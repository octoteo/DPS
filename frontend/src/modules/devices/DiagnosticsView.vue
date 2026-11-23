<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useServices } from '@/app/use-services'
import DataTable from '@/components/DataTable.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import PeripheralObservabilityCard from './components/PeripheralObservabilityCard.vue'
import type {
  DeviceDiagnosticsResponse,
  DeviceLedgerItem,
  DeviceWriteAuditItem,
} from '@/contracts/production'
import { resolvePointChineseName } from './point-naming'

const route = typeof useRoute === 'function' ? useRoute() : undefined
const router = typeof useRouter === 'function' ? useRouter() : undefined
const services = useServices()
const isDev = import.meta.env.DEV

function triggerSimDock(): void {
  if (isDev) {
    window.dispatchEvent(
      new CustomEvent('dps:open-sim-dock', {
        detail: { deviceId: selectedDeviceId.value },
      }),
    )
  }
}

const devices = ref<DeviceLedgerItem[]>([])
const selectedDeviceId = ref<string>('')
const diagnostics = ref<DeviceDiagnosticsResponse | null>(null)
const loadingDevices = ref(false)
const polling = ref(false)
const pollError = ref<string | null>(null)

// 诊断快照手动刷新状态
const refreshing = ref(false)
const refreshResult = ref<{ durationMs: number; success: boolean; message: string } | null>(null)

// 点位检索状态（已彻底移除未经 Command Contract 的虚假写入调试状态）
const pointSearch = ref('')

// 写审计结果过滤
const auditFilter = ref<'' | 'Success' | 'Failed'>('')

// 判断当前选中的设备是否为外设（称重机或读码器）
const isPeripheralDevice = computed(() => {
  if (!diagnostics.value) return false
  const t = (diagnostics.value.deviceType || '').toLowerCase()
  const id = (diagnostics.value.deviceId || '').toUpperCase()
  return (
    t === 'scale' ||
    t.includes('scanner') ||
    t.includes('camera') ||
    id.includes('SCALE') ||
    id.includes('CAM')
  )
})

let activeAbortController: AbortController | null = null
let pollTimer: ReturnType<typeof setTimeout> | null = null
let pollGeneration = 0
let manualRefreshSeq = 0

type AuditRow = DeviceWriteAuditItem & {
  timeDisplay?: unknown
  resultDisplay?: unknown
}

const auditColumns: { key: Extract<keyof AuditRow, string>; label: string }[] = [
  { key: 'timeDisplay', label: '请求时间' },
  { key: 'operationKind', label: '操作类型' },
  { key: 'logicalKey', label: '逻辑点位/方法' },
  { key: 'valueSummary', label: '写入数据摘要' },
  { key: 'durationMs', label: '耗时 (毫秒)' },
  { key: 'protocolStatus', label: '底层协议状态' },
  { key: 'resultDisplay', label: '执行结果' },
]

interface DiagnosticPointItem {
  key: string
  name: string
  accessMode: string
  type: string
  address: string
}

interface KnownPointMeta {
  type: string
  accessMode: 'ReadOnly' | 'WriteOnly' | 'ReadWrite'
}

// 依据 Device Profile 规范映射点位静态元数据
const KNOWN_PROFILE_POINTS: Record<string, Record<string, KnownPointMeta>> = {
  'CodeReader.V1': {
    'Status.Ready': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Fault': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Data.LastCode': { type: 'String', accessMode: 'ReadOnly' },
    'Data.LastReadTime': { type: 'DateTime', accessMode: 'ReadOnly' },
  },
  'Scale.V1': {
    'Status.Ready': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Stable': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Fault': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Data.Weight': { type: 'Double', accessMode: 'ReadOnly' },
    'Data.Unit': { type: 'String', accessMode: 'ReadOnly' },
  },
  'Conveyor.V1': {
    'Watchdog.Heartbeat': { type: 'Int16', accessMode: 'ReadWrite' },
    'Station3011.ScanRequest': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Station3011.Barcode': { type: 'String', accessMode: 'ReadWrite' },
    'Station3011.ScanResult': { type: 'Int16', accessMode: 'ReadWrite' },
    'Station3011.Status': { type: 'Int16', accessMode: 'ReadOnly' },
    'Station3012.ScaleRequest': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Station3012.Weight': { type: 'Single', accessMode: 'ReadWrite' },
    'Station3012.WeightResult': { type: 'Int16', accessMode: 'ReadWrite' },
    'Station3012.Status': { type: 'Int16', accessMode: 'ReadOnly' },
    'Station3022.ScanRequest': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Station3022.Barcode': { type: 'String', accessMode: 'ReadWrite' },
    'Station3022.ScanResult': { type: 'Int16', accessMode: 'ReadWrite' },
    'Station3022.Status': { type: 'Int16', accessMode: 'ReadOnly' },
    'Station3026.RoutingDirection': { type: 'Int16', accessMode: 'ReadWrite' },
    'Station3026.RoutingResult': { type: 'Int16', accessMode: 'ReadWrite' },
    'Station3026.Status': { type: 'Int16', accessMode: 'ReadOnly' },
    'Station3028.PickRequest': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Station3028.Barcode': { type: 'String', accessMode: 'ReadWrite' },
    'Station3028.PickComplete': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Station3028.Status': { type: 'Int16', accessMode: 'ReadOnly' },
    'Station3032.PickRequest': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Station3032.Barcode': { type: 'String', accessMode: 'ReadWrite' },
    'Station3032.PickComplete': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Station3032.Status': { type: 'Int16', accessMode: 'ReadOnly' },
    'Recipe.Length': { type: 'Single', accessMode: 'ReadWrite' },
    'Recipe.Width': { type: 'Single', accessMode: 'ReadWrite' },
    'Recipe.Height': { type: 'Single', accessMode: 'ReadWrite' },
    'Recipe.Pattern': { type: 'Int32', accessMode: 'ReadWrite' },
    'Recipe.Quantity': { type: 'Int32', accessMode: 'ReadWrite' },
    'Recipe.ReadLength': { type: 'Single', accessMode: 'ReadOnly' },
    'Recipe.ReadWidth': { type: 'Single', accessMode: 'ReadOnly' },
    'Recipe.ReadHeight': { type: 'Single', accessMode: 'ReadOnly' },
    'Recipe.ReadPattern': { type: 'Int32', accessMode: 'ReadOnly' },
    'Recipe.ReadQuantity': { type: 'Int32', accessMode: 'ReadOnly' },
    'Recipe.ReadProductModel': { type: 'String', accessMode: 'ReadOnly' },
    'Recipe.ReadProductSpec': { type: 'String', accessMode: 'ReadOnly' },
    'Recipe.ReadProductColor': { type: 'String', accessMode: 'ReadOnly' },
    'Recipe.ReadPackagingMethod': { type: 'String', accessMode: 'ReadOnly' },
    'Recipe.ReadPackagingSpec': { type: 'String', accessMode: 'ReadOnly' },
    'Status.Running': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Fault': { type: 'Boolean', accessMode: 'ReadOnly' },
    Speed: { type: 'Double', accessMode: 'ReadOnly' },
  },
  'GantryRobot.V1': {
    'Status.Ready': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Running': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Fault': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Status.AutoMode': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Request.Seq': { type: 'UInt32', accessMode: 'ReadWrite' },
    'Response.AcceptedSeq': { type: 'UInt32', accessMode: 'ReadOnly' },
    'Response.RejectedSeq': { type: 'UInt32', accessMode: 'ReadOnly' },
    'Execution.DoneSeq': { type: 'UInt32', accessMode: 'ReadOnly' },
    'Position.X': { type: 'Double', accessMode: 'ReadOnly' },
    'Position.Y': { type: 'Double', accessMode: 'ReadOnly' },
    'Position.Z': { type: 'Double', accessMode: 'ReadOnly' },
    'Position.R': { type: 'Double', accessMode: 'ReadOnly' },
  },
  'PlcHandshake.V1': {
    'Inspection.QrReqSeq': { type: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.ScaleReqSeq': { type: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.ScaleBarcode': { type: 'String', accessMode: 'ReadOnly' },
    'Inspection.DoneSeq': { type: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.DoneDecision': { type: 'String', accessMode: 'ReadOnly' },
    'Inspection.RoutingReqSeq': { type: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.RoutingBarcode': { type: 'String', accessMode: 'ReadOnly' },
    'Inspection.RoutingDoneSeq': { type: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.RoutingDoneRoute': { type: 'String', accessMode: 'ReadOnly' },
    'Inspection.PickReqSeq': { type: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PickBarcode': { type: 'String', accessMode: 'ReadOnly' },
    'Inspection.PickArea': { type: 'String', accessMode: 'ReadOnly' },
    'Inspection.PickAcceptedSeq': { type: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PickDoneSeq': { type: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PickDoneResult': { type: 'String', accessMode: 'ReadOnly' },
    'Inspection.PlaceAcceptedSeq': { type: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PlaceDoneSeq': { type: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PlaceDoneResult': { type: 'String', accessMode: 'ReadOnly' },
    'Response.QrBarcode': { type: 'String', accessMode: 'WriteOnly' },
    'Response.QrRejectReason': { type: 'String', accessMode: 'WriteOnly' },
    'Response.QrResultSeq': { type: 'Int64', accessMode: 'WriteOnly' },
    'Response.WeightDecision': { type: 'String', accessMode: 'WriteOnly' },
    'Response.WeightReason': { type: 'String', accessMode: 'WriteOnly' },
    'Response.WeightResultSeq': { type: 'Int64', accessMode: 'WriteOnly' },
    'Response.RoutingBarcode': { type: 'String', accessMode: 'WriteOnly' },
    'Response.RoutingRejectReason': { type: 'String', accessMode: 'WriteOnly' },
    'Response.RoutingResultSeq': { type: 'Int64', accessMode: 'WriteOnly' },
    'Response.RoutingRoute': { type: 'String', accessMode: 'WriteOnly' },
    'Response.PickTaskSeq': { type: 'Int64', accessMode: 'WriteOnly' },
    'Response.PickTaskBarcode': { type: 'String', accessMode: 'WriteOnly' },
    'Response.PickTaskArea': { type: 'String', accessMode: 'WriteOnly' },
    'Response.PlaceTaskSeq': { type: 'Int64', accessMode: 'WriteOnly' },
    'Response.PlaceTaskStationId': { type: 'String', accessMode: 'WriteOnly' },
    'Response.PlaceTaskRoute': { type: 'String', accessMode: 'WriteOnly' },
    'Response.PlaceTaskPlacement': { type: 'String', accessMode: 'WriteOnly' },
  },
  'PalletizerRobot.V1': {
    'Task.A.Request': { type: 'Boolean', accessMode: 'WriteOnly' },
    'Task.A.CommandId': { type: 'Int32', accessMode: 'WriteOnly' },
    'Task.A.PickCoordX': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.A.PickCoordY': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.A.PickCoordZ': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.A.PickCoordR': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.A.PrePlaceCoordX': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.A.PrePlaceCoordY': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.A.PrePlaceCoordZ': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.A.PrePlaceCoordR': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.A.TargetCoordX': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.A.TargetCoordY': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.A.TargetCoordZ': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.A.TargetCoordR': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.A.BoxCode': { type: 'String', accessMode: 'WriteOnly' },
    'Task.A.PalletCode': { type: 'String', accessMode: 'WriteOnly' },
    'Task.A.TargetLayer': { type: 'Int32', accessMode: 'WriteOnly' },
    'Task.A.TargetBox': { type: 'Int32', accessMode: 'WriteOnly' },
    'Task.A.TotalLayers': { type: 'Int32', accessMode: 'WriteOnly' },
    'Task.A.TotalBoxes': { type: 'Int32', accessMode: 'WriteOnly' },
    'Task.A.SuctionCups': { type: 'Int32', accessMode: 'WriteOnly' },
    'Task.A.ReplyRequest': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Task.A.ReplyCommandId': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.A.EchoPickCoordX': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoPickCoordY': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoPickCoordZ': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoPickCoordR': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoPrePlaceCoordX': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoPrePlaceCoordY': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoPrePlaceCoordZ': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoPrePlaceCoordR': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoTargetCoordX': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoTargetCoordY': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoTargetCoordZ': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoTargetCoordR': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoBoxCode': { type: 'String', accessMode: 'ReadOnly' },
    'Task.A.EchoPalletCode': { type: 'String', accessMode: 'ReadOnly' },
    'Task.A.EchoTargetLayer': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.A.EchoTargetBox': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.A.EchoTotalLayers': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.A.EchoTotalBoxes': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.A.EchoSuctionCups': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.A.TaskStatus': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.A.ErrorCode': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.Request': { type: 'Boolean', accessMode: 'WriteOnly' },
    'Task.B.CommandId': { type: 'Int32', accessMode: 'WriteOnly' },
    'Task.B.PickCoordX': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.B.PickCoordY': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.B.PickCoordZ': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.B.PickCoordR': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.B.PrePlaceCoordX': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.B.PrePlaceCoordY': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.B.PrePlaceCoordZ': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.B.PrePlaceCoordR': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.B.TargetCoordX': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.B.TargetCoordY': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.B.TargetCoordZ': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.B.TargetCoordR': { type: 'Double', accessMode: 'WriteOnly' },
    'Task.B.BoxCode': { type: 'String', accessMode: 'WriteOnly' },
    'Task.B.PalletCode': { type: 'String', accessMode: 'WriteOnly' },
    'Task.B.TargetLayer': { type: 'Int32', accessMode: 'WriteOnly' },
    'Task.B.TargetBox': { type: 'Int32', accessMode: 'WriteOnly' },
    'Task.B.TotalLayers': { type: 'Int32', accessMode: 'WriteOnly' },
    'Task.B.TotalBoxes': { type: 'Int32', accessMode: 'WriteOnly' },
    'Task.B.SuctionCups': { type: 'Int32', accessMode: 'WriteOnly' },
    'Task.B.ReplyRequest': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Task.B.ReplyCommandId': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.EchoPickCoordX': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoPickCoordY': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoPickCoordZ': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoPickCoordR': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoPrePlaceCoordX': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoPrePlaceCoordY': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoPrePlaceCoordZ': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoPrePlaceCoordR': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoTargetCoordX': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoTargetCoordY': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoTargetCoordZ': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoTargetCoordR': { type: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoBoxCode': { type: 'String', accessMode: 'ReadOnly' },
    'Task.B.EchoPalletCode': { type: 'String', accessMode: 'ReadOnly' },
    'Task.B.EchoTargetLayer': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.EchoTargetBox': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.EchoTotalLayers': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.EchoTotalBoxes': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.EchoSuctionCups': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.TaskStatus': { type: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.ErrorCode': { type: 'Int32', accessMode: 'ReadOnly' },
    // 码垛物理西门子 S7-1500 PLC 心跳点位类型为 Int16
    'Watchdog.Heartbeat': { type: 'Int16', accessMode: 'WriteOnly' },
    'PalletStation.Codes': { type: 'String[]', accessMode: 'WriteOnly' },
    'PalletStation.Statuses': { type: 'Boolean[]', accessMode: 'WriteOnly' },
    'PalletStation.TotalLayers': { type: 'Int32[]', accessMode: 'WriteOnly' },
    'PalletStation.TotalBoxes': { type: 'Int32[]', accessMode: 'WriteOnly' },
    'PalletStation.CurrentLayers': { type: 'Int32[]', accessMode: 'WriteOnly' },
    'PalletStation.CurrentBoxes': { type: 'Int32[]', accessMode: 'WriteOnly' },
    // A区专属 (正交体系)
    'Status.A.Online': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Status.A.RunState': { type: 'Int32', accessMode: 'ReadOnly' },
    'Position.A.ActualX': { type: 'Double', accessMode: 'ReadOnly' },
    'Position.A.ActualY': { type: 'Double', accessMode: 'ReadOnly' },
    'Position.A.ActualZ': { type: 'Double', accessMode: 'ReadOnly' },
    'Position.A.ActualR': { type: 'Double', accessMode: 'ReadOnly' },
    'Pallet.A.CurrentCode': { type: 'String', accessMode: 'ReadOnly' },
    'Pallet.A.CurrentTotalLayers': { type: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.A.CurrentTotalBoxes': { type: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.A.CurrentLayer': { type: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.A.CurrentBox': { type: 'Int32', accessMode: 'ReadOnly' },

    // B区专属 (正交体系)
    'Status.B.Online': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Status.B.RunState': { type: 'Int32', accessMode: 'ReadOnly' },
    'Position.B.ActualX': { type: 'Double', accessMode: 'ReadOnly' },
    'Position.B.ActualY': { type: 'Double', accessMode: 'ReadOnly' },
    'Position.B.ActualZ': { type: 'Double', accessMode: 'ReadOnly' },
    'Position.B.ActualR': { type: 'Double', accessMode: 'ReadOnly' },
    'Pallet.B.CurrentCode': { type: 'String', accessMode: 'ReadOnly' },
    'Pallet.B.CurrentTotalLayers': { type: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.B.CurrentTotalBoxes': { type: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.B.CurrentLayer': { type: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.B.CurrentBox': { type: 'Int32', accessMode: 'ReadOnly' },

    // 兼容别名
    'Alarm.A.StopAlarms': { type: 'Boolean[]', accessMode: 'ReadOnly' },
    'Alarm.A.WarningAlarms': { type: 'Boolean[]', accessMode: 'ReadOnly' },
    'Alarm.B.StopAlarms': { type: 'Boolean[]', accessMode: 'ReadOnly' },
    'Alarm.B.WarningAlarms': { type: 'Boolean[]', accessMode: 'ReadOnly' },
    'Alarm.A.Dialog': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Alarm.A.ConfirmBtn': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Alarm.A.CancelBtn': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Status.A.CurrentBoxCode': { type: 'String', accessMode: 'ReadOnly' },
    'Alarm.B.Dialog': { type: 'Boolean', accessMode: 'ReadOnly' },
    'Alarm.B.ConfirmBtn': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Alarm.B.CancelBtn': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Status.B.CurrentBoxCode': { type: 'String', accessMode: 'ReadOnly' },
    'IO.A.Input.Start': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Start': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Stop': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Stop': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.EmergencyStop': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.EmergencyStop': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.AlarmReset': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.AlarmReset': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Interlock': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Interlock': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.CameraAlarm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.CameraAlarm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare1': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare1': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare2': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare2': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare3': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare3': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.MaterialPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.MaterialPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.MaterialPress1': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.MaterialPress1': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.MaterialPress2': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.MaterialPress2': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A101.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B101.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A101.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B101.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A101.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B101.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare4': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare4': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A102.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B102.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A102.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B102.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A102.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B102.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare5': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare5': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A103.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B103.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A103.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B103.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A103.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B103.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare6': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare6': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A104.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B104.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A104.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B104.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A104.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B104.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare7': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare7': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A105.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B105.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A105.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B105.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A105.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B105.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare8': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare8': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A106.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B106.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A106.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B106.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A106.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B106.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare9': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare9': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A107.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B107.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A107.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B107.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A107.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B107.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare10': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare10': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A108.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B108.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A108.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B108.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A108.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B108.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare11': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare11': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A109.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B109.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A109.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B109.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A109.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B109.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare12': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare12': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A110.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B110.Confirm': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A110.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B110.ClearPallet': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A110.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B110.PalletPresent': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare13': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare13': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare14': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare14': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare15': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare15': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare16': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare16': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare17': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare17': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare18': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare18': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare19': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare19': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare20': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare20': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare21': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare21': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare22': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare22': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare23': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare23': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare24': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare24': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare25': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare25': { type: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Output.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.YellowLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.YellowLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Interlock': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Interlock': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare1': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare1': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare2': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare2': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare3': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare3': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A101.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B101.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A101.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B101.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A101.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B101.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A101.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B101.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A102.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B102.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A102.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B102.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A102.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B102.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A102.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B102.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A103.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B103.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A103.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B103.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A103.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B103.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A103.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B103.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A104.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B104.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A104.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B104.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A104.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B104.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A104.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B104.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A105.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B105.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A105.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B105.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A105.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B105.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A105.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B105.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A106.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B106.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A106.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B106.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A106.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B106.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A106.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B106.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A107.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B107.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A107.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B107.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A107.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B107.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A107.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B107.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A108.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B108.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A108.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B108.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A108.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B108.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A108.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B108.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A109.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B109.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A109.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B109.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A109.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B109.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A109.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B109.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A110.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B110.GreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A110.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B110.RedLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A110.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B110.Buzzer': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A110.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B110.ButtonGreenLight': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Robot.Vacuum1': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Robot.Vacuum1': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Robot.BreakVacuum1': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Robot.BreakVacuum1': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Robot.Vacuum2': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Robot.Vacuum2': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Robot.BreakVacuum2': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Robot.BreakVacuum2': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Robot.Vacuum3': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Robot.Vacuum3': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Robot.BreakVacuum3': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Robot.BreakVacuum3': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare4': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare4': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare5': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare5': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare6': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare6': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare7': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare7': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare8': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare8': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare9': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare9': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare10': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare10': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare11': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare11': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare12': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare12': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare13': { type: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare13': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Param.X1.FastSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X1.SlowSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X1.ManualSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X1.Acceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X1.Deceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X1.PositiveSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X1.NegativeSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X1.Calibrate': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Param.Y1.FastSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.SlowSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.ManualSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.Acceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.Deceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.PositiveSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.NegativeSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.Calibrate': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Param.Z1.FastSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.SlowSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.ManualSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.Acceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.Deceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.PositiveSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.NegativeSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.Calibrate': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Param.R1.FastSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.SlowSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.ManualSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.Acceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.Deceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.PositiveSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.NegativeSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.Calibrate': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Param.X2.FastSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.SlowSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.ManualSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.Acceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.Deceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.PositiveSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.NegativeSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.Calibrate': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Param.Y2.FastSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.SlowSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.ManualSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.Acceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.Deceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.PositiveSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.NegativeSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.Calibrate': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Param.Z2.FastSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.SlowSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.ManualSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.Acceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.Deceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.PositiveSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.NegativeSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.Calibrate': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Param.R2.FastSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.SlowSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.ManualSpeed': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.Acceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.Deceleration': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.PositiveSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.NegativeSoftLimit': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.Calibrate': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Param.X1.StandbyPosition': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.StandbyPosition': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.StandbyPosition': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.StandbyPosition': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.StandbyPosition': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.StandbyPosition': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.StandbyPosition': { type: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.StandbyPosition': { type: 'Double', accessMode: 'ReadWrite' },
    'Manual.X1.Forward': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.X1.Reverse': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Y1.Forward': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Y1.Reverse': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Z1.Forward': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Z1.Reverse': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.R1.Forward': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.R1.Reverse': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.X2.Forward': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.X2.Reverse': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Y2.Forward': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Y2.Reverse': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Z2.Forward': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Z2.Reverse': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.R2.Forward': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.R2.Reverse': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.Vacuum1': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.BreakVacuum1': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.Vacuum2': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.BreakVacuum2': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.Vacuum3': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.BreakVacuum3': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.Vacuum1': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.BreakVacuum1': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.Vacuum2': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.BreakVacuum2': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.Vacuum3': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.BreakVacuum3': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.FlowReset': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.AxisEnable': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.StopHmi': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.FlowReset': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.AxisEnable': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.StopHmi': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.JogDistance': { type: 'Double', accessMode: 'ReadWrite' },
    'Manual.A.JogMode': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.JogDistance': { type: 'Double', accessMode: 'ReadWrite' },
    'Manual.B.JogMode': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.TargetCoordX': { type: 'Double', accessMode: 'ReadWrite' },
    'Manual.A.TargetCoordY': { type: 'Double', accessMode: 'ReadWrite' },
    'Manual.A.TargetCoordZ': { type: 'Double', accessMode: 'ReadWrite' },
    'Manual.A.TargetCoordR': { type: 'Double', accessMode: 'ReadWrite' },
    'Manual.A.TriggerPositioning': { type: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.TargetCoordX': { type: 'Double', accessMode: 'ReadWrite' },
    'Manual.B.TargetCoordY': { type: 'Double', accessMode: 'ReadWrite' },
    'Manual.B.TargetCoordZ': { type: 'Double', accessMode: 'ReadWrite' },
    'Manual.B.TargetCoordR': { type: 'Double', accessMode: 'ReadWrite' },
    'Manual.B.TriggerPositioning': { type: 'Boolean', accessMode: 'ReadWrite' },
  },
}

const currentDeviceItem = computed(() => {
  return devices.value.find((d) => d.deviceId === selectedDeviceId.value) ?? null
})

function safeString(val: unknown, fallback = '—'): string {
  if (typeof val === 'string' && val.trim().length > 0) return val
  if (typeof val === 'number' || typeof val === 'boolean') return String(val)
  return fallback
}

// 从设备绑定及 Device Profile 中解析点位列表
const configuredPoints = computed<DiagnosticPointItem[]>(() => {
  if (!currentDeviceItem.value?.bindingProfile) return []
  try {
    const raw = (
      typeof currentDeviceItem.value.bindingProfile === 'string'
        ? JSON.parse(currentDeviceItem.value.bindingProfile)
        : currentDeviceItem.value.bindingProfile
    ) as Record<string, unknown>
    const pointsObj = (raw.points && typeof raw.points === 'object' ? raw.points : {}) as Record<
      string,
      Record<string, unknown>
    >
    const devProfile = currentDeviceItem.value.deviceProfile
    const profilePoints = KNOWN_PROFILE_POINTS[devProfile] ?? {}

    const formatAddress = (val: unknown): string | undefined => {
      if (typeof val === 'number' || typeof val === 'string') {
        return String(val)
      }
      if (val && typeof val === 'object' && 'address' in val) {
        const inner = val.address
        if (typeof inner === 'number' || typeof inner === 'string') {
          return String(inner)
        }
      }
      return undefined
    }

    return Object.entries(pointsObj).map(([k, v]) => {
      // 物理地址：OPC UA 取 nodeId，Modbus 取 address，CustomTcp 取 source，兼顾 sourceKey
      const node =
        (typeof v.nodeId === 'string' ? v.nodeId : undefined) ??
        formatAddress(v.address) ??
        (typeof v.source === 'string' ? v.source : undefined) ??
        (typeof v.sourceKey === 'string' ? v.sourceKey : undefined)
      const meta = profilePoints[k]
      // 类型：优先取 Binding/数据库权威声明（v.dataType/v.type），其次回退至 Profile 静态声明，最后由逻辑键名推导
      const dType =
        v.dataType ??
        v.type ??
        meta?.type ??
        (k.endsWith('Seq') ? 'UInt32' : k.includes('Barcode') || k.includes('Code') ? 'String' : 'String')
      // 权限：优先取 Profile，若未定义则安全回退为只读（ReadOnly），严禁默认 ReadWrite
      const mode = meta?.accessMode ?? v.accessMode ?? v.AccessMode ?? 'ReadOnly'
      const ptCustomName = typeof v.name === 'string' ? v.name : undefined
      const ptName = resolvePointChineseName(k, devProfile, ptCustomName)

      return {
        key: k,
        name: ptName,
        accessMode: safeString(mode, 'ReadOnly'),
        type: safeString(dType, 'String'),
        address: safeString(node),
      }
    })
  } catch {
    return []
  }
})

const filteredPoints = computed(() => {
  const kw = pointSearch.value.trim().toLowerCase()
  if (!kw) return configuredPoints.value
  return configuredPoints.value.filter(
    (p) =>
      p.name.toLowerCase().includes(kw) ||
      p.key.toLowerCase().includes(kw) ||
      p.address.toLowerCase().includes(kw),
  )
})

function isTransportSuccess(status: string): boolean {
  return status === 'ProtocolSucceeded' || status === 'Success'
}

function formatTransportStatus(
  status: string,
  protocolStatus?: string | null,
): { tone: 'success' | 'danger' | 'warning' | 'info'; label: string } {
  if (isTransportSuccess(status)) {
    return { tone: 'success', label: '传输成功' }
  }
  switch (status) {
    case 'ProtocolRejected':
      return { tone: 'danger', label: '协议拒绝' }
    case 'TimedOut':
      return { tone: 'danger', label: '传输超时' }
    case 'ConnectionLost':
      return { tone: 'danger', label: '连接中断' }
    case 'Queued':
      return { tone: 'info', label: '排队中' }
    case 'Sending':
      return { tone: 'info', label: '发送中' }
    default:
      return {
        tone: 'danger',
        label: protocolStatus ? `传输失败 (${protocolStatus})` : '传输失败',
      }
  }
}

const filteredAudits = computed<AuditRow[]>(() => {
  if (!diagnostics.value) return []
  const list = diagnostics.value.latestWriteAudits as AuditRow[]
  if (!auditFilter.value) return list
  if (auditFilter.value === 'Success') {
    return list.filter((a) => isTransportSuccess(a.resultTransportStatus))
  }
  return list.filter((a) => !isTransportSuccess(a.resultTransportStatus))
})

onMounted(async () => {
  await loadDeviceList()
  const queryId = typeof route?.query.deviceId === 'string' ? route.query.deviceId : ''
  if (queryId && devices.value.some((d) => d.deviceId === queryId)) {
    selectedDeviceId.value = queryId
  } else if (devices.value.length > 0 && !selectedDeviceId.value) {
    selectedDeviceId.value = devices.value[0]?.deviceId ?? ''
  }
})

onBeforeUnmount(() => {
  stopPolling()
})

if (route) {
  watch(
    () => route.query.deviceId,
    (newQueryId) => {
      if (typeof newQueryId === 'string' && newQueryId && newQueryId !== selectedDeviceId.value) {
        if (devices.value.some((d) => d.deviceId === newQueryId)) {
          selectedDeviceId.value = newQueryId
        }
      }
    },
  )
}

watch(selectedDeviceId, (newId) => {
  stopPolling()
  manualRefreshSeq++
  diagnostics.value = null
  pollError.value = null
  refreshResult.value = null
  refreshing.value = false
  if (newId) {
    if (router && route?.query.deviceId !== newId) {
      void router.replace({ query: { ...route?.query, deviceId: newId } })
    }
    startPolling(newId)
  }
})

async function loadDeviceList(): Promise<void> {
  loadingDevices.value = true
  try {
    const res = await services.query.deviceLedger({ page: 1, pageSize: 100 })
    devices.value = res.items
  } catch (cause) {
    pollError.value = cause instanceof Error ? cause.message : '获取设备台账列表失败。'
  } finally {
    loadingDevices.value = false
  }
}

function stopPolling(): void {
  pollGeneration++
  if (pollTimer) {
    clearTimeout(pollTimer)
    pollTimer = null
  }
  if (activeAbortController) {
    activeAbortController.abort()
    activeAbortController = null
  }
}

function startPolling(deviceId: string): void {
  stopPolling()
  const generation = pollGeneration

  const pollStep = async () => {
    if (generation !== pollGeneration) return

    activeAbortController = new AbortController()
    polling.value = true

    try {
      const data = await services.query.deviceDiagnostics(deviceId, 50)
      if (generation !== pollGeneration) return

      diagnostics.value = data
      pollError.value = null
    } catch (cause) {
      if (generation !== pollGeneration) return
      if (cause instanceof DOMException && cause.name === 'AbortError') return
      pollError.value = cause instanceof Error ? cause.message : '拉取设备诊断详情失败。'
    } finally {
      if (generation === pollGeneration) {
        polling.value = false
        activeAbortController = null
        pollTimer = setTimeout(() => {
          void pollStep()
        }, 2000)
      }
    }
  }

  void pollStep()
}

// 诊断快照手动刷新
async function refreshDiagnostics(): Promise<void> {
  const targetDeviceId = selectedDeviceId.value
  if (!targetDeviceId || refreshing.value) return
  const generation = pollGeneration
  const seq = ++manualRefreshSeq
  refreshing.value = true
  refreshResult.value = null
  const t0 = performance.now()
  try {
    const res = await services.query.deviceDiagnostics(targetDeviceId, 5)
    if (
      generation !== pollGeneration ||
      selectedDeviceId.value !== targetDeviceId ||
      seq !== manualRefreshSeq
    ) {
      return
    }
    const durationMs = Math.round((performance.now() - t0) * 10) / 10
    diagnostics.value = res
    refreshResult.value = {
      durationMs,
      success: true,
      message: res.connected
        ? `诊断快照已刷新，设备连接正常，查询耗时 ${String(durationMs)} ms。`
        : `诊断快照已刷新，当前设备未建立连接，查询耗时 ${String(durationMs)} ms。`,
    }
  } catch (cause) {
    if (
      generation !== pollGeneration ||
      selectedDeviceId.value !== targetDeviceId ||
      seq !== manualRefreshSeq
    ) {
      return
    }
    const durationMs = Math.round((performance.now() - t0) * 10) / 10
    refreshResult.value = {
      durationMs,
      success: false,
      message: cause instanceof Error ? `刷新诊断指标失败: ${cause.message}` : '刷新诊断指标异常。',
    }
  } finally {
    if (
      seq === manualRefreshSeq &&
      generation === pollGeneration &&
      selectedDeviceId.value === targetDeviceId
    ) {
      refreshing.value = false
    }
  }
}

function formatTime(iso: string | null): string {
  if (!iso) return '—'
  const d = new Date(iso)
  return Number.isNaN(d.getTime()) ? iso : d.toLocaleTimeString('zh-CN', { hour12: false })
}

function formatQuality(quality: string | null | undefined): string {
  if (!quality) return '未知质量'
  const map: Record<string, string> = {
    Good: '数据质量良好',
    Uncertain: '质量不确定',
    Bad: '数据质量故障',
    Unknown: '未知质量',
  }
  return map[quality] ?? quality
}

function formatFreshness(freshness: string | null | undefined): string {
  if (!freshness) return '未知时效'
  const map: Record<string, string> = {
    Fresh: '实时最新',
    Aging: '数据老化',
    Stale: '已失鲜',
    Unknown: '未知时效',
  }
  return map[freshness] ?? freshness
}

function formatRuntimeState(state: string | null | undefined): string {
  if (!state) return '未知状态'
  const map: Record<string, string> = {
    Ready: '就绪正常',
    Degraded: '降级运行',
    Reconnecting: '网络重连中',
    Faulted: '故障异常',
    Stopped: '已停止',
    Stopping: '正在停止',
    Starting: '启动中',
    Connecting: '连接握手中',
    Synchronizing: '数据同步中',
    Disabled: '已停用',
  }
  return map[state] ?? state
}

function formatProtocol(protocol: string | null | undefined): string {
  if (!protocol) return '未知协议'
  const map: Record<string, string> = {
    OpcUa: 'OPC UA 工业协议',
    CustomTcp: '自定义 TCP 协议',
    ModbusTcp: 'Modbus TCP 协议',
    Tcp: '标准 TCP 协议',
  }
  return map[protocol] ?? protocol
}
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>设备实时工程诊断</h1>
        <p>提供设备底层物理链路指标、点位通信监控、现场探针测试与写操作安全审计日志。</p>
      </div>
      <div class="page-actions">
        <RouterLink class="page-link" to="/devices">← 返回设备管理</RouterLink>
        <RouterLink class="page-link" to="/observability">通信观测</RouterLink>
      </div>
    </header>

    <div class="diagnostics-layout">
      <!-- 左侧设备选择树/列表 -->
      <aside class="card device-nav">
        <header class="device-nav__head">
          <span>现场设备列表</span>
          <small>共 {{ devices.length }} 台</small>
        </header>
        <ul class="device-list">
          <li
            v-for="d in devices"
            :key="d.deviceId"
            class="device-item"
            :class="{ active: d.deviceId === selectedDeviceId }"
            @click="selectedDeviceId = d.deviceId"
          >
            <div class="device-item__title">
              <b>{{ d.deviceId }}</b>
              <StatusTag :tone="d.enabled ? 'success' : 'neutral'" :label="d.enabled ? '启用' : '停用'" />
            </div>
            <div class="device-item__sub">
              <span>{{ d.name }}</span>
              <span class="mono">{{ d.protocol }}</span>
            </div>
          </li>
        </ul>
      </aside>

      <!-- 右侧诊断主视窗 -->
      <main class="diagnostics-content">
        <article v-if="pollError && !diagnostics" class="card empty-state" role="alert">
          <div>
            <StatusTag tone="danger" label="诊断查询失败" />
            <p>{{ pollError }}</p>
            <IndustrialButton @click="startPolling(selectedDeviceId)">重试</IndustrialButton>
          </div>
        </article>

        <article v-else-if="!diagnostics" class="card empty-state">正在读取设备工程诊断指标…</article>

        <template v-else>
          <!-- 诊断概览卡片 -->
          <section class="card device-overview-card">
            <header class="overview-header">
              <div>
                <h2>{{ diagnostics.name }} ({{ diagnostics.deviceId }})</h2>
                <div class="overview-tags">
                  <StatusTag
                    :tone="diagnostics.connected ? 'success' : 'danger'"
                    :label="diagnostics.connected ? '通信已建立' : '通信断开'"
                  />
                  <StatusTag
                    :tone="diagnostics.quality === 'Good' ? 'success' : 'warning'"
                    :label="formatQuality(diagnostics.quality)"
                  />
                  <StatusTag
                    :tone="diagnostics.freshness === 'Fresh' ? 'success' : 'warning'"
                    :label="formatFreshness(diagnostics.freshness)"
                  />
                  <StatusTag v-if="diagnostics.isSuspended" tone="warning" label="业务受控挂起中" />
                </div>
              </div>
              <div class="overview-actions">
                <span v-if="polling" class="polling-indicator">更新中…</span>
                <IndustrialButton
                  v-if="isDev"
                  tone="neutral"
                  title="打开设备仿真遥控台并聚焦此设备"
                  @click="triggerSimDock"
                >
                  ⚡ 仿真遥控
                </IndustrialButton>
                <IndustrialButton tone="primary" :busy="refreshing" @click="refreshDiagnostics">
                  刷新诊断
                </IndustrialButton>
              </div>
            </header>

            <!-- 诊断快照刷新反馈提示条 -->
            <div
              v-if="refreshResult"
              class="probe-banner"
              :class="{
                'probe-banner--success': refreshResult.success,
                'probe-banner--fail': !refreshResult.success,
              }"
            >
              <span>{{ refreshResult.success ? '✓' : '⚠️' }} {{ refreshResult.message }}</span>
              <span class="mono">耗时 {{ refreshResult.durationMs }} ms</span>
            </div>

            <dl class="metrics-grid">
              <dt>通信协议</dt>
              <dd>{{ formatProtocol(diagnostics.protocol) }}</dd>
              <dt>当前运行状态</dt>
              <dd>{{ formatRuntimeState(diagnostics.runtimeState) }}</dd>
              <dt>网络重连次数</dt>
              <dd>{{ diagnostics.reconnectCount }} 次</dd>
              <dt>连续失败次数</dt>
              <dd>{{ diagnostics.consecutiveFailures }} 次</dd>
              <dt>心跳传输延迟</dt>
              <dd>{{ diagnostics.latencyMs.toFixed(1) }} 毫秒</dd>
              <dt>最后心跳时间</dt>
              <dd>{{ formatTime(diagnostics.lastHeartbeatUtc) }}</dd>
              <dt>最后异常错误</dt>
              <dd :class="{ 'text-danger': diagnostics.lastError }">
                {{ diagnostics.lastError || '无异常记录' }}
              </dd>
            </dl>
          </section>

          <!-- 外围设备实时专属可观测性看板 (动态称重 / 扫码相机) -->
          <PeripheralObservabilityCard
            v-if="isPeripheralDevice"
            :device-id="diagnostics.deviceId"
            :device-type="diagnostics.deviceType"
            :device-name="diagnostics.name"
            :protocol="diagnostics.protocol"
            :connected="diagnostics.connected"
          />

          <!-- 逻辑点位通信配置与状态监控 -->
          <section class="card points-card">
            <header class="card__head">
              <div class="head-title">
                <h3>逻辑点位通信配置与状态监控</h3>
                <small>共 {{ configuredPoints.length }} 个配置点位</small>
              </div>
              <div class="head-filter">
                <input
                  v-model="pointSearch"
                  class="dps-input search-input"
                  placeholder="搜索点位名称或地址…"
                />
              </div>
            </header>

            <div v-if="filteredPoints.length === 0" class="empty-state-mini">
              未匹配到符合条件的逻辑点位配置。
            </div>

            <div v-else class="table-wrap">
              <table class="dps-table">
                <thead>
                  <tr>
                    <th>点位名称</th>
                    <th>点位标识</th>
                    <th>物理地址 / 节点</th>
                    <th>数据类型</th>
                    <th>访问权限</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="pt in filteredPoints" :key="pt.key">
                    <td class="font-bold">{{ pt.name }}</td>
                    <td class="mono text-secondary">{{ pt.key }}</td>
                    <td class="mono">{{ pt.address }}</td>
                    <td>{{ pt.type }}</td>
                    <td>
                      <StatusTag
                        :tone="
                          pt.accessMode === 'ReadOnly'
                            ? 'neutral'
                            : pt.accessMode === 'WriteOnly'
                              ? 'warning'
                              : pt.accessMode === 'ReadWrite'
                                ? 'info'
                                : 'neutral'
                        "
                        :label="
                          pt.accessMode === 'ReadOnly'
                            ? '只读'
                            : pt.accessMode === 'WriteOnly'
                              ? '仅写'
                              : pt.accessMode === 'ReadWrite'
                                ? '读写'
                                : '未指定'
                        "
                      />
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>
          </section>

          <!-- 写操作审计历史 -->
          <section class="card audit-card">
            <header class="card__head">
              <div class="head-title">
                <h3>最近写操作与控制审计记录</h3>
                <small>显示最近 50 条操作记录</small>
              </div>
              <div class="head-filter">
                <select v-model="auditFilter" class="dps-select">
                  <option value="">全部结果</option>
                  <option value="Success">仅传输成功</option>
                  <option value="Failed">仅传输失败</option>
                </select>
              </div>
            </header>

            <div v-if="filteredAudits.length === 0" class="empty-state-mini">
              暂无针对该设备的历史写操作审计日志。
            </div>

            <DataTable v-else :columns="auditColumns" :rows="filteredAudits" row-key="auditId">
              <template #cell-timeDisplay="{ row }">
                <span class="mono">{{ formatTime(row.requestedAtUtc) }}</span>
              </template>
              <template #cell-resultDisplay="{ row }">
                <StatusTag
                  :tone="formatTransportStatus(row.resultTransportStatus, row.protocolStatus).tone"
                  :label="formatTransportStatus(row.resultTransportStatus, row.protocolStatus).label"
                />
              </template>
            </DataTable>
          </section>
        </template>
      </main>
    </div>
  </div>
</template>

<style scoped>
.page-link {
  min-height: 36px;
  display: inline-flex;
  align-items: center;
  padding: 0 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  color: inherit;
  text-decoration: none;
}

.page-link:hover {
  background: var(--dps-surface-2);
}

.diagnostics-layout {
  display: grid;
  grid-template-columns: 280px minmax(0, 1fr);
  gap: 14px;
  align-items: start;
  min-width: 0;
}

.device-nav {
  padding: 0;
  overflow: hidden;
  max-height: 80vh;
  display: flex;
  flex-direction: column;
}

.device-nav__head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 12px 14px;
  background: var(--dps-surface-2);
  border-bottom: 1px solid var(--dps-border);
  font-weight: bold;
}

.device-list {
  list-style: none;
  margin: 0;
  padding: 0;
  overflow-y: auto;
}

.device-item {
  padding: 10px 14px;
  border-bottom: 1px solid var(--dps-border);
  cursor: pointer;
  transition: background 0.15s ease;
}

.device-item:hover {
  background: var(--dps-surface-2);
}

.device-item.active {
  background: var(--dps-surface-active, rgb(59 130 246 / 10%));
  border-left: 3px solid var(--dps-primary);
}

.device-item__title {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.device-item__sub {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-top: 4px;
  font-size: 12px;
  color: var(--dps-muted);
}

.diagnostics-content {
  display: flex;
  flex-direction: column;
  gap: 14px;
  min-width: 0;
}

.device-overview-card {
  padding: 16px;
}

.overview-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  border-bottom: 1px solid var(--dps-border);
  padding-bottom: 12px;
  margin-bottom: 14px;
}

.overview-header h2 {
  margin: 0 0 8px;
  font-size: 18px;
}

.overview-tags {
  display: flex;
  gap: 8px;
}

.overview-actions {
  display: flex;
  align-items: center;
  gap: 10px;
}

.polling-indicator {
  font-size: 12px;
  color: var(--dps-muted);
}

.probe-banner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 8px 12px;
  border-radius: 4px;
  margin-bottom: 14px;
  font-size: 13px;
}

.probe-banner--success {
  background: rgb(34 197 94 / 10%);
  color: var(--dps-success, #22c55e);
  border: 1px solid rgb(34 197 94 / 25%);
}

.probe-banner--fail {
  background: rgb(239 68 68 / 10%);
  color: var(--dps-danger, #ef4444);
  border: 1px solid rgb(239 68 68 / 25%);
}

.metrics-grid {
  display: grid;
  grid-template-columns: 140px 1fr 140px 1fr;
  gap: 10px 14px;
  margin: 0;
}

.metrics-grid dt {
  color: var(--dps-muted);
}

.metrics-grid dd {
  margin: 0;
}

.points-card,
.audit-card {
  padding: 0;
  overflow: hidden;
}

.card__head {
  padding: 12px 16px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  border-bottom: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

.card__head h3 {
  margin: 0;
  font-size: 15px;
}

.head-title {
  display: flex;
  align-items: baseline;
  gap: 10px;
}

.head-title small {
  color: var(--dps-muted);
}

.head-filter {
  display: flex;
  align-items: center;
  gap: 8px;
}

.search-input {
  width: 200px;
  height: 30px;
  font-size: 12px;
}

.dps-input,
.dps-select {
  padding: 4px 10px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  color: inherit;
  font: inherit;
}

.dps-select {
  height: 30px;
  font-size: 12px;
}

.table-wrap {
  overflow-x: auto;
}

.dps-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 13px;
}

.dps-table th,
.dps-table td {
  padding: 10px 14px;
  border-bottom: 1px solid var(--dps-border);
  text-align: left;
}

.dps-table th {
  background: var(--dps-surface-2);
  color: var(--dps-muted);
  font-weight: 500;
}

.empty-state-mini {
  padding: 24px;
  text-align: center;
  color: var(--dps-muted);
  font-size: 13px;
}

.mono {
  font-family: var(--dps-font-mono, monospace);
}

.font-bold {
  font-weight: 600;
}

.text-danger {
  color: var(--dps-danger);
}

.text-success {
  color: var(--dps-success, #22c55e);
}

.text-muted {
  color: var(--dps-muted);
}

/* 调试弹窗样式 */
.modal-mask {
  position: fixed;
  inset: 0;
  z-index: 1000;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgb(0 0 0 / 60%);
}

.modal-card {
  width: min(440px, 92vw);
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 6px;
  box-shadow: 0 8px 30px rgb(0 0 0 / 40%);
  display: flex;
  flex-direction: column;
}

.modal-head {
  padding: 12px 16px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  border-bottom: 1px solid var(--dps-border);
}

.modal-head h3 {
  margin: 0;
  font-size: 16px;
}

.modal-close {
  background: transparent;
  border: none;
  font-size: 20px;
  color: var(--dps-muted);
  cursor: pointer;
}

.modal-body {
  padding: 16px;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.modal-tip {
  margin: 0;
  padding: 8px 10px;
  border-radius: 4px;
  font-size: 12px;
  background: rgb(234 179 8 / 10%);
  color: var(--dps-warning);
}

.form-group {
  display: flex;
  flex-direction: column;
  gap: 6px;
  font-size: 13px;
}

.target-badge {
  padding: 6px 10px;
  background: var(--dps-surface-2);
  border-radius: 4px;
  font-weight: 600;
  color: var(--dps-accent);
}

.modal-foot {
  padding: 12px 16px;
  display: flex;
  justify-content: flex-end;
  gap: 10px;
  border-top: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

@media (width <= 1400px) {
  .diagnostics-layout {
    grid-template-columns: 220px minmax(0, 1fr);
    gap: 10px;
  }
}
</style>
