<script setup lang="ts">
import { ref } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'

const props = withDefaults(
  defineProps<{
    zone?: 'A' | 'B'
    currentActual?: { X: number; Y: number; Z: number; R: number }
    disabled?: boolean
    disabledReason?: string | null
    busy?: boolean
    safeHeightZ?: number
  }>(),
  {
    zone: 'A',
    currentActual: () => ({ X: 1500, Y: 800, Z: 0, R: 0 }),
    disabled: false,
    disabledReason: null,
    busy: false,
    safeHeightZ: 0,
  },
)

const emit = defineEmits<{
  'manual-position': [
    payload: {
      targetX: number
      targetY: number
      targetZ: number
      targetR: number
      speedPercent: number
    },
  ]
  home: [payload: { safeHeightZ: number }]
  park: [payload: { safeHeightZ: number }]
  'emergency-stop': []
  'request-calibrate': []
}>()

// MDI 目标坐标输入值（带 36px 高度标尺）
const targetX = ref<number>(1500)
const targetY = ref<number>(props.zone === 'A' ? 800 : -800)
const targetZ = ref<number>(props.safeHeightZ)
const targetR = ref<number>(0)
const speedPercent = ref<number>(20)
const speedTicks = [10, 20, 30, 50, 100]

// 四轴物理额定速度基准 (X: 500mm/s, Y: 400mm/s, Z: 300mm/s, R: 90°/s)
const AXIS_RATED_MDI: Record<'X' | 'Y' | 'Z' | 'R', { max: number; unit: string }> = {
  X: { max: 500, unit: 'mm/s' },
  Y: { max: 400, unit: 'mm/s' },
  Z: { max: 300, unit: 'mm/s' },
  R: { max: 90, unit: '°/s' },
}

function getEstimatedMdiSpeed(axis: 'X' | 'Y' | 'Z' | 'R'): string {
  const cfg = AXIS_RATED_MDI[axis]
  const pct = Math.max(1, Math.min(100, speedPercent.value || 20))
  const spd = Math.round((cfg.max * pct) / 100 * 10) / 10
  return `${spd} ${cfg.unit}`
}

// 一键读取当前机械手遥测坐标为目标
function copyCurrentCoordinates(): void {
  const actual = props.currentActual
  targetX.value = Number(actual.X.toFixed(2))
  targetY.value = Number(actual.Y.toFixed(2))
  targetZ.value = Number(actual.Z.toFixed(2))
  targetR.value = Number(actual.R.toFixed(2))
}

function handleExecutePosition(): void {
  if (props.disabled || props.busy) return
  emit('manual-position', {
    targetX: targetX.value,
    targetY: targetY.value,
    targetZ: targetZ.value,
    targetR: targetR.value,
    speedPercent: speedPercent.value,
  })
}

function handlePark(): void {
  if (props.disabled || props.busy) return
  emit('park', { safeHeightZ: props.safeHeightZ })
}

function handleHome(): void {
  if (props.disabled || props.busy) return
  emit('home', { safeHeightZ: props.safeHeightZ })
}

function handleRequestCalibrate(): void {
  if (props.disabled || props.busy) return
  emit('request-calibrate')
}
</script>

<template>
  <div class="motion-auxiliary-panel">
    <!-- MDI 多轴绝对定位卡片 -->
    <div class="card mdi-card">
      <div class="card-head">
        <div class="card-head-title">
          <span class="head-badge">多轴定位</span>
          <h3>MDI 多轴绝对定位控制</h3>
        </div>
        <div class="card-head-actions">
          <IndustrialButton
            type="button"
            variant="default"
            class="copy-actual-btn"
            :disabled="disabled"
            title="读取机械手当前实时物理坐标并填入目标输入框"
            @click="copyCurrentCoordinates"
          >
            读取当前坐标为目标
          </IndustrialButton>
          <IndustrialButton
            type="button"
            variant="default"
            class="calibrate-btn"
            :disabled="disabled"
            title="将当前实时物理坐标示教标定为工位或抓取点基准"
            @click="handleRequestCalibrate"
          >
            示教标定当前位
          </IndustrialButton>
        </div>
      </div>

      <!-- 4 轴目标坐标输入网格（强制统一 36px 高度标尺，min-width: 0 杜绝撑裂） -->
      <div class="mdi-form-grid">
        <div class="form-item">
          <label class="form-label" for="target-x">目标 X 轴 (mm)</label>
          <input
            id="target-x"
            v-model.number="targetX"
            type="number"
            step="0.1"
            class="dps-input mono"
            :disabled="disabled"
            placeholder="0.00 ~ 3000.00"
          />
        </div>

        <div class="form-item">
          <label class="form-label" for="target-y">目标 Y 轴 (mm)</label>
          <input
            id="target-y"
            v-model.number="targetY"
            type="number"
            step="0.1"
            class="dps-input mono"
            :disabled="disabled"
            placeholder="-2000.00 ~ 2000.00"
          />
        </div>

        <div class="form-item">
          <label class="form-label" for="target-z">目标 Z 轴 (mm)</label>
          <input
            id="target-z"
            v-model.number="targetZ"
            type="number"
            step="0.1"
            class="dps-input mono"
            :disabled="disabled"
            placeholder="0.00 ~ 1500.00"
          />
        </div>

        <div class="form-item">
          <label class="form-label" for="target-r">目标 R 轴 (°)</label>
          <input
            id="target-r"
            v-model.number="targetR"
            type="number"
            step="0.1"
            class="dps-input mono"
            :disabled="disabled"
            placeholder="-180.00 ~ 180.00"
          />
        </div>
      </div>

      <!-- 四轴插补预期速度动态指示看板 -->
      <div class="mdi-speed-dashboard">
        <span class="dashboard-title">四轴插补预期定位速度:</span>
        <div class="dashboard-items">
          <span class="speed-chip"><strong class="axis-lbl">X:</strong> {{ getEstimatedMdiSpeed('X') }}</span>
          <span class="speed-chip"><strong class="axis-lbl">Y:</strong> {{ getEstimatedMdiSpeed('Y') }}</span>
          <span class="speed-chip"><strong class="axis-lbl">Z:</strong> {{ getEstimatedMdiSpeed('Z') }}</span>
          <span class="speed-chip"><strong class="axis-lbl">R:</strong> {{ getEstimatedMdiSpeed('R') }}</span>
        </div>
      </div>

      <div class="mdi-footer-row">
        <div class="speed-slider-group">
          <div class="slider-header">
            <span class="speed-label">定位速度:</span>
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
              :disabled="disabled"
              title="拖动平滑调节四轴 MDI 绝对定位速度百分比 (1% ~ 100%)"
            />
            <div class="slider-ticks">
              <button
                v-for="tick in speedTicks"
                :key="tick"
                type="button"
                class="tick-btn mono"
                :class="{ 'tick-btn--active': speedPercent === tick }"
                :disabled="disabled"
                @click="speedPercent = tick"
              >
                {{ tick }}%
              </button>
            </div>
          </div>
        </div>

        <IndustrialButton
          type="button"
          variant="primary"
          class="touch-btn execute-pos-btn"
          :disabled="disabled"
          :disabled-reason="disabledReason"
          :busy="busy"
          @click="handleExecutePosition"
        >
          执行多轴平滑定位
        </IndustrialButton>
      </div>
    </div>

    <!-- 快捷动作卡片 -->
    <div class="card quick-actions-card">
      <div class="card-head">
        <div class="card-head-title">
          <span class="head-badge head-badge--safety">安全轨迹</span>
          <h3>快捷预设与安全停车</h3>
        </div>
      </div>

      <div class="quick-actions-grid">
        <IndustrialButton
          type="button"
          variant="default"
          class="touch-btn action-card-btn"
          :disabled="disabled"
          :disabled-reason="disabledReason"
          @click="handlePark"
        >
          <span class="btn-main-txt">一键安全回待料位</span>
          <span class="btn-sub-txt">Z 轴优先抬升至安全标高（≥850 mm）</span>
        </IndustrialButton>

        <IndustrialButton
          type="button"
          variant="default"
          class="touch-btn action-card-btn"
          :disabled="disabled"
          :disabled-reason="disabledReason"
          @click="handleHome"
        >
          <span class="btn-main-txt">一键回机械零点</span>
          <span class="btn-sub-txt">各轴复位回机械零点 (0, 0, 0, 0)</span>
        </IndustrialButton>

        <IndustrialButton
          type="button"
          variant="danger"
          class="touch-btn action-card-btn action-card-btn--estop"
          @click="emit('emergency-stop')"
        >
          <span class="btn-main-txt">全轴紧急刹车停止</span>
          <span class="btn-sub-txt">立即下发 StopJog 切断点动</span>
        </IndustrialButton>
      </div>
    </div>
  </div>
</template>

<style scoped>
.motion-auxiliary-panel {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.card {
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  padding: 14px;
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding-bottom: 10px;
  border-bottom: 1px solid var(--dps-border);
  flex-wrap: wrap;
}

.card-head-title {
  display: flex;
  align-items: center;
  gap: 8px;
}

.card-head-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.head-badge {
  padding: 2px 8px;
  background: color-mix(in srgb, var(--dps-primary) 12%, var(--dps-surface));
  border: 1px solid var(--dps-primary);
  color: var(--dps-primary-strong, var(--dps-primary));
  font-size: 11px;
  font-weight: 700;
  border-radius: 3px;
}

.head-badge--safety {
  background: color-mix(in srgb, var(--dps-info) 14%, var(--dps-surface));
  border-color: var(--dps-info);
  color: var(--dps-info);
}

.card-head-title h3 {
  margin: 0;
  font-size: 14px;
  font-weight: 700;
  color: var(--dps-text);
}

.copy-actual-btn,
.calibrate-btn {
  height: 32px;
  min-height: 32px;
  font-size: 12px;
}

/* 4 轴表单网格（高度统一 36px 标尺） */
.mdi-form-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(130px, 1fr));
  gap: 12px;
  width: 100%;
  box-sizing: border-box;
}

.form-item {
  display: flex;
  flex-direction: column;
  gap: 6px;
  min-width: 0;
  box-sizing: border-box;
}

.form-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-muted);
}

.dps-input {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
  height: var(--dps-input-height, 36px);
  min-height: var(--dps-input-height, 36px);
  padding: 0 10px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  font-size: 13px;
  color: var(--dps-text);
  transition: border-color 120ms ease;
}

.dps-input:focus {
  outline: none;
  border-color: var(--dps-primary);
  background: var(--dps-surface);
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--dps-primary) 25%, transparent);
}

.dps-input:disabled {
  background: var(--dps-surface-3);
  cursor: not-allowed;
  opacity: 0.6;
}

/* MDI 四轴插补预期速度动态指示看板 */
.mdi-speed-dashboard {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 4px 10px;
  background: var(--dps-surface-2, rgba(0, 0, 0, 0.02));
  border: 1px dashed var(--dps-border);
  border-radius: 4px;
  font-size: 11px;
}

.dashboard-title {
  color: var(--dps-muted);
  font-weight: 500;
}

.dashboard-items {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.speed-chip {
  font-family: var(--dps-font-mono);
  color: var(--dps-primary);
  font-weight: 600;
}

.axis-lbl {
  color: var(--dps-text-secondary, #666);
  margin-right: 2px;
}

.mdi-footer-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 14px;
  flex-wrap: wrap;
  margin-top: 4px;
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

.speed-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-muted);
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

.touch-btn {
  min-height: var(--dps-touch, 46px);
  box-sizing: border-box;
}

.execute-pos-btn {
  min-width: 160px;
}

/* 快捷动作网格 */
.quick-actions-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
  gap: 12px;
  width: 100%;
  box-sizing: border-box;
}

.action-card-btn {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 4px;
  padding: 10px 14px;
  text-align: center;
}

.btn-main-txt {
  font-size: 13px;
  font-weight: 750;
}

.btn-sub-txt {
  font-size: 11px;
  color: var(--dps-muted);
  font-weight: normal;
}

.action-card-btn--estop {
  border-color: var(--dps-danger);
}

.action-card-btn--estop .btn-sub-txt {
  color: color-mix(in srgb, #fff 80%, transparent);
}

.mono {
  font-family: var(--dps-font-mono);
}
</style>
