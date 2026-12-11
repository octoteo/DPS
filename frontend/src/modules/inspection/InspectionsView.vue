<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useServices } from '@/app/use-services'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import WeightResultCell from '@/components/WeightResultCell.vue'
import type { BarcodeLabel, LabelBlockReason, LinePassStage, PalletRoute } from '@/contracts/production'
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
  } catch {
    if (generation === requestGeneration) error.value = '条码过站查询失败，请刷新后重试。'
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

const stageLabels: Record<LinePassStage, string> = {
  Idle: '待过站',
  Identified: '等待称重',
  Weighing: '称重中',
  Judged: '已判定，等待处理确认',
  Weighed: '称重完成',
  RejectedNg: '已剔除',
  Routing: '分流中',
  RouteCommitted: '已决定分流，等待确认',
  Routed: '已分流',
  Picking: '取箱中',
  HeldByRobot: '机械手持箱',
  Placing: '放箱中',
  Placed: '已码放',
  Blocked: '已阻断',
}

const routeLabels: Record<PalletRoute, string> = {
  Upper: '上层自动码垛',
  Lower: '下层自动码垛',
  Manual: '人工码垛',
}

const blockedLabels: Record<LabelBlockReason, string> = {
  WeightEvidenceInvalid: '称重读数无效',
  WeightPolicyUnconfigured: '未配置称重规则',
  WeightBaselineMissing: '缺少称重基准',
  ScaleResultUnknown: '称重结果未知',
  CompletionConflict: 'PLC 完成回执与判定不一致',
  RouteIdentityMismatch: '分流条码不一致',
  RouteReadFailed: '复扫未读出条码',
  RoutePolicyUnconfigured: '未配置分流规则',
  RouteDomainUnavailable: '无可用分流工位',
  RouteCompletionConflict: '实际分流结果与判定不一致',
  PickIdentityMismatch: '取箱条码不一致',
  RobotBusy: '机械手忙',
  PickFailed: '取箱失败',
  PlaceTargetUnavailable: '放箱工位不可用',
  PlaceFailed: '放箱失败',
}

function weightText(flow: BarcodeLabel): string {
  return flow.weightKg === null ? '—' : `${String(flow.weightKg)} kg`
}
</script>

<template>
  <div class="page inspection-page">
    <header class="page-head">
      <div>
        <h1>S1 检测（读码与称重）</h1>
      </div>
      <div class="page-actions">
        <label class="stage-filter"
          ><span>阶段</span
          ><select v-model="stageFilter">
            <option value="">全部</option>
            <option value="Identified">已识别（等待称重）</option>
            <option value="Weighing">称重中</option>
            <option value="Judged">已判定（等待处理确认）</option>
            <option value="Weighed">合格完成</option>
            <option value="RejectedNg">已剔除</option>
            <option value="Routing">分流中</option>
            <option value="RouteCommitted">已决定分流（等待确认）</option>
            <option value="Routed">已分流</option>
            <option value="Blocked">阻断</option>
          </select></label
        >
        <span class="active-count">活动流程 {{ activeCount }}</span>
      </div>
    </header>

    <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>

    <section class="card table-card">
      <div class="card__head">纸箱过站记录</div>
      <div class="table-container">
        <table class="flow-table" :aria-busy="loading">
          <thead>
            <tr>
              <th>条码号</th>
              <th>阶段</th>
              <th>实测重量</th>
              <th>称重结果</th>
              <th>分流方向</th>
              <th>已分配托盘</th>
              <th>目标箱位</th>
              <th>阻断原因</th>
              <th>更新时间</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="flow in flows" :key="flow.barcode">
              <td class="mono">{{ flow.barcode }}</td>
              <td>
                <StatusTag
                  :tone="stageTone(flow.lineStage)"
                  :label="flow.status === 'Voided' ? '已作废' : stageLabels[flow.lineStage]"
                />
              </td>
              <td class="mono">{{ weightText(flow) }}</td>
              <td><WeightResultCell :label="flow" /></td>
              <td>{{ flow.route ? routeLabels[flow.route] : '—' }}</td>
              <td class="mono">{{ flow.reservedPalletStationId ?? '—' }}</td>
              <td class="mono">{{ flow.targetBoxSequence ?? '—' }}</td>
              <td>
                {{ flow.blockedReason ? blockedLabels[flow.blockedReason] : '—' }}
                <span v-if="flow.pickStationBlockDetail" class="mono block-detail">
                  {{ flow.pickStationBlockDetail }}
                </span>
              </td>
              <td class="mono">{{ flow.updatedAt }}</td>
            </tr>
            <tr v-if="!loading && flows.length === 0">
              <td colspan="9" class="empty-state">尚无单箱流程</td>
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

.empty-state {
  text-align: center;
  opacity: 0.7;
  padding: 1rem 0;
}

/* 抓取位阻断详情与标签阻断原因同格展示，避免两行挤占列宽。 */
.block-detail {
  display: block;
  margin-top: 2px;
  font-size: 0.85em;
  opacity: 0.8;
}

.pager {
  flex-shrink: 0;
  padding: 8px 12px;
  border-top: 1px solid var(--dps-border);
}
</style>
