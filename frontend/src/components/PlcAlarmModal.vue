<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { computed, ref } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import { useServices } from '@/app/use-services'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const runtime = useRuntimeStore()

const dialog = computed(() => runtime.activePlcDialog)
const busy = ref(false)
const errorMessage = ref<string | null>(null)

const areaTitle = computed(() => {
  if (!dialog.value) return ''
  const area = dialog.value.area
  if (area === 'Upper' || area === 'A') return 'A区'
  if (area === 'Lower' || area === 'B') return 'B区'
  return `${area}区`
})

async function handleAcknowledge(confirmed: boolean): Promise<void> {
  if (!dialog.value || busy.value) return

  busy.value = true
  errorMessage.value = null
  const currentArea = dialog.value.area

  try {
    await services.commands.submit('Device.AcknowledgePlcDialog', {
      commandId: createUuid(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        area: currentArea,
        confirmed,
        reason: confirmed ? '操作员现场确认故障排除并请求复位' : '操作员选择暂缓排查保持安全停机',
      },
    })
    runtime.dismissPlcDialog(currentArea)
  } catch (error) {
    errorMessage.value =
      error instanceof Error ? error.message : '提交 PLC 弹窗确认指令失败，请重试或检查通讯。'
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div
    v-if="dialog"
    class="plc-alarm-overlay"
    role="dialog"
    aria-modal="true"
    aria-labelledby="plc-alarm-title"
  >
    <div class="plc-alarm-dialog">
      <header class="plc-alarm-dialog__head">
        <div class="head-lead">
          <span class="warning-badge" aria-hidden="true">⚠ 停机阻断</span>
          <span class="area-tag">【{{ areaTitle }}】</span>
        </div>
        <h2 id="plc-alarm-title" class="dialog-title">PLC 严重故障模态报警</h2>
      </header>

      <div class="plc-alarm-dialog__content">
        <div class="alarm-detail-card">
          <div class="alarm-row">
            <span class="label">报警代码</span>
            <span class="value mono highlight">{{ dialog.dialogCode }}</span>
          </div>
          <div class="alarm-row">
            <span class="label">报警类型</span>
            <span class="value">{{ dialog.dialogType }}</span>
          </div>
          <div class="alarm-row">
            <span class="label">触发时间</span>
            <span class="value mono">{{ dialog.changedAt }}</span>
          </div>
          <div class="alarm-row description">
            <span class="label">故障描述</span>
            <p class="value message">{{ dialog.dialogMessage }}</p>
          </div>
        </div>

        <p class="instruction-note">
          PLC 已触发硬件安全停机并处于模态确认等待。请排查现场安全隐患后选择操作：
          点击<strong>“确认并请求复位”</strong>将向 PLC 发送脉冲复位信号；
          若现场未排除，请点击<strong>“暂缓排查”</strong>维持安全保护。
        </p>

        <div v-if="errorMessage" class="error-banner" role="alert">
          <span>{{ errorMessage }}</span>
        </div>
      </div>

      <footer class="plc-alarm-dialog__actions">
        <IndustrialButton
          class="dialog-btn secondary-btn"
          :busy="busy"
          :disabled="busy"
          type="button"
          @click="handleAcknowledge(false)"
        >
          【否】暂缓排查
        </IndustrialButton>
        <IndustrialButton
          class="dialog-btn primary-btn"
          :busy="busy"
          :disabled="busy"
          type="button"
          variant="danger"
          @click="handleAcknowledge(true)"
        >
          【是】确认并请求复位
        </IndustrialButton>
      </footer>
    </div>
  </div>
</template>

<style scoped>
.plc-alarm-overlay {
  position: fixed;
  inset: 0;
  z-index: 9999;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 16px;
  background: rgb(15 23 42 / 82%);
  backdrop-filter: blur(4px);
}

.plc-alarm-dialog {
  display: flex;
  flex-direction: column;
  width: 100%;
  max-width: 580px;
  background: var(--dps-surface, #fcfbf9);
  border: 2px solid var(--dps-danger, #dc2626);
  border-radius: 6px;
  box-shadow:
    0 25px 50px -12px rgb(0 0 0 / 50%),
    0 0 0 1px rgb(220 38 38 / 20%);
  overflow: hidden;
}

.plc-alarm-dialog__head {
  padding: 16px 20px;
  background:
    repeating-linear-gradient(-55deg, transparent 0 14px, rgb(255 255 255 / 6%) 14px 16px),
    linear-gradient(90deg, #7d0712, #bc0717 60%, #8b0712);
  color: #fff;
  border-bottom: 1px solid #5d020a;
}

.head-lead {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 4px;
}

.warning-badge {
  display: inline-block;
  padding: 2px 6px;
  background: #ffb000;
  color: #451a03;
  font-size: 11px;
  font-weight: 800;
  border-radius: 3px;
  letter-spacing: 0.05em;
}

.area-tag {
  color: #ffdba1;
  font-size: 13px;
  font-weight: 700;
}

.dialog-title {
  margin: 0;
  font: 700 18px/1.3 var(--dps-font-display, inherit);
  color: #fff;
  letter-spacing: 0.02em;
}

.plc-alarm-dialog__content {
  padding: 20px;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.alarm-detail-card {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 14px;
  background: var(--dps-surface-2, #f3efe6);
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: 4px;
}

.alarm-row {
  display: flex;
  align-items: baseline;
  gap: 12px;
}

.alarm-row.description {
  flex-direction: column;
  align-items: flex-start;
  gap: 4px;
}

.alarm-row .label {
  flex-shrink: 0;
  width: 72px;
  font-size: 12px;
  font-weight: 600;
  color: #64748b;
}

.alarm-row .value {
  font-size: 13px;
  color: #1e293b;
}

.alarm-row .value.highlight {
  color: var(--dps-danger, #dc2626);
  font-weight: 700;
}

.alarm-row .message {
  margin: 0;
  font-size: 14px;
  font-weight: 600;
  color: #0f172a;
  line-height: 1.4;
}

.instruction-note {
  margin: 0;
  font-size: 13px;
  color: #475569;
  line-height: 1.5;
}

.error-banner {
  padding: 10px 14px;
  background: #fef2f2;
  border: 1px solid #f87171;
  border-radius: 4px;
  color: #991b1b;
  font-size: 13px;
}

.plc-alarm-dialog__actions {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  padding: 16px 20px;
  background: var(--dps-surface-2, #f3efe6);
  border-top: 1px solid var(--dps-border, #dfd7c8);
}

.dialog-btn {
  height: 46px;
  min-height: 46px;
  font-size: 14px;
  font-weight: 700;
}

.primary-btn {
  background: var(--dps-danger, #dc2626);
  border-color: #b91c1c;
  color: #fff;
}

.secondary-btn {
  background: var(--dps-surface, #fff);
  border-color: var(--dps-border-strong, #cfc4b0);
  color: #334155;
}
</style>
