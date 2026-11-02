<script setup lang="ts">
import { computed, ref } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { ROBOT_POINTS_CATALOG, type RobotPointDefinition } from './robot-points-catalog'

interface Props {
  currentZone: 'A' | 'B'
  robotId: string
  disabled?: boolean
  pointsValues?: Record<string, unknown>
}

const props = withDefaults(defineProps<Props>(), {
  disabled: false,
  pointsValues: () => ({}),
})

const emit = defineEmits<{
  (e: 'writePoint', payload: { pointKey: string; value: boolean; pointName: string }): void
}>()

// 过滤当前工区的数字量输入与输出点位
const zoneInputs = computed<RobotPointDefinition[]>(() => {
  const prefix = `IO.${props.currentZone}.Input.`
  return ROBOT_POINTS_CATALOG.filter((p) => p.key.startsWith(prefix))
})

const zoneOutputs = computed<RobotPointDefinition[]>(() => {
  const prefix = `IO.${props.currentZone}.Output.`
  return ROBOT_POINTS_CATALOG.filter((p) => p.key.startsWith(prefix))
})

function getPointBoolValue(key: string): boolean {
  const val = props.pointsValues[key]
  if (typeof val === 'boolean') return val
  if (typeof val === 'number') return val !== 0
  if (typeof val === 'string') return val.toLowerCase() === 'true' || val === '1'
  return false
}

// 防误触二次确认弹窗状态 (DESIGN.md 1.2 防呆优先)
const confirmingTarget = ref<{
  point: RobotPointDefinition
  nextVal: boolean
} | null>(null)

function handleRequestToggleOutput(point: RobotPointDefinition): void {
  if (props.disabled) return
  const currentVal = getPointBoolValue(point.key)
  const nextVal = !currentVal
  confirmingTarget.value = {
    point,
    nextVal,
  }
}

function handleConfirmToggle(): void {
  if (!confirmingTarget.value) return
  const { point, nextVal } = confirmingTarget.value
  emit('writePoint', {
    pointKey: point.key,
    value: nextVal,
    pointName: point.displayName,
  })
  confirmingTarget.value = null
}

function handleCancelToggle(): void {
  confirmingTarget.value = null
}
</script>

<template>
  <div class="manual-io-panel">
    <!-- 面板头部概要 -->
    <div class="panel-section-header">
      <div class="header-info">
        <h2 class="panel-title">{{ currentZone }}区 数字量 I/O 信号仪表盘</h2>
        <span class="panel-desc">
          实时监控机械手与外部传感器信号，受控输出具备安全防误触确认与 Single Writer 门禁。
        </span>
      </div>
      <div class="header-stats">
        <StatusTag tone="info" :label="`输入点: ${zoneInputs.length}`" />
        <StatusTag tone="info" :label="`输出点: ${zoneOutputs.length}`" />
      </div>
    </div>

    <!-- I/O 双列容器 -->
    <div class="io-columns-grid">
      <!-- 左列：数字量输入信号 (DI) -->
      <section class="io-card">
        <div class="card-title-row">
          <div class="card-title-lead">
            <span class="indicator-badge di-badge">DI</span>
            <h3 class="card-title">数字量输入信号 ({{ zoneInputs.length }} 点)</h3>
          </div>
          <span class="card-subtitle">只读实时物理遥测</span>
        </div>

        <div class="io-points-list" role="list">
          <div
            v-for="p in zoneInputs"
            :key="p.key"
            class="io-point-row"
            :class="{ 'io-point-row--active': getPointBoolValue(p.key) }"
            role="listitem"
          >
            <div class="point-status-dot-wrap">
              <span
                class="io-status-led"
                :class="getPointBoolValue(p.key) ? 'io-status-led--on' : 'io-status-led--off'"
                :title="getPointBoolValue(p.key) ? '信号导通 (ON)' : '信号断开 (OFF)'"
              />
            </div>
            <div class="point-text-block">
              <span class="point-name">{{ p.displayName }}</span>
              <span class="point-key-code" :title="p.nodeId">{{ p.key }}</span>
            </div>
            <div class="point-value-tag">
              <span
                class="value-chip"
                :class="getPointBoolValue(p.key) ? 'value-chip--true' : 'value-chip--false'"
              >
                {{ getPointBoolValue(p.key) ? 'ON' : 'OFF' }}
              </span>
            </div>
          </div>
        </div>
      </section>

      <!-- 右列：数字量输出控制 (DO) -->
      <section class="io-card">
        <div class="card-title-row">
          <div class="card-title-lead">
            <span class="indicator-badge do-badge">DO</span>
            <h3 class="card-title">数字量输出信号 ({{ zoneOutputs.length }} 点)</h3>
          </div>
          <span class="card-subtitle">受控手动输出强制</span>
        </div>

        <div class="io-points-list" role="list">
          <div
            v-for="p in zoneOutputs"
            :key="p.key"
            class="io-point-row"
            :class="{ 'io-point-row--active': getPointBoolValue(p.key) }"
            role="listitem"
          >
            <div class="point-status-dot-wrap">
              <span
                class="io-status-led"
                :class="getPointBoolValue(p.key) ? 'io-status-led--on' : 'io-status-led--off'"
                :title="getPointBoolValue(p.key) ? '输出闭合 (ON)' : '输出断开 (OFF)'"
              />
            </div>
            <div class="point-text-block">
              <span class="point-name">{{ p.displayName }}</span>
              <span class="point-key-code" :title="p.nodeId">{{ p.key }}</span>
            </div>
            <div class="point-action-block">
              <IndustrialButton
                type="button"
                :variant="getPointBoolValue(p.key) ? 'danger' : 'primary'"
                size="compact"
                class="do-toggle-btn"
                :disabled="disabled"
                :title="getPointBoolValue(p.key) ? '点击弹出强制复位确认' : '点击弹出强制置位确认'"
                @click="handleRequestToggleOutput(p)"
              >
                {{ getPointBoolValue(p.key) ? '强制关闭' : '强制开启' }}
              </IndustrialButton>
            </div>
          </div>
        </div>
      </section>
    </div>

    <!-- DO 强制输出防误触二次确认弹窗 (DESIGN.md 1.2 工业防呆) -->
    <div
      v-if="confirmingTarget"
      class="io-modal-overlay"
      role="dialog"
      aria-modal="true"
      aria-labelledby="do-confirm-title"
    >
      <div class="io-modal-card">
        <div class="modal-header">
          <span class="warning-icon" aria-hidden="true">⚠️</span>
          <h3 id="do-confirm-title" class="modal-title">物理数字量输出强制确认</h3>
        </div>
        <div class="modal-body">
          <p class="confirm-tip">即将向 PLC 发送物理数字量输出强制指令，请确认操作意图：</p>
          <div class="target-meta-box">
            <div class="meta-row">
              <span class="meta-label">工区与设备：</span>
              <span class="meta-val">{{ currentZone }}区 ({{ robotId }})</span>
            </div>
            <div class="meta-row">
              <span class="meta-label">目标点位：</span>
              <span class="meta-val font-bold">{{ confirmingTarget.point.displayName }}</span>
            </div>
            <div class="meta-row">
              <span class="meta-label">逻辑标识：</span>
              <span class="meta-val code">{{ confirmingTarget.point.key }}</span>
            </div>
            <div class="meta-row">
              <span class="meta-label">PLC 节点：</span>
              <span class="meta-val code">{{ confirmingTarget.point.nodeId }}</span>
            </div>
            <div class="meta-row">
              <span class="meta-label">目标动作：</span>
              <span
                class="meta-val font-bold"
                :class="confirmingTarget.nextVal ? 'text-primary' : 'text-danger'"
              >
                {{ confirmingTarget.nextVal ? '强制开启 (置位 ON)' : '强制关闭 (复位 OFF)' }}
              </span>
            </div>
          </div>
          <div class="security-warning-callout">
            <strong>安全警示：</strong>
            强制驱动数字量电磁阀或气缸将立即引发机械动作或真空释放，请确保现场无人员涉险并符合车间安全规程。
          </div>
        </div>
        <div class="modal-footer">
          <IndustrialButton type="button" variant="default" size="compact" @click="handleCancelToggle">
            取消操作
          </IndustrialButton>
          <IndustrialButton
            type="button"
            :variant="confirmingTarget.nextVal ? 'primary' : 'danger'"
            size="compact"
            @click="handleConfirmToggle"
          >
            确认强制{{ confirmingTarget.nextVal ? '开启' : '关闭' }}
          </IndustrialButton>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.manual-io-panel {
  display: flex;
  flex-direction: column;
  gap: var(--dps-space-md, 16px);
  width: 100%;
}

.panel-section-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 12px 16px;
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: var(--dps-radius-md, 6px);
}

.panel-title {
  font-size: 16px;
  font-weight: 700;
  color: var(--dps-text-primary, #1e293b);
  margin: 0;
}

.panel-desc {
  font-size: 13px;
  color: var(--dps-text-secondary, #64748b);
  margin-top: 4px;
  display: block;
}

.header-stats {
  display: flex;
  gap: 8px;
}

.io-columns-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: var(--dps-space-md, 16px);
  min-width: 0;
}

@media (width <= 1024px) {
  .io-columns-grid {
    grid-template-columns: 1fr;
  }
}

.io-card {
  display: flex;
  flex-direction: column;
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: var(--dps-radius-md, 6px);
  overflow: hidden;
}

.card-title-row {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 10px 14px;
  background: var(--dps-surface-2, #f3efe6);
  border-bottom: 1px solid var(--dps-border, #dfd7c8);
}

.card-title-lead {
  display: flex;
  align-items: center;
  gap: 8px;
}

.card-title {
  font-size: 14px;
  font-weight: 700;
  color: var(--dps-text-primary, #1e293b);
  margin: 0;
}

.card-subtitle {
  font-size: 12px;
  color: var(--dps-text-muted, #94a3b8);
}

.indicator-badge {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  font-size: 11px;
  font-weight: 700;
  padding: 2px 6px;
  border-radius: 4px;
}

.di-badge {
  background: #e0f2fe;
  color: #0369a1;
}

.do-badge {
  background: #fef3c7;
  color: #b45309;
}

.io-points-list {
  display: flex;
  flex-direction: column;
  max-height: 640px;
  overflow-y: auto;
}

.io-point-row {
  display: flex;
  align-items: center;
  padding: 8px 14px;
  gap: 12px;
  border-bottom: 1px solid var(--dps-border-subtle, #ede8df);
  transition: background-color 0.15s ease;
}

.io-point-row:hover {
  background: var(--dps-surface-hover, #faf8f5);
}

.io-point-row--active {
  background: rgb(34 197 94 / 4%);
}

.point-status-dot-wrap {
  flex-shrink: 0;
  display: flex;
  align-items: center;
  justify-content: center;
}

.io-status-led {
  width: 14px;
  height: 14px;
  border-radius: 50%;
  display: inline-block;
  box-shadow: inset 0 1px 2px rgb(0 0 0 / 20%);
  transition: all 0.2s ease;
}

.io-status-led--on {
  background: #22c55e;
  box-shadow:
    0 0 8px rgb(34 197 94 / 80%),
    inset 0 1px 2px rgb(255 255 255 / 40%);
}

.io-status-led--off {
  background: #cbd5e1;
  box-shadow: inset 0 1px 2px rgb(0 0 0 / 15%);
}

.point-text-block {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.point-name {
  font-size: 13px;
  font-weight: 600;
  color: var(--dps-text-primary, #1e293b);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.point-key-code {
  font-family: var(--dps-font-mono, monospace);
  font-size: 11px;
  color: var(--dps-text-muted, #94a3b8);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.point-value-tag {
  flex-shrink: 0;
}

.value-chip {
  display: inline-block;
  font-family: var(--dps-font-mono, monospace);
  font-size: 11px;
  font-weight: 700;
  padding: 2px 8px;
  border-radius: 4px;
}

.value-chip--true {
  background: #dcfce7;
  color: #15803d;
}

.value-chip--false {
  background: #f1f5f9;
  color: #64748b;
}

.point-action-block {
  flex-shrink: 0;
}

.do-toggle-btn {
  height: var(--dps-control-height-dense, 30px);
  padding: 0 12px;
  font-size: 12px;
  font-weight: 600;
}

/* 防误触二次确认模态弹窗 */
.io-modal-overlay {
  position: fixed;
  inset: 0;
  background: rgb(0 0 0 / 55%);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
  padding: 16px;
}

.io-modal-card {
  width: 100%;
  max-width: 500px;
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: var(--dps-radius-lg, 8px);
  box-shadow: 0 10px 25px rgb(0 0 0 / 20%);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.modal-header {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 14px 18px;
  background: var(--dps-surface-2, #f3efe6);
  border-bottom: 1px solid var(--dps-border, #dfd7c8);
}

.warning-icon {
  font-size: 18px;
}

.modal-title {
  margin: 0;
  font-size: 16px;
  font-weight: 700;
  color: var(--dps-text-primary, #1e293b);
}

.modal-body {
  padding: 18px;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.confirm-tip {
  margin: 0;
  font-size: 14px;
  color: var(--dps-text-primary, #1e293b);
  line-height: 1.5;
}

.target-meta-box {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 12px 14px;
  background: var(--dps-surface-subtle, #f8f6f0);
  border: 1px solid var(--dps-border-subtle, #ede8df);
  border-radius: var(--dps-radius-md, 6px);
}

.meta-row {
  display: flex;
  font-size: 13px;
  align-items: center;
}

.meta-label {
  width: 90px;
  flex-shrink: 0;
  color: var(--dps-text-secondary, #64748b);
}

.meta-val {
  color: var(--dps-text-primary, #1e293b);
}

.meta-val.font-bold {
  font-weight: 700;
}

.meta-val.code {
  font-family: var(--dps-font-mono, monospace);
  font-size: 12px;
  background: rgb(0 0 0 / 4%);
  padding: 1px 6px;
  border-radius: 3px;
}

.text-primary {
  color: var(--dps-primary, #b8860b);
}

.text-danger {
  color: var(--dps-danger, #dc2626);
}

.security-warning-callout {
  padding: 10px 12px;
  font-size: 12px;
  line-height: 1.5;
  background: #fef2f2;
  border: 1px solid #fecaca;
  color: #991b1b;
  border-radius: var(--dps-radius-md, 6px);
}

.modal-footer {
  display: flex;
  justify-content: flex-end;
  gap: 10px;
  padding: 12px 18px;
  background: var(--dps-surface-2, #f3efe6);
  border-top: 1px solid var(--dps-border, #dfd7c8);
}
</style>
