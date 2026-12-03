<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useServices } from '@/app/use-services'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type { RecoveryCase, RecoveryCaseStatus, RecoveryVerdict } from '@/contracts/production'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const runtime = useRuntimeStore()
const cases = ref<RecoveryCase[]>([])
const page = ref(1)
const pageSize = ref(20)
const total = ref(0)
const loading = ref(false)
const submitting = ref(false)
const error = ref<string | null>(null)
const command = ref<CommandStatus | null>(null)
const statusFilter = ref<'All' | RecoveryCaseStatus>('Open')
const resolveTarget = ref<RecoveryCase | null>(null)
const resolveVerdict = ref<RecoveryVerdict | null>(null)
const resolveGate = useCommandGate('Recovery.ResolveTask', { targetStateEvidence: true })
let requestGeneration = 0
let commandGeneration = 0

const visibleCases = computed(() =>
  statusFilter.value === 'All'
    ? cases.value
    : cases.value.filter((item) => item.status === statusFilter.value),
)
const openCount = computed(() => cases.value.filter((item) => item.status === 'Open').length)

onMounted(() => void loadCases())
onBeforeUnmount(() => {
  requestGeneration += 1
  commandGeneration += 1
})
watch(
  () => runtime.recoveryProjectionRevision,
  () => void loadCases(),
)

async function loadCases(targetPage = page.value): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  try {
    const res = await services.query.recoveryCases({ page: targetPage, pageSize: pageSize.value })
    if (generation !== requestGeneration) return
    cases.value = res.items
    page.value = res.page
    total.value = res.total
    error.value = null
  } catch {
    if (generation === requestGeneration) error.value = 'RecoveryCase Query 失败，列表以最后投影为准'
  } finally {
    if (generation === requestGeneration) loading.value = false
  }
}

function openResolve(recoveryCase: RecoveryCase): void {
  resolveTarget.value = recoveryCase
  resolveVerdict.value = null
}

function closeResolve(): void {
  resolveTarget.value = null
  resolveVerdict.value = null
}

async function submitResolve(reason: string): Promise<void> {
  const recoveryCase = resolveTarget.value
  if (!recoveryCase || !resolveVerdict.value) return
  submitting.value = true
  error.value = null
  const generation = ++commandGeneration
  try {
    await services.auth.refreshAntiforgery()
    const receipt = await services.commands.submit(
      'Recovery.ResolveTask',
      {
        commandId: createUuid(),
        reason,
        clientTimestamp: new Date().toISOString(),
        payload: { caseId: recoveryCase.caseId, verdict: resolveVerdict.value },
      },
      { targetStateEvidence: true },
    )
    command.value = await reconcile(receipt.commandId, generation)
    if (command.value.state !== 'Completed') {
      error.value = `${command.value.failureCode ?? command.value.state}：${command.value.failureDetail ?? '结果需要人工对账。'}`
    }
    closeResolve()
    await loadCases()
  } catch {
    if (generation === commandGeneration) error.value = 'Recovery.ResolveTask 失败'
  } finally {
    if (generation === commandGeneration) submitting.value = false
  }
}

async function reconcile(commandId: string, generation: number): Promise<CommandStatus> {
  for (let attempt = 0; attempt < 150; attempt += 1) {
    if (generation !== commandGeneration) throw new Error('Command reconciliation cancelled.')
    const current = await services.commands.get(commandId)
    if (['Completed', 'Rejected', 'Failed', 'TimedOut', 'Cancelled', 'Unknown'].includes(current.state))
      return current
    await new Promise((resolve) => window.setTimeout(resolve, 100))
  }
  throw new Error('Command reconciliation timed out; outcome remains Unknown until Server reconciliation.')
}

function statusTone(status: RecoveryCaseStatus): 'success' | 'warning' | 'info' | 'neutral' {
  if (status === 'Resolved') return 'success'
  if (status === 'Cancelled') return 'neutral'
  return 'warning'
}

function verdictLabel(verdict: RecoveryVerdict | null): string {
  if (!verdict) return '—'
  const labels: Record<RecoveryVerdict, string> = {
    ConfirmedStillAtPickStation: '确认仍在 Pick 工位',
    ConfirmedHeldByRobot: '确认仍在机器人手端',
    ConfirmedPlaced: '确认已码放',
  }
  return labels[verdict]
}

const verdictOptions: Array<{ value: RecoveryVerdict; label: string }> = [
  { value: 'ConfirmedStillAtPickStation', label: '确认仍在 Pick 工位' },
  { value: 'ConfirmedHeldByRobot', label: '确认仍在机器人手端' },
  { value: 'ConfirmedPlaced', label: '确认已码放（Target 为 条码标签 时需要码垛工位/顺序）' },
]
</script>

<template>
  <div class="page recovery-page">
    <header class="page-head">
      <div>
        <h1>恢复处置</h1>
        <p class="page-sub">RecoveryCase 投影 · 处置经 Command 管道，恢复不删除原任务、Audit 或 Evidence。</p>
      </div>
      <div class="page-actions">
        <label class="stage-filter">
          状态
          <select v-model="statusFilter">
            <option value="Open">Open</option>
            <option value="Resolved">Resolved</option>
            <option value="Cancelled">Cancelled</option>
            <option value="All">全部</option>
          </select>
        </label>
        <span class="active-count">Open 案例 {{ openCount }}</span>
      </div>
    </header>
    <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>
    <section class="card table-card">
      <div class="card__head">RecoveryCase Projection</div>
      <div class="table-container">
        <table class="recovery-table" :aria-busy="loading">
          <thead>
            <tr>
              <th>CaseId</th>
              <th>目标类型</th>
              <th>目标</th>
              <th>条码</th>
              <th>原因</th>
              <th>状态</th>
              <th>结论</th>
              <th>更新时间</th>
              <th>处置</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="item in visibleCases" :key="item.caseId">
              <td class="mono">{{ item.caseId.slice(0, 8) }}</td>
              <td>{{ item.targetKind }}</td>
              <td class="mono">{{ item.targetId }}</td>
              <td class="mono">{{ item.barcode ?? '—' }}</td>
              <td>
                {{ item.reason }}<span v-if="item.reasonDetail"> · {{ item.reasonDetail }}</span>
              </td>
              <td><StatusTag :tone="statusTone(item.status)" :label="item.status" /></td>
              <td>{{ verdictLabel(item.verdict) }}</td>
              <td class="mono">{{ item.updatedAt }}</td>
              <td>
                <IndustrialButton
                  v-if="item.status === 'Open'"
                  variant="ghost"
                  :disabled="!resolveGate.allowed"
                  :disabled-reason="resolveGate.disabledReason ?? null"
                  @click="openResolve(item)"
                >
                  处置…
                </IndustrialButton>
                <span v-else class="mono muted">{{ item.resolvedBy ?? '—' }}</span>
              </td>
            </tr>
            <tr v-if="visibleCases.length === 0">
              <td colspan="9" class="empty-state">没有符合条件的恢复案例</td>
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
          :show-page-size="true"
          @update:page="(p) => void loadCases(p)"
          @update:page-size="
            (s) => {
              pageSize = s
              page = 1
              void loadCases(1)
            }
          "
        />
      </footer>
    </section>
    <HighRiskConfirmDialog
      :open="resolveTarget !== null"
      title="恢复案例处置"
      :target="resolveTarget?.targetId ?? 'Unknown'"
      :current-state="resolveTarget?.status ?? 'Unknown'"
      impact="处置结论将结案该 RecoveryCase；原任务、Audit 与 Evidence 保留。条码标签 已码放结论需要码垛工位与顺序。"
      requires-reason
      requires-reauthentication
      @close="closeResolve"
      @confirm="submitResolve"
    >
      <div class="verdict-picker">
        <label v-for="option in verdictOptions" :key="option.value" class="verdict-option">
          <input v-model="resolveVerdict" type="radio" name="recovery-verdict" :value="option.value" />
          <span>{{ option.label }}</span>
        </label>
      </div>
    </HighRiskConfirmDialog>
  </div>
</template>

<style scoped>
.recovery-page {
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
  gap: 12px;
}

.stage-filter {
  display: flex;
  align-items: center;
  gap: 6px;
  color: var(--dps-muted);
  font-size: 11px;
}

.active-count {
  color: var(--dps-warning);
  font: 700 11px var(--dps-font-mono);
}

.inline-alert {
  padding: 8px 10px;
  background: rgb(200 77 87 / 12%);
  border-left: 3px solid var(--dps-danger);
}

.card {
  margin-top: 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
}

.table-card {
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

.recovery-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
}

.recovery-table th,
.recovery-table td {
  padding: 8px 10px;
  border-bottom: 1px solid var(--dps-border);
  text-align: left;
}

.recovery-table th {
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

.muted {
  color: var(--dps-muted);
}

.empty-state {
  color: var(--dps-muted);
  text-align: center;
}

.verdict-picker {
  display: grid;
  gap: 8px;
  margin: 12px 0;
}

.verdict-option {
  display: flex;
  align-items: center;
  gap: 8px;
}

.pager {
  flex-shrink: 0;
  padding: 8px 12px;
  border-top: 1px solid var(--dps-border);
}
</style>
