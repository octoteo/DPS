<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'

export interface AxisLimitRange {
  min: number
  max: number
}

export interface AxisSoftLimits {
  X?: AxisLimitRange
  Y?: AxisLimitRange
  Z?: AxisLimitRange
  R?: AxisLimitRange
}

interface AxisDefinition {
  key: 'X' | 'Y' | 'Z' | 'R'
  name: string
  fullName: string
  unit: string
  minLimit: number
  maxLimit: number
  defaultPark: number
}

const props = withDefaults(
  defineProps<{
    zone?: 'A' | 'B'
    actualPositions?: { X: number; Y: number; Z: number; R: number }
    servoEnabled?: boolean
    emergencyStopActive?: boolean
    canJog?: boolean
    jogDisabledReason?: string | null
    lowZThreshold?: number
    safeHeightZ?: number
    softLimits?: AxisSoftLimits
  }>(),
  {
    zone: 'A',
    actualPositions: () => ({ X: 1500, Y: 800, Z: 0, R: 0 }),
    servoEnabled: true,
    emergencyStopActive: false,
    canJog: true,
    jogDisabledReason: null,
    lowZThreshold: 1000,
    safeHeightZ: 0,
    softLimits: () => ({}),
  },
)

const emit = defineEmits<{
  'start-jog': [
    payload: {
      axis: string
      direction: 'Positive' | 'Negative'
      isStepJog: boolean
      stepDistanceMm: number
      speedPercent: number
    },
  ]
  'stop-jog': [payload: { axis: string }]
  'renew-lease': []
}>()

// 点动模式：false 为连续点动 (Hold to Jog)，true 为寸动步进 (Inching)
const isStepJog = ref(false)
const stepDistanceMm = ref<number>(1.0)
const stepOptions = [0.1, 1.0, 5.0, 10.0, 50.0, 100.0]

// 速度选择：无级平滑进度条 (1% ~ 100%)，默认 25%
const speedPercent = ref<number>(25)
const speedTicks = [10, 25, 50, 100]

// 预估真实物理速度（基于四轴额定基准速度与动力学换算）
function getEstimatedSpeed(axisKey: 'X' | 'Y' | 'Z' | 'R'): string {
  const percent = speedPercent.value
  const ratio = Math.max(1, Math.min(100, percent)) / 100
  if (axisKey === 'X') {
    const spd = Math.round(500 * ratio)
    return `${spd} mm/s (全速 500)`
  }
  if (axisKey === 'Y') {
    const spd = Math.round(400 * ratio)
    return `${spd} mm/s (全速 400)`
  }
  if (axisKey === 'Z') {
    const spd = Math.round(300 * ratio)
    return `${spd} mm/s (全速 300)`
  }
  if (axisKey === 'R') {
    const spd = Math.round(90 * ratio)
    return `${spd} °/s (全速 180)`
  }
  return '-'
}

// 轴定义矩阵（根据工区 A / B 动态适配限位与轴代号，优先采用由 PLC 遥测读取的真实软限位）
const axisDefinitions = computed<AxisDefinition[]>(() => {
  const isA = props.zone === 'A'
  const limits = props.softLimits

  // 默认限位（当上层未传入动态软限位时采用的标准安全基线）
  const minX = limits?.X?.min ?? 0
  const maxX = limits?.X?.max ?? 3000

  const minY = limits?.Y?.min ?? (isA ? 0 : -2000)
  const maxY = limits?.Y?.max ?? 2000

  const minZ = limits?.Z?.min ?? 0
  const maxZ = limits?.Z?.max ?? 1500

  const minR = limits?.R?.min ?? -180
  const maxR = limits?.R?.max ?? 180

  return [
    {
      key: 'X',
      name: `X${isA ? '1' : '2'}`,
      fullName: '主行走轴 (X)',
      unit: 'mm',
      minLimit: minX,
      maxLimit: maxX,
      defaultPark: Math.round((minX + maxX) / 2),
    },
    {
      key: 'Y',
      name: `Y${isA ? '1' : '2'}`,
      fullName: '横移出叉轴 (Y)',
      unit: 'mm',
      minLimit: minY,
      maxLimit: maxY,
      defaultPark: isA ? 800 : -800,
    },
    {
      key: 'Z',
      name: `Z${isA ? '1' : '2'}`,
      fullName: '垂直升降轴 (Z)',
      unit: 'mm',
      minLimit: minZ,
      maxLimit: maxZ,
      defaultPark: props.safeHeightZ,
    },
    {
      key: 'R',
      name: `R${isA ? '1' : '2'}`,
      fullName: '转腕旋转轴 (R)',
      unit: '°',
      minLimit: minR,
      maxLimit: maxR,
      defaultPark: 0,
    },
  ]
})

// 当前正在长按运行的轴与方向
const activeJog = ref<{ axis: string; direction: 'Positive' | 'Negative' } | null>(null)

// 计算游标百分比
function computeCursorPercent(val: number, min: number, max: number): number {
  if (max <= min) return 0
  const clamped = Math.max(min, Math.min(max, val))
  return ((clamped - min) / (max - min)) * 100
}

// 检查是否受限于软限位
function isPositiveLimitReached(axis: AxisDefinition): boolean {
  const actual = props.actualPositions[axis.key]
  return actual >= axis.maxLimit
}

function isNegativeLimitReached(axis: AxisDefinition): boolean {
  const actual = props.actualPositions[axis.key]
  return actual <= axis.minLimit
}

function getButtonDisabledReason(axis: AxisDefinition, direction: 'Positive' | 'Negative'): string | null {
  if (props.emergencyStopActive) return '急停回路已断开，所有轴向点动已被强制禁用。'
  if (!props.servoEnabled) return '伺服主回路动力未使能，请先开启伺服使能。'
  if (!props.canJog) return props.jogDisabledReason ?? '当前状态禁止点动。'
  if (direction === 'Positive' && isPositiveLimitReached(axis)) {
    return '已触碰正向软限位边界，仅允许反向脱离。'
  }
  if (direction === 'Negative' && isNegativeLimitReached(axis)) {
    return '已触碰负向软限位边界，仅允许正向脱离。'
  }
  return null
}

function canExecuteJog(axis: AxisDefinition, direction: 'Positive' | 'Negative'): boolean {
  return getButtonDisabledReason(axis, direction) === null
}

// P1-2: 连续点动期间滑动窗口定时续租心跳 (每 1000ms 触发一次)
let renewTimer: ReturnType<typeof setInterval> | null = null

function startLeaseRenewal(): void {
  stopLeaseRenewal()
  renewTimer = setInterval(() => {
    if (activeJog.value && !isStepJog.value) {
      emit('renew-lease')
    } else {
      stopLeaseRenewal()
    }
  }, 1000)
}

function stopLeaseRenewal(): void {
  if (renewTimer !== null) {
    clearInterval(renewTimer)
    renewTimer = null
  }
}

// Hold-to-Jog 长按安全控制链路
function handlePressStart(axis: AxisDefinition, direction: 'Positive' | 'Negative', event: Event): void {
  // 阻止触摸默认滚动行为与右键菜单
  event.preventDefault()
  if (!canExecuteJog(axis, direction)) return

  activeJog.value = { axis: axis.name, direction }
  if (!isStepJog.value) {
    startLeaseRenewal()
  }
  emit('start-jog', {
    axis: axis.name,
    direction,
    isStepJog: isStepJog.value,
    stepDistanceMm: stepDistanceMm.value,
    speedPercent: speedPercent.value,
  })
}

function handlePressEnd(axis: AxisDefinition, direction: 'Positive' | 'Negative', event?: Event): void {
  if (event) event.preventDefault()
  if (activeJog.value?.axis === axis.name && activeJog.value.direction === direction) {
    stopLeaseRenewal()
    activeJog.value = null
    // 寸动（Step-Jog）模式下为单次脉冲步进，松手不发送 StopJog 截断 PLC 步进插补
    if (!isStepJog.value) {
      emit('stop-jog', { axis: axis.name })
    }
  }
}

function handleGlobalStopAll(): void {
  stopLeaseRenewal()
  if (activeJog.value) {
    const axis = activeJog.value.axis
    const wasStepJog = isStepJog.value
    activeJog.value = null
    // 若此前是寸动触发，失焦/抬起时同样不发送 StopJog 截断
    if (!wasStepJog) {
      emit('stop-jog', { axis })
    }
  }
}

onMounted(() => {
  window.addEventListener('mouseup', handleGlobalStopAll)
  window.addEventListener('blur', handleGlobalStopAll)
  window.addEventListener('touchend', handleGlobalStopAll)
  window.addEventListener('touchcancel', handleGlobalStopAll)
})

onBeforeUnmount(() => {
  stopLeaseRenewal()
  window.removeEventListener('mouseup', handleGlobalStopAll)
  window.removeEventListener('blur', handleGlobalStopAll)
  window.removeEventListener('touchend', handleGlobalStopAll)
  window.removeEventListener('touchcancel', handleGlobalStopAll)
  handleGlobalStopAll()
})
</script>

<template>
  <div class="axis-jog-panel">
    <!-- 点动模式与速度控制栏 -->
    <div class="jog-toolbar-card">
      <div class="toolbar-left">
        <span class="toolbar-label">点动模式：</span>
        <div class="seg-pill-group" role="radiogroup" aria-label="点动模式选择">
          <button
            type="button"
            class="seg-pill-btn"
            :class="{ 'seg-pill-btn--active': !isStepJog }"
            @click="isStepJog = false"
          >
            长按连续点动
          </button>
          <button
            type="button"
            class="seg-pill-btn"
            :class="{ 'seg-pill-btn--active': isStepJog }"
            @click="isStepJog = true"
          >
            寸动步进
          </button>
        </div>

        <div v-if="isStepJog" class="step-select-group">
          <span class="toolbar-label">步长：</span>
          <div class="step-buttons">
            <button
              v-for="step in stepOptions"
              :key="step"
              type="button"
              class="step-val-btn"
              :class="{ 'step-val-btn--active': stepDistanceMm === step }"
              @click="stepDistanceMm = step"
            >
              {{ step >= 1 ? `${step}mm` : `${step}mm` }}
            </button>
          </div>
        </div>
      </div>

      <div class="toolbar-right">
        <div class="speed-slider-group">
          <div class="slider-header">
            <span class="toolbar-label">点动倍率:</span>
            <span class="slider-val-badge mono">{{ speedPercent }}%</span>
          </div>
          <div class="slider-container">
            <input
              type="range"
              class="speed-slider"
              min="1"
              max="100"
              step="1"
              v-model.number="speedPercent"
              title="拖动平滑调节四轴点动速度百分比 (1% ~ 100%)"
            />
            <div class="slider-ticks">
              <button
                v-for="tick in speedTicks"
                :key="tick"
                type="button"
                class="tick-btn"
                :class="{ 'tick-btn--active': speedPercent === tick }"
                @click="speedPercent = tick"
              >
                {{ tick }}%
              </button>
            </div>
          </div>
        </div>
        <span
          v-if="actualPositions.Z > lowZThreshold"
          class="low-z-speed-note"
          title="Z 轴处于低位干涉区（> 1000mm），水平运动已自动触发低空防撞降速"
        >
          低位降速中
        </span>
      </div>
    </div>

    <!-- 4 轴独立点动与 LCD 仪表卡片网格 -->
    <div class="axis-cards-grid">
      <div v-for="axis in axisDefinitions" :key="axis.key" class="axis-card">
        <!-- 轴标头与当前轴名 -->
        <div class="axis-card__head">
          <div class="axis-identity">
            <span class="axis-badge mono">{{ axis.name }}</span>
            <span class="axis-title">{{ axis.fullName }}</span>
            <span v-if="axis.key === 'Z' && actualPositions.Z > lowZThreshold" class="axis-hazard-badge">
              低位干涉
            </span>
          </div>
          <span v-if="activeJog?.axis === axis.name" class="active-jog-pulse">
            正在运行 ({{ activeJog.direction === 'Positive' ? '正向' : '反向' }})
          </span>
        </div>

        <!-- 工业 LCD 实时坐标数显 -->
        <div class="lcd-display-frame">
          <div class="lcd-screen">
            <span class="lcd-label">实时物理坐标</span>
            <div class="lcd-value-row">
              <span class="lcd-number mono">
                {{ actualPositions[axis.key].toFixed(2) }}
              </span>
              <span class="lcd-unit">{{ axis.unit }}</span>
            </div>
          </div>
        </div>

        <!-- 软限位视觉刻度与警戒条 -->
        <div class="soft-limit-meter">
          <div class="meter-labels">
            <span class="limit-text limit-min mono">{{ axis.minLimit }}</span>
            <span class="limit-text limit-park mono">待料位 {{ axis.defaultPark }}</span>
            <span class="limit-text limit-max mono">{{ axis.maxLimit }}</span>
          </div>
          <div class="meter-track">
            <!-- 待料位标记 -->
            <div
              class="park-marker"
              :style="{ left: `${computeCursorPercent(axis.defaultPark, axis.minLimit, axis.maxLimit)}%` }"
              title="待料基准位"
            />
            <!-- 当前坐标游标 -->
            <div
              class="cursor-needle"
              :class="{
                'cursor-needle--alarm': isPositiveLimitReached(axis) || isNegativeLimitReached(axis),
              }"
              :style="{
                left: `${computeCursorPercent(actualPositions[axis.key], axis.minLimit, axis.maxLimit)}%`,
              }"
            />
          </div>
          <div class="limit-state-text">
            <span v-if="isNegativeLimitReached(axis)" class="limit-warn-text"> ⚠ 已到达负软限位边界 </span>
            <span v-else-if="isPositiveLimitReached(axis)" class="limit-warn-text">
              ⚠ 已到达正软限位边界
            </span>
            <span v-else class="limit-normal-text"> 软限位正常 · 包络安全 </span>
          </div>
        </div>

        <!-- 动力学实时换算速度指示条 -->
        <div class="axis-speed-indicator">
          <span class="speed-indicator-label">动力学预期速度:</span>
          <span class="speed-indicator-val mono">{{ getEstimatedSpeed(axis.key) }}</span>
        </div>

        <!-- Hold-to-Jog 长按防呆控制器双大按键 (46px touch height) -->
        <div class="jog-actions-row">
          <button
            type="button"
            class="jog-btn jog-btn--positive"
            :class="{
              'jog-btn--active': activeJog?.axis === axis.name && activeJog?.direction === 'Positive',
            }"
            :disabled="!canExecuteJog(axis, 'Positive')"
            :title="
              getButtonDisabledReason(axis, 'Positive') ??
              (isStepJog ? '单次点击触发寸动步进位移' : '长按触发正向运转，松开立即停止')
            "
            @mousedown="handlePressStart(axis, 'Positive', $event)"
            @mouseup="handlePressEnd(axis, 'Positive', $event)"
            @mouseleave="handlePressEnd(axis, 'Positive', $event)"
            @touchstart="handlePressStart(axis, 'Positive', $event)"
            @touchend="handlePressEnd(axis, 'Positive', $event)"
            @touchcancel="handlePressEnd(axis, 'Positive', $event)"
          >
            <span class="jog-dir-symbol mono">+</span>
            <span class="jog-action-text">
              {{ isStepJog ? `寸动正向 (+${stepDistanceMm}mm)` : '长按正向点动' }}
            </span>
          </button>

          <button
            type="button"
            class="jog-btn jog-btn--negative"
            :class="{
              'jog-btn--active': activeJog?.axis === axis.name && activeJog?.direction === 'Negative',
            }"
            :disabled="!canExecuteJog(axis, 'Negative')"
            :title="
              getButtonDisabledReason(axis, 'Negative') ??
              (isStepJog ? '单次点击触发寸动步进位移' : '长按触发反向运转，松开立即停止')
            "
            @mousedown="handlePressStart(axis, 'Negative', $event)"
            @mouseup="handlePressEnd(axis, 'Negative', $event)"
            @mouseleave="handlePressEnd(axis, 'Negative', $event)"
            @touchstart="handlePressStart(axis, 'Negative', $event)"
            @touchend="handlePressEnd(axis, 'Negative', $event)"
            @touchcancel="handlePressEnd(axis, 'Negative', $event)"
          >
            <span class="jog-dir-symbol mono">−</span>
            <span class="jog-action-text">
              {{ isStepJog ? `寸动反向 (-${stepDistanceMm}mm)` : '长按反向点动' }}
            </span>
          </button>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.axis-jog-panel {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

/* 顶部点动与速度工具栏 */
.jog-toolbar-card {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  padding: 10px 16px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  box-sizing: border-box;
}

.toolbar-left,
.toolbar-right {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
  min-width: 0;
}

.toolbar-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-muted);
}

.seg-pill-group {
  display: inline-flex;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  padding: 2px;
}

.seg-pill-btn {
  height: 28px;
  padding: 0 12px;
  font-size: 12px;
  font-weight: 600;
  border: none;
  background: transparent;
  color: var(--dps-muted);
  cursor: pointer;
  border-radius: 3px;
  transition: all 120ms ease;
}

.seg-pill-btn--active {
  background: var(--dps-primary);
  color: #fff;
  box-shadow: 0 1px 3px rgb(0 0 0 / 15%);
}

.step-select-group {
  display: flex;
  align-items: center;
  gap: 6px;
}

.step-buttons {
  display: flex;
  align-items: center;
  gap: 4px;
}

.step-val-btn {
  height: 28px;
  padding: 0 8px;
  font-size: 11px;
  font-family: var(--dps-font-mono);
  font-weight: 600;
  border: 1px solid var(--dps-border);
  background: var(--dps-surface);
  color: var(--dps-text);
  border-radius: 3px;
  cursor: pointer;
  transition: all 120ms ease;
}

.step-val-btn--active {
  background: var(--dps-primary);
  border-color: var(--dps-primary);
  color: #fff;
}

/* 工业无级速度滑块总成 */
.speed-slider-group {
  display: flex;
  align-items: center;
  gap: 10px;
  background: var(--dps-surface-2, rgba(0, 0, 0, 0.02));
  padding: 3px 8px;
  border-radius: 4px;
  border: 1px solid var(--dps-border);
}

.slider-header {
  display: flex;
  align-items: center;
  gap: 6px;
}

.slider-val-badge {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 40px;
  height: 22px;
  padding: 0 4px;
  background: var(--dps-primary-light, #e6f4ff);
  color: var(--dps-primary, #0958d9);
  font-weight: 700;
  font-size: 12px;
  border-radius: 3px;
  border: 1px solid var(--dps-primary);
}

.slider-container {
  display: flex;
  align-items: center;
  gap: 6px;
}

.speed-slider {
  width: 110px;
  height: 6px;
  -webkit-appearance: none;
  appearance: none;
  background: var(--dps-border);
  border-radius: 3px;
  outline: none;
  cursor: pointer;
  accent-color: var(--dps-primary);
}

.speed-slider::-webkit-slider-thumb {
  -webkit-appearance: none;
  appearance: none;
  width: 14px;
  height: 14px;
  border-radius: 50%;
  background: var(--dps-primary);
  border: 2px solid #fff;
  box-shadow: 0 1px 3px rgba(0, 0, 0, 0.3);
  cursor: pointer;
  transition: transform 100ms ease;
}

.speed-slider::-webkit-slider-thumb:hover {
  transform: scale(1.2);
}

.slider-ticks {
  display: flex;
  align-items: center;
  gap: 2px;
}

.tick-btn {
  height: 22px;
  padding: 0 4px;
  font-size: 10px;
  font-family: var(--dps-font-mono);
  font-weight: 600;
  border: 1px solid var(--dps-border);
  background: var(--dps-surface);
  color: var(--dps-text-secondary, #666);
  border-radius: 2px;
  cursor: pointer;
  transition: all 120ms ease;
}

.tick-btn--active {
  background: var(--dps-primary);
  border-color: var(--dps-primary);
  color: #fff;
}

.axis-speed-indicator {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 3px 8px;
  background: rgba(0, 0, 0, 0.02);
  border: 1px dashed var(--dps-border);
  border-radius: 3px;
  font-size: 11px;
}

.speed-indicator-label {
  color: var(--dps-muted, #8c8c8c);
}

.speed-indicator-val {
  color: var(--dps-primary);
  font-weight: 600;
}

/* 4 轴卡片自适应网格 */
.axis-cards-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(280px, 1fr));
  gap: 14px;
  width: 100%;
  box-sizing: border-box;
}

.axis-card {
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  padding: 14px;
  display: flex;
  flex-direction: column;
  gap: 12px;
  box-sizing: border-box;
  min-width: 0;
  box-shadow: 0 1px 4px rgb(0 0 0 / 4%);
}

.axis-card__head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.axis-identity {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.axis-badge {
  padding: 2px 8px;
  background: color-mix(in srgb, var(--dps-primary) 12%, var(--dps-surface));
  border: 1px solid var(--dps-primary);
  color: var(--dps-primary-strong, var(--dps-primary));
  font-size: 13px;
  font-weight: 800;
  border-radius: 3px;
}

.axis-title {
  font-size: 13px;
  font-weight: 700;
  color: var(--dps-text);
  white-space: nowrap;
}

.active-jog-pulse {
  font-size: 11px;
  font-weight: 700;
  color: var(--dps-primary);
  animation: pulse-txt 800ms infinite ease-in-out;
}

@keyframes pulse-txt {
  0%,
  100% {
    opacity: 1;
  }

  50% {
    opacity: 0.4;
  }
}

/* 工业 LCD 实时坐标显示屏（浅色/深色双主题自适应） */
.lcd-display-frame {
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border-strong);
  border-radius: var(--dps-radius, 4px);
  padding: 10px 14px;
  box-sizing: border-box;
  box-shadow: inset 0 1px 3px rgb(0 0 0 / 8%);
  transition:
    background-color 150ms ease,
    border-color 150ms ease;
}

.lcd-screen {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.lcd-label {
  font-size: 10px;
  font-weight: 700;
  color: var(--dps-muted);
  letter-spacing: 0.05em;
  text-transform: uppercase;
}

.lcd-value-row {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 8px;
}

.lcd-number {
  font-size: 26px;
  font-weight: 800;
  color: var(--dps-info);
  letter-spacing: 0.04em;
  font-family: var(--dps-font-mono);
}

html[data-theme='dark'] .lcd-number {
  text-shadow: 0 0 8px color-mix(in srgb, var(--dps-info) 45%, transparent);
}

.lcd-unit {
  font-size: 13px;
  font-weight: 700;
  color: var(--dps-muted);
  font-family: var(--dps-font-mono);
}

/* 软限位视觉刻度与警戒条 */
.soft-limit-meter {
  display: flex;
  flex-direction: column;
  gap: 4px;
  box-sizing: border-box;
}

.meter-labels {
  display: flex;
  justify-content: space-between;
  font-size: 10px;
  color: var(--dps-muted);
}

.meter-track {
  position: relative;
  height: 8px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  overflow: visible;
}

.park-marker {
  position: absolute;
  top: -2px;
  width: 2px;
  height: 12px;
  background: var(--dps-info);
  transform: translateX(-50%);
  z-index: 1;
}

.cursor-needle {
  position: absolute;
  top: -3px;
  width: 8px;
  height: 14px;
  background: var(--dps-primary);
  border: 1px solid var(--dps-surface);
  border-radius: 2px;
  transform: translateX(-50%);
  z-index: 2;
  box-shadow: 0 0 4px rgb(0 0 0 / 25%);
}

.cursor-needle--alarm {
  background: var(--dps-danger);
  box-shadow: 0 0 8px var(--dps-danger);
}

.limit-state-text {
  font-size: 11px;
  text-align: right;
  min-height: 16px;
}

.limit-warn-text {
  color: var(--dps-danger);
  font-weight: 700;
}

.limit-normal-text {
  color: var(--dps-muted);
}

/* 点动大按键 (严格 46px 触控阶梯) */
.jog-actions-row {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 10px;
  margin-top: 4px;
}

.jog-btn {
  min-height: var(--dps-touch, 46px);
  height: var(--dps-touch, 46px);
  padding: 0 10px;
  font-size: 12px;
  font-weight: 750;
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  background: var(--dps-surface);
  color: var(--dps-text);
  cursor: pointer;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  user-select: none;
  touch-action: none;
  box-shadow:
    0 2px 0 var(--dps-border-strong),
    0 3px 6px rgb(0 0 0 / 8%);
  transition:
    transform 60ms,
    background 100ms,
    border-color 100ms;
}

.jog-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
  box-shadow: none;
}

.jog-btn:hover:not(:disabled) {
  border-color: var(--dps-primary);
  background: color-mix(in srgb, var(--dps-primary) 8%, var(--dps-surface));
}

.jog-btn:active:not(:disabled),
.jog-btn--active {
  transform: translateY(2px);
  box-shadow: 0 0 0 var(--dps-border-strong);
  background: var(--dps-primary) !important;
  color: #fff !important;
  border-color: var(--dps-primary-strong, var(--dps-primary)) !important;
}

.jog-dir-symbol {
  font-size: 18px;
  font-weight: 900;
  line-height: 1;
}

.mono {
  font-family: var(--dps-font-mono);
}
</style>
