<script setup lang="ts">
import { computed } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()
const jogGate = useCommandGate('Device.StartJog')
const changeModeGate = useCommandGate('Production.ChangeMode', { targetStateEvidence: true })

const operatingMode = computed(() => runtime.snapshot?.operatingMode ?? 'Unknown')
const jogAxes = ['X+', 'X−', 'Y+', 'Y−', 'Z+', 'Z−'] as const
const modeSwitchReason =
  changeModeGate.value.disabledReason ?? 'Production.ChangeMode Contract 为 PlannedDisabled。'
const jogReason = jogGate.value.disabledReason ?? 'Device.StartJog Contract 为 PlannedDisabled。'
// 安全回路信号（急停/安全门/光栅）属于 PLC 安全域投影，v2.2 无安全回路 Contract → Unconfigured。
const safetyCircuits = ['安全回路闭合', '急停释放', '安全门关闭', '光栅未遮挡']
</script>

<template>
  <div class="page manual-page">
    <header class="page-head">
      <div>
        <h1>手动操作台</h1>
        <p class="page-sub">StartJog/StopJog 必须经过 Command API，并由 Server 重新验证全部门禁。</p>
      </div>
      <StatusTag tone="warning" label="受控操作" />
    </header>

    <div class="danger-box">
      ⚠ 点动和设备命令必须满足：手动模式、安全回路闭合、通信质量
      GOOD、设备无故障。写命令成功不代表设备动作完成。
    </div>

    <section class="card mode-strip">
      <b>运行模式</b>
      <div class="seg">
        <button
          :class="{ active: operatingMode === 'Automatic' }"
          type="button"
          disabled
          :title="modeSwitchReason"
        >
          自动
        </button>
        <button
          :class="{ active: operatingMode === 'Manual' }"
          type="button"
          disabled
          :title="modeSwitchReason"
        >
          手动
        </button>
      </div>
      <span class="mode-now"
        >当前模式（Server 投影）：<b class="mono">{{ operatingMode }}</b></span
      >
      <span class="safety-leds">
        <span v-for="circuit in safetyCircuits" :key="circuit" class="safety-led"
          >◌ {{ circuit }} · Unconfigured</span
        >
      </span>
    </section>

    <section class="card">
      <header class="card__head">Manual Command · jog（PLZ 手动点动 Contract 未冻结 → fail-closed）</header>
      <div class="card__body manual-actions">
        <IndustrialButton v-for="axis in jogAxes" :key="axis" disabled :disabled-reason="jogReason">
          {{ axis }}
        </IndustrialButton>
      </div>
      <div class="card__body secondary">
        <IndustrialButton disabled :disabled-reason="jogReason">回原点</IndustrialButton>
        <IndustrialButton disabled :disabled-reason="jogReason">停靠</IndustrialButton>
      </div>
    </section>

    <section class="card">
      <header class="card__head">命令生命周期语义（文档 #33 语义）</header>
      <ul class="semantics">
        <li><b>Completed</b> — 设备确认执行完成。</li>
        <li><b>Rejected</b> — 协议或门禁拒绝（不会执行）。</li>
        <li><b>TimedOut</b> — 等待设备响应超时；结果不可证明。</li>
        <li><b>Unknown</b> — 派发后无法证明结果；需要人工对账，不自动重发。</li>
      </ul>
    </section>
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

.danger-box {
  margin-top: 12px;
  padding: 10px 12px;
  background: rgb(200 77 87 / 12%);
  border-left: 3px solid var(--dps-danger);
  font-size: 12px;
  line-height: 1.6;
}

.card {
  margin-top: 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
}

.mode-strip {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 12px;
  padding: 12px;
}

.seg {
  display: flex;
}

.seg button {
  min-height: 34px;
  padding: 0 14px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-right: 0;
  color: var(--dps-muted);
}

.seg button:first-child {
  border-radius: 4px 0 0 4px;
}

.seg button:last-child {
  border-right: 1px solid var(--dps-border);
  border-radius: 0 4px 4px 0;
}

.seg button.active {
  color: #fff;
  background: var(--dps-primary);
}

.mode-now {
  color: var(--dps-muted);
  font-size: 11px;
}

.safety-leds {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin-left: auto;
}

.safety-led {
  color: var(--dps-muted);
  font-size: 10px;
}

.card__head {
  padding: 10px 12px;
  border-bottom: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font: 700 11px var(--dps-font-mono);
  letter-spacing: 0.05em;
}

.card__body {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  padding: 12px;
}

.card__body.secondary {
  border-top: 1px solid var(--dps-border);
}

.semantics {
  margin: 0;
  padding: 12px 12px 12px 26px;
  color: var(--dps-muted);
  font-size: 12px;
  line-height: 1.8;
}

.mono {
  font-family: var(--dps-font-mono);
}
</style>
