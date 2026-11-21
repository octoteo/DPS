<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { ClientRuntimeState, OperatingMode } from '@/contracts/runtime'

const props = withDefaults(
  defineProps<{
    operatingMode?: OperatingMode
    clientState?: ClientRuntimeState
    emergencyStopActive?: boolean
    interlockClosed?: boolean
    materialPresent?: boolean
    servoEnabled?: boolean
    actualZ?: number
    zone?: 'A' | 'B'
    lowZThreshold?: number
    safeHeightZ?: number
    hysteresisMm?: number
  }>(),
  {
    operatingMode: 'Manual',
    clientState: 'Live',
    emergencyStopActive: false,
    interlockClosed: true,
    materialPresent: false,
    servoEnabled: true,
    actualZ: 0,
    zone: 'A',
    lowZThreshold: 1000,
    safeHeightZ: 0,
    hysteresisMm: 0,
  },
)

const emit = defineEmits<{
  'toggle-servo': []
  'reset-step': []
}>()

// Z 轴低位工件防撞干涉互锁：带滞环防抖状态机（顶端零位坐标系：最高点 0mm，向下移动数值递增）
const isLowZInterlocked = ref(props.actualZ > props.lowZThreshold)

watch(
  () => [props.actualZ, props.lowZThreshold, props.hysteresisMm],
  () => {
    const z = props.actualZ
    const threshold = props.lowZThreshold
    const hyst = props.hysteresisMm
    if (!isLowZInterlocked.value) {
      if (z > threshold) {
        isLowZInterlocked.value = true
      }
    } else {
      if (z <= threshold - hyst) {
        isLowZInterlocked.value = false
      }
    }
  },
  { immediate: true },
)

const modeTone = computed(() => {
  if (props.operatingMode === 'Manual') return 'warning'
  if (props.operatingMode === 'Automatic') return 'neutral'
  return 'danger'
})

const modeText = computed(() => {
  if (props.operatingMode === 'Manual') return '手动工程模式'
  if (props.operatingMode === 'Automatic') return '自动生产模式（点动锁定）'
  return '模式未知'
})
</script>

<template>
  <div class="safety-banner-wrapper">
    <!-- 原位固定状态槽 (Zero-CLS In-situ Reserved Slot) -->
    <div class="collision-hazard-slot">
      <!-- 干涉激活状态 -->
      <div
        v-if="isLowZInterlocked"
        class="collision-hazard-bar collision-hazard-bar--active"
        role="alert"
        aria-live="assertive"
      >
        <span class="hazard-icon" aria-hidden="true">⚠</span>
        <div class="hazard-content">
          <span class="hazard-title">低位工件防撞干涉互锁已触发</span>
          <span class="hazard-desc">
            当前垂直升降轴下降深度处于低位干涉区（<span class="mono">{{ actualZ.toFixed(2) }} mm</span> &gt;
            {{ lowZThreshold.toFixed(2) }}
            mm），水平多轴高速移动已受控限制，请优先将垂直升降轴提升至安全标高（≤{{ safeHeightZ.toFixed(0) }}
            mm）！
          </span>
        </div>
      </div>

      <!-- 标高正常常态 (原位占位，高度完全一致，绝不引起下方布局偏移) -->
      <div v-else class="collision-hazard-safe">
        <span class="safe-icon" aria-hidden="true">🛡️</span>
        <div class="safe-content">
          <span class="safe-title">垂直升降轴标高安全</span>
          <span class="safe-desc">
            当前下降深度处于安全区（<span class="mono">{{ actualZ.toFixed(2) }} mm</span> ≤
            {{ lowZThreshold.toFixed(2) }}
            mm），已脱离工件与托盘低位干涉包络面。
          </span>
        </div>
      </div>
    </div>

    <!-- 顶部综合状态与安全回路监视条 -->
    <section class="safety-rail-card">
      <div class="safety-rail-left">
        <div class="mode-indicator">
          <span class="rail-label">运行模式</span>
          <StatusTag :tone="modeTone" :label="modeText" />
        </div>

        <div class="circuit-item" :class="{ 'circuit-item--alarm': emergencyStopActive }">
          <span class="status-dot" :class="emergencyStopActive ? 'status-dot--red' : 'status-dot--green'" />
          <span class="circuit-text">{{
            emergencyStopActive ? '急停按钮已按下（运动已切断）' : '急停回路闭合正常'
          }}</span>
        </div>

        <div class="circuit-item" :class="{ 'circuit-item--alarm': !interlockClosed }">
          <span class="status-dot" :class="interlockClosed ? 'status-dot--green' : 'status-dot--red'" />
          <span class="circuit-text">{{
            interlockClosed ? '安全门连锁已闭合' : '安全门连锁断开（禁止动作）'
          }}</span>
        </div>

        <div class="circuit-item">
          <span class="status-dot" :class="materialPresent ? 'status-dot--cyan' : 'status-dot--gray'" />
          <span class="circuit-text">{{
            materialPresent ? `${zone}区取料位有箱` : `${zone}区取料位空闲`
          }}</span>
        </div>
      </div>

      <div class="safety-rail-right">
        <div class="servo-switch-group">
          <span class="rail-label">伺服动力</span>
          <IndustrialButton
            type="button"
            :variant="servoEnabled ? 'primary' : 'default'"
            class="touch-btn servo-toggle-btn"
            :class="{ 'servo-toggle-btn--active': servoEnabled }"
            @click="emit('toggle-servo')"
          >
            <span class="btn-dot" :class="servoEnabled ? 'btn-dot--active' : ''" />
            {{ servoEnabled ? '主回路动力已使能' : '伺服主回路未使能' }}
          </IndustrialButton>
        </div>

        <IndustrialButton
          type="button"
          variant="default"
          class="touch-btn reset-step-btn"
          @click="emit('reset-step')"
        >
          复位流程步序号
        </IndustrialButton>
      </div>
    </section>
  </div>
</template>

<style scoped>
.safety-banner-wrapper {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  gap: 10px;
}

/* 原位卡槽：固定高度标尺，彻底杜绝 CLS 布局偏移 */
.collision-hazard-slot {
  width: 100%;
  min-height: 48px;
  box-sizing: border-box;
}

.collision-hazard-bar,
.collision-hazard-safe {
  width: 100%;
  min-height: 48px;
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 8px 16px;
  border-radius: var(--dps-radius, 4px);
  box-sizing: border-box;
}

/* Z 轴防撞干涉警戒条 */
.collision-hazard-bar {
  background: color-mix(in srgb, var(--dps-warning) 16%, var(--dps-surface));
  border: 1px solid var(--dps-warning);
  border-left: 5px solid var(--dps-warning);
  color: var(--dps-text);
  animation: pulse-warn 2s infinite ease-in-out;
}

@keyframes pulse-warn {
  0%,
  100% {
    border-color: var(--dps-warning);
  }

  50% {
    border-color: var(--dps-danger);
  }
}

.hazard-icon {
  font-size: 20px;
  color: var(--dps-warning);
  flex-shrink: 0;
}

.hazard-content {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.hazard-title {
  font-size: 13px;
  font-weight: 700;
  color: var(--dps-warning);
}

.hazard-desc {
  font-size: 12px;
  line-height: 1.5;
  color: var(--dps-text);
}

/* 标高正常常态卡槽 */
.collision-hazard-safe {
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-left: 5px solid var(--dps-success);
  color: var(--dps-text);
}

.safe-icon {
  font-size: 18px;
  flex-shrink: 0;
}

.safe-content {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  min-width: 0;
}

.safe-title {
  font-size: 12px;
  font-weight: 700;
  color: var(--dps-success);
}

.safe-desc {
  font-size: 12px;
  color: var(--dps-muted);
}

/* 安全监控卡片条 */
.safety-rail-card {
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

.safety-rail-left {
  display: flex;
  align-items: center;
  gap: 18px;
  flex-wrap: wrap;
  min-width: 0;
}

.mode-indicator {
  display: flex;
  align-items: center;
  gap: 8px;
}

.rail-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-muted);
}

.circuit-item {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  color: var(--dps-text);
}

.circuit-item--alarm {
  color: var(--dps-danger);
  font-weight: 600;
}

.status-dot {
  width: 9px;
  height: 9px;
  border-radius: 50%;
  display: inline-block;
  flex-shrink: 0;
}

.status-dot--green {
  background: var(--dps-success);
  box-shadow: 0 0 6px color-mix(in srgb, var(--dps-success) 60%, transparent);
}

.status-dot--red {
  background: var(--dps-danger);
  box-shadow: 0 0 6px color-mix(in srgb, var(--dps-danger) 70%, transparent);
  animation: blink-dot 1s infinite;
}

.status-dot--cyan {
  background: var(--dps-info);
  box-shadow: 0 0 6px color-mix(in srgb, var(--dps-info) 60%, transparent);
}

.status-dot--gray {
  background: var(--dps-border-strong);
}

@keyframes blink-dot {
  0%,
  100% {
    opacity: 1;
  }

  50% {
    opacity: 0.3;
  }
}

.safety-rail-right {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.servo-switch-group {
  display: flex;
  align-items: center;
  gap: 8px;
}

.touch-btn {
  min-height: var(--dps-touch, 46px);
  box-sizing: border-box;
}

.servo-toggle-btn {
  display: inline-flex;
  align-items: center;
  gap: 8px;
}

.btn-dot {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  background: var(--dps-muted);
}

.btn-dot--active {
  background: var(--dps-success);
  box-shadow: 0 0 6px var(--dps-success);
}

.mono {
  font-family: var(--dps-font-mono);
}
</style>
