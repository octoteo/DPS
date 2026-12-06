<script setup lang="ts">
import { onBeforeUnmount, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { TraceDetail } from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const runtime = useRuntimeStore()
const barcode = ref('')
const trace = ref<TraceDetail | null>(null)
const loading = ref(false)
const error = ref<string | null>(null)
const notFound = ref(false)
// 导出追溯归档属受审计导出 Contract，v2.2 未冻结 → fail-closed。
const exportDisabledReason = '导出追溯 Contract 尚未冻结（受审计导出）。'

onBeforeUnmount(() => {})

async function search(): Promise<void> {
  const code = barcode.value.trim()
  if (!code) return
  loading.value = true
  error.value = null
  notFound.value = false
  trace.value = null
  try {
    trace.value = await services.query.traceDetail(code)
  } catch (cause) {
    const status = (cause as { status?: number }).status
    if (status === 404) {
      notFound.value = true
    } else {
      error.value = '追溯查询失败，请稍后重试'
    }
  } finally {
    loading.value = false
  }
}

function statusTone(status: string): 'success' | 'warning' | 'danger' | 'info' | 'neutral' {
  if (status === 'Done' || status === 'Placed') return 'success'
  if (status === 'Unknown' || status === 'Failed') return 'danger'
  if (status === 'Executing' || status === 'Submitted' || status === 'Planned') return 'warning'
  return 'neutral'
}
</script>

<template>
  <div class="page trace-page">
    <header class="page-head">
      <div>
        <h1>追溯查询</h1>
        <p class="page-sub">按单箱条码聚合 条码标签、抓取与放箱任务事实；全部来自 Server 投影。</p>
      </div>
      <div class="page-actions">
        <IndustrialButton disabled :disabled-reason="exportDisabledReason">导出追溯</IndustrialButton>
        <RouterLink class="router-btn" to="/production">查看生产管理</RouterLink>
      </div>
    </header>

    <form class="search-row" @submit.prevent="search">
      <input
        v-model="barcode"
        class="search-input mono"
        type="text"
        placeholder="输入单箱条码（如 BOX-0001）"
        aria-label="单箱条码"
      />
      <IndustrialButton variant="primary" :busy="loading" type="submit">查询</IndustrialButton>
      <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="runtime.clientState" />
    </form>

    <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>
    <p v-if="notFound" class="inline-alert neutral" role="status">
      未找到该条码的 条码标签：当前活动生产窗口内没有此箱的追踪事实。
    </p>

    <template v-if="trace">
      <section class="card">
        <div class="card__head">条码标签 · {{ trace.label.barcode }}</div>
        <dl class="flow-grid">
          <dt>阶段</dt>
          <dd><StatusTag :tone="statusTone(trace.label.lineStage)" :label="trace.label.lineStage" /></dd>
          <dt>路由判定</dt>
          <dd>
            {{ trace.label.route ?? '—'
            }}<span v-if="trace.label.routingPolicyVersion" class="mono">
              · {{ trace.label.routingPolicyVersion }}</span
            >
          </dd>
          <dt>判定结果</dt>
          <dd>{{ trace.label.verdict ?? '—' }}</dd>
          <dt>重量</dt>
          <dd class="mono">{{ trace.label.weightKg ?? '—' }} {{ trace.label.weightUnit ?? '' }}</dd>
          <dt>阻断原因</dt>
          <dd>{{ trace.label.blockedReason ?? '—' }}</dd>
          <dt>身份时间</dt>
          <dd class="mono">{{ trace.label.identifiedAt }}</dd>
        </dl>
      </section>

      <section class="card">
        <div class="card__head">Pick 任务（{{ trace.pickTasks.length }}）</div>
        <div class="table-container">
          <table class="task-table" :aria-busy="loading">
            <thead>
              <tr>
                <th>TaskId</th>
                <th>区域</th>
                <th>机器人</th>
                <th>PickReqSeq</th>
                <th>TaskSeq</th>
                <th>状态</th>
                <th>说明</th>
                <th>更新时间</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="task in trace.pickTasks" :key="task.taskId">
                <td class="mono">{{ task.taskId.slice(0, 8) }}</td>
                <td>{{ task.area }}</td>
                <td>{{ task.robotId }}</td>
                <td class="mono">{{ task.pickReqSeq }}</td>
                <td class="mono">{{ task.taskSeq ?? '—' }}</td>
                <td><StatusTag :tone="statusTone(task.status)" :label="task.status" /></td>
                <td>{{ task.failureDetail ?? '—' }}</td>
                <td class="mono">{{ task.updatedAt }}</td>
              </tr>
              <tr v-if="trace.pickTasks.length === 0">
                <td colspan="8" class="empty-state">没有抓取任务</td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>

      <section class="card">
        <div class="card__head">Place 任务（{{ trace.placeTasks.length }}）</div>
        <div class="table-container">
          <table class="task-table" :aria-busy="loading">
            <thead>
              <tr>
                <th>TaskId</th>
                <th>区域</th>
                <th>机器人</th>
                <th>工位</th>
                <th>层/箱位</th>
                <th>TaskSeq</th>
                <th>状态</th>
                <th>更新时间</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="task in trace.placeTasks" :key="task.taskId">
                <td class="mono">{{ task.taskId.slice(0, 8) }}</td>
                <td>{{ task.area }}</td>
                <td>{{ task.robotId }}</td>
                <td class="mono">{{ task.palletStationId }}</td>
                <td class="mono">L{{ task.layerNumber }} · #{{ task.globalSequence }}</td>
                <td class="mono">{{ task.taskSeq ?? '—' }}</td>
                <td><StatusTag :tone="statusTone(task.status)" :label="task.status" /></td>
                <td class="mono">{{ task.updatedAt }}</td>
              </tr>
              <tr v-if="trace.placeTasks.length === 0">
                <td colspan="8" class="empty-state">没有放箱任务</td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>
    </template>
  </div>
</template>

<style scoped>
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

.router-btn {
  display: inline-flex;
  align-items: center;
  min-height: 34px;
  padding: 0 12px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  color: var(--dps-text);
  text-decoration: none;
  font-size: 12px;
}

.search-row {
  display: flex;
  align-items: center;
  gap: 8px;
  margin: 12px 0;
}

.search-input {
  flex: 1;
  min-height: 36px;
  padding: 0 10px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  color: var(--dps-text);
}

.inline-alert {
  padding: 8px 10px;
  background: rgb(200 77 87 / 12%);
  border-left: 3px solid var(--dps-danger);
}

.inline-alert.neutral {
  background: var(--dps-surface-2);
  border-left-color: var(--dps-muted);
}

.card {
  margin-top: 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
}

.card__head {
  padding: 10px 12px;
  border-bottom: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font: 700 11px var(--dps-font-mono);
  letter-spacing: 0.05em;
}

.flow-grid {
  display: grid;
  grid-template-columns: 140px 1fr;
  margin: 0;
}

.flow-grid dt,
.flow-grid dd {
  margin: 0;
  padding: 8px 12px;
  border-bottom: 1px solid var(--dps-border);
}

.flow-grid dt {
  color: var(--dps-muted);
}

.table-container {
  max-height: 360px;
  overflow: auto;
}

.task-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
}

.task-table th,
.task-table td {
  padding: 8px 10px;
  border-bottom: 1px solid var(--dps-border);
  text-align: left;
}

.task-table th {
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
</style>
