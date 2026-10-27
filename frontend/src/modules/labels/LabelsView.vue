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
  totalCount: 0,
  total: 0,
  pendingCount: 0,
  mesConnected: false,
})

const publishedRecipes = ref<RecipeSummary[]>([])
const loading = ref(false)
const submitting = ref(false)
const error = ref<string | null>(null)
const actionMessage = ref<string | null>(null)

// 过滤筛选状态
const searchKeyword = ref('')
const selectedStatusFilter = ref<'ALL' | 'Pending' | 'Bound'>('ALL')
const selectedStageFilter = ref<string>('ALL')

// 新建/手动录入标签模态弹窗状态
const createModalOpen = ref(false)
const newBarcode = ref('')
const newRecipeVersionId = ref('')
const newGrossWeightKg = ref<number | null>(null)
const newNetWeightKg = ref<number | null>(null)

// 修改/编辑标签模态弹窗状态
const editModalOpen = ref(false)
const editTarget = ref<InFlightLabelSummary | null>(null)
const editRecipeVersionId = ref('')
const editGrossWeightKg = ref<number | null>(null)
const editNetWeightKg = ref<number | null>(null)

// 作废/移出确认弹窗状态
const removeModalOpen = ref(false)
const removeTarget = ref<InFlightLabelSummary | null>(null)
const removeReason = ref('')

// 快捷补录物料配方模态弹窗状态
const bindModalOpen = ref(false)
const bindTarget = ref<InFlightLabelSummary | null>(null)
const selectedRecipeVersionId = ref('')

// 门禁权限
const bindGate = useCommandGate('Label.BindMaterial')
const createGate = useCommandGate('Label.Create')
const removeGate = useCommandGate('Label.Remove')
const updateGate = useCommandGate('Label.Update')

let requestGeneration = 0
let refreshTimer: number | null = null

const eligibleRecipes = computed(() =>
  publishedRecipes.value.filter(
    (item) => item.lifecycle === 'Published' && item.productionEligibility.status === 'Eligible',
  ),
)

// 响应式多维过滤在途数据
const displayItems = computed(() => {
  let list = labelsData.value.items
  const kw = searchKeyword.value.trim().toLowerCase()
  if (kw) {
    list = list.filter(
      (item) =>
        item.barcode.toLowerCase().includes(kw) ||
        (item.materialCode && item.materialCode.toLowerCase().includes(kw)) ||
        (item.materialName && item.materialName.toLowerCase().includes(kw)) ||
        (item.recipeCode && item.recipeCode.toLowerCase().includes(kw)),
    )
  }
  if (selectedStatusFilter.value !== 'ALL') {
    list = list.filter((item) => item.materialBindingStatus === selectedStatusFilter.value)
  }
  if (selectedStageFilter.value !== 'ALL') {
    list = list.filter((item) => item.stage === selectedStageFilter.value)
  }
  return list
})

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
    labelsData.value = {
      ...res,
      totalCount: res.totalCount,
      total: res.totalCount,
    }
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
    console.warn('获取已发布配方失败', cause)
  }
}

// ---- 新建/手动录入标签流程 ----
function openCreateModal(): void {
  newBarcode.value = ''
  newRecipeVersionId.value = ''
  newGrossWeightKg.value = null
  newNetWeightKg.value = null
  createModalOpen.value = true
  actionMessage.value = null
  error.value = null
}

function closeCreateModal(): void {
  createModalOpen.value = false
}

async function submitCreateLabel(): Promise<void> {
  const barcode = newBarcode.value.trim()
  if (!barcode) return
  submitting.value = true
  error.value = null
  actionMessage.value = null

  try {
    await services.commands.submit('Label.Create', {
      commandId: crypto.randomUUID(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode,
        recipeVersionId: newRecipeVersionId.value || null,
        grossWeightKg: newGrossWeightKg.value,
        netWeightKg: newNetWeightKg.value,
      },
    })
    actionMessage.value = `${t('labels.createSuccess')}（${barcode}）`
    closeCreateModal()
    await loadLabels()
  } catch (cause) {
    error.value = message(cause, t('labels.createFailed'))
  } finally {
    submitting.value = false
  }
}

// ---- 修改/换绑标签流程 ----
function openEditModal(item: InFlightLabelSummary): void {
  editTarget.value = item
  // 查找匹配的配方ID
  const matched = publishedRecipes.value.find(
    (r) => r.code === item.recipeCode || r.code === item.materialCode,
  )
  editRecipeVersionId.value = matched?.id ?? ''
  editGrossWeightKg.value = item.grossWeightKg
  editNetWeightKg.value = item.netWeightKg
  editModalOpen.value = true
  actionMessage.value = null
  error.value = null
}

function closeEditModal(): void {
  editModalOpen.value = false
  editTarget.value = null
}

async function submitUpdateLabel(): Promise<void> {
  if (!editTarget.value) return
  submitting.value = true
  error.value = null
  actionMessage.value = null

  try {
    await services.commands.submit('Label.Update', {
      commandId: crypto.randomUUID(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode: editTarget.value.barcode,
        recipeVersionId: editRecipeVersionId.value || null,
        grossWeightKg: editGrossWeightKg.value,
        netWeightKg: editNetWeightKg.value,
      },
    })
    actionMessage.value = `${t('labels.updateSuccess')}（${editTarget.value.barcode}）`
    closeEditModal()
    await loadLabels()
  } catch (cause) {
    error.value = message(cause, t('labels.updateFailed'))
  } finally {
    submitting.value = false
  }
}

// ---- 作废/移出在途纸箱流程 ----
function openRemoveModal(item: InFlightLabelSummary): void {
  removeTarget.value = item
  removeReason.value = ''
  removeModalOpen.value = true
  actionMessage.value = null
  error.value = null
}

function closeRemoveModal(): void {
  removeModalOpen.value = false
  removeTarget.value = null
}

async function submitRemoveLabel(): Promise<void> {
  if (!removeTarget.value) return
  submitting.value = true
  error.value = null
  actionMessage.value = null

  try {
    await services.commands.submit('Label.Remove', {
      commandId: crypto.randomUUID(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode: removeTarget.value.barcode,
        reason: removeReason.value.trim() || undefined,
      },
    })
    actionMessage.value = `${t('labels.removeSuccess')}（${removeTarget.value.barcode}）`
    closeRemoveModal()
    await loadLabels()
  } catch (cause) {
    error.value = message(cause, t('labels.removeFailed'))
  } finally {
    submitting.value = false
  }
}

// ---- 快捷补录物料流程 ----
function openBindModal(item: InFlightLabelSummary): void {
  bindTarget.value = item
  selectedRecipeVersionId.value = eligibleRecipes.value[0]?.id ?? ''
  bindModalOpen.value = true
  actionMessage.value = null
  error.value = null
}

function closeBindModal(): void {
  bindModalOpen.value = false
  bindTarget.value = null
  selectedRecipeVersionId.value = ''
}

async function submitBindMaterial(): Promise<void> {
  if (!bindTarget.value || !selectedRecipeVersionId.value) return
  submitting.value = true
  error.value = null
  actionMessage.value = null

  try {
    await services.commands.submit('Label.BindMaterial', {
      commandId: crypto.randomUUID(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode: bindTarget.value.barcode,
        recipeVersionId: selectedRecipeVersionId.value,
      },
    })
    actionMessage.value = `${t('labels.bindSuccess')}（${bindTarget.value.barcode}）`
    closeBindModal()
    await loadLabels()
  } catch (cause) {
    error.value = message(cause, t('labels.bindFailed'))
  } finally {
    submitting.value = false
  }
}

// ---- 辅助逻辑与展示 ----
function canRemove(item: InFlightLabelSummary): boolean {
  return !['Picking', 'HeldByRobot', 'Placing', 'Placed', 'RejectedNg'].includes(item.stage)
}

function canEdit(item: InFlightLabelSummary): boolean {
  return !['Picking', 'HeldByRobot', 'Placing', 'Placed', 'RejectedNg'].includes(item.stage)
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

function weightDisplay(val: number | null | undefined): string {
  return val !== null && val !== undefined ? `${val.toFixed(2)} kg` : '—'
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
        <IndustrialButton
          variant="primary"
          size="compact"
          :disabled="!createGate.allowed"
          @click="openCreateModal"
        >
          + {{ t('labels.createLabel') }}
        </IndustrialButton>
        <IndustrialButton variant="default" size="compact" :loading="loading" @click="loadLabels">
          {{ t('common.refresh') }}
        </IndustrialButton>
      </div>
    </header>

    <!-- 待补录告警横幅 -->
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

    <!-- 统计指示行 -->
    <div class="summary-cards">
      <div class="summary-card">
        <span class="card-label">{{ t('labels.totalInFlight') }}</span>
        <span class="card-value font-mono">{{ labelsData.totalCount }}</span>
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

    <!-- 提示与反馈 -->
    <p v-if="error" class="inline-alert error-alert" role="alert">{{ error }}</p>
    <p v-if="actionMessage" class="inline-alert success-alert" role="status">{{ actionMessage }}</p>

    <!-- 主表格卡片与检索栏 -->
    <section class="card table-card">
      <div class="card__head flex-between">
        <div class="head-left">
          <span class="head-title">{{ t('labels.tableTitle') }}</span>
          <span class="badge-total">{{ t('labels.boxCount', { count: displayItems.length }) }}</span>
        </div>

        <!-- 过滤与搜索控件区 -->
        <div class="filter-toolbar">
          <div class="search-box">
            <input
              v-model="searchKeyword"
              type="text"
              class="form-input search-input"
              :placeholder="t('labels.searchPlaceholder')"
            />
          </div>

          <div class="filter-item">
            <select v-model="selectedStatusFilter" class="form-select filter-select">
              <option value="ALL">{{ t('labels.filterAll') }}</option>
              <option value="Pending">{{ t('labels.pending') }}</option>
              <option value="Bound">{{ t('labels.bound') }}</option>
            </select>
          </div>

          <div class="filter-item">
            <select v-model="selectedStageFilter" class="form-select filter-select">
              <option value="ALL">{{ t('labels.filterAllStages') }}</option>
              <option value="Identified">{{ t('labels.stageIdentified') }}</option>
              <option value="Weighing">{{ t('labels.stageWeighing') }}</option>
              <option value="Judged">{{ t('labels.stageJudged') }}</option>
              <option value="Weighed">{{ t('labels.stageWeighed') }}</option>
              <option value="Routing">{{ t('labels.stageRouting') }}</option>
              <option value="RouteCommitted">{{ t('labels.stageRouteCommitted') }}</option>
              <option value="Routed">{{ t('labels.stageRouted') }}</option>
              <option value="Picking">{{ t('labels.stagePicking') }}</option>
              <option value="HeldByRobot">{{ t('labels.stageHeldByRobot') }}</option>
              <option value="Placing">{{ t('labels.stagePlacing') }}</option>
            </select>
          </div>
        </div>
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
              v-for="item in displayItems"
              :key="item.barcode"
              :class="{ 'row-pending': item.materialBindingStatus === 'Pending' }"
            >
              <td class="font-mono barcode-cell">{{ item.barcode }}</td>
              <td class="font-mono time-cell">{{ item.identifiedAt }}</td>
              <td class="font-mono weight-cell">{{ weightDisplay(item.grossWeightKg) }}</td>
              <td class="font-mono weight-cell">{{ weightDisplay(item.netWeightKg) }}</td>
              <td class="font-mono weight-cell">
                {{ weightDisplay(item.weightKg ?? item.measuredWeightKg) }}
              </td>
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
                <span v-if="item.materialName || item.recipeCode">
                  {{ item.materialName || item.recipeCode }}
                </span>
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
                <div class="row-actions">
                  <!-- 快捷关联配方 -->
                  <IndustrialButton
                    v-if="item.materialBindingStatus === 'Pending'"
                    variant="primary"
                    size="dense"
                    :disabled="!bindGate.allowed"
                    @click="openBindModal(item)"
                  >
                    {{ t('labels.bindMaterial') }}
                  </IndustrialButton>

                  <!-- 修改换绑 -->
                  <IndustrialButton
                    variant="default"
                    size="dense"
                    :disabled="!updateGate.allowed || !canEdit(item)"
                    :title="canEdit(item) ? '' : '机械手作业中禁止修改'"
                    @click="openEditModal(item)"
                  >
                    {{ t('labels.editLabel') }}
                  </IndustrialButton>

                  <!-- 作废移出 -->
                  <IndustrialButton
                    variant="danger"
                    size="dense"
                    :disabled="!removeGate.allowed || !canRemove(item)"
                    :title="canRemove(item) ? '' : '机械手作业中严禁移除'"
                    @click="openRemoveModal(item)"
                  >
                    {{ t('labels.removeLabel') }}
                  </IndustrialButton>
                </div>
              </td>
            </tr>
            <tr v-if="!loading && displayItems.length === 0">
              <td colspan="10" class="empty-state">{{ t('labels.emptyText') }}</td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <!-- 1. 新建/手动录入标签模态弹窗 -->
    <div
      v-if="createModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-labelledby="create-modal-title"
    >
      <div class="modal-card">
        <header class="modal-header">
          <h2 id="create-modal-title">{{ t('labels.createLabelTitle') }}</h2>
          <button class="modal-close" aria-label="关闭" @click="closeCreateModal">×</button>
        </header>

        <div class="modal-body">
          <div class="form-group">
            <label for="create-barcode" class="form-label">{{ t('labels.barcode') }} *</label>
            <input
              id="create-barcode"
              v-model="newBarcode"
              type="text"
              class="form-input"
              placeholder="请输入条码标识（如 BOX-1001）"
            />
          </div>

          <div class="form-group">
            <label for="create-recipe" class="form-label">{{ t('labels.selectRecipe') }}</label>
            <select id="create-recipe" v-model="newRecipeVersionId" class="form-select">
              <option value="">暂不关联（创建为待补录状态）</option>
              <option v-for="recipe in eligibleRecipes" :key="recipe.id" :value="recipe.id">
                {{ recipe.code }} - {{ recipe.name }} (修订 {{ recipe.revision }})
              </option>
            </select>
          </div>

          <div class="form-grid-2">
            <div class="form-group">
              <label for="create-gross" class="form-label">{{ t('labels.grossWeight') }}</label>
              <input
                id="create-gross"
                v-model.number="newGrossWeightKg"
                type="number"
                step="0.01"
                min="0"
                class="form-input"
                placeholder="例如 12.50"
              />
            </div>
            <div class="form-group">
              <label for="create-net" class="form-label">{{ t('labels.netWeight') }}</label>
              <input
                id="create-net"
                v-model.number="newNetWeightKg"
                type="number"
                step="0.01"
                min="0"
                class="form-input"
                placeholder="例如 11.50"
              />
            </div>
          </div>
        </div>

        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" :disabled="submitting" @click="closeCreateModal">
            {{ t('common.cancel') }}
          </IndustrialButton>
          <IndustrialButton
            variant="primary"
            size="compact"
            :loading="submitting"
            :disabled="!newBarcode.trim() || !createGate.allowed"
            @click="submitCreateLabel"
          >
            {{ t('common.confirm') }}
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 2. 修改标签与换绑物料模态弹窗 -->
    <div
      v-if="editModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-labelledby="edit-modal-title"
    >
      <div class="modal-card">
        <header class="modal-header">
          <h2 id="edit-modal-title">{{ t('labels.editLabelTitle') }}</h2>
          <button class="modal-close" aria-label="关闭" @click="closeEditModal">×</button>
        </header>

        <div class="modal-body">
          <div class="form-row">
            <span class="form-label">{{ t('labels.barcode') }}</span>
            <span class="form-value font-mono">{{ editTarget?.barcode }}</span>
          </div>

          <div class="form-group">
            <label for="edit-recipe" class="form-label">{{ t('labels.selectRecipe') }}</label>
            <select id="edit-recipe" v-model="editRecipeVersionId" class="form-select">
              <option value="">保持原配方不变</option>
              <option v-for="recipe in eligibleRecipes" :key="recipe.id" :value="recipe.id">
                {{ recipe.code }} - {{ recipe.name }} (修订 {{ recipe.revision }})
              </option>
            </select>
          </div>

          <div class="form-grid-2">
            <div class="form-group">
              <label for="edit-gross" class="form-label">{{ t('labels.grossWeight') }}</label>
              <input
                id="edit-gross"
                v-model.number="editGrossWeightKg"
                type="number"
                step="0.01"
                min="0"
                class="form-input"
              />
            </div>
            <div class="form-group">
              <label for="edit-net" class="form-label">{{ t('labels.netWeight') }}</label>
              <input
                id="edit-net"
                v-model.number="editNetWeightKg"
                type="number"
                step="0.01"
                min="0"
                class="form-input"
              />
            </div>
          </div>
        </div>

        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" :disabled="submitting" @click="closeEditModal">
            {{ t('common.cancel') }}
          </IndustrialButton>
          <IndustrialButton
            variant="primary"
            size="compact"
            :loading="submitting"
            :disabled="!updateGate.allowed"
            @click="submitUpdateLabel"
          >
            {{ t('common.confirm') }}
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 3. 作废/移出确认模态弹窗 -->
    <div
      v-if="removeModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-labelledby="remove-modal-title"
    >
      <div class="modal-card">
        <header class="modal-header">
          <h2 id="remove-modal-title" class="danger-title">{{ t('labels.removeLabelTitle') }}</h2>
          <button class="modal-close" aria-label="关闭" @click="closeRemoveModal">×</button>
        </header>

        <div class="modal-body">
          <p class="remove-confirm-text">
            {{ t('labels.removeConfirmText', { barcode: removeTarget?.barcode }) }}
          </p>

          <div class="form-group">
            <label for="remove-reason" class="form-label">{{ t('labels.removeReason') }}</label>
            <input
              id="remove-reason"
              v-model="removeReason"
              type="text"
              class="form-input"
              :placeholder="t('labels.removeReasonPlaceholder')"
            />
          </div>
        </div>

        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" :disabled="submitting" @click="closeRemoveModal">
            {{ t('common.cancel') }}
          </IndustrialButton>
          <IndustrialButton
            variant="danger"
            size="compact"
            :loading="submitting"
            :disabled="!removeGate.allowed"
            @click="submitRemoveLabel"
          >
            {{ t('labels.removeLabel') }}
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 4. 快捷补录配方模态弹窗 -->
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
            <span class="form-value font-mono">{{ bindTarget?.barcode }}</span>
          </div>

          <div class="form-row">
            <span class="form-label">{{ t('labels.grossWeight') }}</span>
            <span class="form-value font-mono">
              {{ weightDisplay(bindTarget?.grossWeightKg) }}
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

.page-actions {
  display: flex;
  gap: 10px;
  align-items: center;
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
  box-shadow: 0 0 0 2px rgb(22 163 74 / 20%);
}

.indicator-offline {
  background-color: var(--dps-text-muted, #94a3b8);
}

.status-text {
  font-size: 13px;
  color: var(--dps-text, #334155);
}

.inline-alert {
  margin: 0;
  padding: 10px 14px;
  border-radius: 4px;
  font-size: 13px;
}

.error-alert {
  background-color: #fef2f2;
  color: var(--dps-danger, #dc2626);
  border: 1px solid #fee2e2;
}

.success-alert {
  background-color: #f0fdf4;
  color: var(--dps-success, #16a34a);
  border: 1px solid #dcfce7;
}

.table-card {
  display: flex;
  flex-direction: column;
  background: var(--dps-surface, #fff);
  border: 1px solid var(--dps-border, #e2e8f0);
  border-radius: 6px;
  overflow: hidden;
}

.flex-between {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 14px 16px;
  border-bottom: 1px solid var(--dps-border, #e2e8f0);
  flex-wrap: wrap;
  gap: 12px;
}

.head-left {
  display: flex;
  align-items: center;
  gap: 10px;
}

.head-title {
  font-size: 15px;
  font-weight: 600;
  color: var(--dps-text, #0f172a);
}

.badge-total {
  font-size: 12px;
  padding: 2px 8px;
  border-radius: 12px;
  background: var(--dps-surface-alt, #f1f5f9);
  color: var(--dps-text-muted, #64748b);
  font-weight: 500;
}

.filter-toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.search-input {
  width: 240px;
  height: 36px;
  padding: 0 10px;
  border: 1px solid var(--dps-border, #cbd5e1);
  border-radius: 4px;
  font-size: 13px;
}

.filter-select {
  height: 36px;
  padding: 0 10px;
  border: 1px solid var(--dps-border, #cbd5e1);
  border-radius: 4px;
  font-size: 13px;
  background-color: #fff;
}

.table-container {
  overflow-x: auto;
}

.labels-table {
  width: 100%;
  border-collapse: collapse;
  text-align: left;
  font-size: 13px;
}

.labels-table th {
  background: var(--dps-surface-alt, #f8fafc);
  color: var(--dps-text-muted, #64748b);
  font-weight: 600;
  padding: 10px 14px;
  border-bottom: 1px solid var(--dps-border, #e2e8f0);
  white-space: nowrap;
}

.labels-table td {
  padding: 10px 14px;
  border-bottom: 1px solid var(--dps-border, #e2e8f0);
  color: var(--dps-text, #1e293b);
  vertical-align: middle;
}

.row-pending {
  background-color: #fffdf5;
}

.row-actions {
  display: flex;
  gap: 6px;
  align-items: center;
}

.font-mono {
  font-family: ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace;
}

.barcode-cell {
  font-weight: 600;
  color: var(--dps-primary, #0284c7);
}

.time-cell {
  font-size: 12px;
  color: var(--dps-text-muted, #64748b);
}

.weight-cell {
  font-weight: 500;
}

.route-badge {
  display: inline-block;
  padding: 2px 6px;
  border-radius: 4px;
  font-size: 12px;
  font-weight: 500;
}

.route-manual {
  background-color: #fef3c7;
  color: #92400e;
}

.route-upper {
  background-color: #e0f2fe;
  color: #0369a1;
}

.route-lower {
  background-color: #f3e8ff;
  color: #7e22ce;
}

.actions-col {
  text-align: right;
  white-space: nowrap;
}

.empty-state {
  text-align: center;
  padding: 36px !important;
  color: var(--dps-text-muted, #94a3b8);
  font-style: italic;
}

.text-muted {
  color: var(--dps-text-muted, #94a3b8);
}

/* 模态弹窗 */
.modal-backdrop {
  position: fixed;
  top: 0;
  left: 0;
  width: 100vw;
  height: 100vh;
  background-color: rgb(15 23 42 / 50%);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
}

.modal-card {
  background: #fff;
  border-radius: 8px;
  width: 90%;
  max-width: 480px;
  box-shadow:
    0 20px 25px -5px rgb(0 0 0 / 10%),
    0 10px 10px -5px rgb(0 0 0 / 4%);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.modal-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 14px 18px;
  border-bottom: 1px solid var(--dps-border, #e2e8f0);
}

.modal-header h2 {
  margin: 0;
  font-size: 16px;
  font-weight: 600;
  color: var(--dps-text, #0f172a);
}

.modal-header .danger-title {
  color: var(--dps-danger, #dc2626);
}

.modal-close {
  background: transparent;
  border: none;
  font-size: 20px;
  cursor: pointer;
  color: var(--dps-text-muted, #64748b);
}

.modal-body {
  padding: 18px;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.modal-footer {
  display: flex;
  justify-content: flex-end;
  gap: 10px;
  padding: 12px 18px;
  border-top: 1px solid var(--dps-border, #e2e8f0);
  background: var(--dps-surface-alt, #f8fafc);
}

.form-group {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.form-grid-2 {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
}

.form-label {
  font-size: 13px;
  font-weight: 500;
  color: var(--dps-text, #334155);
}

.form-input,
.form-select {
  height: 36px;
  padding: 0 10px;
  border: 1px solid var(--dps-border, #cbd5e1);
  border-radius: 4px;
  font-size: 13px;
  color: var(--dps-text, #0f172a);
}

.form-row {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 6px 0;
  border-bottom: 1px dashed var(--dps-border, #e2e8f0);
}

.form-value {
  font-size: 13px;
  font-weight: 600;
}

.remove-confirm-text {
  margin: 0;
  font-size: 14px;
  color: var(--dps-text, #334155);
  line-height: 1.5;
}
</style>
