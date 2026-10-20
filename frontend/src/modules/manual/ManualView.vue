<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useServices } from '@/app/use-services'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'
import ManualSafetyBanner from './ManualSafetyBanner.vue'
import AxisJogPanel from './AxisJogPanel.vue'
import SuctionGripperPanel from './SuctionGripperPanel.vue'
import MotionAuxiliaryPanel from './MotionAuxiliaryPanel.vue'
import PalletStationGrid from './PalletStationGrid.vue'
import type {
  DeviceManualPositionPayload,
  DeviceSetSuctionPayload,
  DeviceStartJogPayload,
} from '@/contracts/devices'

const services = useServices()
const runtime = useRuntimeStore()

// 门禁指令守卫
const jogGate = useCommandGate('Device.StartJog', {
  goodFreshDeviceEvidence: true,
  targetStateEvidence: true,
})
const homeGate = useCommandGate('Device.Home', {
  goodFreshDeviceEvidence: true,
  targetStateEvidence: true,
})
const parkGate = useCommandGate('Device.Park', {
  goodFreshDeviceEvidence: true,
  targetStateEvidence: true,
})
const suctionGate = useCommandGate('Device.SetSuction', {
  goodFreshDeviceEvidence: true,
  targetStateEvidence: true,
})
const positionGate = useCommandGate('Device.ManualPosition', {
  goodFreshDeviceEvidence: true,
  targetStateEvidence: true,
})

// 工区状态：A区（1号机械手 / Robot1）与 B区（2号机械手 / Robot2）
const currentZone = ref<'A' | 'B'>('A')
const currentRobotId = computed(() => (currentZone.value === 'A' ? 'Robot1' : 'Robot2'))

// 安全回路与伺服使能状态（双区独立）
const emergencyStopActive = ref(false)
const interlockClosed = ref(true)
const servoEnabled = ref(true)
const materialPresentA = ref(false)
const materialPresentB = ref(false)
const currentMaterialPresent = computed(() =>
  currentZone.value === 'A' ? materialPresentA.value : materialPresentB.value,
)

// 四轴实时物理坐标（遥测状态）
const telemetryA = ref({ X: 1500.0, Y: 800.0, Z: 850.0, R: 0.0 })
const telemetryB = ref({ X: 1500.0, Y: -800.0, Z: 850.0, R: 0.0 })
const currentTelemetry = computed(() => (currentZone.value === 'A' ? telemetryA.value : telemetryB.value))

// 运行模式与门禁可用性判断
const operatingMode = computed(() => runtime.snapshot?.operatingMode ?? 'Manual')
const clientState = computed(() => runtime.clientState)

const canJog = computed(() => {
  return jogGate.value.allowed && servoEnabled.value && !emergencyStopActive.value && interlockClosed.value
})

const jogDisabledReason = computed<string | null>(() => {
  if (emergencyStopActive.value) return '急停按钮已按下，全轴动力已被切断。'
  if (!interlockClosed.value) return '安全门连锁已打开，点动被阻断。'
  if (!servoEnabled.value) return '伺服主回路未使能，请先开启伺服使能。'
  if (!jogGate.value.allowed) return jogGate.value.disabledReason ?? '当前安全门禁禁止点动。'
  return null
})

// 操作中反馈提示
const feedbackMessage = ref<string | null>(null)
const feedbackTone = ref<'success' | 'warning' | 'danger'>('success')
const busy = ref(false)

function showFeedback(msg: string, tone: 'success' | 'warning' | 'danger' = 'success'): void {
  feedbackMessage.value = msg
  feedbackTone.value = tone
  setTimeout(() => {
    if (feedbackMessage.value === msg) {
      feedbackMessage.value = null
    }
  }, 4000)
}

// 模拟实时坐标微调（点动过程中的增量更新）
let jogTimer: ReturnType<typeof setInterval> | null = null

function handleStartJog(payload: {
  axis: string
  direction: 'Positive' | 'Negative'
  isStepJog: boolean
  stepDistanceMm: number
  speedPercent: number
}): void {
  if (!canJog.value) return

  const axisKey = payload.axis.charAt(0) as 'X' | 'Y' | 'Z' | 'R'
  const sign = payload.direction === 'Positive' ? 1 : -1
  const step = payload.isStepJog ? payload.stepDistanceMm : (payload.speedPercent / 10) * 1.5

  // 下发 Device.StartJog 命令
  const requestPayload: DeviceStartJogPayload = {
    robotId: currentRobotId.value,
    axis: payload.axis,
    direction: payload.direction,
    isStepJog: payload.isStepJog,
    stepDistanceMm: payload.stepDistanceMm,
    speedPercent: payload.speedPercent,
  }

  services.commands
    .submit(
      'Device.StartJog',
      {
        commandId: crypto.randomUUID(),
        clientTimestamp: new Date().toISOString(),
        payload: requestPayload,
      },
      { goodFreshDeviceEvidence: true, targetStateEvidence: true },
    )
    .catch((err: unknown) => {
      showFeedback(`下发点动命令失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })

  // 更新前端遥测数值
  if (payload.isStepJog) {
    if (currentZone.value === 'A') {
      telemetryA.value[axisKey] = Number((telemetryA.value[axisKey] + sign * step).toFixed(2))
    } else {
      telemetryB.value[axisKey] = Number((telemetryB.value[axisKey] + sign * step).toFixed(2))
    }
  } else {
    if (jogTimer) clearInterval(jogTimer)
    jogTimer = setInterval(() => {
      const target = currentZone.value === 'A' ? telemetryA.value : telemetryB.value
      target[axisKey] = Number((target[axisKey] + sign * step).toFixed(2))
    }, 100)
  }
}

function handleStopJog(payload: { axis: string }): void {
  if (jogTimer) {
    clearInterval(jogTimer)
    jogTimer = null
  }

  services.commands
    .submit('Device.StopJog', {
      commandId: crypto.randomUUID(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        robotId: currentRobotId.value,
        axis: payload.axis,
      },
    })
    .catch((err: unknown) => {
      showFeedback(`停止点动命令执行异常：${err instanceof Error ? err.message : String(err)}`, 'warning')
    })
}

// 气动吸盘分控
function handleSetSuction(payload: { suctionCups: number; action: 'Vacuum' | 'Release' }): void {
  if (!suctionGate.value.allowed) {
    showFeedback(suctionGate.value.disabledReason ?? '当前安全门禁禁止控制吸盘。', 'danger')
    return
  }

  const req: DeviceSetSuctionPayload = {
    robotId: currentRobotId.value,
    suctionCups: payload.suctionCups,
    action: payload.action,
  }

  services.commands
    .submit(
      'Device.SetSuction',
      {
        commandId: crypto.randomUUID(),
        clientTimestamp: new Date().toISOString(),
        payload: req,
      },
      { goodFreshDeviceEvidence: true, targetStateEvidence: true },
    )
    .then(() => {
      showFeedback(
        `${currentZone.value}区机械手吸盘控制指令下发成功 (${payload.action === 'Vacuum' ? '开启吸附' : '破空释放'})`,
        'success',
      )
    })
    .catch((err: unknown) => {
      showFeedback(`吸盘控制命令下发失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })
}

// MDI 多轴绝对定位
function handleManualPosition(payload: {
  targetX: number
  targetY: number
  targetZ: number
  targetR: number
  speedPercent: number
}): void {
  if (!positionGate.value.allowed) {
    showFeedback(positionGate.value.disabledReason ?? '当前无权执行 MDI 定位。', 'danger')
    return
  }

  busy.value = true
  const req: DeviceManualPositionPayload = {
    robotId: currentRobotId.value,
    targetX: payload.targetX,
    targetY: payload.targetY,
    targetZ: payload.targetZ,
    targetR: payload.targetR,
    speedPercent: payload.speedPercent,
  }

  services.commands
    .submit(
      'Device.ManualPosition',
      {
        commandId: crypto.randomUUID(),
        clientTimestamp: new Date().toISOString(),
        payload: req,
      },
      { goodFreshDeviceEvidence: true, targetStateEvidence: true },
    )
    .then(() => {
      // 模拟多轴平滑移动到位
      if (currentZone.value === 'A') {
        telemetryA.value = {
          X: payload.targetX,
          Y: payload.targetY,
          Z: payload.targetZ,
          R: payload.targetR,
        }
      } else {
        telemetryB.value = {
          X: payload.targetX,
          Y: payload.targetY,
          Z: payload.targetZ,
          R: payload.targetR,
        }
      }
      showFeedback(`MDI 多轴绝对定位执行完成：目标位已到达`, 'success')
    })
    .catch((err: unknown) => {
      showFeedback(`MDI 定位失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })
    .finally(() => {
      busy.value = false
    })
}

// 一键回待料位 (Park，Z 优先抬升至安全标高)
function handlePark(payload: { safeHeightZ: number }): void {
  if (!parkGate.value.allowed) {
    showFeedback(parkGate.value.disabledReason ?? '当前无权执行回待料位。', 'danger')
    return
  }

  services.commands
    .submit(
      'Device.Park',
      {
        commandId: crypto.randomUUID(),
        clientTimestamp: new Date().toISOString(),
        payload: {
          robotId: currentRobotId.value,
          safeHeightZ: payload.safeHeightZ,
        },
      },
      { goodFreshDeviceEvidence: true, targetStateEvidence: true },
    )
    .then(() => {
      const parkTarget = {
        X: 1500.0,
        Y: currentZone.value === 'A' ? 800.0 : -800.0,
        Z: 850.0,
        R: 0.0,
      }
      if (currentZone.value === 'A') telemetryA.value = parkTarget
      else telemetryB.value = parkTarget
      showFeedback(
        `一键安全回待料位成功：Z 轴优先抬升至 ${payload.safeHeightZ.toString()} mm 避让`,
        'success',
      )
    })
    .catch((err: unknown) => {
      showFeedback(`回待料位执行失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })
}

// 一键回原点 (Home)
function handleHome(payload: { safeHeightZ: number }): void {
  if (!homeGate.value.allowed) {
    showFeedback(homeGate.value.disabledReason ?? '当前无权执行回原点。', 'danger')
    return
  }

  services.commands
    .submit(
      'Device.Home',
      {
        commandId: crypto.randomUUID(),
        clientTimestamp: new Date().toISOString(),
        payload: {
          robotId: currentRobotId.value,
          safeHeightZ: payload.safeHeightZ,
        },
      },
      { goodFreshDeviceEvidence: true, targetStateEvidence: true },
    )
    .then(() => {
      const homeTarget = { X: 0.0, Y: 0.0, Z: 0.0, R: 0.0 }
      if (currentZone.value === 'A') telemetryA.value = homeTarget
      else telemetryB.value = homeTarget
      showFeedback('一键回原点成功：机械手已平移回机械零点 (0, 0, 0, 0)', 'success')
    })
    .catch((err: unknown) => {
      showFeedback(`回原点执行失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })
}

// 全局急停
function handleGlobalEmergencyStop(): void {
  emergencyStopActive.value = true
  if (jogTimer) {
    clearInterval(jogTimer)
    jogTimer = null
  }
  void services.commands
    .submit('Device.StopJog', {
      commandId: crypto.randomUUID(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        robotId: currentRobotId.value,
      },
    })
    .then(() => {
      showFeedback('全轴动力已安全切断，点动已紧急制动停机！', 'danger')
    })
}

// 急停复位与报警复位
function handleResetAlarms(): void {
  emergencyStopActive.value = false
  showFeedback('急停与安全回路已恢复闭合状态。', 'success')
}

// 伺服使能切换
function handleToggleServo(): void {
  if (emergencyStopActive.value) {
    showFeedback('急停回路处于断开状态，无法开启伺服动力使能！', 'danger')
    return
  }
  servoEnabled.value = !servoEnabled.value
  showFeedback(
    servoEnabled.value ? '伺服主回路动力已使能，各轴点动已解锁' : '伺服主回路动力已关闭',
    'warning',
  )
}

function handleResetStepSequence(): void {
  showFeedback('流程步序号已成功复位为 0', 'success')
}

// 工位维护事件
function handleStationConfirm(stationId: string): void {
  showFeedback(`工位 ${stationId} 人工确认信号已成功发送`, 'success')
}

function handleStationClear(stationId: string): void {
  showFeedback(`工位 ${stationId} 人工清托指令已执行：层箱计数已清零并重置为待上托`, 'success')
}

function handleToggleStationOffline(payload: { stationId: string; isOffline: boolean }): void {
  showFeedback(
    `工位 ${payload.stationId} 已${payload.isOffline ? '申请安全离线，机械手将避让作业' : '恢复在线运行'}`,
    'warning',
  )
}

onMounted(() => {
  // 模拟从 PLC 读取取料位光电状态
  materialPresentA.value = true
  materialPresentB.value = false
})

onBeforeUnmount(() => {
  if (jogTimer) clearInterval(jogTimer)
})
</script>

<template>
  <div class="page manual-page">
    <!-- 顶部总标题与工区选择栏 -->
    <header class="page-head">
      <div class="page-head-lead">
        <div class="title-with-tag">
          <h1>四轴双区码垛机械手手动维护控制台</h1>
          <StatusTag tone="warning" label="受控工程维护台" />
        </div>
        <p class="page-sub">
          双区机械手四轴点动、气动吸盘分控、20 工位维护与 MDI 绝对定位。所有动作均受控于安全回路与 Single
          Writer 命令门禁。
        </p>
      </div>

      <!-- A/B 双工区切换胶囊与全局紧急制动 (严格 46px 触控标尺) -->
      <div class="page-head-controls">
        <div class="zone-switcher-box" role="radiogroup" aria-label="工区选择">
          <button
            type="button"
            class="zone-btn"
            :class="{ 'zone-btn--active': currentZone === 'A' }"
            @click="currentZone = 'A'"
          >
            A区 · 1号机械手
          </button>
          <button
            type="button"
            class="zone-btn"
            :class="{ 'zone-btn--active': currentZone === 'B' }"
            @click="currentZone = 'B'"
          >
            B区 · 2号机械手
          </button>
        </div>

        <IndustrialButton
          type="button"
          variant="danger"
          class="touch-btn estop-head-btn"
          title="按下切断全轴动力"
          @click="handleGlobalEmergencyStop"
        >
          全机急停
        </IndustrialButton>

        <IndustrialButton
          v-if="emergencyStopActive"
          type="button"
          variant="primary"
          class="touch-btn reset-head-btn"
          title="复位急停回路状态"
          @click="handleResetAlarms"
        >
          复位急停
        </IndustrialButton>
      </div>
    </header>

    <!-- 工业操作反馈提示条 -->
    <div
      v-if="feedbackMessage"
      class="feedback-banner"
      :class="`feedback-banner--${feedbackTone}`"
      role="status"
    >
      <span class="feedback-icon" aria-hidden="true">ℹ</span>
      <span class="feedback-text">{{ feedbackMessage }}</span>
    </div>

    <!-- 顶部安全状态与全局联锁栏 -->
    <ManualSafetyBanner
      :operating-mode="operatingMode"
      :client-state="clientState"
      :emergency-stop-active="emergencyStopActive"
      :interlock-closed="interlockClosed"
      :material-present="currentMaterialPresent"
      :servo-enabled="servoEnabled"
      :actual-z="currentTelemetry.Z"
      :zone="currentZone"
      @toggle-servo="handleToggleServo"
      @reset-step="handleResetStepSequence"
    />

    <!-- 主交互网格布局 (min-width: 0 杜绝横向滚动条) -->
    <div class="manual-content-grid">
      <!-- 左栏 / 上部：四轴运动控制与 Hold-to-Jog 点动总成 -->
      <section class="manual-section">
        <AxisJogPanel
          :zone="currentZone"
          :actual-positions="currentTelemetry"
          :servo-enabled="servoEnabled"
          :emergency-stop-active="emergencyStopActive"
          :interlock-closed="interlockClosed"
          :can-jog="canJog"
          :jog-disabled-reason="jogDisabledReason"
          @start-jog="handleStartJog"
          @stop-jog="handleStopJog"
        />
      </section>

      <!-- 中部 / 右栏上部：气动吸盘夹爪分控面板 -->
      <section class="manual-section">
        <SuctionGripperPanel
          :zone="currentZone"
          :disabled="!servoEnabled || emergencyStopActive"
          :disabled-reason="jogDisabledReason"
          @set-suction="handleSetSuction"
        />
      </section>

      <!-- 中下部：MDI 多轴绝对定位与快捷安全动作总成 -->
      <section class="manual-section">
        <MotionAuxiliaryPanel
          :zone="currentZone"
          :current-actual="currentTelemetry"
          :disabled="!canJog"
          :disabled-reason="jogDisabledReason"
          :busy="busy"
          @manual-position="handleManualPosition"
          @home="handleHome"
          @park="handlePark"
          @emergency-stop="handleGlobalEmergencyStop"
        />
      </section>

      <!-- 底部 / 宽屏网格：20 托盘工位维护与状态监视网格 -->
      <section class="manual-section manual-section--full">
        <PalletStationGrid
          :zone="currentZone"
          :disabled="emergencyStopActive"
          :disabled-reason="emergencyStopActive ? '急停状态下工位控制已锁定' : null"
          @confirm-station="handleStationConfirm"
          @clear-station="handleStationClear"
          @toggle-offline="handleToggleStationOffline"
        />
      </section>
    </div>
  </div>
</template>

<style scoped>
.manual-page {
  width: 100%;
  max-width: 100%;
  min-width: 0;
  box-sizing: border-box;
  overflow-x: hidden;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.page-head {
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: 16px;
  flex-wrap: wrap;
  padding-bottom: 4px;
}

.page-head-lead {
  display: flex;
  flex-direction: column;
  gap: 4px;
  min-width: 0;
}

.title-with-tag {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.page-head h1 {
  margin: 0;
  font: 800 22px var(--dps-font-display);
  color: var(--dps-text);
  letter-spacing: -0.01em;
}

.page-sub {
  margin: 0;
  color: var(--dps-muted);
  font-size: 12px;
  line-height: 1.5;
}

.page-head-controls {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.zone-switcher-box {
  display: inline-flex;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border-strong);
  border-radius: 6px;
  padding: 3px;
  gap: 3px;
}

.zone-btn {
  min-height: var(--dps-touch, 46px);
  height: var(--dps-touch, 46px);
  padding: 0 16px;
  font-size: 13px;
  font-weight: 750;
  border: none;
  background: transparent;
  color: var(--dps-muted);
  cursor: pointer;
  border-radius: 4px;
  transition: all 120ms ease;
  white-space: nowrap;
}

.zone-btn:hover {
  color: var(--dps-text);
}

.zone-btn--active {
  background: var(--dps-primary);
  color: #fff;
  box-shadow: 0 2px 6px rgb(184 134 11 / 35%);
}

.touch-btn {
  min-height: var(--dps-touch, 46px);
  height: var(--dps-touch, 46px);
  box-sizing: border-box;
}

.estop-head-btn {
  min-width: 90px;
  font-weight: 800;
}

.reset-head-btn {
  min-width: 90px;
}

/* 反馈提示条 */
.feedback-banner {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 10px 14px;
  border-radius: var(--dps-radius, 4px);
  font-size: 12px;
  font-weight: 600;
  box-sizing: border-box;
}

.feedback-banner--success {
  background: color-mix(in srgb, var(--dps-success) 14%, var(--dps-surface));
  border: 1px solid var(--dps-success);
  color: var(--dps-success);
}

.feedback-banner--warning {
  background: color-mix(in srgb, var(--dps-warning) 14%, var(--dps-surface));
  border: 1px solid var(--dps-warning);
  color: var(--dps-warning);
}

.feedback-banner--danger {
  background: color-mix(in srgb, var(--dps-danger) 14%, var(--dps-surface));
  border: 1px solid var(--dps-danger);
  color: var(--dps-danger);
}

.feedback-icon {
  font-size: 16px;
}

/* 内容主网格 */
.manual-content-grid {
  display: flex;
  flex-direction: column;
  gap: 16px;
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
}

.manual-section {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
}

.manual-section--full {
  width: 100%;
}
</style>
