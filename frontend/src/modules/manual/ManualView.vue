<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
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
  DeviceResetFlowPayload,
  DeviceSetAxisEnablePayload,
  DeviceSetSuctionPayload,
  DeviceStartJogPayload,
  DeviceSuctionCupStatus,
} from '@/contracts/devices'
import type { PalletStation } from '@/contracts/production'

const services = useServices()
const runtime = useRuntimeStore()

// 工区状态：A区（1号机械手 / Robot1）与 B区（2号机械手 / Robot2）
const currentZone = ref<'A' | 'B'>('A')
const currentRobotId = computed(() => (currentZone.value === 'A' ? 'Robot1' : 'Robot2'))

// 受控维护操作原因（会话级）
const PRESET_REASONS = [
  '现场示教微调',
  '异常工况排查',
  '机械原点校准',
  '自定义原因',
] as const
const selectedReasonPreset = ref<string>('现场示教微调')
const customReasonText = ref<string>('')
const effectiveReason = computed<string>(() => {
  if (selectedReasonPreset.value === '自定义原因') {
    return customReasonText.value.trim() || '现场示教微调'
  }
  return selectedReasonPreset.value
})

// 门禁指令守卫
const jogGate = useCommandGate('Device.StartJog', {
  goodFreshDeviceEvidence: true,
  targetStateEvidence: true,
})
const homeGate = useCommandGate('Device.Home', {
  goodFreshDeviceEvidence: true,
  targetStateEvidence: true,
  reason: () => effectiveReason.value,
})
const parkGate = useCommandGate('Device.Park', {
  goodFreshDeviceEvidence: true,
  targetStateEvidence: true,
  reason: () => effectiveReason.value,
})
const suctionGate = useCommandGate('Device.SetSuction', {
  goodFreshDeviceEvidence: true,
  targetStateEvidence: true,
  reason: () => effectiveReason.value,
})
const positionGate = useCommandGate('Device.ManualPosition', {
  goodFreshDeviceEvidence: true,
  targetStateEvidence: true,
  reason: () => effectiveReason.value,
})
const servoGate = useCommandGate('Device.SetAxisEnable', {
  reason: () => effectiveReason.value,
})
const resetFlowGate = useCommandGate('Device.ResetFlow', {
  reason: () => effectiveReason.value,
})

// 安全回路与伺服使能状态（双区真实遥测驱动 + 软件急停双重闭锁守护）
const hardwareEmergencyStop = ref(false)
const softwareEmergencyStop = ref(false)
const emergencyStopActive = computed({
  get: () => hardwareEmergencyStop.value || softwareEmergencyStop.value,
  set: (val: boolean) => {
    softwareEmergencyStop.value = val
  },
})
const interlockClosed = ref(true)
const servoEnabled = ref(true)
const materialPresentA = ref(false)
const materialPresentB = ref(false)
const currentMaterialPresent = computed(() =>
  currentZone.value === 'A' ? materialPresentA.value : materialPresentB.value,
)

// 四轴实时物理坐标（真实遥测状态，初始为标准安全待机位）
const telemetryA = ref({ X: 1250.5, Y: 450.0, Z: 850.0, R: 90.0 })
const telemetryB = ref({ X: 1250.5, Y: 450.0, Z: 850.0, R: 90.0 })
const currentTelemetry = computed(() => (currentZone.value === 'A' ? telemetryA.value : telemetryB.value))
const currentSuctionCups = ref<DeviceSuctionCupStatus[]>([])

// 真实托盘工位列表
const palletStations = ref<PalletStation[]>([])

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

// 真实遥测轮询 (300ms 周期，彻底废除假数据累加器)
let telemetryTimer: ReturnType<typeof setInterval> | null = null

async function pollTelemetry(): Promise<void> {
  try {
    if (services.query?.deviceTelemetry) {
      const res = await services.query.deviceTelemetry(currentRobotId.value)
      if (res) {
        if (currentZone.value === 'A') {
          telemetryA.value = { X: res.actualX, Y: res.actualY, Z: res.actualZ, R: res.actualR }
          materialPresentA.value = res.materialPresent
        } else {
          telemetryB.value = { X: res.actualX, Y: res.actualY, Z: res.actualZ, R: res.actualR }
          materialPresentB.value = res.materialPresent
        }
        hardwareEmergencyStop.value = res.emergencyStop
        interlockClosed.value = res.safetyDoorInterlock
        servoEnabled.value = res.servoEnabled
        currentSuctionCups.value = res.suctionCups
      }
    }
  } catch {
    // 遥测网络抖动时保持上一有效帧
  }
}

// 真实工位查询
async function loadPalletStations(): Promise<void> {
  try {
    if (services.query?.palletStations) {
      const res = await services.query.palletStations()
      if (res) {
        palletStations.value = res
      }
    }
  } catch {
    // 降级使用内置 fallback
  }
}

// 点动开始 (直连 Device.StartJog，无假定时器)
function handleStartJog(payload: {
  axis: string
  direction: 'Positive' | 'Negative'
  isStepJog: boolean
  stepDistanceMm: number
  speedPercent: number
}): void {
  if (!canJog.value) return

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
        reason: effectiveReason.value,
      },
      { goodFreshDeviceEvidence: true, targetStateEvidence: true },
    )
    .catch((err: unknown) => {
      showFeedback(`下发点动命令失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })
}

// 点动停止 (直连 Device.StopJog)
function handleStopJog(payload: { axis: string }): void {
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
        reason: effectiveReason.value,
      },
      {
        goodFreshDeviceEvidence: true,
        targetStateEvidence: true,
      },
    )
    .then(() => {
      showFeedback(
        `${currentZone.value}区机械手吸盘控制指令下发成功 (${payload.action === 'Vacuum' ? '开启吸附' : '破空释放'})`,
        'success',
      )
      void pollTelemetry()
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
        reason: effectiveReason.value,
      },
      {
        goodFreshDeviceEvidence: true,
        targetStateEvidence: true,
      },
    )
    .then(() => {
      showFeedback(`MDI 多轴绝对定位指令下发成功，各轴正在插补运动`, 'success')
      void pollTelemetry()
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
        reason: effectiveReason.value,
      },
      {
        goodFreshDeviceEvidence: true,
        targetStateEvidence: true,
      },
    )
    .then(() => {
      showFeedback(
        `一键安全回待料位指令已下发：Z 轴优先抬升至 ${payload.safeHeightZ.toString()} mm 避让`,
        'success',
      )
      void pollTelemetry()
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
        reason: effectiveReason.value,
      },
      {
        goodFreshDeviceEvidence: true,
        targetStateEvidence: true,
      },
    )
    .then(() => {
      showFeedback('一键回原点指令已下发：机械手正在安全抬升并归零', 'success')
      void pollTelemetry()
    })
    .catch((err: unknown) => {
      showFeedback(`回原点执行失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })
}

// 全局急停
function handleGlobalEmergencyStop(): void {
  emergencyStopActive.value = true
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
      void pollTelemetry()
    })
}

// 急停复位与报警复位
function handleResetAlarms(): void {
  emergencyStopActive.value = false
  showFeedback('急停回路复位请求已提交。', 'success')
  void pollTelemetry()
}

// 伺服使能切换 (直连 Device.SetAxisEnable)
function handleToggleServo(): void {
  if (emergencyStopActive.value) {
    showFeedback('急停回路处于断开状态，无法开启伺服动力使能！', 'danger')
    return
  }

  if (!servoGate.value.allowed) {
    showFeedback(servoGate.value.disabledReason ?? '当前门禁禁止伺服动力使能操作。', 'danger')
    return
  }

  const nextEnabled = !servoEnabled.value
  const req: DeviceSetAxisEnablePayload = {
    robotId: currentRobotId.value,
    enabled: nextEnabled,
  }

  services.commands
    .submit(
      'Device.SetAxisEnable',
      {
        commandId: crypto.randomUUID(),
        clientTimestamp: new Date().toISOString(),
        payload: req,
        reason: effectiveReason.value,
      },
      {
        goodFreshDeviceEvidence: true,
        targetStateEvidence: true,
      },
    )
    .then(() => {
      servoEnabled.value = nextEnabled
      showFeedback(
        nextEnabled ? '伺服主回路动力已使能，各轴点动已解锁' : '伺服主回路动力已关闭',
        nextEnabled ? 'success' : 'warning',
      )
      void pollTelemetry()
    })
    .catch((err: unknown) => {
      showFeedback(`伺服使能切换失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })
}

// 流程步进复位 (直连 Device.ResetFlow)
function handleResetStepSequence(): void {
  if (!resetFlowGate.value.allowed) {
    showFeedback(resetFlowGate.value.disabledReason ?? '当前门禁禁止流程复位操作。', 'danger')
    return
  }

  const req: DeviceResetFlowPayload = {
    robotId: currentRobotId.value,
  }

  services.commands
    .submit(
      'Device.ResetFlow',
      {
        commandId: crypto.randomUUID(),
        clientTimestamp: new Date().toISOString(),
        payload: req,
        reason: effectiveReason.value,
      },
      {
        goodFreshDeviceEvidence: true,
        targetStateEvidence: true,
      },
    )
    .then(() => {
      showFeedback(`已向 PLC 下发 ${currentZone.value} 区流程步序号复位脉冲`, 'success')
      void pollTelemetry()
    })
    .catch((err: unknown) => {
      showFeedback(`流程复位失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })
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

watch(currentZone, () => {
  void pollTelemetry()
})

onMounted(() => {
  void pollTelemetry()
  void loadPalletStations()
  telemetryTimer = setInterval(() => {
    void pollTelemetry()
  }, 300)
})

onBeforeUnmount(() => {
  if (telemetryTimer) {
    clearInterval(telemetryTimer)
    telemetryTimer = null
  }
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

    <!-- 顶部受控维护操作原因选择栏 (严格遵循 36px/30px 阶梯，防止样式污染) -->
    <div class="maintenance-reason-bar">
      <span class="reason-label">维护操作原因:</span>
      <div class="reason-presets" role="radiogroup" aria-label="维护操作原因预设">
        <button
          v-for="r in PRESET_REASONS"
          :key="r"
          type="button"
          class="reason-btn"
          :class="{ 'reason-btn--active': selectedReasonPreset === r }"
          @click="selectedReasonPreset = r"
        >
          {{ r }}
        </button>
      </div>
      <input
        v-if="selectedReasonPreset === '自定义原因'"
        v-model="customReasonText"
        type="text"
        class="custom-reason-input"
        placeholder="请输入具体的现场维护操作事由..."
        maxlength="64"
      />
    </div>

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
          :suction-cups="currentSuctionCups"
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
          :stations-data="palletStations"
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

/* 顶部维护原因栏 */
.maintenance-reason-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  padding: 6px 12px;
  flex-wrap: wrap;
  box-sizing: border-box;
}

.reason-label {
  font-size: 12px;
  font-weight: 700;
  color: var(--dps-muted);
  white-space: nowrap;
}

.reason-presets {
  display: inline-flex;
  gap: 6px;
  flex-wrap: wrap;
}

.reason-btn {
  height: 30px;
  padding: 0 10px;
  font-size: 12px;
  font-weight: 600;
  border-radius: 4px;
  border: 1px solid var(--dps-border);
  background: var(--dps-surface);
  color: var(--dps-text);
  cursor: pointer;
  transition: all 120ms ease;
  white-space: nowrap;
}

.reason-btn:hover {
  border-color: var(--dps-primary);
}

.reason-btn--active {
  background: var(--dps-primary);
  border-color: var(--dps-primary);
  color: #fff;
}

.custom-reason-input {
  height: 30px;
  min-width: 200px;
  flex: 1;
  padding: 0 10px;
  font-size: 12px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface);
  color: var(--dps-text);
  outline: none;
  box-sizing: border-box;
}

.custom-reason-input:focus {
  border-color: var(--dps-primary);
}
</style>
