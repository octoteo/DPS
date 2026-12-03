<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { BatchSummary, PalletStation } from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const runtime = useRuntimeStore()
const batches = ref<BatchSummary[]>([])
const batchPageNum = ref(1)
const batchPageSize = ref(20)
const pagedBatches = computed(() => {
  const start = (batchPageNum.value - 1) * batchPageSize.value
  return batches.value.slice(start, start + batchPageSize.value)
})
const stations = ref<PalletStation[]>([])
const loading = ref(false)
const error = ref<string | null>(null)
let requestGeneration = 0

const exportDisabledReason = '报表导出（受审计 Excel/打印导出）Contract 尚未冻结。'
const cycleBaseline = 'Unconfigured'

const totalBoxes = computed(() => batches.value.reduce((sum, batch) => sum + batch.actualQuantity, 0))
const plannedBoxes = computed(() => batches.value.reduce((sum, batch) => sum + batch.plannedQuantity, 0))
const completedPallets = computed(() => stations.value.filter((station) => station.state === 'Full').length)
const runningPallets = computed(() => stations.value.filter((station) => station.state === 'Active').length)
const devicesOnline = computed(() => runtime.snapshot?.devices.length ?? 0)

onMounted(() => void loadReports())
onBeforeUnmount(() => {
  requestGeneration += 1
})
watch(
  () => runtime.batchProjectionRevision,
  () => void loadReports(),
)
watch(
  () => runtime.palletProjectionRevision,
  () => void loadReports(),
)

async function loadReports(): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  try {
    const [batchPage, stationList] = await Promise.all([
      services.query.batches({ page: 1, pageSize: 200 }),
      services.query.palletStations(),
    ])
    if (generation !== requestGeneration) return
    batches.value = batchPage.items
    stations.value = stationList
    error.value = null
  } catch {
    if (generation === requestGeneration) error.value = '报表数据查询失败，以最后投影为准'
  } finally {
    if (generation === requestGeneration) loading.value = false
  }
}

function batchTone(status: BatchSummary['status']): 'success' | 'warning' | 'info' | 'neutral' {
  if (status === 'Active') return 'success'
  if (status === 'Completed') return 'info'
  if (status === 'Planned') return 'warning'
  return 'neutral'
}
</script>

<template>
  <div class="page reports-page">
    <header class="page-head">
      <div>
        <h1>生产报表</h1>
        <p class="page-sub">由 Server Query 聚合的生产事实报表；导出与打印为受审计动作。</p>
      </div>
      <div class="page-actions">
        <IndustrialButton disabled :disabled-reason="exportDisabledReason">导出 Excel</IndustrialButton>
        <IndustrialButton disabled :disabled-reason="exportDisabledReason">打印</IndustrialButton>
        <IndustrialButton variant="ghost" @click="loadReports()">刷新</IndustrialButton>
        <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="runtime.clientState" />
      </div>
    </header>
    <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>

    <div class="kpi-grid">
      <div class="card kpi">
        <div class="kpi-label">累计码放</div>
        <div class="kpi-value">{{ totalBoxes }}<span class="kpi-unit"> 箱</span></div>
        <div class="kpi-foot">计划 {{ plannedBoxes }} 箱</div>
      </div>
      <div class="card kpi">
        <div class="kpi-label">完成托盘</div>
        <div class="kpi-value">{{ completedPallets }}<span class="kpi-unit"> 托</span></div>
        <div class="kpi-foot">在码 {{ runningPallets }} / {{ stations.length }}</div>
      </div>
      <div class="card kpi">
        <div class="kpi-label">有效码放节拍</div>
        <div class="kpi-value">{{ cycleBaseline }}</div>
        <div class="kpi-foot">节拍统计以 HIL 基线为准（TBC）</div>
      </div>
      <div class="card kpi">
        <div class="kpi-label">批次总数</div>
        <div class="kpi-value">{{ batches.length }}</div>
        <div class="kpi-foot">含全部生命周期</div>
      </div>
      <div class="card kpi">
        <div class="kpi-label">设备接入</div>
        <div class="kpi-value">{{ devicesOnline }}</div>
        <div class="kpi-foot">Runtime 快照设备数</div>
      </div>
    </div>

    <section class="card table-card">
      <div class="card__head">批次生产汇总（Batch Query 投影）</div>
      <div class="table-container">
        <table class="report-table" :aria-busy="loading">
          <thead>
            <tr>
              <th>批次号</th>
              <th>状态</th>
              <th>成品物料</th>
              <th>计划 / 实际</th>
              <th>来源</th>
              <th>开始时间</th>
              <th>版本</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="batch in pagedBatches" :key="batch.batchId">
              <td class="mono">{{ batch.code }}</td>
              <td><StatusTag :tone="batchTone(batch.status)" :label="batch.status" /></td>
              <td class="mono">{{ batch.recipe.finishedMaterialId.slice(0, 8) }}</td>
              <td class="mono">{{ batch.plannedQuantity }} / {{ batch.actualQuantity }}</td>
              <td>{{ batch.source }}</td>
              <td class="mono">{{ batch.startedAt ?? '—' }}</td>
              <td class="mono">{{ batch.version }}</td>
            </tr>
            <tr v-if="batches.length === 0">
              <td colspan="7" class="empty-state">没有批次事实</td>
            </tr>
          </tbody>
        </table>
      </div>
      <footer class="pager">
        <IndustrialPagination
          :page="batchPageNum"
          :page-size="batchPageSize"
          :total="batches.length"
          :loading="loading"
          layout="full"
          @update:page="(p) => (batchPageNum = p)"
          @update:page-size="
            (s) => {
              batchPageSize = s
              batchPageNum = 1
            }
          "
        />
      </footer>
    </section>
  </div>
</template>

<style scoped>
.reports-page {
  box-sizing: border-box;
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.page-head {
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: 12px;
}

.page-head h1 {
  margin: 0;
  font: 800 22px var(--dps-font-display);
}

.page-sub {
  margin: 4px 0 0;
  color: var(--dps-muted);
  font-size: 12px;
}

.page-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.inline-alert {
  margin-top: 10px;
  padding: 8px 10px;
  background: rgb(200 77 87 / 12%);
  border-left: 3px solid var(--dps-danger);
}

.kpi-grid {
  display: grid;
  grid-template-columns: repeat(5, 1fr);
  gap: 8px;
  margin-top: 12px;
}

.kpi {
  padding: 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
}

.kpi-label {
  color: var(--dps-muted);
  font-size: 10px;
}

.kpi-value {
  margin-top: 6px;
  font: 800 20px var(--dps-font-display);
}

.kpi-unit {
  font-size: 11px;
  color: var(--dps-muted);
}

.kpi-foot {
  margin-top: 4px;
  color: var(--dps-muted);
  font-size: 10px;
}

.card {
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
}

section.card {
  margin-top: 12px;
}

section.table-card {
  flex: 1;
  min-height: 280px;
  display: flex;
  flex-direction: column;
  overflow: hidden;
  margin-top: 0;
}

.card__head {
  padding: 10px 12px;
  border-bottom: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font: 700 11px var(--dps-font-mono);
  letter-spacing: 0.05em;
}

.table-container {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.report-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
}

.report-table th,
.report-table td {
  padding: 8px 10px;
  border-bottom: 1px solid var(--dps-border);
  text-align: left;
}

.report-table th {
  position: sticky;
  top: 0;
  z-index: 2;
  background: var(--dps-surface-2, #f7f4ed);
  color: var(--dps-muted);
  font-weight: 600;
  white-space: nowrap;
}

.mono {
  font-family: var(--dps-font-mono);
}

.empty-state {
  color: var(--dps-muted);
  text-align: center;
}

.pager {
  flex-shrink: 0;
  padding: 8px 12px;
  border-top: 1px solid var(--dps-border);
}
</style>
