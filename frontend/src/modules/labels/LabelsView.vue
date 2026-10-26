<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { RecipeSummary } from '@/contracts/domain'
import type {
  BoxFlowStage,
  InFlightLabelsResponse,
  InFlightLabelSummary,
  PalletRoute,
} from '@/contracts/production'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'

const { t } = useI18n()
const services = useServices()
const runtime = useRuntimeStore()

const labelsData = ref<InFlightLabelsResponse>({
  items: [],
  total: 0,
  pendingCount: 0,
  mesConnected: false,
})

const publishedRecipes = ref<RecipeSummary[]>([])
const loading = ref(false)
const submitting = ref(false)
const error = ref<string | null>(null)
const actionMessage = ref<string | null>(null)

// 补录物料配方模态弹窗状态
const bindModalOpen = ref(false)
const activeTarget = ref<InFlightLabelSummary | null>(null)
const selectedRecipeVersionId = ref('')

const bindGate = useCommandGate('Label.BindMaterial')

let requestGeneration = 0
let refreshTimer: number | null = null

const eligibleRecipes = computed(() =>
  publishedRecipes.value.filter(
    (item) => item.lifecycle === 'Published' && item.productionEligibility.status === 'Eligible',
  ),
)

onMounted(async () => {
  await Promise.all([loadLabels(), loadPublishedRecipes()])
  refreshTimer = window.setInterval(() => {
    void loadLabels()
  }, 4_000)
})

onBeforeUnmount(() => {
  requestGeneration += 1
  if (refreshTimer !== null) {
    window.clearInterval(refreshTimer)
    refreshTimer = null
  }
})

watch(
  () => runtime.boxFlowProjectionRevision,
  () => void loadLabels(),
)

async function loadLabels(): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  try {
    const res = await services.query.inFlightLabels()
    if (generation !== requestGeneration) return
    labelsData.value = res
    error.value = null
  } catch (cause) {
    if (generation === requestGeneration) {
      error.value = message(cause, '在途标签数据获取失败')
    }
  } finally {
    if (generation === requestGeneration) {
      loading.value = false
    }
  }
}

async function loadPublishedRecipes(): Promise<void> {
  try {
    const page = await services.query.recipes({
      page: 1,
      pageSize: 200,
      lifecycle: 'Published',
    })
    publishedRecipes.value = page.items
  } catch (cause) {
    // 允许静默失败，避免打断在途监控
    console.warn('获取已发布配方失败', cause)
  }
}

function openBindModal(item: InFlightLabelSummary): void {
  activeTarget.value = item
  selectedRecipeVersionId.value = eligibleRecipes.value[0]?.id ?? ''
  bindModalOpen.value = true
  actionMessage.value = null
}

function closeBindModal(): void {
  bindModalOpen.value = false
  activeTarget.value = null
  selectedRecipeVersionId.value = ''
}

async function submitBindMaterial(): Promise<void> {
  if (!activeTarget.value || !selectedRecipeVersionId.value) return
  submitting.value = true
  error.value = null
  actionMessage.value = null

  try {
    await services.commands.submit('Label.BindMaterial', {
      commandId: crypto.randomUUID(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode: activeTarget.value.barcode,
        recipeVersionId: selectedRecipeVersionId.value,
      },
    })
    actionMessage.value = `${t('labels.bindSuccess')}（${activeTarget.value.barcode}）`
    closeBindModal()
    await loadLabels()
  } catch (cause) {
    error.value = message(cause, t('labels.bindFailed'))
  } finally {
    submitting.value = false
  }
}

function routeText(route: PalletRoute | null): string {
  if (route === 'Upper') return t('labels.upperRoute')
  if (route === 'Lower') return t('labels.lowerRoute')
  if (route === 'Manual') return t('labels.manualRoute')
  return '—'
}

function stageText(stage: BoxFlowStage): string {
  switch (stage) {
    case 'Identified':
      return t('labels.stageIdentified')
    case 'Weighing':
      return t('labels.stageWeighing')
    case 'Judged':
      return t('labels.stageJudged')
    case 'Weighed':
      return t('labels.stageWeighed')
    case 'RejectedNg':
      return t('labels.stageRejectedNg')
    case 'Routing':
      return t('labels.stageRouting')
    case 'RouteCommitted':
      return t('labels.stageRouteCommitted')
    case 'Routed':
      return t('labels.stageRouted')
    case 'Picking':
      return t('labels.stagePicking')
    case 'HeldByRobot':
      return t('labels.stageHeldByRobot')
    case 'Placing':
      return t('labels.stagePlacing')
    case 'Placed':
      return t('labels.stagePlaced')
    case 'Blocked':
      return t('labels.stageBlocked')
    default:
      return stage
  }
}

function stageTone(stage: BoxFlowStage): 'neutral' | 'info' | 'success' | 'warning' | 'danger' {
  switch (stage) {
    case 'Blocked':
    case 'RejectedNg':
      return 'danger'
    case 'Placed':
      return 'success'
    case 'Routing':
    case 'RouteCommitted':
    case 'Routed':
    case 'Picking':
    case 'HeldByRobot':
    case 'Placing':
      return 'info'
    default:
      return 'neutral'
  }
}

function weightDisplay(val: number | null): string {
  return val !== null ? `${val.toFixed(2)} kg` : '—'
}

function message(cause: unknown, fallback: string): string {
  if (cause instanceof ApplicationError) {
    return `${cause.problem.code}：${cause.problem.detail || cause.problem.title}`
  }
  return cause instanceof Error ? cause.message : fallback
}
</script>

<template>
  <div class="page labels-page">
    <header class="page-head">
      <div>
        <h1>{{ t('labels.title') }}</h1>
        <p class="subtitle">{{ t('labels.subtitle') }}</p>
      </div>
      <div class="page-actions">
        <IndustrialButton variant="default" size="compact" :loading="loading" @click="loadLabels">
          {{ t('common.refresh') }}
        </IndustrialButton>
      </div>
    </header>

    <!-- 顶部待补录告警横幅 -->
    <div v-if="labelsData.pendingCount > 0" class="pending-warning-banner" role="alert">
      <div class="banner-icon">
        <svg viewBox="0 0 24 24" width="20" height="20" fill="currentColor">
          <path d="M12 2L1 21h22L12 2zm1 14h-2v-2h2v2zm0-4h-2V8h2v4z" />
        </svg>
      </div>
      <div class="banner-content">
        <strong>{{ t('labels.pendingWarning', { count: labelsData.pendingCount }) }}</strong>
      </div>
    </div>

    <!-- 状态指示与统计卡片行 -->
    <div class="summary-cards">
      <div class="summary-card">
        <span class="card-label">{{ t('labels.totalInFlight') }}</span>
        <span class="card-value font-mono">{{ labelsData.total }}</span>
      </div>

      <div class="summary-card" :class="{ 'card-warn': labelsData.pendingCount > 0 }">
        <span class="card-label">{{ t('labels.pendingCount') }}</span>
        <span class="card-value font-mono">{{ labelsData.pendingCount }}</span>
      </div>

      <div class="summary-card">
        <span class="card-label">{{ t('labels.mesStatusTitle') }}</span>
        <div class="mes-status">
          <span
            class="status-indicator"
            :class="labelsData.mesConnected ? 'indicator-online' : 'indicator-offline'"
          />
          <span class="status-text">
            {{ labelsData.mesConnected ? t('labels.mesConnected') : t('labels.mesDisconnected') }}
          </span>
        </div>
      </div>
    </div>

    <!-- 错误与操作反馈提示 -->
    <p v-if="error" class="inline-alert error-alert" role="alert">{{ error }}</p>
    <p v-if="actionMessage" class="inline-alert success-alert" role="status">{{ actionMessage }}</p>

    <!-- 主表格卡片 -->
    <section class="card table-card">
      <div class="card__head">
        <span class="head-title">{{ t('labels.tableTitle') }}</span>
        <span class="badge-total">{{ t('labels.boxCount', { count: labelsData.items.length }) }}</span>
      </div>

      <div class="table-container">
        <table class="labels-table" :aria-busy="loading">
          <thead>
            <tr>
              <th>{{ t('labels.barcode') }}</th>
              <th>{{ t('labels.identifiedAt') }}</th>
              <th>{{ t('labels.grossWeight') }}</th>
              <th>{{ t('labels.netWeight') }}</th>
              <th>{{ t('labels.measuredWeight') }}</th>
              <th>{{ t('labels.stage') }}</th>
              <th>{{ t('labels.bindingStatus') }}</th>
              <th>{{ t('labels.recipeCode') }}</th>
              <th>{{ t('labels.route') }}</th>
              <th class="actions-col">{{ t('common.actions') }}</th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="item in labelsData.items"
              :key="item.barcode"
              :class="{ 'row-pending': item.materialBindingStatus === 'Pending' }"
            >
              <td class="font-mono barcode-cell">{{ item.barcode }}</td>
              <td class="font-mono time-cell">{{ item.identifiedAt }}</td>
              <td class="font-mono weight-cell">{{ weightDisplay(item.grossWeightKg) }}</td>
              <td class="font-mono weight-cell">{{ weightDisplay(item.netWeightKg) }}</td>
              <td class="font-mono weight-cell">{{ weightDisplay(item.measuredWeightKg) }}</td>
              <td>
                <StatusTag :tone="stageTone(item.stage)" :label="stageText(item.stage)" />
              </td>
              <td>
                <StatusTag
                  :tone="item.materialBindingStatus === 'Pending' ? 'warning' : 'success'"
                  :label="item.materialBindingStatus === 'Pending' ? t('labels.pending') : t('labels.bound')"
                />
              </td>
              <td class="font-mono">
                <span v-if="item.recipeCode">{{ item.recipeCode }}</span>
                <span v-else class="text-muted">{{ t('labels.unbound') }}</span>
              </td>
              <td>
                <span
                  class="route-badge"
                  :class="{
                    'route-manual': item.route === 'Manual',
                    'route-upper': item.route === 'Upper',
                    'route-lower': item.route === 'Lower',
                  }"
                >
                  {{ routeText(item.route) }}
                </span>
              </td>
              <td class="actions-col">
                <IndustrialButton
                  v-if="item.materialBindingStatus === 'Pending'"
                  variant="primary"
                  size="dense"
                  :disabled="!bindGate.allowed"
                  @click="openBindModal(item)"
                >
                  {{ t('labels.bindMaterial') }}
                </IndustrialButton>
                <span v-else class="text-muted">—</span>
              </td>
            </tr>
            <tr v-if="!loading && labelsData.items.length === 0">
              <td colspan="10" class="empty-state">{{ t('labels.emptyText') }}</td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <!-- 关联物料配方模态弹窗 -->
    <div
      v-if="bindModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-labelledby="bind-modal-title"
    >
      <div class="modal-card">
        <header class="modal-header">
          <h2 id="bind-modal-title">{{ t('labels.bindMaterialTitle') }}</h2>
          <button class="modal-close" aria-label="关闭" @click="closeBindModal">×</button>
        </header>

        <div class="modal-body">
          <div class="form-row">
            <span class="form-label">{{ t('labels.barcode') }}</span>
            <span class="form-value font-mono">{{ activeTarget?.barcode }}</span>
          </div>

          <div class="form-row">
            <span class="form-label">{{ t('labels.grossWeight') }}</span>
            <span class="form-value font-mono">
              {{ weightDisplay(activeTarget?.grossWeightKg ?? null) }}
            </span>
          </div>

          <div class="form-group">
            <label for="recipe-select" class="form-label">{{ t('labels.selectRecipe') }}</label>
            <select id="recipe-select" v-model="selectedRecipeVersionId" class="form-select">
              <option value="" disabled>{{ t('labels.selectRecipePlaceholder') }}</option>
              <option v-for="recipe in eligibleRecipes" :key="recipe.id" :value="recipe.id">
                {{ recipe.code }} - {{ recipe.name }} (修订 {{ recipe.revision }})
              </option>
            </select>
          </div>
        </div>

        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" :disabled="submitting" @click="closeBindModal">
            {{ t('common.cancel') }}
          </IndustrialButton>
          <IndustrialButton
            variant="primary"
            size="compact"
            :loading="submitting"
            :disabled="!selectedRecipeVersionId || !bindGate.allowed"
            @click="submitBindMaterial"
          >
            {{ t('common.confirm') }}
          </IndustrialButton>
        </footer>
      </div>
    </div>
  </div>
</template>

<style scoped>
.labels-page {
  display: flex;
  flex-direction: column;
  gap: 16px;
  padding: 16px;
}

.page-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.page-head h1 {
  margin: 0;
  font-size: 20px;
  font-weight: 600;
  color: var(--dps-text, #1e293b);
}

.subtitle {
  margin: 4px 0 0;
  font-size: 13px;
  color: var(--dps-text-muted, #64748b);
}

.pending-warning-banner {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 12px 16px;
  background-color: #fffbeb;
  border: 1px solid #fef3c7;
  border-left: 4px solid var(--dps-warn, #d97706);
  border-radius: 4px;
  color: #92400e;
}

.banner-icon {
  display: flex;
  align-items: center;
  color: var(--dps-warn, #d97706);
}

.banner-content {
  font-size: 14px;
  line-height: 1.5;
}

.summary-cards {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
  gap: 16px;
}

.summary-card {
  background: var(--dps-surface, #fff);
  border: 1px solid var(--dps-border, #e2e8f0);
  border-radius: 6px;
  padding: 14px 16px;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.summary-card.card-warn {
  border-color: var(--dps-warn, #d97706);
  background: #fffdf5;
}

.card-label {
  font-size: 12px;
  font-weight: 500;
  color: var(--dps-text-muted, #64748b);
}

.card-value {
  font-size: 24px;
  font-weight: 700;
  color: var(--dps-text, #0f172a);
}

.card-warn .card-value {
  color: var(--dps-warn, #d97706);
}

.mes-status {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-top: 4px;
}

.status-indicator {
  width: 10px;
  height: 10px;
  border-radius: 50%;
}

.indicator-online {
  background-color: var(--dps-success, #16a34a);
  box-shadow: 0 0 6px rgb(22 163 74 / 40%);
}

.indicator-offline {
  background-color: var(--dps-warn, #d97706);
  box-shadow: 0 0 6px rgb(217 119 6 / 40%);
}

.status-text {
  font-size: 13px;
  font-weight: 500;
  color: var(--dps-text, #1e293b);
}

.card {
  background: var(--dps-surface, #fff);
  border: 1px solid var(--dps-border, #e2e8f0);
  border-radius: 6px;
  overflow: hidden;
}

.card__head {
  padding: 12px 16px;
  background: var(--dps-surface-2, #f8fafc);
  border-bottom: 1px solid var(--dps-border, #e2e8f0);
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.head-title {
  font-size: 14px;
  font-weight: 600;
  color: var(--dps-text, #0f172a);
}

.badge-total {
  font-size: 12px;
  font-weight: 500;
  color: var(--dps-text-muted, #64748b);
  background: var(--dps-desktop, #e8e2d5);
  padding: 2px 8px;
  border-radius: 10px;
}

.table-container {
  overflow-x: auto;
}

.labels-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 13px;
  text-align: left;
}

.labels-table th {
  padding: 10px 14px;
  font-weight: 600;
  color: var(--dps-text-muted, #475569);
  background: var(--dps-surface-2, #f8fafc);
  border-bottom: 1px solid var(--dps-border, #e2e8f0);
  white-space: nowrap;
}

.labels-table td {
  padding: 10px 14px;
  border-bottom: 1px solid var(--dps-border, #e2e8f0);
  color: var(--dps-text, #1e293b);
  white-space: nowrap;
}

.row-pending {
  background-color: #fffdf5;
}

.barcode-cell {
  font-weight: 600;
  color: var(--dps-text, #0f172a);
}

.time-cell {
  color: var(--dps-text-muted, #64748b);
  font-size: 12px;
}

.weight-cell {
  text-align: right;
  padding-right: 20px;
}

.actions-col {
  text-align: center;
  width: 110px;
}

.route-badge {
  display: inline-block;
  padding: 2px 8px;
  border-radius: 4px;
  font-size: 12px;
  font-weight: 500;
  background: var(--dps-surface-2, #f1f5f9);
  color: var(--dps-text, #334155);
}

.route-badge.route-upper {
  background: #eff6ff;
  color: #1d4ed8;
}

.route-badge.route-lower {
  background: #f0fdf4;
  color: #15803d;
}

.route-badge.route-manual {
  background: #fef2f2;
  color: #b91c1c;
  font-weight: 600;
}

.text-muted {
  color: var(--dps-text-muted, #94a3b8);
}

.empty-state {
  text-align: center;
  padding: 32px 16px;
  color: var(--dps-text-muted, #94a3b8);
}

.inline-alert {
  padding: 10px 14px;
  border-radius: 4px;
  font-size: 13px;
  margin: 0;
}

.error-alert {
  background: #fef2f2;
  color: #b91c1c;
  border: 1px solid #fecaca;
}

.success-alert {
  background: #f0fdf4;
  color: #15803d;
  border: 1px solid #bbf7d0;
}

/* 模态框样式 */
.modal-backdrop {
  position: fixed;
  inset: 0;
  background: rgb(0 0 0 / 45%);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
}

.modal-card {
  width: 480px;
  max-width: 90vw;
  background: var(--dps-surface, #fff);
  border-radius: 8px;
  box-shadow: 0 10px 25px rgb(0 0 0 / 20%);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.modal-header {
  padding: 14px 20px;
  background: var(--dps-surface-2, #f8fafc);
  border-bottom: 1px solid var(--dps-border, #e2e8f0);
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.modal-header h2 {
  margin: 0;
  font-size: 16px;
  font-weight: 600;
}

.modal-close {
  background: none;
  border: none;
  font-size: 20px;
  line-height: 1;
  color: var(--dps-text-muted, #64748b);
  cursor: pointer;
}

.modal-body {
  padding: 20px;
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.form-row {
  display: flex;
  justify-content: space-between;
  font-size: 13px;
  padding-bottom: 8px;
  border-bottom: 1px dashed var(--dps-border, #e2e8f0);
}

.form-label {
  color: var(--dps-text-muted, #64748b);
}

.form-value {
  font-weight: 600;
  color: var(--dps-text, #0f172a);
}

.form-group {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.form-select {
  height: var(--dps-input-height, 36px);
  padding: 0 10px;
  border: 1px solid var(--dps-border, #cbd5e1);
  border-radius: 4px;
  font-size: 13px;
  background: var(--dps-surface, #fff);
  color: var(--dps-text, #0f172a);
}

.form-select:focus {
  outline: none;
  border-color: var(--dps-primary, #b8860b);
}

.modal-footer {
  padding: 12px 20px;
  background: var(--dps-surface-2, #f8fafc);
  border-top: 1px solid var(--dps-border, #e2e8f0);
  display: flex;
  justify-content: flex-end;
  gap: 10px;
}
</style>
