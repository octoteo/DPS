<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import DataTable from '@/components/DataTable.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { Material, MaterialDetail, MaterialRecipeUsage } from '@/contracts/domain'
import { useCommandGate } from '@/security/use-command-gate'

const props = defineProps<{
  open: boolean
  materialId: string | null
}>()

const emit = defineEmits<{
  close: []
  edit: [material: Material]
  delete: [material: Material]
}>()

const services = useServices()
const deleteGate = useCommandGate('Material.Delete', { targetStateEvidence: true })

const loading = ref(false)
const error = ref<string | null>(null)
const detail = ref<MaterialDetail | null>(null)

const recipeUsages = ref<MaterialRecipeUsage[]>([])
const recipePage = ref(1)
const recipePageSize = 10
const recipeTotal = ref(0)
const recipeLoading = ref(false)

const material = computed(() => detail.value?.material ?? null)

const recipeColumns: { key: Extract<keyof MaterialRecipeUsage, string>; label: string }[] = [
  { key: 'recipeCode', label: '配方编码' },
  { key: 'recipeName', label: '配方名称' },
  { key: 'revision', label: '修订号' },
  { key: 'lifecycle', label: '生命周期' },
]

const canDelete = computed(() => {
  if (!material.value) return false
  if (material.value.status !== 'NeedsMapping') return false
  if (!detail.value) return false
  return (
    detail.value.recipeUsageCount === 0 &&
    detail.value.productionBatchCount === 0 &&
    detail.value.palletCycleCount === 0
  )
})

const deleteDisabledReason = computed(() => {
  if (!material.value) return '未加载物料。'
  if (!deleteGate.value.allowed) return deleteGate.value.disabledReason ?? '无删除权限。'
  if (material.value.status !== 'NeedsMapping') return '仅草稿态 (NeedsMapping) 物料允许删除。'
  if (!detail.value) return '正在加载事实引用统计…'
  if (detail.value.recipeUsageCount > 0)
    return `存在 ${String(detail.value.recipeUsageCount)} 个配方引用，严禁删除。`
  if (detail.value.productionBatchCount > 0)
    return `存在 ${String(detail.value.productionBatchCount)} 个生产批次引用，严禁删除。`
  if (detail.value.palletCycleCount > 0)
    return `存在 ${String(detail.value.palletCycleCount)} 个托盘周期引用，严禁删除。`
  return null
})

let detailGeneration = 0
let recipeGeneration = 0

onBeforeUnmount(() => {
  detailGeneration += 1
  recipeGeneration += 1
})

watch(
  () => [props.open, props.materialId] as const,
  ([open, id]) => {
    detailGeneration += 1
    recipeGeneration += 1
    if (!open || !id) {
      detail.value = null
      recipeUsages.value = []
      recipePage.value = 1
      recipeTotal.value = 0
      return
    }
    void loadDetail(id)
  },
  { immediate: true },
)

async function loadDetail(id: string): Promise<void> {
  const currentGen = ++detailGeneration
  loading.value = true
  error.value = null
  try {
    const res = await services.query.materialDetail(id)
    if (currentGen !== detailGeneration || !props.open || props.materialId !== id) return
    detail.value = res
    recipeTotal.value = res.recipeUsageCount
    recipePage.value = 1
    // 真实加载完整第 1 页（10条数据），避免直接拿 5 条摘要造成遗漏
    await loadRecipePage(1, id, currentGen)
  } catch (cause) {
    if (currentGen !== detailGeneration || !props.open || props.materialId !== id) return
    error.value = message(cause, '物料详情加载失败')
  } finally {
    if (currentGen === detailGeneration) {
      loading.value = false
    }
  }
}

async function loadRecipePage(
  targetPage: number,
  targetId: string | null = props.materialId,
  parentGen: number = detailGeneration,
): Promise<void> {
  if (!targetId || !props.open) return
  const currentGen = ++recipeGeneration
  recipeLoading.value = true
  try {
    const res = await services.query.materialRecipeUsages(targetId, {
      page: targetPage,
      pageSize: recipePageSize,
    })
    if (currentGen !== recipeGeneration || parentGen !== detailGeneration || props.materialId !== targetId)
      return
    recipeUsages.value = res.items
    recipeTotal.value = res.total
    recipePage.value = res.page
  } catch (cause) {
    if (currentGen !== recipeGeneration || parentGen !== detailGeneration || props.materialId !== targetId)
      return
    error.value = message(cause, '配方引用加载失败')
  } finally {
    if (currentGen === recipeGeneration && parentGen === detailGeneration) {
      recipeLoading.value = false
    }
  }
}

function dimensionsText(m: Material): string {
  const d = m.dimensionsMm
  return d ? `${String(d.length)} × ${String(d.width)} × ${String(d.height)} mm` : '—'
}

function message(cause: unknown, fallback: string): string {
  if (cause instanceof ApplicationError)
    return `${cause.problem.code}：${cause.problem.detail || cause.problem.title}`
  return cause instanceof Error ? cause.message : fallback
}
</script>

<template>
  <div v-if="open" class="drawer-backdrop" role="presentation" @click.self="emit('close')">
    <aside class="material-drawer" role="dialog" aria-modal="true" aria-label="Material Detail Drawer">
      <header class="drawer-header">
        <div class="drawer-title">
          <strong>{{ material?.name ?? '物料详情' }}</strong>
          <small class="mono">{{ material?.code ?? materialId }}</small>
        </div>
        <div class="drawer-header-tags">
          <StatusTag
            v-if="material"
            :tone="
              material.status === 'Active'
                ? 'success'
                : material.status === 'NeedsMapping'
                  ? 'danger'
                  : 'neutral'
            "
            :label="material.status"
          />
          <StatusTag
            v-if="material"
            :tone="material.kind === 'Packaging' ? 'warning' : 'info'"
            :label="material.kind"
          />
          <button class="drawer-close-btn" type="button" aria-label="关闭" @click="emit('close')">×</button>
        </div>
      </header>

      <div v-if="loading" class="drawer-loading">正在加载物料详情…</div>
      <div v-else-if="error" class="drawer-error" role="alert">{{ error }}</div>
      <div v-else-if="material" class="drawer-body">
        <section class="info-section">
          <h3>物理主数据规格</h3>
          <div class="info-grid">
            <div class="info-item">
              <span class="info-label">规格型号</span>
              <span class="info-value">{{ material.spec || '—' }}</span>
            </div>
            <div class="info-item">
              <span class="info-label">计量单位</span>
              <span class="info-value">{{ material.unitOfMeasure }}</span>
            </div>
            <div class="info-item">
              <span class="info-label">物理尺寸</span>
              <span class="info-value mono">{{ dimensionsText(material) }}</span>
            </div>
            <div class="info-item">
              <span class="info-label">空包装自重</span>
              <span class="info-value">{{
                material.tareWeightKg !== null ? `${material.tareWeightKg} kg` : '—'
              }}</span>
            </div>
            <div class="info-item">
              <span class="info-label">条码 (Barcode)</span>
              <span class="info-value mono">{{ material.barcode || '—' }}</span>
            </div>
            <div class="info-item">
              <span class="info-label">GTIN</span>
              <span class="info-value mono">{{ material.gtin || '—' }}</span>
            </div>
            <div class="info-item full">
              <span class="info-label">码垛资格</span>
              <span class="info-value">
                <StatusTag
                  :tone="material.palletizingEligibility.eligible ? 'success' : 'danger'"
                  :label="
                    material.palletizingEligibility.eligible
                      ? 'Eligible'
                      : (material.palletizingEligibility.code ?? 'Ineligible')
                  "
                />
                <span v-if="material.palletizingEligibility.disabledReason" class="ineligibility-reason">
                  {{ material.palletizingEligibility.disabledReason }}
                </span>
              </span>
            </div>
            <div v-if="material.notes" class="info-item full">
              <span class="info-label">备注</span>
              <span class="info-value">{{ material.notes }}</span>
            </div>
          </div>
        </section>

        <section class="info-section">
          <h3>多表事实引用检查</h3>
          <div class="fact-counts-grid">
            <div class="fact-card" :class="{ 'has-refs': (detail?.recipeUsageCount ?? 0) > 0 }">
              <span class="fact-count">{{ detail?.recipeUsageCount ?? 0 }}</span>
              <span class="fact-title">配方引用</span>
            </div>
            <div class="fact-card" :class="{ 'has-refs': (detail?.productionBatchCount ?? 0) > 0 }">
              <span class="fact-count">{{ detail?.productionBatchCount ?? 0 }}</span>
              <span class="fact-title">生产批次引用</span>
            </div>
            <div class="fact-card" :class="{ 'has-refs': (detail?.palletCycleCount ?? 0) > 0 }">
              <span class="fact-count">{{ detail?.palletCycleCount ?? 0 }}</span>
              <span class="fact-title">托盘周期引用</span>
            </div>
          </div>
        </section>

        <section class="info-section">
          <div class="section-head">
            <h3>关联配方引用</h3>
            <span class="recipe-total-badge">{{ recipeTotal }} 条记录</span>
          </div>
          <DataTable :columns="recipeColumns" :rows="recipeUsages" row-key="recipeVersionId">
            <template #cell-lifecycle="{ row }">
              <StatusTag
                :tone="
                  row.lifecycle === 'Published'
                    ? 'success'
                    : row.lifecycle === 'Archived'
                      ? 'neutral'
                      : 'warning'
                "
                :label="row.lifecycle"
              />
            </template>
          </DataTable>
          <div v-if="recipeTotal > recipePageSize" class="recipe-pager">
            <IndustrialButton
              :disabled="recipePage <= 1 || recipeLoading"
              @click="loadRecipePage(recipePage - 1)"
            >
              上一页
            </IndustrialButton>
            <span class="pager-info">第 {{ recipePage }} 页</span>
            <IndustrialButton
              :disabled="recipePage * recipePageSize >= recipeTotal || recipeLoading"
              @click="loadRecipePage(recipePage + 1)"
            >
              下一页
            </IndustrialButton>
          </div>
        </section>
      </div>

      <footer class="drawer-footer">
        <IndustrialButton
          v-if="material?.status === 'NeedsMapping'"
          variant="danger"
          :disabled="!canDelete"
          :disabled-reason="deleteDisabledReason"
          @click="material && emit('delete', material)"
        >
          删除草稿物料
        </IndustrialButton>
        <span class="drawer-spacer" />
        <IndustrialButton @click="emit('close')">关闭</IndustrialButton>
        <IndustrialButton v-if="material" variant="primary" @click="emit('edit', material)">
          编辑物料
        </IndustrialButton>
      </footer>
    </aside>
  </div>
</template>

<style scoped>
.drawer-backdrop {
  position: fixed;
  inset: 0;
  z-index: 999;
  display: flex;
  justify-content: flex-end;
  background: rgb(20 17 13 / 48%);
}

.material-drawer {
  width: min(600px, 100vw);
  height: 100vh;
  display: flex;
  flex-direction: column;
  background: var(--dps-surface);
  border-left: 1px solid var(--dps-border-strong);
  box-shadow: var(--dps-shadow);
  overflow: hidden;
}

.drawer-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 16px 20px;
  border-bottom: 1px solid var(--dps-border);
  gap: 12px;
}

.drawer-title strong {
  display: block;
  font-size: 1.1rem;
}

.drawer-title small {
  color: var(--dps-muted);
}

.drawer-header-tags {
  display: flex;
  align-items: center;
  gap: 8px;
}

.drawer-close-btn {
  background: none;
  border: none;
  font-size: 1.5rem;
  color: var(--dps-muted);
  cursor: pointer;
  padding: 0 4px;
  line-height: 1;
}

.drawer-close-btn:hover {
  color: var(--dps-foreground);
}

.drawer-body {
  flex: 1;
  overflow-y: auto;
  padding: 20px;
  display: flex;
  flex-direction: column;
  gap: 24px;
}

.drawer-loading,
.drawer-error {
  padding: 40px 20px;
  text-align: center;
  color: var(--dps-muted);
}

.drawer-error {
  color: var(--dps-danger);
}

.info-section h3 {
  margin: 0 0 12px;
  font-size: 0.95rem;
  font-weight: 600;
  color: var(--dps-foreground);
}

.section-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 8px;
}

.section-head h3 {
  margin: 0;
}

.recipe-total-badge {
  font-size: 0.8rem;
  color: var(--dps-muted);
}

.info-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  background: var(--dps-surface-soft);
  border: 1px solid var(--dps-border);
  border-radius: 6px;
  padding: 14px;
}

.info-item {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.info-item.full {
  grid-column: 1 / -1;
}

.info-label {
  font-size: 0.8rem;
  color: var(--dps-muted);
}

.info-value {
  font-size: 0.9rem;
}

.ineligibility-reason {
  margin-left: 8px;
  font-size: 0.8rem;
  color: var(--dps-danger);
}

.fact-counts-grid {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 12px;
}

.fact-card {
  display: flex;
  flex-direction: column;
  align-items: center;
  padding: 12px;
  border-radius: 6px;
  border: 1px solid var(--dps-border);
  background: var(--dps-surface-soft);
}

.fact-card.has-refs {
  border-color: var(--dps-warning);
  background: rgb(245 158 11 / 8%);
}

.fact-count {
  font-size: 1.4rem;
  font-weight: bold;
  font-family: monospace;
}

.fact-title {
  font-size: 0.8rem;
  color: var(--dps-muted);
  margin-top: 4px;
}

.recipe-pager {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 10px;
  margin-top: 10px;
}

.pager-info {
  font-size: 0.85rem;
  color: var(--dps-muted);
}

.drawer-footer {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 14px 20px;
  border-top: 1px solid var(--dps-border);
  background: var(--dps-surface);
}

.drawer-spacer {
  flex: 1;
}
</style>
