<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { BarcodeLabel, LinePassStage } from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const runtime = useRuntimeStore()
const flows = ref<BarcodeLabel[]>([])
const page = ref(1)
const pageSize = ref(20)
const total = ref(0)
const loading = ref(false)
const error = ref<string | null>(null)
const stageFilter = ref<LinePassStage | ''>('')
let requestGeneration = 0

const INACTIVE_STAGES: readonly LinePassStage[] = [
  'Weighed',
  'RejectedNg',
  'RouteCommitted',
  'Routed',
  'Blocked',
]

const activeCount = computed(
  () => flows.value.filter((flow) => !INACTIVE_STAGES.includes(flow.lineStage)).length,
)

onMounted(() => void loadFlows())
onBeforeUnmount(() => {
  requestGeneration += 1
})
watch(
  () => runtime.labelProjectionRevision,
  () => void loadFlows(),
)
watch(stageFilter, () => {
  page.value = 1
  void loadFlows(1)
})

async function loadFlows(targetPage = page.value): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  try {
    const res = await services.query.labels({
      page: targetPage,
      pageSize: pageSize.value,
      ...(stageFilter.value ? { stage: stageFilter.value } : {}),
    })
    if (generation !== requestGeneration) return
    flows.value = res.items
    page.value = res.page
    total.value = res.total
    error.value = null
  } catch (cause) {
    if (generation === requestGeneration) error.value = message(cause, '条码过站查询失败')
  } finally {
    if (generation === requestGeneration) loading.value = false
  }
}

function stageTone(stage: LinePassStage): 'success' | 'warning' | 'info' | 'neutral' {
  if (stage === 'Weighed') return 'success'
  if (stage === 'RejectedNg') return 'warning'
  if (stage === 'Identified' || stage === 'Weighing' || stage === 'Judged') return 'info'
  return 'neutral'
}

function deviationText(flow: BarcodeLabel): string {
  if (flow.deviationPercent === null) return '—'
  const value = String(flow.deviationPercent)
  return `${flow.deviationPercent > 0 ? '+' : ''}${value}%`
}

function weightText(flow: BarcodeLabel): string {
  if (flow.weightKg === null) return '—'
  return `${String(flow.weightKg)} ${flow.weightUnit ?? 'kg'}`
}

function message(cause: unknown, fallback: string): string {
  if (cause instanceof ApplicationError)
    return `${cause.problem.code}：${cause.problem.detail || cause.problem.title}`
  return cause instanceof Error ? cause.message : fallback
}
</script>

<template>
  <div class="page inspection-page">
    <header class="page-head">
      <div>
        <h1>S1 检测（读码与称重）</h1>
        <p>
          单箱身份 <code>Barcode</code>；称重判定需要 Good/Fresh/Stable 重量证据与版本化策略，不可判定时一律
          fail-closed。
        </p>
      </div>
      <div class="page-actions">
        <label class="stage-filter"
          ><span>阶段</span
          ><select v-model="stageFilter">
            <option value="">全部</option>
            <option value="Identified">已识别（等待称重）</option>
            <option value="Weighing">称重中</option>
            <option value="Judged">已判定（等待完成证据）</option>
            <option value="Weighed">合格完成</option>
            <option value="RejectedNg">NG</option>
            <option value="Routing">分流中</option>
            <option value="RouteCommitted">已定路由（等待证据）</option>
            <option value="Routed">已分流</option>
            <option value="Blocked">阻断</option>
          </select></label
        >
        <span class="active-count">活动流程 {{ activeCount }}</span>
      </div>
    </header>

    <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>

    <section class="card table-card">
      <div class="card__head">产线过站条码投影</div>
      <div class="table-container">
        <table class="flow-table" :aria-busy="loading">
          <thead>
            <tr>
              <th>Barcode</th>
              <th>阶段</th>
              <th>重量</th>
              <th>基准 (kg)</th>
              <th>偏差</th>
              <th>判定</th>
              <th>路由</th>
              <th>策略版本</th>
              <th>阻断原因</th>
              <th>更新时间</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="flow in flows" :key="flow.barcode">
              <td class="mono">{{ flow.barcode }}</td>
              <td><StatusTag :tone="stageTone(flow.lineStage)" :label="flow.lineStage" /></td>
              <td class="mono">{{ weightText(flow) }}</td>
              <td class="mono">{{ flow.nominalPackedUnitWeightKg ?? '—' }}</td>
              <td class="mono">{{ deviationText(flow) }}</td>
              <td>
                <span
                  v-if="flow.verdict"
                  :class="flow.verdict === 'Continue' ? 'verdict-ok' : 'verdict-ng'"
                  >{{ flow.verdict }}</span
                >
                <span v-else>—</span>
              </td>
              <td class="mono">{{ flow.route ?? '—' }}</td>
              <td class="mono">{{ flow.policyVersion ?? 'Unconfigured' }}</td>
              <td :title="flow.blockDetail ?? undefined">{{ flow.blockedReason ?? '—' }}</td>
              <td class="mono">{{ flow.updatedAt }}</td>
            </tr>
            <tr v-if="!loading && flows.length === 0">
              <td colspan="10" class="empty-state">尚无单箱流程</td>
            </tr>
          </tbody>
        </table>
      </div>
      <footer class="pager">
        <IndustrialPagination
          :page="page"
          :page-size="pageSize"
          :total="total"
          :loading="loading"
          layout="simple"
          :show-page-size="true"
          @update:page="(p) => void loadFlows(p)"
          @update:page-size="
            (s) => {
              pageSize = s
              page = 1
              void loadFlows(1)
            }
          "
        />
      </footer>
    </section>
  </div>
</template>

<style scoped>
.inspection-page {
  box-sizing: border-box;
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.table-card {
  flex: 1;
  min-height: 280px;
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.table-container {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.stage-filter {
  display: flex;
  flex-direction: column;
  gap: 0.25rem;
  font-size: 0.75rem;
}

.active-count {
  align-self: center;
  font-size: 0.8rem;
  opacity: 0.8;
}

.flow-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 0.8rem;
}

.flow-table th {
  position: sticky;
  top: 0;
  z-index: 2;
  background: var(--dps-surface-2, #f7f4ed);
  white-space: nowrap;
}

.flow-table th,
.flow-table td {
  padding: 0.4rem 0.6rem;
  text-align: left;
  border-bottom: 1px solid color-mix(in srgb, currentcolor 12%, transparent);
}

.verdict-ok {
  color: var(--dps-status-success, #1c7d43);
  font-weight: 600;
}

.verdict-ng {
  color: var(--dps-status-warning, #b45309);
  font-weight: 600;
}

.empty-state {
  text-align: center;
  opacity: 0.7;
  padding: 1rem 0;
}

.pager {
  flex-shrink: 0;
  padding: 8px 12px;
  border-top: 1px solid var(--dps-border);
}
</style>
