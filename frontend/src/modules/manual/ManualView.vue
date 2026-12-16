<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { computed, inject, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { routeLocationKey } from 'vue-router'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import { useServices } from '@/app/use-services'
import { useToast } from '@/app/use-toast'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { submitAndReconcile } from '@/utils/command-reconcile'
import type { CalibrationSavePayload } from '@/contracts/calibration'
import ManualSafetyBanner from './ManualSafetyBanner.vue'
import AxisJogPanel, { type AxisSoftLimits } from './AxisJogPanel.vue'
import SuctionGripperPanel from './SuctionGripperPanel.vue'
import MotionAuxiliaryPanel from './MotionAuxiliaryPanel.vue'
import PalletStationGrid from './PalletStationGrid.vue'
import ManualIoPanel from './ManualIoPanel.vue'
import ManualParamTaskPanel from './ManualParamTaskPanel.vue'
import ManualPointsExplorer from './ManualPointsExplorer.vue'
import type {
  DeviceCalibratePayload,
  DeviceWritePointPayload,
  DeviceManualPositionPayload,
  DeviceResetFlowPayload,
  DeviceSetAxisEnablePayload,
  DeviceSetSuctionPayload,
  DeviceStartJogPayload,
  DeviceSuctionCupStatus,
} from '@/contracts/devices'
import type {
  PalletConfirmClearedPayload,
  PalletRequestClearPayload,
  PalletStation,
} from '@/contracts/production'

const services = useServices()
const runtime = useRuntimeStore()
const session = useSessionStore()
const route = inject(routeLocationKey, null)

// 超级管理员豁免判定（PLC 工程师与研发人员专用免阻断特权）
const isSuperAdmin = computed(() => {
  const user = session.user
  if (!user) return false
  const roleMatch = user.roles.some((r) => {
    const role = r.toLowerCase()
    return role === 'superadmin' || role === 'superadministrator'
  })
  const userMatch = user.userName.toLowerCase() === 'superadmin' || user.userName.toLowerCase() === 'root'
  return roleMatch || userMatch
})

// 高风险操作二次确认与管理员密码提权对话框总成
const highRiskDialog = ref<{
  open: boolean
  title: string
  target: string
  currentState: string
  impact: string
  requiresReauth: boolean
  defaultReason: string
  error: string | null
  busy: boolean
  action: ((reason: string) => Promise<void>) | null
}>({
  open: false,
  title: '',
  target: '',
  currentState: '',
  impact: '',
  requiresReauth: false,
  defaultReason: '现场示教微调',
  error: null,
  busy: false,
  action: null,
})

function openHighRiskDialog(options: {
  title: string
  target: string
  currentState: string
  impact: string
  requiresReauth?: boolean
  defaultReason?: string
  action: (reason: string) => Promise<void>
}): void {
  highRiskDialog.value = {
    open: true,
    title: options.title,
    target: options.target,
    currentState: options.currentState,
    impact: options.impact,
    requiresReauth: options.requiresReauth ?? true,
    defaultReason: options.defaultReason || effectiveReason.value || '现场示教微调',
    error: null,
    busy: false,
    action: options.action,
  }
}

function closeHighRiskDialog(): void {
  highRiskDialog.value.open = false
  highRiskDialog.value.error = null
  highRiskDialog.value.busy = false
  highRiskDialog.value.action = null
}

async function onHighRiskConfirm(confirmedReason: string): Promise<void> {
  if (!highRiskDialog.value.action) {
    closeHighRiskDialog()
    return
  }
  highRiskDialog.value.busy = true
  highRiskDialog.value.error = null
  try {
    await highRiskDialog.value.action(confirmedReason)
    closeHighRiskDialog()
  } catch (err: unknown) {
    highRiskDialog.value.error = err instanceof Error ? err.message : String(err)
  } finally {
    highRiskDialog.value.busy = false
  }
}

// 工区状态：A区（1号机械手 / Robot1）与 B区（2号机械手 / Robot2）
const initialQueryZone = route?.query.zone === 'B' ? 'B' : 'A'
const currentZone = ref<'A' | 'B'>(initialQueryZone)
const currentRobotId = computed(() => (currentZone.value === 'A' ? 'ROBOT-01' : 'ROBOT-02'))
const preferredStationId = ref<string | null>(
  typeof route?.query.station === 'string' && /^[AB]1(0[1-9]|10)$/i.test(route.query.station)
    ? route.query.station.toUpperCase()
    : null,
)

// 受控维护操作原因（会话级）
const PRESET_REASONS = ['现场示教微调', '异常工况排查', '机械原点校准', '自定义原因'] as const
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
const clearPalletGate = useCommandGate('Pallet.RequestClear', {
  targetStateEvidence: true,
  reason: () => effectiveReason.value,
})
const confirmClearedGate = useCommandGate('Pallet.ConfirmCleared', {
  goodFreshDeviceEvidence: true,
  targetStateEvidence: true,
  reason: () => effectiveReason.value,
})
const writePointGate = useCommandGate('Device.WritePoint', {
  goodFreshDeviceEvidence: true,
  targetStateEvidence: true,
  reason: () => effectiveReason.value,
})

const activeTab = ref<'motion' | 'io' | 'param' | 'points'>('motion')
const pointsValues = ref<Record<string, unknown>>({})
const pointsLoading = ref(false)
const lastSampledAt = ref('')

// 系统运动学安全配置缓存（顶端零位坐标系：最高点 0mm，向下移动位移为正数）
const kinematicConfigs = ref<{
  lowInterferenceThreshold: number
  safeElevation: number
  hysteresisBuffer: number
  standbyElevation: number
}>({
  lowInterferenceThreshold: 1000,
  safeElevation: 0,
  hysteresisBuffer: 20,
  standbyElevation: 0,
})

async function fetchKinematicConfigs(): Promise<void> {
  try {
    const res = await services.query.systemConfigs({ group: 'kinematics', pageSize: 50 })
    for (const item of res.items) {
      const val = Number(item.value)
      if (Number.isFinite(val) && val >= 0) {
        if (item.code === 'kinematics.z.lowInterferenceThreshold') {
          kinematicConfigs.value.lowInterferenceThreshold = val
        } else if (item.code === 'kinematics.z.safeElevation') {
          kinematicConfigs.value.safeElevation = val
        } else if (item.code === 'kinematics.z.hysteresisBuffer') {
          kinematicConfigs.value.hysteresisBuffer = val
        } else if (item.code === 'kinematics.z.standbyElevation') {
          kinematicConfigs.value.standbyElevation = val
        }
      }
    }
  } catch {
    // 网络抖动或离线时维持默认安全配置
  }
}

// 综合有效安全标高：以系统参数配置为安全底线，优先融合 PLC 现场微调待料位（靠近顶端零位）
const effectiveSafeHeightZ = computed<number>(() => {
  const plcKey = currentZone.value === 'A' ? 'Param.Z1.StandbyPosition' : 'Param.Z2.StandbyPosition'
  const plcStandby = Number(pointsValues.value[plcKey])
  const baseSafe = kinematicConfigs.value.safeElevation
  if (Number.isFinite(plcStandby) && plcStandby >= 0) {
    return Math.min(baseSafe, plcStandby)
  }
  return baseSafe
})

const effectiveLowZThreshold = computed<number>(() => kinematicConfigs.value.lowInterferenceThreshold)
const effectiveHysteresisBuffer = computed<number>(() => kinematicConfigs.value.hysteresisBuffer)

async function fetchDevicePoints(): Promise<void> {
  try {
    pointsLoading.value = true
    const res = await services.query.devicePoints(currentRobotId.value)
    const map: Record<string, unknown> = {}
    for (const pt of res.points) {
      map[pt.pointKey] = pt.currentValue
    }
    pointsValues.value = map
    lastSampledAt.value = res.sampledAtUtc
  } catch {
    // 遥测网络抖动时保留上一有效快照
  } finally {
    pointsLoading.value = false
  }
}

async function handleWritePoint(payload: {
  pointKey: string
  value: unknown
  pointName: string
}): Promise<void> {
  if (emergencyStopActive.value) {
    showFeedback('急停回路处于激活状态，安全系统已闭锁单点写入！', 'danger')
    return
  }

  // 超级管理员豁免所有门禁；普通管理员在非再认证阻断（如模式不对）时拦截
  if (
    !isSuperAdmin.value &&
    !writePointGate.value.allowed &&
    writePointGate.value.code !== 'RecentReauthenticationRequired'
  ) {
    showFeedback(writePointGate.value.disabledReason ?? '当前安全门禁禁止单点写入。', 'danger')
    return
  }

  // 若非超级管理员且近期未完成再认证，自动弹出密码提权对话框
  if (!isSuperAdmin.value && !session.hasRecentReauthentication()) {
    openHighRiskDialog({
      title: '高风险点位写入确认',
      target: `${payload.pointName} (${payload.pointKey})`,
      currentState: `待写入物理值: ${String(payload.value)}`,
      impact: '将直接向西门子 S7-1500 PLC 物理运动控制器底层寄存器写入点位，影响机械手动力学。',
      requiresReauth: true,
      defaultReason: effectiveReason.value || '现场示教微调',
      action: async (confirmedReason: string) => {
        await executeWritePoint(payload, confirmedReason)
      },
    })
    return
  }

  await executeWritePoint(payload, effectiveReason.value)
}

async function executeWritePoint(
  payload: {
    pointKey: string
    value: unknown
    pointName: string
  },
  reasonText: string,
): Promise<void> {
  const req: DeviceWritePointPayload = {
    deviceId: currentRobotId.value,
    pointKey: payload.pointKey,
    logicalKey: payload.pointKey,
    value: payload.value,
    valueText: String(payload.value),
    reason: reasonText,
  }

  try {
    await services.commands.submit(
      'Device.WritePoint',
      {
        commandId: createUuid(),
        clientTimestamp: new Date().toISOString(),
        payload: req,
        reason: reasonText,
      },
      {
        goodFreshDeviceEvidence: true,
        targetStateEvidence: true,
      },
    )
    showFeedback(
      `已成功向 PLC 写入点位 ${payload.pointName} (${payload.pointKey}) = ${String(payload.value)}`,
      'success',
    )
    await fetchDevicePoints()
  } catch (err: unknown) {
    showFeedback(
      `写入点位 ${payload.pointName} 失败：${err instanceof Error ? err.message : String(err)}`,
      'danger',
    )
    throw err
  }
}

const calibrateGate = useCommandGate('Device.Calibrate', {
  goodFreshDeviceEvidence: true,
  targetStateEvidence: true,
  reason: () => effectiveReason.value,
})

// 安全回路与伺服使能状态（双区物理分立，彻底杜绝工区切换时的遥测假象与串扰）
interface ZoneSafetyState {
  hardwareEmergencyStop: boolean
  softwareEmergencyStop: boolean
  interlockClosed: boolean
  servoEnabled: boolean
}

const safetyStateA = ref<ZoneSafetyState>({
  hardwareEmergencyStop: false,
  softwareEmergencyStop: false,
  interlockClosed: true,
  servoEnabled: true,
})

const safetyStateB = ref<ZoneSafetyState>({
  hardwareEmergencyStop: false,
  softwareEmergencyStop: false,
  interlockClosed: true,
  servoEnabled: true,
})

const currentSafety = computed(() => (currentZone.value === 'A' ? safetyStateA.value : safetyStateB.value))

const emergencyStopActive = computed({
  get: () => currentSafety.value.hardwareEmergencyStop || currentSafety.value.softwareEmergencyStop,
  set: (val: boolean) => {
    currentSafety.value.softwareEmergencyStop = val
  },
})

const servoEnabled = computed({
  get: () => currentSafety.value.servoEnabled,
  set: (val: boolean) => {
    currentSafety.value.servoEnabled = val
  },
})
const materialPresentA = ref(false)
const materialPresentB = ref(false)
const currentMaterialPresent = computed(() =>
  currentZone.value === 'A' ? materialPresentA.value : materialPresentB.value,
)

// 四轴实时物理坐标（真实遥测状态，初始为标准安全待机位）
const telemetryA = ref({ X: 1250.5, Y: 450.0, Z: 0.0, R: 90.0 })
const telemetryB = ref({ X: 1250.5, Y: 450.0, Z: 0.0, R: 90.0 })
const currentTelemetry = computed(() => (currentZone.value === 'A' ? telemetryA.value : telemetryB.value))
const suctionCupsA = ref<DeviceSuctionCupStatus[]>([])
const suctionCupsB = ref<DeviceSuctionCupStatus[]>([])
const currentSuctionCups = computed(() =>
  currentZone.value === 'A' ? suctionCupsA.value : suctionCupsB.value,
)

// 真实托盘工位列表
const palletStations = ref<PalletStation[]>([])

// 运行模式与门禁可用性判断
const operatingMode = computed(() => runtime.snapshot?.operatingMode ?? 'Manual')
const clientState = computed(() => runtime.clientState)

// 动态软限位参数（优先从 PLC 实时点位缓存 pointsValues 中提取）
const currentSoftLimits = computed<AxisSoftLimits>(() => {
  const isA = currentZone.value === 'A'
  const p = isA ? '1' : '2'

  const getNum = (key: string, fallback: number): number => {
    const val = Number(pointsValues.value[key])
    return Number.isFinite(val) ? val : fallback
  }

  return {
    X: {
      min: getNum(`Param.X${p}.NegativeSoftLimit`, 0),
      max: getNum(`Param.X${p}.PositiveSoftLimit`, 6580),
    },
    Y: {
      min: getNum(`Param.Y${p}.NegativeSoftLimit`, isA ? 0 : -3700),
      max: getNum(`Param.Y${p}.PositiveSoftLimit`, isA ? 3700 : 0),
    },
    Z: {
      min: getNum(`Param.Z${p}.NegativeSoftLimit`, 0),
      max: getNum(`Param.Z${p}.PositiveSoftLimit`, 3000),
    },
    R: {
      min: getNum(`Param.R${p}.NegativeSoftLimit`, 0),
      max: getNum(`Param.R${p}.PositiveSoftLimit`, 275),
    },
  }
})

const canJog = computed(() => {
  return jogGate.value.allowed && servoEnabled.value && !emergencyStopActive.value
})

const jogDisabledReason = computed<string | null>(() => {
  if (emergencyStopActive.value) return '急停按钮已按下，全轴动力已被切断。'
  if (!servoEnabled.value) return '伺服主回路未使能，请先开启伺服使能。'
  if (!jogGate.value.allowed) return jogGate.value.disabledReason ?? '当前安全门禁禁止点动。'
  return null
})

// 全局浮动操作反馈提示 (0 像素布局挤压，高可用自闭环)
const toast = useToast()
const busy = ref(false)

function showFeedback(msg: string, tone: 'success' | 'warning' | 'danger' = 'success'): void {
  toast.show(msg, { tone })
}

// 真实遥测轮询 (300ms 周期，彻底废除假数据累加器)
let telemetryTimer: ReturnType<typeof setInterval> | null = null
let stationTimer: ReturnType<typeof setInterval> | null = null

async function pollTelemetry(): Promise<void> {
  try {
    const res = await services.query.deviceTelemetry(currentRobotId.value)
    if (currentZone.value === 'A') {
      telemetryA.value = { X: res.actualX, Y: res.actualY, Z: res.actualZ, R: res.actualR }
      materialPresentA.value = res.materialPresent
      safetyStateA.value.hardwareEmergencyStop = res.emergencyStop
      safetyStateA.value.interlockClosed = res.safetyDoorInterlock
      safetyStateA.value.servoEnabled = res.servoEnabled
      suctionCupsA.value = res.suctionCups
    } else {
      telemetryB.value = { X: res.actualX, Y: res.actualY, Z: res.actualZ, R: res.actualR }
      materialPresentB.value = res.materialPresent
      safetyStateB.value.hardwareEmergencyStop = res.emergencyStop
      safetyStateB.value.interlockClosed = res.safetyDoorInterlock
      safetyStateB.value.servoEnabled = res.servoEnabled
      suctionCupsB.value = res.suctionCups
    }
  } catch {
    // 遥测网络抖动时保持上一有效帧
  }
}

// 真实工位查询
let stationPollInFlight = false
async function loadPalletStations(): Promise<void> {
  if (stationPollInFlight) return
  stationPollInFlight = true
  try {
    const res = await services.query.palletStations()
    palletStations.value = res
  } catch {
    // 降级使用内置 fallback
  } finally {
    stationPollInFlight = false
  }
}

// 点动异步补刀闭锁守护：记录前端点动按键按压状态与活跃轴
const isJogPressed = ref(false)
let lastRequestedJogAxis: string | null = null

// 点动开始 (直连 Device.StartJog，弱网异步补刀闭锁)
function handleStartJog(payload: {
  axis: string
  direction: 'Positive' | 'Negative'
  isStepJog: boolean
  stepDistanceMm: number
  speedPercent: number
}): void {
  if (!canJog.value) return

  isJogPressed.value = true
  lastRequestedJogAxis = payload.axis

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
        commandId: createUuid(),
        clientTimestamp: new Date().toISOString(),
        payload: requestPayload,
        reason: effectiveReason.value,
      },
      { goodFreshDeviceEvidence: true, targetStateEvidence: true },
    )
    .then(() => {
      // 弱网异步补刀防护：如果响应返回时操作员已松手，自动补发 StopJog 杜绝悬挂！
      if (!isJogPressed.value && lastRequestedJogAxis === payload.axis) {
        handleStopJog({ axis: payload.axis })
      }
    })
    .catch((err: unknown) => {
      showFeedback(`下发点动命令失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })
}

// 点动停止 (直连 Device.StopJog)
function handleStopJog(payload: { axis: string }): void {
  isJogPressed.value = false
  services.commands
    .submit('Device.StopJog', {
      commandId: createUuid(),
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

// P1-2: 点动安全租约心跳续期
function handleRenewJogLease(): void {
  if (!isJogPressed.value) return
  if (typeof services.query.renewJogLease === 'function') {
    services.query.renewJogLease(currentRobotId.value).catch((err: unknown) => {
      console.warn(`[JogLease] 租约心跳续期失败:`, err)
    })
  }
}

// 气动吸盘分控
function handleSetSuction(payload: {
  suctionCups: number
  action: 'Vacuum' | 'Release' | 'Blow' | 'Off'
}): void {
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
        commandId: createUuid(),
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
        `${currentZone.value}区机械手吸盘控制指令下发成功 (${payload.action === 'Vacuum' ? '开启吸附' : payload.action === 'Off' ? '全关空闲' : '破空释放'})`,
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
        commandId: createUuid(),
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
function handlePark(payload?: { safeHeightZ?: number }): void {
  if (!parkGate.value.allowed) {
    showFeedback(parkGate.value.disabledReason ?? '当前无权执行回待料位。', 'danger')
    return
  }

  const targetSafeZ = payload?.safeHeightZ ?? effectiveSafeHeightZ.value

  services.commands
    .submit(
      'Device.Park',
      {
        commandId: createUuid(),
        clientTimestamp: new Date().toISOString(),
        payload: {
          robotId: currentRobotId.value,
          safeHeightZ: targetSafeZ,
        },
        reason: effectiveReason.value,
      },
      {
        goodFreshDeviceEvidence: true,
        targetStateEvidence: true,
      },
    )
    .then(() => {
      showFeedback(`一键安全回待料位指令已下发：Z 轴优先抬升至 ≤${targetSafeZ.toString()} mm 避让`, 'success')
      void pollTelemetry()
    })
    .catch((err: unknown) => {
      showFeedback(`回待料位执行失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })
}

// 一键回原点 (Home)
function handleHome(payload?: { safeHeightZ?: number }): void {
  if (!homeGate.value.allowed) {
    showFeedback(homeGate.value.disabledReason ?? '当前无权执行回原点。', 'danger')
    return
  }

  const targetSafeZ = payload?.safeHeightZ ?? effectiveSafeHeightZ.value

  services.commands
    .submit(
      'Device.Home',
      {
        commandId: createUuid(),
        clientTimestamp: new Date().toISOString(),
        payload: {
          robotId: currentRobotId.value,
          safeHeightZ: targetSafeZ,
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
        `一键回原点指令已下发：机械手正在安全抬升（≤${targetSafeZ.toString()} mm）并归零`,
        'success',
      )
      void pollTelemetry()
    })
    .catch((err: unknown) => {
      showFeedback(`回原点执行失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })
}

// 受控停机（立即平稳刹停正在执行的点动或多轴定位）
function handleStopMotion(): void {
  void services.commands
    .submit('Device.StopJog', {
      commandId: createUuid(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        robotId: currentRobotId.value,
      },
      reason: effectiveReason.value,
    })
    .then(() => {
      showFeedback('已下发受控停止：点动已复位，定位已平稳刹停。', 'warning')
      void pollTelemetry()
    })
    .catch((err: unknown) => {
      showFeedback(`停止指令下发失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })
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
        commandId: createUuid(),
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
        commandId: createUuid(),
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

// 工位维护事件：真实对接 Pallet.RequestClear 与 Pallet.ConfirmCleared
function handleStationClear(stationId: string): void {
  if (!clearPalletGate.value.allowed) {
    showFeedback(clearPalletGate.value.disabledReason ?? '当前安全门禁禁止工位清托操作。', 'danger')
    return
  }

  const station = palletStations.value.find(
    (s) => s.palletStationId.toUpperCase() === stationId.toUpperCase(),
  )
  const expectedVersion = station?.stateVersion ?? 1

  const payload: PalletRequestClearPayload = {
    palletStationId: stationId,
  }

  services.commands
    .submit(
      'Pallet.RequestClear',
      {
        commandId: createUuid(),
        clientTimestamp: new Date().toISOString(),
        payload,
        expectedVersion,
        reason: effectiveReason.value,
      },
      {
        targetStateEvidence: true,
      },
    )
    .then(async () => {
      showFeedback(`工位 ${stationId} 人工清托换料指令已下发，工位已进入清托中状态`, 'success')
      await loadPalletStations()
    })
    .catch((err: unknown) => {
      showFeedback(`工位清托执行失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })
}

function handleStationConfirm(stationId: string): void {
  if (!confirmClearedGate.value.allowed) {
    showFeedback(confirmClearedGate.value.disabledReason ?? '当前安全门禁禁止工位确认就位操作。', 'danger')
    return
  }

  const station = palletStations.value.find(
    (s) => s.palletStationId.toUpperCase() === stationId.toUpperCase(),
  )
  const expectedVersion = station?.stateVersion ?? 1

  const payload: PalletConfirmClearedPayload = {
    palletStationId: stationId,
    physicalPalletAbsentConfirmed: true,
    plcResult: 'Confirmed',
  }

  services.commands
    .submit(
      'Pallet.ConfirmCleared',
      {
        commandId: createUuid(),
        clientTimestamp: new Date().toISOString(),
        payload,
        expectedVersion,
        reason: effectiveReason.value,
      },
      {
        goodFreshDeviceEvidence: true,
        targetStateEvidence: true,
      },
    )
    .then(async () => {
      showFeedback(`工位 ${stationId} 人工确认就位指令下发成功，工位已就绪并恢复作业`, 'success')
      await loadPalletStations()
    })
    .catch((err: unknown) => {
      showFeedback(`工位确认执行失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    })
}

// 示教基准标定弹窗与命令对接 (Device.Calibrate)
interface CalibrateModalData {
  X: number
  Y: number
  Z: number
  R: number
  targetStationId: string
}

const calibrateModalData = ref<CalibrateModalData | null>(null)

const availableStationsForCalibration = computed(() => {
  const prefix = currentZone.value
  return Array.from({ length: 10 }, (_, i) => `${prefix}1${String(i + 1).padStart(2, '0')}`)
})

function handleRequestCalibrate(): void {
  const prefix = currentZone.value
  const preferred = preferredStationId.value
  const defaultStation = preferred && preferred.startsWith(prefix) ? preferred : `${prefix}101`
  calibrateModalData.value = {
    X: currentTelemetry.value.X,
    Y: currentTelemetry.value.Y,
    Z: currentTelemetry.value.Z,
    R: currentTelemetry.value.R,
    targetStationId: defaultStation,
  }
}

function cancelCalibrate(): void {
  calibrateModalData.value = null
}

async function confirmCalibrate(): Promise<void> {
  if (!calibrateModalData.value) return
  if (
    !isSuperAdmin.value &&
    !calibrateGate.value.allowed &&
    calibrateGate.value.code !== 'RecentReauthenticationRequired'
  ) {
    showFeedback(calibrateGate.value.disabledReason ?? '当前安全门禁禁止示教标定操作。', 'danger')
    return
  }

  const data = calibrateModalData.value
  if (!isSuperAdmin.value && !session.hasRecentReauthentication()) {
    openHighRiskDialog({
      title: '工位示教基准标定确认',
      target: `工位 ${data.targetStationId}`,
      currentState: `标定坐标: X=${String(data.X)}, Y=${String(data.Y)}, Z=${String(data.Z)}, R=${String(data.R)}`,
      impact: '将直接覆写机械手物理工位示教基准点，后续码垛放料作业将以该坐标为新基准。',
      requiresReauth: true,
      defaultReason: effectiveReason.value || '机械原点校准',
      action: async (confirmedReason: string) => {
        await executeCalibrate(data, confirmedReason)
      },
    })
    return
  }

  await executeCalibrate(data, effectiveReason.value)
}

async function executeCalibrate(
  data: { targetStationId: string; X: number; Y: number; Z: number; R: number },
  reasonText: string,
): Promise<void> {
  try {
    // 优先统一收敛至 Calibration.Save（携带真实 expectedVersion CAS 保护）
    if (typeof services.query.calibrationOverview === 'function') {
      const overview = await services.query.calibrationOverview()
      const target = overview.stations.find((s) => s.stationId === data.targetStationId)
      if (target) {
        const savePayload: CalibrationSavePayload = {
          targetType: 'Station',
          targetId: data.targetStationId,
          x: data.X,
          y: data.Y,
          z: data.Z,
          r: data.R,
          notes: reasonText,
        }
        await submitAndReconcile(
          services,
          'Calibration.Save',
          {
            commandId: createUuid(),
            clientTimestamp: new Date().toISOString(),
            expectedVersion: target.version,
            payload: savePayload,
            reason: reasonText,
          },
          { prerequisites: { targetStateEvidence: true } },
        )
        showFeedback(`工位 ${data.targetStationId} 示教基准标定保存成功，参考原点已校准`, 'success')
        calibrateModalData.value = null
        await pollTelemetry()
        return
      }
    }

    const payload: DeviceCalibratePayload = {
      robotId: currentRobotId.value,
      targetStationId: data.targetStationId,
      taughtX: data.X,
      taughtY: data.Y,
      taughtZ: data.Z,
      taughtR: data.R,
      reason: reasonText,
    }

    await services.commands.submit(
      'Device.Calibrate',
      {
        commandId: createUuid(),
        clientTimestamp: new Date().toISOString(),
        payload,
        reason: reasonText,
      },
      {
        goodFreshDeviceEvidence: true,
        targetStateEvidence: true,
      },
    )
    showFeedback(`工位 ${data.targetStationId} 示教基准标定指令下发成功，参考原点已校准`, 'success')
    calibrateModalData.value = null
    await pollTelemetry()
  } catch (err: unknown) {
    showFeedback(`示教基准标定失败：${err instanceof Error ? err.message : String(err)}`, 'danger')
    throw err
  }
}

watch(currentZone, () => {
  void pollTelemetry()
  void fetchDevicePoints()
})

onMounted(() => {
  void pollTelemetry()
  void loadPalletStations()
  void fetchDevicePoints()
  void fetchKinematicConfigs()
  telemetryTimer = setInterval(() => {
    void pollTelemetry()
  }, 300)
  stationTimer = setInterval(() => {
    void loadPalletStations()
  }, 1000)
})

onBeforeUnmount(() => {
  if (telemetryTimer) {
    clearInterval(telemetryTimer)
    telemetryTimer = null
  }
  if (stationTimer) {
    clearInterval(stationTimer)
    stationTimer = null
  }
})
</script>

<template>
  <div class="page manual-page">
    <!-- 顶部总标题与工区选择栏 -->
    <header class="page-head">
      <div class="page-head-lead">
        <div class="title-with-tag">
          <h1>手动控制台</h1>
          <StatusTag tone="warning" label="受控工程维护台" />
        </div>
        <p class="page-sub">
          双区机械手四轴点动、气动吸盘分控、20 工位维护与 MDI 绝对定位。所有动作均受控于安全回路与 Single
          Writer 命令门禁。
        </p>
      </div>

      <!-- A/B 双工区切换、安全快捷动作与受控停止 (严格 46px 触控标尺) -->
      <div class="page-head-controls">
        <!-- 1. A/B 双工区切换胶囊 (先确认控制目标) -->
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

        <!-- 2. 安全快捷动作：回待料位与回机械零点 -->
        <IndustrialButton
          type="button"
          variant="default"
          class="touch-btn head-action-btn"
          :disabled="!canJog"
          :disabled-reason="jogDisabledReason"
          title="垂直升降轴优先提升至安全标高（≤0 mm），水平平移回归工区待料位"
          @click="handlePark()"
        >
          安全回待料位
        </IndustrialButton>

        <IndustrialButton
          type="button"
          variant="default"
          class="touch-btn head-action-btn"
          :disabled="!canJog"
          :disabled-reason="jogDisabledReason"
          title="垂直升降轴优先提升归零，四轴复位回归机械零点 (0, 0, 0, 0)"
          @click="handleHome()"
        >
          回机械零点
        </IndustrialButton>

        <!-- 3. 最右侧外沿红色受控停止按钮 (盲按防误触) -->
        <IndustrialButton
          type="button"
          variant="danger"
          class="touch-btn stop-head-btn"
          title="平稳刹停正在执行的点动或绝对定位 (MC_Stop)"
          @click="handleStopMotion"
        >
          停止运行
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

    <!-- 手动控制台 4 大分舱导航 Tab (42px~46px 触控级标准标尺) -->
    <nav class="console-tab-nav" role="tablist" aria-label="手动控制台分舱">
      <button
        type="button"
        role="tab"
        class="tab-btn"
        :class="{ 'tab-btn--active': activeTab === 'motion' }"
        :aria-selected="activeTab === 'motion'"
        @click="activeTab = 'motion'"
      >
        运动与示教控制台
      </button>
      <button
        type="button"
        role="tab"
        class="tab-btn"
        :class="{ 'tab-btn--active': activeTab === 'io' }"
        :aria-selected="activeTab === 'io'"
        @click="activeTab = 'io'"
      >
        数字量 I/O 仪表盘
      </button>
      <button
        type="button"
        role="tab"
        class="tab-btn"
        :class="{ 'tab-btn--active': activeTab === 'param' }"
        :aria-selected="activeTab === 'param'"
        @click="activeTab = 'param'"
      >
        运动参数与任务交互
      </button>
      <button
        type="button"
        role="tab"
        class="tab-btn"
        :class="{ 'tab-btn--active': activeTab === 'points' }"
        :aria-selected="activeTab === 'points'"
        @click="activeTab = 'points'"
      >
        全量点位监视与操控
      </button>
    </nav>

    <!-- Tab 1: 运动与示教控制台 -->
    <div v-show="activeTab === 'motion'" class="tab-pane motion-pane">
      <!-- 顶部安全状态与全局联锁栏 -->
      <ManualSafetyBanner
        :operating-mode="operatingMode"
        :client-state="clientState"
        :emergency-stop-active="emergencyStopActive"
        :material-present="currentMaterialPresent"
        :servo-enabled="servoEnabled"
        :actual-z="currentTelemetry.Z"
        :zone="currentZone"
        :low-z-threshold="effectiveLowZThreshold"
        :safe-height-z="effectiveSafeHeightZ"
        :hysteresis-mm="effectiveHysteresisBuffer"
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
            :soft-limits="currentSoftLimits"
            :servo-enabled="servoEnabled"
            :emergency-stop-active="emergencyStopActive"
            :can-jog="canJog"
            :jog-disabled-reason="jogDisabledReason"
            :low-z-threshold="effectiveLowZThreshold"
            :safe-height-z="effectiveSafeHeightZ"
            @start-jog="handleStartJog"
            @stop-jog="handleStopJog"
            @renew-lease="handleRenewJogLease"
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

        <!-- 中下部：MDI 多轴绝对定位总成 -->
        <section class="manual-section">
          <MotionAuxiliaryPanel
            :zone="currentZone"
            :current-actual="currentTelemetry"
            :disabled="!canJog"
            :disabled-reason="jogDisabledReason"
            :busy="busy"
            :safe-height-z="effectiveSafeHeightZ"
            @manual-position="handleManualPosition"
            @request-calibrate="handleRequestCalibrate"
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
          />
        </section>
      </div>
    </div>

    <!-- Tab 2: 数字量 I/O 仪表盘 -->
    <div v-show="activeTab === 'io'" class="tab-pane">
      <ManualIoPanel
        :current-zone="currentZone"
        :robot-id="currentRobotId"
        :disabled="emergencyStopActive"
        :points-values="pointsValues"
        @write-point="handleWritePoint"
      />
    </div>

    <!-- Tab 3: 运动参数与任务交互 -->
    <div v-show="activeTab === 'param'" class="tab-pane">
      <ManualParamTaskPanel
        :current-zone="currentZone"
        :robot-id="currentRobotId"
        :disabled="emergencyStopActive"
        :points-values="pointsValues"
        @write-point="handleWritePoint"
      />
    </div>

    <!-- Tab 4: 全量点位监视与操控 -->
    <div v-show="activeTab === 'points'" class="tab-pane">
      <ManualPointsExplorer
        :current-zone="currentZone"
        :robot-id="currentRobotId"
        :disabled="emergencyStopActive"
        :points-values="pointsValues"
        :last-sampled-at="lastSampledAt"
        :loading="pointsLoading"
        @write-point="handleWritePoint"
        @refresh="fetchDevicePoints"
      />
    </div>

    <!-- 示教基准标定二次确认模态弹窗 -->
    <div
      v-if="calibrateModalData"
      class="calibrate-modal-overlay"
      role="dialog"
      aria-modal="true"
      aria-labelledby="calibrate-dialog-title"
    >
      <div class="calibrate-modal-box">
        <header class="calibrate-modal-head">
          <span class="calibrate-icon" aria-hidden="true">🎯</span>
          <h4 id="calibrate-dialog-title">工位示教基准标定二次确认</h4>
        </header>
        <div class="calibrate-modal-body">
          <p>
            您即将将当前机械手（<b class="mono highlight">{{ currentRobotId }}</b
            >）的实时坐标标定为工位作业基准！
          </p>
          <div class="calibrate-field-row">
            <label for="station-select">标定目标工位：</label>
            <select
              id="station-select"
              v-model="calibrateModalData.targetStationId"
              class="station-select mono"
            >
              <option v-for="st in availableStationsForCalibration" :key="st" :value="st">
                {{ st }}
              </option>
            </select>
          </div>
          <div class="coords-preview-box">
            <div class="coord-pill">
              <span class="lbl">X:</span>
              <span class="val mono">{{ calibrateModalData.X.toFixed(1) }} mm</span>
            </div>
            <div class="coord-pill">
              <span class="lbl">Y:</span>
              <span class="val mono">{{ calibrateModalData.Y.toFixed(1) }} mm</span>
            </div>
            <div class="coord-pill">
              <span class="lbl">Z:</span>
              <span class="val mono">{{ calibrateModalData.Z.toFixed(1) }} mm</span>
            </div>
            <div class="coord-pill">
              <span class="lbl">R:</span>
              <span class="val mono">{{ calibrateModalData.R.toFixed(1) }}°</span>
            </div>
          </div>
          <p class="calibrate-consequence">
            标定提交后，将直接写入控制底座标定仓库并校准工位起始原点。请务必确认机械手末端夹爪已精确对准工位基准角！
          </p>
        </div>
        <footer class="calibrate-modal-foot">
          <IndustrialButton type="button" variant="default" @click="cancelCalibrate">
            取消标定
          </IndustrialButton>
          <IndustrialButton
            type="button"
            variant="primary"
            class="confirm-calibrate-btn"
            @click="confirmCalibrate"
          >
            确认标定并写入
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 高风险操作二次确认与管理员密码提权对话框 -->
    <HighRiskConfirmDialog
      :open="highRiskDialog.open"
      :title="highRiskDialog.title"
      :target="highRiskDialog.target"
      :current-state="highRiskDialog.currentState"
      :impact="highRiskDialog.impact"
      :requires-reauthentication="highRiskDialog.requiresReauth"
      :requires-reason="true"
      :default-reason="highRiskDialog.defaultReason"
      :external-error="highRiskDialog.error"
      :external-busy="highRiskDialog.busy"
      @confirm="onHighRiskConfirm"
      @close="closeHighRiskDialog"
    />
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
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  flex-wrap: nowrap;
  padding-bottom: 4px;
}

.page-head-lead {
  display: flex;
  flex-direction: column;
  gap: 4px;
  min-width: 0;
  flex: 1;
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
  gap: 8px;
  flex-shrink: 0;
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
  padding: 0 12px;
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

.head-action-btn {
  min-width: 90px;
  padding: 0 12px;
  font-weight: 700;
  white-space: nowrap;
}

.stop-head-btn {
  min-width: 88px;
  font-weight: 700;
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

/* 示教标定二次确认模态弹窗 */
.calibrate-modal-overlay {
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

.calibrate-modal-box {
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 6px;
  width: 100%;
  max-width: 480px;
  box-shadow: var(--dps-shadow);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.calibrate-modal-head {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 14px 16px;
  background: linear-gradient(var(--dps-surface), var(--dps-surface-2));
  border-bottom: 1px solid var(--dps-border);
}

.calibrate-icon {
  font-size: 20px;
}

.calibrate-modal-head h4 {
  margin: 0;
  font-size: 15px;
  font-weight: 750;
  color: var(--dps-text);
}

.calibrate-modal-body {
  padding: 16px;
  font-size: 13px;
  line-height: 1.6;
  color: var(--dps-text);
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.calibrate-field-row {
  display: flex;
  align-items: center;
  gap: 10px;
}

.calibrate-field-row label {
  font-size: 12px;
  font-weight: 700;
  color: var(--dps-text);
  white-space: nowrap;
}

.station-select {
  height: 32px;
  padding: 0 10px;
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  background: var(--dps-surface-2);
  color: var(--dps-text);
  font-size: 13px;
  font-weight: 700;
  outline: none;
}

.station-select:focus {
  border-color: var(--dps-primary);
}

.coords-preview-box {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 8px;
  padding: 10px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.coord-pill {
  display: flex;
  flex-direction: column;
  gap: 2px;
  align-items: center;
}

.coord-pill .lbl {
  font-size: 11px;
  font-weight: 700;
  color: var(--dps-muted);
}

.coord-pill .val {
  font-size: 12px;
  font-weight: 750;
  color: var(--dps-text);
}

.calibrate-consequence {
  margin: 0;
  color: var(--dps-muted);
  font-size: 12px;
  line-height: 1.5;
}

.highlight {
  color: var(--dps-primary);
  font-size: 14px;
}

.calibrate-modal-foot {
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

/* 4 大分舱导航 Tab 栏 */
.console-tab-nav {
  display: flex;
  gap: 8px;
  padding: 4px;
  background: var(--dps-surface-2, #f3efe6);
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: var(--dps-radius-md, 6px);
  margin-bottom: var(--dps-space-md, 16px);
}

.tab-btn {
  flex: 1;
  height: 44px;
  border: 1px solid transparent;
  background: transparent;
  color: var(--dps-text-secondary, #64748b);
  font-size: 14px;
  font-weight: 700;
  border-radius: 4px;
  cursor: pointer;
  transition: all 0.2s ease;
  display: flex;
  align-items: center;
  justify-content: center;
}

.tab-btn:hover {
  color: var(--dps-text-primary, #1e293b);
  background: rgb(255 255 255 / 50%);
}

.tab-btn--active {
  background: var(--dps-surface, #fcfbf9);
  color: var(--dps-primary, #b8860b);
  border-color: var(--dps-border-strong, #cfc4b0);
  box-shadow: 0 2px 4px rgb(0 0 0 / 6%);
}

.tab-pane {
  display: flex;
  flex-direction: column;
  gap: var(--dps-space-md, 16px);
  width: 100%;
}
</style>
