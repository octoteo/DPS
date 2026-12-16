<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import type { PalletStationState, PalletStation } from '@/contracts/production'

export interface StationViewModel {
  stationId: string
  area: 'A' | 'B'
  observedPalletPresent: boolean | null
  palletCode: string
  status: PalletStationState
  blockedReason?: string | null
  currentLayer: number
  totalLayers: number
  currentBox: number
  totalBoxes: number
  greenLight: boolean
  redLight: boolean
  buzzer: boolean
  buttonLight: boolean
}

const props = withDefaults(
  defineProps<{
    zone?: 'A' | 'B'
    disabled?: boolean
    disabledReason?: string | null
    stationsData?: PalletStation[]
  }>(),
  {
    zone: 'A',
    disabled: false,
    disabledReason: null,
    stationsData: () => [],
  },
)

const emit = defineEmits<{
  'confirm-station': [stationId: string]
  'clear-station': [stationId: string]
}>()

// 视图筛选：当前工区 vs 全部 20 工位
const showAllStations = ref(false)

// 20 工位物理槽位初始化 (A101~A110, B101~B110)
const stations = ref<StationViewModel[]>(
  Array.from({ length: 20 }, (_, idx) => {
    const isA = idx < 10
    const area = isA ? 'A' : 'B'
    const num = (idx % 10) + 1
    const stationId = `${area}1${String(num).padStart(2, '0')}`
    return {
      stationId,
      area,
      observedPalletPresent: null,
      palletCode: '',
      status: 'Empty',
      blockedReason: null,
      currentLayer: 0,
      totalLayers: 0,
      currentBox: 0,
      totalBoxes: 0,
      greenLight: false,
      redLight: false,
      buzzer: false,
      buttonLight: false,
    }
  }),
)

watch(
  () => props.stationsData,
  (newVal) => {
    if (newVal.length === 0) return
    newVal.forEach((ps) => {
      const target = stations.value.find(
        (s) => s.stationId.toUpperCase() === ps.palletStationId.toUpperCase(),
      )
      if (target) {
        target.status = ps.state
        target.blockedReason = ps.blockedReason ?? null
        target.observedPalletPresent = ps.observedPalletPresent ?? null
        if (ps.currentCycle) {
          target.palletCode = ps.currentCycle.palletCycleId
          target.currentLayer = ps.currentCycle.currentLayer
          target.totalLayers = ps.currentCycle.recipe.layerCount
          target.currentBox = ps.currentCycle.totalPlacedCount
          target.totalBoxes = ps.currentCycle.recipe.totalBoxes
        } else {
          target.palletCode = ''
          target.currentLayer = 0
          target.totalLayers = 0
          target.currentBox = 0
          target.totalBoxes = 0
        }
      }
    })
  },
  { deep: true, immediate: true },
)

// 过滤后的工位列表
const filteredStations = computed(() => {
  if (showAllStations.value) return stations.value
  return stations.value.filter((s) => s.area === props.zone)
})

// 二次确认清托弹窗状态
const clearingStation = ref<StationViewModel | null>(null)

function requestClear(station: StationViewModel): void {
  clearingStation.value = station
}

function confirmClear(): void {
  if (!clearingStation.value) return
  const id = clearingStation.value.stationId
  emit('clear-station', id)
  clearingStation.value = null
}

function cancelClear(): void {
  clearingStation.value = null
}

function handleConfirmSignal(station: StationViewModel): void {
  station.buttonLight = false
  emit('confirm-station', station.stationId)
}

function statusChinese(status: PalletStationState): string {
  switch (status) {
    case 'Empty':
      return '待上空托'
    case 'Active':
      return '码垛作业中'
    case 'Full':
      return '满垛待叉取'
    case 'Clearing':
      return '清托中'
    case 'Reconciling':
      return '对账核对中'
    case 'Blocked':
      return '工位受阻'
    default:
      return '状态就绪'
  }
}
</script>

<template>
  <div class="pallet-station-panel">
    <div class="card station-panel-card">
      <div class="card-head">
        <div class="card-head-title">
          <span class="head-badge">工位矩阵</span>
          <h3>20 托盘工位状态监视与维护网格</h3>
        </div>
        <div class="filter-controls">
          <div class="seg-pill-group">
            <button
              type="button"
              class="seg-pill-btn"
              :class="{ 'seg-pill-btn--active': !showAllStations }"
              @click="showAllStations = false"
            >
              当前 {{ zone }} 区工位 (10个)
            </button>
            <button
              type="button"
              class="seg-pill-btn"
              :class="{ 'seg-pill-btn--active': showAllStations }"
              @click="showAllStations = true"
            >
              显示全厂 20 个工位
            </button>
          </div>
        </div>
      </div>

      <!-- 工位卡片网格 -->
      <div class="stations-grid">
        <div
          v-for="st in filteredStations"
          :key="st.stationId"
          class="station-card"
          :class="{
            'station-card--full': st.status === 'Full',
            'station-card--active': st.status === 'Active',
            'station-card--clearing': st.status === 'Clearing',
            'station-card--blocked': st.status === 'Blocked',
          }"
        >
          <!-- 工位头部 -->
          <div class="station-card-head">
            <div class="st-id-group">
              <span class="st-id mono">{{ st.stationId }}</span>
              <span class="st-pallet-code mono">{{ st.palletCode }}</span>
            </div>
            <span class="st-status-badge" :class="`st-status-badge--${st.status.toLowerCase()}`">
              {{ statusChinese(st.status) }}
            </span>
          </div>

          <!-- 传感器与信号灯状态指示 -->
          <div class="st-indicators-row">
            <div
              class="sensor-chip"
              :class="{
                'sensor-chip--ok': st.observedPalletPresent === true,
                'sensor-chip--missing': st.observedPalletPresent === false,
              }"
            >
              <span class="sensor-dot" />
              <span>
                {{
                  st.observedPalletPresent === true
                    ? '托盘在位'
                    : st.observedPalletPresent === false
                      ? '托盘缺位'
                      : '状态未知'
                }}
              </span>
            </div>

            <div class="signal-lamps-group">
              <span
                class="lamp lamp--green"
                :class="{ 'lamp--on': st.greenLight }"
                title="工位绿灯 (允许进出料)"
              />
              <span
                class="lamp lamp--red"
                :class="{ 'lamp--on': st.redLight }"
                title="工位红灯 (满垛待出料)"
              />
              <span class="lamp lamp--buzzer" :class="{ 'lamp--on': st.buzzer }" title="工位蜂鸣器" />
              <span
                class="lamp lamp--button"
                :class="{ 'lamp--on': st.buttonLight }"
                title="现场确认按钮指示背光"
              />
            </div>
          </div>

          <!-- 码垛进度与箱数统计 -->
          <div class="st-progress-box">
            <div class="st-progress-labels">
              <span>当前进度：</span>
              <span class="mono">
                第 {{ st.currentLayer }}/{{ st.totalLayers }} 层 · {{ st.currentBox }}/{{ st.totalBoxes }} 箱
              </span>
            </div>
            <div class="progress-bar-track">
              <div
                class="progress-bar-fill"
                :style="{
                  width: `${st.totalBoxes > 0 ? (st.currentBox / st.totalBoxes) * 100 : 0}%`,
                }"
              />
            </div>
          </div>

          <!-- 受阻原因提示（如有） -->
          <div v-if="st.status === 'Blocked'" class="st-blocked-tip">
            <span class="tip-icon" aria-hidden="true">⚠</span>
            <span class="tip-text">{{ st.blockedReason || '工区安全闭锁已触发，机械手避让暂停' }}</span>
          </div>

          <!-- 人工维护操作按键 (严格 30px 致密标尺，双列自适应) -->
          <div class="st-actions-row">
            <button
              type="button"
              class="st-action-btn st-action-btn--confirm"
              :class="{ 'st-action-btn--highlight': st.status === 'Clearing' }"
              :disabled="disabled || st.status === 'Blocked' || st.status !== 'Clearing'"
              title="仅在清托中确认现场旧托盘已移走并完成清线"
              @click="handleConfirmSignal(st)"
            >
              确认旧托盘已移走
            </button>
            <button
              type="button"
              class="st-action-btn st-action-btn--clear"
              :disabled="disabled || st.status === 'Blocked'"
              title="人工清空该工位垛位计数，弹出二次确认框"
              @click="requestClear(st)"
            >
              人工清托
            </button>
          </div>
        </div>
      </div>
    </div>

    <!-- 人工清托二次确认模态弹窗 -->
    <div
      v-if="clearingStation"
      class="clear-modal-overlay"
      role="dialog"
      aria-modal="true"
      aria-labelledby="clear-dialog-title"
    >
      <div class="clear-modal-box">
        <header class="clear-modal-head">
          <span class="warn-icon" aria-hidden="true">⚠</span>
          <h4 id="clear-dialog-title">人工清托二次确认</h4>
        </header>
        <div class="clear-modal-body">
          <p>
            您即将对工位 <b class="mono highlight">{{ clearingStation.stationId }}</b> 执行人工清托指令！
          </p>
          <p class="clear-consequence">
            此操作将向系统下发换托请求，将工位切换为<b>“清托中”</b>状态并通知叉车离场换盘。
            请确认现场安全光栅已复位！
          </p>
        </div>
        <footer class="clear-modal-foot">
          <IndustrialButton type="button" variant="default" @click="cancelClear"> 取消操作 </IndustrialButton>
          <IndustrialButton type="button" variant="danger" @click="confirmClear">
            确认清托重置
          </IndustrialButton>
        </footer>
      </div>
    </div>
  </div>
</template>

<style scoped>
.pallet-station-panel {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
}

.station-panel-card {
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
  flex-wrap: wrap;
  gap: 12px;
  padding-bottom: 10px;
  border-bottom: 1px solid var(--dps-border);
}

.card-head-title {
  display: flex;
  align-items: center;
  gap: 8px;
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

.card-head-title h3 {
  margin: 0;
  font-size: 14px;
  font-weight: 700;
  color: var(--dps-text);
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
  padding: 0 10px;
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
}

/* 20 工位自适应网格 */
.stations-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(260px, 1fr));
  gap: 12px;
  width: 100%;
  box-sizing: border-box;
}

.station-card {
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  padding: 12px;
  display: flex;
  flex-direction: column;
  gap: 10px;
  box-sizing: border-box;
  min-width: 0;
  transition: border-color 120ms ease;
}

.station-card--active {
  border-left: 4px solid var(--dps-primary);
}

.station-card--full {
  border-left: 4px solid var(--dps-success);
}

.station-card--clearing {
  border-left: 4px solid var(--dps-warning);
}

.station-card--blocked {
  border-left: 4px solid var(--dps-danger);
  opacity: 0.85;
}

.station-card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.st-id-group {
  display: flex;
  align-items: baseline;
  gap: 6px;
}

.st-id {
  font-size: 15px;
  font-weight: 800;
  color: var(--dps-text);
}

.st-pallet-code {
  font-size: 11px;
  color: var(--dps-muted);
}

.st-status-badge {
  font-size: 11px;
  font-weight: 700;
  padding: 2px 6px;
  border-radius: 3px;
  background: var(--dps-surface-3);
  color: var(--dps-muted);
}

.st-status-badge--active {
  background: color-mix(in srgb, var(--dps-primary) 14%, var(--dps-surface));
  color: var(--dps-primary-strong, var(--dps-primary));
}

.st-status-badge--full {
  background: color-mix(in srgb, var(--dps-success) 14%, var(--dps-surface));
  color: var(--dps-success);
}

.st-status-badge--clearing {
  background: color-mix(in srgb, var(--dps-warning) 14%, var(--dps-surface));
  color: var(--dps-warning);
}

.st-status-badge--blocked {
  background: color-mix(in srgb, var(--dps-danger) 14%, var(--dps-surface));
  color: var(--dps-danger);
}

.st-indicators-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.sensor-chip {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  font-size: 11px;
  color: var(--dps-muted);
}

.sensor-chip--ok {
  color: var(--dps-text);
  font-weight: 600;
}

.sensor-dot {
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: var(--dps-border-strong);
}

.sensor-chip--ok .sensor-dot {
  background: var(--dps-success);
  box-shadow: 0 0 6px var(--dps-success);
}

.sensor-chip--missing {
  color: var(--dps-warning);
  font-weight: 600;
}

.sensor-chip--missing .sensor-dot {
  background: var(--dps-warning);
}

.signal-lamps-group {
  display: flex;
  align-items: center;
  gap: 5px;
}

.lamp {
  width: 9px;
  height: 9px;
  border-radius: 50%;
  background: var(--dps-surface-3);
  border: 1px solid var(--dps-border-strong);
}

.lamp--green.lamp--on {
  background: var(--dps-success);
  box-shadow: 0 0 6px var(--dps-success);
}

.lamp--red.lamp--on {
  background: var(--dps-danger);
  box-shadow: 0 0 6px var(--dps-danger);
}

.lamp--buzzer.lamp--on {
  background: var(--dps-warning);
  box-shadow: 0 0 6px var(--dps-warning);
}

.lamp--button.lamp--on {
  background: var(--dps-info);
  box-shadow: 0 0 6px var(--dps-info);
}

.st-progress-box {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.st-progress-labels {
  display: flex;
  justify-content: space-between;
  font-size: 11px;
  color: var(--dps-muted);
}

.progress-bar-track {
  height: 6px;
  background: var(--dps-surface-3);
  border-radius: 3px;
  overflow: hidden;
}

.progress-bar-fill {
  height: 100%;
  background: var(--dps-primary);
  border-radius: 3px;
  transition: width 200ms ease;
}

.station-card--full .progress-bar-fill {
  background: var(--dps-success);
}

.st-blocked-tip {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 11px;
  color: var(--dps-danger);
  background: color-mix(in srgb, var(--dps-danger) 10%, var(--dps-surface));
  padding: 4px 8px;
  border-radius: 3px;
  box-sizing: border-box;
}

.tip-icon {
  font-weight: bold;
}

.tip-text {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

/* 按钮行（对齐致密标尺 30px 高度，双列均分） */
.st-actions-row {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
  margin-top: 2px;
}

.st-action-btn {
  height: 30px;
  padding: 0 6px;
  font-size: 11px;
  font-weight: 650;
  border: 1px solid var(--dps-border-strong);
  border-radius: 3px;
  background: var(--dps-surface);
  color: var(--dps-text);
  cursor: pointer;
  transition: all 120ms ease;
  white-space: nowrap;
}

.st-action-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.st-action-btn:hover:not(:disabled) {
  border-color: var(--dps-primary);
}

.st-action-btn--confirm:hover:not(:disabled) {
  background: color-mix(in srgb, var(--dps-primary) 12%, var(--dps-surface));
}

.st-action-btn--highlight {
  background: color-mix(in srgb, var(--dps-warning) 16%, var(--dps-surface));
  border-color: var(--dps-warning);
  color: var(--dps-warning);
  font-weight: 750;
}

.st-action-btn--clear:hover:not(:disabled) {
  background: color-mix(in srgb, var(--dps-danger) 12%, var(--dps-surface));
  color: var(--dps-danger);
}

/* 二次确认弹窗 */
.clear-modal-overlay {
  position: fixed;
  inset: 0;
  background: rgb(0 0 0 / 60%);
  backdrop-filter: blur(2px);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
  padding: 20px;
}

.clear-modal-box {
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 6px;
  width: 100%;
  max-width: 440px;
  box-shadow: var(--dps-shadow);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.clear-modal-head {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 14px 16px;
  background: linear-gradient(var(--dps-surface), var(--dps-surface-2));
  border-bottom: 1px solid var(--dps-border);
}

.warn-icon {
  font-size: 20px;
  color: var(--dps-danger);
}

.clear-modal-head h4 {
  margin: 0;
  font-size: 15px;
  font-weight: 750;
  color: var(--dps-text);
}

.clear-modal-body {
  padding: 16px;
  font-size: 13px;
  line-height: 1.6;
  color: var(--dps-text);
}

.clear-consequence {
  margin-top: 8px;
  color: var(--dps-muted);
  font-size: 12px;
}

.highlight {
  color: var(--dps-primary);
  font-size: 14px;
}

.clear-modal-foot {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 10px;
  padding: 12px 16px;
  background: var(--dps-surface-2);
  border-top: 1px solid var(--dps-border);
}

.mono {
  font-family: var(--dps-font-mono);
}
</style>
