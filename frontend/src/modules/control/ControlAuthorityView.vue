<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useServices } from '@/app/use-services'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type { ControlLeaseState } from '@/contracts/production'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const runtime = useRuntimeStore()
const leaseState = ref<ControlLeaseState | null>(null)
const loading = ref(false)
const submitting = ref(false)
const error = ref<string | null>(null)
const command = ref<CommandStatus | null>(null)
const confirmAction = ref<ConfirmAction | null>(null)
const acquireGate = useCommandGate('ControlLease.Acquire', { targetStateEvidence: true })
const heartbeatGate = useCommandGate('ControlLease.Heartbeat', { targetStateEvidence: true })
const releaseGate = useCommandGate('ControlLease.Release', { targetStateEvidence: true })
const takeoverGate = useCommandGate('ControlLease.ForceTakeover', { targetStateEvidence: true })
const setEnabledGate = useCommandGate('RemoteControl.SetEnabled', { targetStateEvidence: true })
let requestGeneration = 0
let commandGeneration = 0

type ConfirmAction = 'Acquire' | 'ForceTakeover' | 'SetEnabled' | 'Disable'

const lease = computed(() => leaseState.value?.lease ?? null)
const remoteControlEnabled = computed(() => leaseState.value?.remoteControlEnabled ?? false)
// 展示用倒计时（投影）：Dead-man 判定权在 Server，本地不参与任何控制判定。
const expiresAtText = computed(() => {
  const state = leaseState.value
  if (!state?.lease || state.lease.status !== 'Held') return '—'
  const last = Date.parse(state.lease.lastHeartbeatAt)
  if (Number.isNaN(last)) return '—'
  return new Date(last + state.heartbeatTimeoutSeconds * 1000).toISOString()
})

onMounted(() => void loadLease())
onBeforeUnmount(() => {
  requestGeneration += 1
  commandGeneration += 1
})
watch(
  () => runtime.controlLeaseProjectionRevision,
  () => void loadLease(),
)

async function loadLease(): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  try {
    const projection = await services.query.controlLease()
    if (generation !== requestGeneration) return
    leaseState.value = projection
    error.value = null
  } catch {
    if (generation === requestGeneration) error.value = 'ControlLease Query 失败，面板以最后投影为准'
  } finally {
    if (generation === requestGeneration) loading.value = false
  }
}

function openConfirm(action: ConfirmAction): void {
  confirmAction.value = action
}

function closeConfirm(): void {
  confirmAction.value = null
}

const confirmMeta = computed(() => {
  const action = confirmAction.value
  if (action === 'Acquire') {
    return {
      title: '申请控制权',
      impact: '同一目标同一时刻至多一个 Owner；申请成功后旧 Owner 的命令将被拒绝。',
    }
  }
  if (action === 'ForceTakeover') {
    return {
      title: '强制接管控制权',
      impact: '先阻断旧 Owner（原 Lease 转 TakenOver），再授予新 Lease；旧 Owner 后续命令被拒。',
    }
  }
  if (action === 'SetEnabled') {
    return {
      title: remoteControlEnabled.value ? '禁用远程控制' : '启用远程控制',
      impact: remoteControlEnabled.value
        ? '禁用后一切新 Acquire 被拒；已 Held 的 Lease 保持至自然过期。'
        : '启用后新的 Acquire 才可能被授予。',
    }
  }
  return null
})

async function submitConfirmed(reason: string): Promise<void> {
  const action = confirmAction.value
  if (!action) return
  closeConfirm()
  if (action === 'Acquire') {
    await submit('ControlLease.Acquire', { target: 'production-control' }, reason)
    return
  }
  if (action === 'ForceTakeover') {
    await submit('ControlLease.ForceTakeover', { target: 'production-control' }, reason)
    return
  }
  if (action === 'SetEnabled') {
    await submit('RemoteControl.SetEnabled', { enabled: !remoteControlEnabled.value }, reason)
  }
}

async function heartbeat(): Promise<void> {
  await submit('ControlLease.Heartbeat', { target: 'production-control' })
}

async function release(): Promise<void> {
  await submit('ControlLease.Release', { target: 'production-control' })
}

/**
 * HMI 不在 payload 中携带 TerminalId：Server 端从认证会话注入权威标识（SEC-017）。
 */
async function submit(
  commandType:
    | 'ControlLease.Acquire'
    | 'ControlLease.Heartbeat'
    | 'ControlLease.Release'
    | 'ControlLease.ForceTakeover'
    | 'RemoteControl.SetEnabled',
  payload: Record<string, unknown>,
  reason?: string,
): Promise<void> {
  submitting.value = true
  error.value = null
  const generation = ++commandGeneration
  try {
    await services.auth.refreshAntiforgery()
    const receipt = await services.commands.submit(commandType, {
      commandId: createUuid(),
      ...(reason ? { reason } : {}),
      clientTimestamp: new Date().toISOString(),
      payload,
    })
    command.value = await reconcile(receipt.commandId, generation)
    if (command.value.state !== 'Completed') {
      error.value = `${command.value.failureCode ?? command.value.state}：${command.value.failureDetail ?? '结果需要人工对账。'}`
    }
    await loadLease()
  } catch {
    if (generation === commandGeneration) error.value = `${commandType} 失败`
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

function statusTone(status: string): 'success' | 'warning' | 'info' | 'danger' | 'neutral' {
  if (status === 'Held') return 'success'
  if (status === 'Expired' || status === 'TakenOver') return 'danger'
  if (status === 'Released') return 'info'
  return 'neutral'
}
</script>

<template>
  <div class="page control-page">
    <header class="page-head">
      <div>
        <h1>终端控制权</h1>
        <p class="page-sub">
          ControlLease / RemoteControlPolicy 投影 · 终端身份由 Server 会话签发，HMI 不自报。
        </p>
      </div>
      <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="runtime.clientState" />
    </header>
    <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>
    <section class="card">
      <div class="card__head">Control Authority Projection</div>
      <dl class="lease-grid">
        <dt>控制权状态</dt>
        <dd>
          <StatusTag v-if="lease" :tone="statusTone(lease.status)" :label="lease.status" />
          <span v-else class="muted">无有效 Lease</span>
        </dd>
        <dt>持有者</dt>
        <dd class="mono">{{ lease?.ownerUserId ?? '—' }}</dd>
        <dt>会话终端</dt>
        <dd class="mono">{{ lease ? 'Server 会话签发' : '—' }}</dd>
        <dt>最近心跳</dt>
        <dd class="mono">{{ lease?.lastHeartbeatAt ?? '—' }}</dd>
        <dt>展示用到期时间</dt>
        <dd class="mono">{{ expiresAtText }}<span class="muted">（Dead-man 判定以 Server 为准）</span></dd>
        <dt>远程控制策略</dt>
        <dd>
          <StatusTag
            :tone="remoteControlEnabled ? 'success' : 'neutral'"
            :label="remoteControlEnabled ? 'Enabled' : 'Disabled'"
          />
        </dd>
      </dl>
    </section>
    <section class="card">
      <div class="card__head">Control Actions · 全部经 Command 管道</div>
      <div class="action-row">
        <IndustrialButton
          variant="primary"
          :disabled="!acquireGate.allowed || submitting"
          :disabled-reason="acquireGate.disabledReason ?? null"
          @click="openConfirm('Acquire')"
        >
          申请控制权
        </IndustrialButton>
        <IndustrialButton
          :disabled="!heartbeatGate.allowed || submitting"
          :disabled-reason="heartbeatGate.disabledReason ?? null"
          @click="heartbeat()"
        >
          心跳续约
        </IndustrialButton>
        <IndustrialButton
          :disabled="!releaseGate.allowed || submitting"
          :disabled-reason="releaseGate.disabledReason ?? null"
          @click="release()"
        >
          释放控制权
        </IndustrialButton>
        <IndustrialButton
          :disabled="!takeoverGate.allowed || submitting"
          :disabled-reason="takeoverGate.disabledReason ?? null"
          @click="openConfirm('ForceTakeover')"
        >
          强制接管
        </IndustrialButton>
        <IndustrialButton
          :disabled="!setEnabledGate.allowed || submitting"
          :disabled-reason="setEnabledGate.disabledReason ?? null"
          @click="openConfirm('SetEnabled')"
        >
          {{ remoteControlEnabled ? '禁用远程控制' : '启用远程控制' }}
        </IndustrialButton>
      </div>
      <p class="boundary-note">
        控制权事件（Acquire / Heartbeat / Release / Expired / TakenOver / 策略变更）由 Server 实时推送； HMI
        显示的持有者与到期时间完全来自 Server 投影，不参与本地判定。
      </p>
    </section>
    <HighRiskConfirmDialog
      v-if="confirmMeta"
      :open="confirmAction !== null"
      :title="confirmMeta.title"
      target="production-control"
      current-state="ControlAuthority"
      :impact="confirmMeta.impact"
      requires-reason
      requires-reauthentication
      @close="closeConfirm"
      @confirm="submitConfirmed"
    />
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

.card__head {
  padding: 10px 12px;
  border-bottom: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font: 700 11px var(--dps-font-mono);
  letter-spacing: 0.05em;
}

.lease-grid {
  display: grid;
  grid-template-columns: 160px 1fr;
  margin: 0;
}

.lease-grid dt,
.lease-grid dd {
  margin: 0;
  padding: 10px 12px;
  border-bottom: 1px solid var(--dps-border);
}

.lease-grid dt {
  color: var(--dps-muted);
}

.lease-grid dd {
  text-align: right;
}

.mono {
  font-family: var(--dps-font-mono);
}

.muted {
  color: var(--dps-muted);
}

.action-row {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  padding: 12px;
}

.boundary-note {
  margin: 0;
  padding: 10px 12px;
  background: var(--dps-surface-2);
  border-top: 1px solid var(--dps-border);
  border-left: 3px solid var(--dps-info);
  font-size: 11px;
  line-height: 1.6;
}
</style>
