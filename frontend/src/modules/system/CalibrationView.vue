<script setup lang="ts">
import { computed, inject, onMounted, onUnmounted, ref } from 'vue'
import { routerKey } from 'vue-router'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useServices } from '@/app/use-services'
import { useToast } from '@/app/use-toast'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { formatCommandError, submitAndReconcile } from '@/utils/command-reconcile'
import { createUuid } from '@/utils/uuid'
import type {
  CalibrationSavePayload,
  PalletStationCalibrationResponse,
  PickPointCalibrationResponse,
} from '@/contracts/calibration'
import type { DeviceTelemetryResponse } from '@/contracts/devices'

const CALIBRATION_BOUNDS = {
  minXY: -10000,
  maxXY: 10000,
  minZ: 0,
  maxZ: 10000,
  minR: -360,
  maxR: 360,
} as const

interface RobotTelemetryState {
  connected: boolean
  X: number
  Y: number
  Z: number
  R: number
  emergencyStop: boolean
  servoEnabled: boolean
  sampledAtUtc: string | null
}

function createOfflineTelemetry(): RobotTelemetryState {
  return {
    connected: false,
    X: 0,
    Y: 0,
    Z: 0,
    R: 0,
    emergencyStop: false,
    servoEnabled: false,
    sampledAtUtc: null,
  }
}

const services = useServices()
const runtime = useRuntimeStore()
const session = useSessionStore()
const toast = useToast()
const router = inject(routerKey, null)

const isSuperAdmin = computed<boolean>(() => {
  const user = session.user
  if (!user) return false
  const roleMatch = user.roles.some((r) => {
    const role = r.toLowerCase()
    return role === 'superadmin' || role === 'superadministrator'
  })
  const userMatch = user.userName.toLowerCase() === 'superadmin' || user.userName.toLowerCase() === 'root'
  return roleMatch || userMatch
})

const saveGate = useCommandGate('Calibration.Save', {
  targetStateEvidence: true,
})

// A/B 双区逻辑机械手真实四轴遥测（ROBOT-01 与 ROBOT-02 严格正交解耦）
const telemetryA = ref<RobotTelemetryState>(createOfflineTelemetry())
const telemetryB = ref<RobotTelemetryState>(createOfflineTelemetry())
let telemetryTimer: ReturnType<typeof setInterval> | null = null
let disposed = false
const isDisposed = () => disposed

function mapTelemetryResponse(res: DeviceTelemetryResponse): RobotTelemetryState {
  return {
    connected: true,
    X: res.actualX,
    Y: res.actualY,
    Z: res.actualZ,
    R: res.actualR,
    emergencyStop: res.emergencyStop,
    servoEnabled: res.servoEnabled,
    sampledAtUtc: res.sampledAtUtc,
  }
}

async function pollRobotTelemetries(): Promise<void> {
  if (isDisposed() || typeof services.query.deviceTelemetry !== 'function') {
    return
  }
  const [resA, resB] = await Promise.allSettled([
    services.query.deviceTelemetry('ROBOT-01'),
    services.query.deviceTelemetry('ROBOT-02'),
  ])

  if (isDisposed()) return

  if (resA.status === 'fulfilled' && typeof resA.value.actualX === 'number') {
    telemetryA.value = mapTelemetryResponse(resA.value)
  } else {
    telemetryA.value.connected = false
  }

  if (resB.status === 'fulfilled' && typeof resB.value.actualX === 'number') {
    telemetryB.value = mapTelemetryResponse(resB.value)
  } else {
    telemetryB.value.connected = false
  }
}

function getZoneTelemetry(area: 'A' | 'B'): RobotTelemetryState {
  return area === 'A' ? telemetryA.value : telemetryB.value
}

// 标定快照数据模型
const loading = ref(false)
const saving = ref(false)
const stations = ref<PalletStationCalibrationResponse[]>([])
const pickPoints = ref<PickPointCalibrationResponse[]>([])

// 选中正在编辑/示教的工位抽屉（坐标采用字符串草稿以无损支持任意小数输入，如 12.345 或 -0.5）
const editingStation = ref<PalletStationCalibrationResponse | null>(null)
const stationDraft = ref<{
  originX: string
  originY: string
  originZ: string
  originR: string
  notes: string
}>({
  originX: '0',
  originY: '0',
  originZ: '0',
  originR: '0',
  notes: '',
})

// 进料抓取基准编辑草稿（A区与 B区，字符串草稿确保输入小数点及多位小数时不跳变）
const pickDraftA = ref<{
  pickX: string
  pickY: string
  pickZ: string
  pickR: string
  notes: string
  locatingConfirmed: boolean
  inwardUDeg: string
  inwardVDeg: string
  approachRDeg: string
  entrySwapLengthWidth: boolean
}>({
  pickX: '0',
  pickY: '0',
  pickZ: '0',
  pickR: '0',
  notes: '',
  locatingConfirmed: false,
  inwardUDeg: '0',
  inwardVDeg: '90',
  approachRDeg: '0',
  entrySwapLengthWidth: false,
})

const pickDraftB = ref<{
  pickX: string
  pickY: string
  pickZ: string
  pickR: string
  notes: string
  locatingConfirmed: boolean
  inwardUDeg: string
  inwardVDeg: string
  approachRDeg: string
  entrySwapLengthWidth: boolean
}>({
  pickX: '0',
  pickY: '0',
  pickZ: '0',
  pickR: '0',
  notes: '',
  locatingConfirmed: false,
  inwardUDeg: '0',
  inwardVDeg: '90',
  approachRDeg: '0',
  entrySwapLengthWidth: false,
})

function parseDecimalCoord(raw: string | number): number {
  if (typeof raw === 'number') return raw
  const trimmed = raw.trim()
  if (!trimmed || trimmed === '-' || trimmed === '.' || trimmed === '-.') {
    return Number.NaN
  }
  return Number(trimmed)
}

function formatCoord(value: number): string {
  if (!Number.isFinite(value)) return '—'
  const rounded = Number(value.toFixed(4))
  const text = String(rounded)
  const dotIdx = text.indexOf('.')
  if (dotIdx === -1) return `${text}.00`
  const decimals = text.length - dotIdx - 1
  return decimals < 2 ? rounded.toFixed(2) : text
}

function formatDiffCoord(draftRaw: string, baseValue: number): string {
  const parsed = parseDecimalCoord(draftRaw)
  if (!Number.isFinite(parsed)) return '—'
  return formatCoord(parsed - baseValue)
}

// 高风险操作二次重认证与确认对话框状态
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
  requiresReauth: true,
  defaultReason: '现场标定校准',
  error: null,
  busy: false,
  action: null,
})

function openHighRiskDialog(options: {
  title: string
  target: string
  currentState: string
  impact: string
  defaultReason: string
  action: (reason: string) => Promise<void>
}): void {
  highRiskDialog.value = {
    open: true,
    title: options.title,
    target: options.target,
    currentState: options.currentState,
    impact: options.impact,
    requiresReauth: !isSuperAdmin.value,
    defaultReason: options.defaultReason,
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
    highRiskDialog.value.error = formatCommandError(err, '标定保存执行失败')
  } finally {
    highRiskDialog.value.busy = false
  }
}

function showFeedback(msg: string, tone: 'success' | 'warning' | 'danger' = 'success'): void {
  toast.show(msg, { tone })
}

function validateCoordinates(x: number, y: number, z: number, r: number): string | null {
  if (![x, y, z, r].every((v) => typeof v === 'number' && Number.isFinite(v))) {
    return '标定坐标必须为有效的十进制数值，请检查输入项。'
  }
  if (
    x < CALIBRATION_BOUNDS.minXY ||
    x > CALIBRATION_BOUNDS.maxXY ||
    y < CALIBRATION_BOUNDS.minXY ||
    y > CALIBRATION_BOUNDS.maxXY ||
    z < CALIBRATION_BOUNDS.minZ ||
    z > CALIBRATION_BOUNDS.maxZ
  ) {
    return `坐标超出物理安全包络范围：X/Y 须在 ${String(CALIBRATION_BOUNDS.minXY)}~${String(CALIBRATION_BOUNDS.maxXY)} mm 之间，Z 须在 ${String(CALIBRATION_BOUNDS.minZ)}~${String(CALIBRATION_BOUNDS.maxZ)} mm 之间。`
  }
  if (r < CALIBRATION_BOUNDS.minR || r > CALIBRATION_BOUNDS.maxR) {
    return `旋转角度 R 超出安全范围（${String(CALIBRATION_BOUNDS.minR)}°~${String(CALIBRATION_BOUNDS.maxR)}°）。`
  }
  return null
}

/**
 * 定位面确认校验：两个箱内方向必须正交，入口姿态与方向必须在合法角度范围内。
 * 后端同样会校验，这里提前给出可读提示，避免提交后才被拒绝。
 */
function validateLocatingFaces(inwardU: number, inwardV: number, approachR: number): string | null {
  if (![inwardU, inwardV, approachR].every((v) => typeof v === 'number' && Number.isFinite(v))) {
    return '定位面方向与入口姿态必须为有效的角度数值，请检查输入项。'
  }
  const normalize = (value: number): number => ((value % 360) + 360) % 360
  const delta = normalize(normalize(inwardV) - normalize(inwardU))
  if (delta !== 90 && delta !== 270) {
    return '两个箱内方向必须相互正交（相差 90° 或 270°），当前输入无法确定取料半箱偏移方向。'
  }
  if (approachR < CALIBRATION_BOUNDS.minR || approachR > CALIBRATION_BOUNDS.maxR) {
    return `入口抓取姿态 R 超出安全范围（${String(CALIBRATION_BOUNDS.minR)}°~${String(CALIBRATION_BOUNDS.maxR)}°）。`
  }
  return null
}

function isUncalibratedStation(station: PalletStationCalibrationResponse): boolean {
  return (
    station.originX === 0 &&
    station.originY === 0 &&
    station.originZ === 0 &&
    station.originR === 0 &&
    (!station.updatedBy || station.updatedBy === 'system:bootstrap')
  )
}

// 加载标定快照
async function loadCalibrationData(): Promise<void> {
  loading.value = true
  try {
    const snapshot = await services.query.calibrationOverview()
    stations.value = snapshot.stations
    pickPoints.value = snapshot.pickPoints

    const pickA = snapshot.pickPoints.find((p: PickPointCalibrationResponse) => p.area === 'A')
    if (pickA) {
      pickDraftA.value = {
        pickX: String(pickA.pickX),
        pickY: String(pickA.pickY),
        pickZ: String(pickA.pickZ),
        pickR: String(pickA.pickR),
        notes: pickA.notes ?? '',
        locatingConfirmed: pickA.frameKind === 'LocatingFaces',
        inwardUDeg: String(pickA.inwardUDeg ?? 0),
        inwardVDeg: String(pickA.inwardVDeg ?? 90),
        approachRDeg: String(pickA.approachRDeg ?? 0),
        entrySwapLengthWidth: pickA.entrySwapLengthWidth ?? false,
      }
    }

    const pickB = snapshot.pickPoints.find((p: PickPointCalibrationResponse) => p.area === 'B')
    if (pickB) {
      pickDraftB.value = {
        pickX: String(pickB.pickX),
        pickY: String(pickB.pickY),
        pickZ: String(pickB.pickZ),
        pickR: String(pickB.pickR),
        notes: pickB.notes ?? '',
        locatingConfirmed: pickB.frameKind === 'LocatingFaces',
        inwardUDeg: String(pickB.inwardUDeg ?? 0),
        inwardVDeg: String(pickB.inwardVDeg ?? 90),
        approachRDeg: String(pickB.approachRDeg ?? 0),
        entrySwapLengthWidth: pickB.entrySwapLengthWidth ?? false,
      }
    }
  } catch (err) {
    showFeedback(`拉取标定数据失败：${err instanceof Error ? err.message : '网络或服务异常'}`, 'danger')
  } finally {
    loading.value = false
  }
}

// 工位筛选与统计
const stationAreaFilter = ref<'ALL' | 'A' | 'B' | 'UNCALIBRATED'>('ALL')
const uncalibratedCount = computed(() => stations.value.filter(isUncalibratedStation).length)
const calibratedCount = computed(() => stations.value.length - uncalibratedCount.value)

const filteredStations = computed(() => {
  if (stationAreaFilter.value === 'ALL') return stations.value
  if (stationAreaFilter.value === 'UNCALIBRATED') {
    return stations.value.filter(isUncalibratedStation)
  }
  return stations.value.filter((s) => s.area === stationAreaFilter.value)
})

// 打开工位编辑与示教抽屉
function openStationEdit(station: PalletStationCalibrationResponse): void {
  editingStation.value = station
  stationDraft.value = {
    originX: String(station.originX),
    originY: String(station.originY),
    originZ: String(station.originZ),
    originR: String(station.originR),
    notes: station.notes ?? '',
  }
}

function closeStationEdit(): void {
  editingStation.value = null
}

// 跳转至手动控制页对应工区进行点动微调
function navigateToManualTune(station: PalletStationCalibrationResponse): void {
  if (!router || typeof router.push !== 'function') {
    showFeedback('当前环境不支持路由跳转，请从左侧导航进入手动控制台。', 'warning')
    return
  }
  void router.push({
    path: '/manual',
    query: {
      zone: station.area,
      station: station.stationId,
    },
  })
}

// 一键示教当前遥测物理坐标填入工位表单（按工区严格绑定 ROBOT-01 / ROBOT-02）
function teachInCurrentCoordinatesToStation(): void {
  if (!editingStation.value) return
  const area = editingStation.value.area
  const robotLabel = area === 'A' ? '1号机械手 (ROBOT-01)' : '2号机械手 (ROBOT-02)'
  const tel = getZoneTelemetry(area)
  if (!tel.connected) {
    showFeedback(`${robotLabel} 实时遥测未在线，禁止读取坐标进行示教。`, 'warning')
    return
  }
  stationDraft.value.originX = String(Number(tel.X.toFixed(4)))
  stationDraft.value.originY = String(Number(tel.Y.toFixed(4)))
  stationDraft.value.originZ = String(Number(tel.Z.toFixed(4)))
  stationDraft.value.originR = String(Number(tel.R.toFixed(4)))
  showFeedback(
    `已将 ${robotLabel} 当前四轴实时物理坐标填入 ${editingStation.value.stationId} 表单`,
    'success',
  )
}

// 一键示教填入抓取点基准
function teachInToPickBaseline(area: 'A' | 'B'): void {
  const robotLabel = area === 'A' ? '1号机械手 (ROBOT-01)' : '2号机械手 (ROBOT-02)'
  const tel = getZoneTelemetry(area)
  if (!tel.connected) {
    showFeedback(`${robotLabel} 实时遥测未在线，禁止读取坐标进行示教。`, 'warning')
    return
  }
  const target = area === 'A' ? pickDraftA.value : pickDraftB.value
  target.pickX = String(Number(tel.X.toFixed(4)))
  target.pickY = String(Number(tel.Y.toFixed(4)))
  target.pickZ = String(Number(tel.Z.toFixed(4)))
  target.pickR = String(Number(tel.R.toFixed(4)))
  showFeedback(`已将 ${robotLabel} 当前四轴坐标填入 ${area} 区来料抓取点基准`, 'success')
}

function checkGateBeforeSubmit(): boolean {
  if (
    !isSuperAdmin.value &&
    !saveGate.value.allowed &&
    saveGate.value.code !== 'RecentReauthenticationRequired'
  ) {
    showFeedback(saveGate.value.disabledReason ?? '当前安全门禁禁止保存标定。', 'danger')
    return false
  }
  return true
}

async function executeSaveCalibration(
  payload: CalibrationSavePayload,
  expectedVersion: number,
  reason: string,
  successMessage: string,
  onSuccess?: () => void,
): Promise<void> {
  saving.value = true
  try {
    await submitAndReconcile(
      services,
      'Calibration.Save',
      {
        commandId: createUuid(),
        clientTimestamp: new Date().toISOString(),
        expectedVersion,
        reason,
        payload,
      },
      { prerequisites: { targetStateEvidence: true } },
    )
    showFeedback(successMessage, 'success')
    onSuccess?.()
    await loadCalibrationData()
  } catch (err) {
    const formatted = formatCommandError(err, '服务拒绝或版本冲突')
    showFeedback(`保存标定失败：${formatted}`, 'danger')
    throw err
  } finally {
    saving.value = false
  }
}

// 保存工位原点标定（携带 expectedVersion，UI 绝不展示 Version 文本）
async function saveStationCalibration(): Promise<void> {
  if (!editingStation.value) return

  const originX = parseDecimalCoord(stationDraft.value.originX)
  const originY = parseDecimalCoord(stationDraft.value.originY)
  const originZ = parseDecimalCoord(stationDraft.value.originZ)
  const originR = parseDecimalCoord(stationDraft.value.originR)

  const validationError = validateCoordinates(originX, originY, originZ, originR)
  if (validationError) {
    showFeedback(validationError, 'warning')
    return
  }

  if (!checkGateBeforeSubmit()) return

  const station = editingStation.value
  const payload: CalibrationSavePayload = {
    targetType: 'Station',
    targetId: station.stationId,
    x: originX,
    y: originY,
    z: originZ,
    r: originR,
    notes: stationDraft.value.notes.trim() || null,
  }
  const defaultReason = `操作员修改 ${station.stationId} 工位物理原点标定`
  const successMsg = `工位 ${station.stationId} 物理原点标定已成功保存！`

  if (!isSuperAdmin.value && !session.hasRecentReauthentication()) {
    openHighRiskDialog({
      title: '工位原点标定保存确认',
      target: `托盘工位 ${station.stationId}（${station.area}区）`,
      currentState: `X=${payload.x.toFixed(2)}, Y=${payload.y.toFixed(2)}, Z=${payload.z.toFixed(2)}, R=${payload.r.toFixed(2)}`,
      impact: '保存后将立即更新该工位的物理世界坐标原点，影响后续所有自动码垛放料绝对坐标规划。',
      defaultReason,
      action: async (confirmedReason: string) => {
        await executeSaveCalibration(payload, station.version, confirmedReason, successMsg, closeStationEdit)
      },
    })
    return
  }

  try {
    await executeSaveCalibration(payload, station.version, defaultReason, successMsg, closeStationEdit)
  } catch {
    // 错误已通过 Toast 反馈
  }
}

// 保存抓取基准标定
async function savePickBaseline(area: 'A' | 'B'): Promise<void> {
  const existingPick = pickPoints.value.find((p) => p.area === area)
  const draft = area === 'A' ? pickDraftA.value : pickDraftB.value

  const pickX = parseDecimalCoord(draft.pickX)
  const pickY = parseDecimalCoord(draft.pickY)
  const pickZ = parseDecimalCoord(draft.pickZ)
  const pickR = parseDecimalCoord(draft.pickR)

  const validationError = validateCoordinates(pickX, pickY, pickZ, pickR)
  if (validationError) {
    showFeedback(validationError, 'warning')
    return
  }

  if (!checkGateBeforeSubmit()) return

  // 定位面确认：必须录入两个箱内方向与入口姿态，后端才允许用于生产取料。
  const inwardU = parseDecimalCoord(draft.inwardUDeg)
  const inwardV = parseDecimalCoord(draft.inwardVDeg)
  const approachR = parseDecimalCoord(draft.approachRDeg)
  if (draft.locatingConfirmed) {
    const locatingError = validateLocatingFaces(inwardU, inwardV, approachR)
    if (locatingError) {
      showFeedback(locatingError, 'warning')
      return
    }
  }

  const payload: CalibrationSavePayload = {
    targetType: 'PickPoint',
    targetId: area,
    x: pickX,
    y: pickY,
    z: pickZ,
    r: pickR,
    notes: draft.notes.trim() || null,
    frameKind: draft.locatingConfirmed ? 'LocatingFaces' : 'LegacyTeachPoint',
    inwardUDeg: draft.locatingConfirmed ? inwardU : null,
    inwardVDeg: draft.locatingConfirmed ? inwardV : null,
    approachRDeg: draft.locatingConfirmed ? approachR : null,
    entrySwapLengthWidth: draft.locatingConfirmed ? draft.entrySwapLengthWidth : null,
  }
  const expectedVersion = existingPick?.version ?? 1
  const defaultReason = `操作员更新 ${area} 区进料抓取点基准绝对坐标`
  const successMsg = draft.locatingConfirmed
    ? `${area} 区抓取位定位面确认完成（三面交点 + 箱内方向），可用于生产取料。`
    : `${area} 区抓取点基准坐标已保存（历史示教点语义，不可用于生产取料）。`

  if (!isSuperAdmin.value && !session.hasRecentReauthentication()) {
    openHighRiskDialog({
      title: '进料抓取基准保存确认',
      target: `${area} 区来料输送线抓取基准`,
      currentState: `X=${payload.x.toFixed(2)}, Y=${payload.y.toFixed(2)}, Z=${payload.z.toFixed(2)}, R=${payload.r.toFixed(2)}`,
      impact: '保存后将直接改变机械手前往来料输送线的绝对取料坐标，请确保与物理光电对齐。',
      defaultReason,
      action: async (confirmedReason: string) => {
        await executeSaveCalibration(payload, expectedVersion, confirmedReason, successMsg)
      },
    })
    return
  }

  try {
    await executeSaveCalibration(payload, expectedVersion, defaultReason, successMsg)
  } catch {
    // 错误已通过 Toast 反馈
  }
}

onMounted(() => {
  void loadCalibrationData()
  void pollRobotTelemetries()
  telemetryTimer = setInterval(() => {
    void pollRobotTelemetries()
  }, 500)
})

onUnmounted(() => {
  disposed = true
  if (telemetryTimer) {
    clearInterval(telemetryTimer)
    telemetryTimer = null
  }
})
</script>

<template>
  <div class="page calibration-page">
    <!-- 标定台主标题栏 -->
    <header class="page-head">
      <div class="page-head-lead">
        <div class="title-with-tag">
          <h1>码垛机械手与工位标定管理台</h1>
          <StatusTag tone="warning" label="受控标定管理" />
          <StatusTag
            :tone="uncalibratedCount === 0 ? 'success' : 'warning'"
            :label="`已标定 ${calibratedCount}/${stations.length} 工位`"
          />
        </div>
        <p class="page-sub">
          管理 20 个托盘工位物理世界原点偏置与 A/B
          区进料输送线抓取基准绝对坐标。系统遵循绝对解耦原则：配方仅维护局部排布，放料绝对坐标由标定原点与相对排布矢量叠加计算生成。
        </p>
      </div>

      <div class="page-head-actions">
        <IndustrialButton
          type="button"
          variant="default"
          class="touch-btn"
          :busy="loading"
          @click="loadCalibrationData"
        >
          刷新标定快照
        </IndustrialButton>
        <StatusTag
          :tone="runtime.live ? 'success' : 'danger'"
          :label="runtime.live ? '实时在线' : '离线同步中'"
        />
      </div>
    </header>

    <!-- 双机械手实时四轴物理遥测监视条 -->
    <section class="telemetry-dual-grid" aria-label="双机械手实时物理坐标遥测">
      <div class="card telemetry-robot-card">
        <div class="telemetry-robot-head">
          <div class="monitor-left">
            <span class="monitor-badge monitor-badge--a">1号机械手 · A区</span>
            <span class="monitor-title">ROBOT-01 实时停靠坐标</span>
          </div>
          <StatusTag
            :tone="telemetryA.connected ? (telemetryA.emergencyStop ? 'danger' : 'success') : 'neutral'"
            :label="telemetryA.connected ? (telemetryA.emergencyStop ? '急停触发' : '遥测在线') : '遥测离线'"
          />
        </div>

        <div class="monitor-coords-row">
          <div class="coord-pill">
            <span class="coord-axis">X:</span>
            <span class="coord-val mono">
              {{ telemetryA.connected ? `${telemetryA.X.toFixed(2)} mm` : '—' }}
            </span>
          </div>
          <div class="coord-pill">
            <span class="coord-axis">Y:</span>
            <span class="coord-val mono">
              {{ telemetryA.connected ? `${telemetryA.Y.toFixed(2)} mm` : '—' }}
            </span>
          </div>
          <div class="coord-pill">
            <span class="coord-axis">Z:</span>
            <span class="coord-val mono">
              {{ telemetryA.connected ? `${telemetryA.Z.toFixed(2)} mm` : '—' }}
            </span>
          </div>
          <div class="coord-pill">
            <span class="coord-axis">R:</span>
            <span class="coord-val mono">
              {{ telemetryA.connected ? `${telemetryA.R.toFixed(2)} °` : '—' }}
            </span>
          </div>
        </div>
      </div>

      <div class="card telemetry-robot-card">
        <div class="telemetry-robot-head">
          <div class="monitor-left">
            <span class="monitor-badge monitor-badge--b">2号机械手 · B区</span>
            <span class="monitor-title">ROBOT-02 实时停靠坐标</span>
          </div>
          <StatusTag
            :tone="telemetryB.connected ? (telemetryB.emergencyStop ? 'danger' : 'success') : 'neutral'"
            :label="telemetryB.connected ? (telemetryB.emergencyStop ? '急停触发' : '遥测在线') : '遥测离线'"
          />
        </div>

        <div class="monitor-coords-row">
          <div class="coord-pill">
            <span class="coord-axis">X:</span>
            <span class="coord-val mono">
              {{ telemetryB.connected ? `${telemetryB.X.toFixed(2)} mm` : '—' }}
            </span>
          </div>
          <div class="coord-pill">
            <span class="coord-axis">Y:</span>
            <span class="coord-val mono">
              {{ telemetryB.connected ? `${telemetryB.Y.toFixed(2)} mm` : '—' }}
            </span>
          </div>
          <div class="coord-pill">
            <span class="coord-axis">Z:</span>
            <span class="coord-val mono">
              {{ telemetryB.connected ? `${telemetryB.Z.toFixed(2)} mm` : '—' }}
            </span>
          </div>
          <div class="coord-pill">
            <span class="coord-axis">R:</span>
            <span class="coord-val mono">
              {{ telemetryB.connected ? `${telemetryB.R.toFixed(2)} °` : '—' }}
            </span>
          </div>
        </div>
      </div>
    </section>

    <!-- 主体布局：进料基准 + 20 工位矩阵 -->
    <div class="calibration-layout-grid">
      <!-- A/B 双工区进料输送线抓取点基准标定 -->
      <section class="card pick-points-card">
        <div class="card-head">
          <div class="card-head-title">
            <span class="head-badge">进料基准</span>
            <h3>来料输送线抓取点基准绝对坐标配置</h3>
          </div>
        </div>

        <div class="pick-baselines-grid">
          <!-- A 区抓取基准 -->
          <div class="pick-item-box">
            <div class="pick-item-head">
              <span class="pick-title">A 区来料抓取基准 (ROBOT-01)</span>
              <IndustrialButton
                type="button"
                variant="default"
                class="teach-in-btn"
                :disabled="!telemetryA.connected"
                :disabled-reason="
                  telemetryA.connected ? null : '1号机械手 (ROBOT-01) 遥测离线，暂不可读取示教坐标'
                "
                title="读取 1号机械手当前四轴实时坐标填入 A 区抓取点"
                @click="teachInToPickBaseline('A')"
              >
                示教当前坐标填入
              </IndustrialButton>
            </div>

            <div class="pick-form-grid">
              <div class="form-item">
                <label class="form-label" for="pick-x-a">X 抓取位 (mm)</label>
                <input
                  id="pick-x-a"
                  v-model="pickDraftA.pickX"
                  type="text"
                  inputmode="decimal"
                  class="dps-input mono"
                />
              </div>
              <div class="form-item">
                <label class="form-label" for="pick-y-a">Y 抓取位 (mm)</label>
                <input
                  id="pick-y-a"
                  v-model="pickDraftA.pickY"
                  type="text"
                  inputmode="decimal"
                  class="dps-input mono"
                />
              </div>
              <div class="form-item">
                <label class="form-label" for="pick-z-a">Z 抓取位 (mm)</label>
                <input
                  id="pick-z-a"
                  v-model="pickDraftA.pickZ"
                  type="text"
                  inputmode="decimal"
                  class="dps-input mono"
                />
              </div>
              <div class="form-item">
                <label class="form-label" for="pick-r-a">R 抓取角 (°)</label>
                <input
                  id="pick-r-a"
                  v-model="pickDraftA.pickR"
                  type="text"
                  inputmode="decimal"
                  class="dps-input mono"
                />
              </div>
            </div>

            <div class="pick-item-notes">
              <input
                v-model="pickDraftA.notes"
                type="text"
                class="dps-input notes-input"
                placeholder="标定备注说明（如：1号线光电对齐基准）"
              />
            </div>

            <div class="pick-item-locating">
              <label class="locating-toggle">
                <input v-model="pickDraftA.locatingConfirmed" type="checkbox" />
                已按「挡停端面 + 单侧靠边面 + 输送承载面」三面交点确认定位面
              </label>
              <p class="locating-hint">
                未确认时保存为历史示教点语义，生产取料会被拦住；勾选后须填写两个箱内方向与入口姿态。
              </p>
              <div v-if="pickDraftA.locatingConfirmed" class="pick-form-grid">
                <div class="form-item">
                  <label class="form-label" for="pick-u-a">箱内方向 U (°)</label>
                  <input
                    id="pick-u-a"
                    v-model="pickDraftA.inwardUDeg"
                    type="text"
                    inputmode="decimal"
                    class="dps-input mono"
                  />
                </div>
                <div class="form-item">
                  <label class="form-label" for="pick-v-a">箱内方向 V (°)</label>
                  <input
                    id="pick-v-a"
                    v-model="pickDraftA.inwardVDeg"
                    type="text"
                    inputmode="decimal"
                    class="dps-input mono"
                  />
                </div>
                <div class="form-item">
                  <label class="form-label" for="pick-approach-r-a">入口抓取姿态 R (°)</label>
                  <input
                    id="pick-approach-r-a"
                    v-model="pickDraftA.approachRDeg"
                    type="text"
                    inputmode="decimal"
                    class="dps-input mono"
                  />
                </div>
                <div class="form-item">
                  <label class="form-label" for="pick-swap-a">入口旋转 90°</label>
                  <label class="locating-toggle">
                    <input id="pick-swap-a" v-model="pickDraftA.entrySwapLengthWidth" type="checkbox" />
                    交换长宽投影
                  </label>
                </div>
              </div>
            </div>

            <div class="pick-item-footer">
              <span class="audit-info">
                最后更新：{{
                  pickPoints.find((p) => p.area === 'A')?.updatedAt
                    ? new Date(pickPoints.find((p) => p.area === 'A')!.updatedAt).toLocaleString('zh-CN')
                    : '系统初始化'
                }}
                · {{ pickPoints.find((p) => p.area === 'A')?.updatedBy ?? '操作员' }}
              </span>
              <IndustrialButton
                type="button"
                variant="primary"
                class="touch-btn save-pick-btn"
                :busy="saving"
                @click="savePickBaseline('A')"
              >
                保存 A 区抓取基准
              </IndustrialButton>
            </div>
          </div>

          <!-- B 区抓取基准 -->
          <div class="pick-item-box">
            <div class="pick-item-head">
              <span class="pick-title">B 区来料抓取基准 (ROBOT-02)</span>
              <IndustrialButton
                type="button"
                variant="default"
                class="teach-in-btn"
                :disabled="!telemetryB.connected"
                :disabled-reason="
                  telemetryB.connected ? null : '2号机械手 (ROBOT-02) 遥测离线，暂不可读取示教坐标'
                "
                title="读取 2号机械手当前四轴实时坐标填入 B 区抓取点"
                @click="teachInToPickBaseline('B')"
              >
                示教当前坐标填入
              </IndustrialButton>
            </div>

            <div class="pick-form-grid">
              <div class="form-item">
                <label class="form-label" for="pick-x-b">X 抓取位 (mm)</label>
                <input
                  id="pick-x-b"
                  v-model="pickDraftB.pickX"
                  type="text"
                  inputmode="decimal"
                  class="dps-input mono"
                />
              </div>
              <div class="form-item">
                <label class="form-label" for="pick-y-b">Y 抓取位 (mm)</label>
                <input
                  id="pick-y-b"
                  v-model="pickDraftB.pickY"
                  type="text"
                  inputmode="decimal"
                  class="dps-input mono"
                />
              </div>
              <div class="form-item">
                <label class="form-label" for="pick-z-b">Z 抓取位 (mm)</label>
                <input
                  id="pick-z-b"
                  v-model="pickDraftB.pickZ"
                  type="text"
                  inputmode="decimal"
                  class="dps-input mono"
                />
              </div>
              <div class="form-item">
                <label class="form-label" for="pick-r-b">R 抓取角 (°)</label>
                <input
                  id="pick-r-b"
                  v-model="pickDraftB.pickR"
                  type="text"
                  inputmode="decimal"
                  class="dps-input mono"
                />
              </div>
            </div>

            <div class="pick-item-notes">
              <input
                v-model="pickDraftB.notes"
                type="text"
                class="dps-input notes-input"
                placeholder="标定备注说明（如：2号线进料点基准）"
              />
            </div>

            <div class="pick-item-locating">
              <label class="locating-toggle">
                <input v-model="pickDraftB.locatingConfirmed" type="checkbox" />
                已按「挡停端面 + 单侧靠边面 + 输送承载面」三面交点确认定位面
              </label>
              <p class="locating-hint">
                未确认时保存为历史示教点语义，生产取料会被拦住；勾选后须填写两个箱内方向与入口姿态。
              </p>
              <div v-if="pickDraftB.locatingConfirmed" class="pick-form-grid">
                <div class="form-item">
                  <label class="form-label" for="pick-u-b">箱内方向 U (°)</label>
                  <input
                    id="pick-u-b"
                    v-model="pickDraftB.inwardUDeg"
                    type="text"
                    inputmode="decimal"
                    class="dps-input mono"
                  />
                </div>
                <div class="form-item">
                  <label class="form-label" for="pick-v-b">箱内方向 V (°)</label>
                  <input
                    id="pick-v-b"
                    v-model="pickDraftB.inwardVDeg"
                    type="text"
                    inputmode="decimal"
                    class="dps-input mono"
                  />
                </div>
                <div class="form-item">
                  <label class="form-label" for="pick-approach-r-b">入口抓取姿态 R (°)</label>
                  <input
                    id="pick-approach-r-b"
                    v-model="pickDraftB.approachRDeg"
                    type="text"
                    inputmode="decimal"
                    class="dps-input mono"
                  />
                </div>
                <div class="form-item">
                  <label class="form-label" for="pick-swap-b">入口旋转 90°</label>
                  <label class="locating-toggle">
                    <input id="pick-swap-b" v-model="pickDraftB.entrySwapLengthWidth" type="checkbox" />
                    交换长宽投影
                  </label>
                </div>
              </div>
            </div>

            <div class="pick-item-footer">
              <span class="audit-info">
                最后更新：{{
                  pickPoints.find((p) => p.area === 'B')?.updatedAt
                    ? new Date(pickPoints.find((p) => p.area === 'B')!.updatedAt).toLocaleString('zh-CN')
                    : '系统初始化'
                }}
                · {{ pickPoints.find((p) => p.area === 'B')?.updatedBy ?? '操作员' }}
              </span>
              <IndustrialButton
                type="button"
                variant="primary"
                class="touch-btn save-pick-btn"
                :busy="saving"
                @click="savePickBaseline('B')"
              >
                保存 B 区抓取基准
              </IndustrialButton>
            </div>
          </div>
        </div>
      </section>

      <!-- 20 托盘工位物理原点偏置标定表格与操作 -->
      <section class="card stations-table-card">
        <div class="card-head">
          <div class="card-head-title">
            <span class="head-badge">工位原点</span>
            <h3>20 托盘工位物理世界原点偏置矩阵 (A101~A110, B101~B110)</h3>
          </div>
          <div class="filter-controls">
            <div class="seg-pill-group">
              <button
                type="button"
                class="seg-pill-btn"
                :class="{ 'seg-pill-btn--active': stationAreaFilter === 'ALL' }"
                @click="stationAreaFilter = 'ALL'"
              >
                全部工位 ({{ stations.length }}个)
              </button>
              <button
                type="button"
                class="seg-pill-btn"
                :class="{ 'seg-pill-btn--active': stationAreaFilter === 'A' }"
                @click="stationAreaFilter = 'A'"
              >
                A区工位 (A101~A110)
              </button>
              <button
                type="button"
                class="seg-pill-btn"
                :class="{ 'seg-pill-btn--active': stationAreaFilter === 'B' }"
                @click="stationAreaFilter = 'B'"
              >
                B区工位 (B101~B110)
              </button>
              <button
                type="button"
                class="seg-pill-btn"
                :class="{ 'seg-pill-btn--active': stationAreaFilter === 'UNCALIBRATED' }"
                @click="stationAreaFilter = 'UNCALIBRATED'"
              >
                待现场标定 ({{ uncalibratedCount }}个)
              </button>
            </div>
          </div>
        </div>

        <!-- 结构化标定表格 (纯正中文、等宽对齐、零版本号暴露) -->
        <div class="table-container">
          <table class="dps-table">
            <thead>
              <tr>
                <th style="width: 96px">工位编号</th>
                <th style="width: 82px">所属工区</th>
                <th style="width: 100px">标定状态</th>
                <th style="width: 125px">原点 X 偏置 (mm)</th>
                <th style="width: 125px">原点 Y 偏置 (mm)</th>
                <th style="width: 125px">原点 Z 偏置 (mm)</th>
                <th style="width: 115px">基准方位 R (°)</th>
                <th>标定备注说明</th>
                <th style="width: 150px">最后更新时间</th>
                <th style="width: 185px; text-align: center">操作</th>
              </tr>
            </thead>
            <tbody>
              <tr
                v-for="st in filteredStations"
                :key="st.stationId"
                :class="{ 'row-uncalibrated': isUncalibratedStation(st) }"
              >
                <td class="mono font-bold">{{ st.stationId }}</td>
                <td>
                  <span class="area-chip" :class="`area-chip--${st.area.toLowerCase()}`">
                    {{ st.area }}区
                  </span>
                </td>
                <td>
                  <StatusTag
                    :tone="isUncalibratedStation(st) ? 'warning' : 'success'"
                    :label="isUncalibratedStation(st) ? '待标定' : '已标定'"
                  />
                </td>
                <td class="mono">{{ formatCoord(st.originX) }}</td>
                <td class="mono">{{ formatCoord(st.originY) }}</td>
                <td class="mono">{{ formatCoord(st.originZ) }}</td>
                <td class="mono">{{ formatCoord(st.originR) }}</td>
                <td class="truncate-cell">{{ st.notes ?? '—' }}</td>
                <td class="text-muted font-11">
                  {{ st.updatedAt ? new Date(st.updatedAt).toLocaleString('zh-CN') : '—' }}
                </td>
                <td class="action-cell">
                  <button type="button" class="table-action-btn" @click="openStationEdit(st)">
                    示教/编辑
                  </button>
                  <button
                    type="button"
                    class="table-action-btn table-action-btn--ghost"
                    title="跳转至手动控制台并自动切换至该工区进行点动微调"
                    @click="navigateToManualTune(st)"
                  >
                    手动微调
                  </button>
                </td>
              </tr>
              <tr v-if="filteredStations.length === 0">
                <td colspan="10" class="empty-table-cell">当前筛选条件下暂无工位记录</td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>
    </div>

    <!-- 工位原点标定与示教抽屉/模态弹窗 -->
    <div
      v-if="editingStation"
      class="drawer-overlay"
      role="dialog"
      aria-modal="true"
      aria-labelledby="drawer-title"
    >
      <div class="drawer-box">
        <header class="drawer-head">
          <div class="drawer-head-lead">
            <span class="head-badge">原点示教</span>
            <h3 id="drawer-title">工位 {{ editingStation.stationId }} 物理世界原点偏置标定</h3>
          </div>
          <button type="button" class="drawer-close-btn" @click="closeStationEdit">✕</button>
        </header>

        <div class="drawer-body">
          <div class="teach-action-strip">
            <div class="teach-desc">
              <span>
                绑定遥测源：
                <strong>
                  {{
                    editingStation.area === 'A' ? '1号机械手 (ROBOT-01 · A区)' : '2号机械手 (ROBOT-02 · B区)'
                  }}
                </strong>
                ，当前坐标：
                <span class="mono">
                  <template v-if="getZoneTelemetry(editingStation.area).connected">
                    X={{ getZoneTelemetry(editingStation.area).X.toFixed(2) }}, Y={{
                      getZoneTelemetry(editingStation.area).Y.toFixed(2)
                    }}, Z={{ getZoneTelemetry(editingStation.area).Z.toFixed(2) }}, R={{
                      getZoneTelemetry(editingStation.area).R.toFixed(2)
                    }}
                  </template>
                  <template v-else>遥测未在线</template>
                </span>
              </span>
            </div>
            <IndustrialButton
              type="button"
              variant="default"
              class="touch-btn teach-big-btn"
              :disabled="!getZoneTelemetry(editingStation.area).connected"
              :disabled-reason="
                getZoneTelemetry(editingStation.area).connected
                  ? null
                  : '对应工区机械手遥测离线，请先确认设备在线后再读取坐标'
              "
              @click="teachInCurrentCoordinatesToStation"
            >
              一键读取机械手当前实时坐标填入
            </IndustrialButton>
          </div>

          <div class="drawer-form-grid">
            <div class="form-item">
              <label class="form-label" for="edit-x">原点 X0 偏置 (mm)</label>
              <input
                id="edit-x"
                v-model="stationDraft.originX"
                type="text"
                inputmode="decimal"
                class="dps-input mono"
              />
            </div>

            <div class="form-item">
              <label class="form-label" for="edit-y">原点 Y0 偏置 (mm)</label>
              <input
                id="edit-y"
                v-model="stationDraft.originY"
                type="text"
                inputmode="decimal"
                class="dps-input mono"
              />
            </div>

            <div class="form-item">
              <label class="form-label" for="edit-z">原点 Z0 偏置 (mm)</label>
              <input
                id="edit-z"
                v-model="stationDraft.originZ"
                type="text"
                inputmode="decimal"
                class="dps-input mono"
              />
            </div>

            <div class="form-item">
              <label class="form-label" for="edit-r">基准方位 R0 (°)</label>
              <input
                id="edit-r"
                v-model="stationDraft.originR"
                type="text"
                inputmode="decimal"
                class="dps-input mono"
              />
            </div>
          </div>

          <!-- 差异指示 -->
          <div class="diff-indicator-box">
            <span class="diff-label">标定变动差异对比：</span>
            <div class="diff-values-row mono font-12">
              <span>ΔX: {{ formatDiffCoord(stationDraft.originX, editingStation.originX) }} mm</span>
              <span>ΔY: {{ formatDiffCoord(stationDraft.originY, editingStation.originY) }} mm</span>
              <span>ΔZ: {{ formatDiffCoord(stationDraft.originZ, editingStation.originZ) }} mm</span>
              <span>ΔR: {{ formatDiffCoord(stationDraft.originR, editingStation.originR) }} °</span>
            </div>
          </div>

          <div class="form-item">
            <label class="form-label" for="edit-notes">标定审计备注</label>
            <textarea
              id="edit-notes"
              v-model="stationDraft.notes"
              rows="3"
              class="dps-textarea"
              placeholder="请输入标定修改原因或现场对齐依据（如：101号工位地面沉降微调标定）"
            />
          </div>
        </div>

        <footer class="drawer-foot">
          <IndustrialButton type="button" variant="default" @click="closeStationEdit">
            取消
          </IndustrialButton>
          <IndustrialButton
            type="button"
            variant="primary"
            class="touch-btn confirm-save-btn"
            :busy="saving"
            @click="saveStationCalibration"
          >
            确认保存工位偏置
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 高风险工程标定二次重认证对话框 -->
    <HighRiskConfirmDialog
      :open="highRiskDialog.open"
      :title="highRiskDialog.title"
      :target="highRiskDialog.target"
      :current-state="highRiskDialog.currentState"
      :impact="highRiskDialog.impact"
      :requires-reason="true"
      :requires-reauthentication="highRiskDialog.requiresReauth"
      :default-reason="highRiskDialog.defaultReason"
      :external-error="highRiskDialog.error"
      :external-busy="highRiskDialog.busy"
      external-busy-text="正在验证凭据并写入标定基线..."
      @close="closeHighRiskDialog"
      @confirm="onHighRiskConfirm"
    />
  </div>
</template>

<style scoped>
.calibration-page {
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

.page-head-actions {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.touch-btn {
  min-height: var(--dps-touch, 46px);
  height: var(--dps-touch, 46px);
  box-sizing: border-box;
}

/* 双机械手实时遥测监视面板 */
.telemetry-dual-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(360px, 1fr));
  gap: 14px;
  width: 100%;
  box-sizing: border-box;
}

.telemetry-robot-card {
  padding: 12px 14px;
  gap: 10px;
}

.telemetry-robot-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
}

.monitor-left {
  display: flex;
  align-items: center;
  gap: 8px;
}

.monitor-badge {
  padding: 2px 8px;
  background: color-mix(in srgb, var(--dps-primary) 12%, var(--dps-surface));
  border: 1px solid var(--dps-primary);
  color: var(--dps-primary-strong, var(--dps-primary));
  font-size: 11px;
  font-weight: 750;
  border-radius: 3px;
}

.monitor-badge--a {
  background: color-mix(in srgb, var(--dps-info) 12%, var(--dps-surface));
  border-color: var(--dps-info);
  color: var(--dps-info);
}

.monitor-title {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-text);
}

.monitor-coords-row {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 8px;
}

.coord-pill {
  display: inline-flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 4px;
  padding: 6px 10px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  min-width: 0;
  box-sizing: border-box;
}

.coord-axis {
  font-size: 11px;
  font-weight: 700;
  color: var(--dps-muted);
  font-family: var(--dps-font-mono);
}

.coord-val {
  font-size: 13px;
  font-weight: 750;
  color: var(--dps-info);
  font-family: var(--dps-font-mono);
  white-space: nowrap;
}

html[data-theme='dark'] .coord-val {
  text-shadow: 0 0 6px color-mix(in srgb, var(--dps-info) 40%, transparent);
}

/* 标定内容网格 */
.calibration-layout-grid {
  display: flex;
  flex-direction: column;
  gap: 16px;
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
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

/* 抓取点基准网格 */
.pick-baselines-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(320px, 1fr));
  gap: 14px;
  width: 100%;
  box-sizing: border-box;
}

.pick-item-box {
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  padding: 12px;
  display: flex;
  flex-direction: column;
  gap: 10px;
  min-width: 0;
  box-sizing: border-box;
}

.pick-item-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.pick-title {
  font-size: 13px;
  font-weight: 750;
  color: var(--dps-text);
}

.teach-in-btn {
  height: 30px;
  min-height: 30px;
  font-size: 11px;
}

.pick-form-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(120px, 1fr));
  gap: 10px;
}

.form-item {
  display: flex;
  flex-direction: column;
  gap: 5px;
  min-width: 0;
  box-sizing: border-box;
}

.form-label {
  font-size: 11px;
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
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  font-size: 13px;
  color: var(--dps-text);
  transition: border-color 120ms ease;
}

.dps-input:focus {
  outline: none;
  border-color: var(--dps-primary);
}

.notes-input {
  font-size: 12px;
}

.pick-item-locating {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 8px 0;
  border-top: 1px dashed color-mix(in srgb, currentcolor 16%, transparent);
}

.locating-toggle {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  font-size: 0.92em;
}

.locating-hint {
  margin: 0;
  font-size: 0.85em;
  opacity: 0.75;
}

.pick-item-footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
  margin-top: 4px;
}

.audit-info {
  font-size: 11px;
  color: var(--dps-muted);
}

.save-pick-btn {
  min-width: 130px;
}

/* 标定表格 */
.seg-pill-group {
  display: inline-flex;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  padding: 2px;
  flex-wrap: wrap;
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

.table-container {
  width: 100%;
  overflow-x: auto;
  box-sizing: border-box;
}

.dps-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
  text-align: left;
}

.dps-table th,
.dps-table td {
  padding: 8px 10px;
  border-bottom: 1px solid var(--dps-border);
  box-sizing: border-box;
}

.dps-table th {
  background: var(--dps-surface-2);
  color: var(--dps-muted);
  font-weight: 700;
  font-size: 11px;
}

.dps-table tbody tr:hover {
  background: color-mix(in srgb, var(--dps-primary) 4%, var(--dps-surface));
}

.row-uncalibrated {
  background: color-mix(in srgb, var(--dps-warning) 5%, transparent);
}

.empty-table-cell {
  text-align: center;
  padding: 24px 12px;
  color: var(--dps-muted);
}

.font-bold {
  font-weight: 750;
}

.font-11 {
  font-size: 11px;
}

.font-12 {
  font-size: 12px;
}

.area-chip {
  padding: 2px 6px;
  border-radius: 3px;
  font-size: 11px;
  font-weight: 700;
}

.area-chip--a {
  background: color-mix(in srgb, var(--dps-info) 14%, var(--dps-surface));
  color: var(--dps-info);
}

.area-chip--b {
  background: color-mix(in srgb, var(--dps-primary) 14%, var(--dps-surface));
  color: var(--dps-primary-strong, var(--dps-primary));
}

.truncate-cell {
  max-width: 180px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--dps-muted);
}

.text-muted {
  color: var(--dps-muted);
}

.action-cell {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
}

.table-action-btn {
  height: 28px;
  min-height: 28px;
  padding: 0 10px;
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

.table-action-btn--ghost {
  background: transparent;
  color: var(--dps-muted);
}

.table-action-btn:hover {
  border-color: var(--dps-primary);
  color: var(--dps-primary-strong, var(--dps-primary));
  background: color-mix(in srgb, var(--dps-primary) 8%, var(--dps-surface));
}

/* 编辑/示教抽屉 */
.drawer-overlay {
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

.drawer-box {
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 6px;
  width: 100%;
  max-width: 520px;
  box-shadow: var(--dps-shadow);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.drawer-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 12px 16px;
  background: linear-gradient(var(--dps-surface), var(--dps-surface-2));
  border-bottom: 1px solid var(--dps-border);
}

.drawer-head-lead {
  display: flex;
  align-items: center;
  gap: 8px;
}

.drawer-head h3 {
  margin: 0;
  font-size: 14px;
  font-weight: 750;
}

.drawer-close-btn {
  border: none;
  background: transparent;
  font-size: 16px;
  cursor: pointer;
  color: var(--dps-muted);
}

.drawer-body {
  padding: 16px;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.teach-action-strip {
  background: color-mix(in srgb, var(--dps-primary) 8%, var(--dps-surface));
  border: 1px dashed var(--dps-primary);
  border-radius: 4px;
  padding: 10px 12px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.teach-desc {
  font-size: 12px;
  color: var(--dps-text);
  line-height: 1.4;
}

.teach-big-btn {
  width: 100%;
}

.drawer-form-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
}

.diff-indicator-box {
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  padding: 8px 12px;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.diff-label {
  font-size: 11px;
  color: var(--dps-muted);
  font-weight: 600;
}

.diff-values-row {
  display: flex;
  justify-content: space-between;
  gap: 8px;
  color: var(--dps-text);
}

.dps-textarea {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
  padding: 8px 10px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  font-size: 12px;
  color: var(--dps-text);
  resize: vertical;
}

.dps-textarea:focus {
  outline: none;
  border-color: var(--dps-primary);
}

.drawer-foot {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 10px;
  padding: 12px 16px;
  background: var(--dps-surface-2);
  border-top: 1px solid var(--dps-border);
}

.confirm-save-btn {
  min-width: 140px;
}

.mono {
  font-family: var(--dps-font-mono);
}
</style>
