<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { DeviceLedgerItem, DeviceLedgerSavePayload, DeviceProfileTemplate } from '@/contracts/production'

const props = defineProps<{
  open: boolean
  device: DeviceLedgerItem | null
  profiles: DeviceProfileTemplate[]
  saving: boolean
  error: string | null
}>()

const emit = defineEmits<{
  (e: 'close'): void
  (e: 'save', payload: { payload: DeviceLedgerSavePayload; reason: string }): void
}>()

// Tab 状态
const activeTab = ref<'connection' | 'binding' | 'timing'>('connection')

// Tab 1: 基础连接与通信
const deviceId = ref('')
const name = ref('')
const deviceType = ref('Robot')
const deviceProfile = ref('')
const protocol = ref('OpcUa')
const host = ref('127.0.0.1')
const port = ref(4840)
const endpointUrl = ref('')
const enabled = ref(true)
const criticality = ref<'Normal' | 'Critical'>('Normal')
const reason = ref('更新设备通信与参数配置')

// 存储原始的额外 JSON 字段以实现无损保留
const extraConnectionOptions = ref<Record<string, unknown>>({})
const rawBindingJson = ref<string>('{}')
const rawTimingJson = ref<string | null>(null)

// Tab 2: 点位与操作映射可视化与 JSON 切换
const bindingMode = ref<'visual' | 'json'>('visual')
const visualPoints = ref<Array<{ key: string; address: string; dataType: string; accessMode: string }>>([])

// Tab 3: 采集与时序参数
const publishingIntervalMs = ref<number | null>(null)
const samplingIntervalMs = ref<number | null>(null)
const pollIntervalMs = ref<number | null>(null)
const requestTimeoutMs = ref<number | null>(null)
const reconnectMinMs = ref<number | null>(null)
const reconnectMaxMs = ref<number | null>(null)
const rawTimingObject = ref<Record<string, unknown>>({})

const validationError = ref<string | null>(null)

const isEdit = computed(() => props.device !== null)

const selectedProfile = computed(
  () => props.profiles.find((p) => p.profileId === deviceProfile.value) ?? null,
)

const availableProtocols = computed(() => {
  if (selectedProfile.value && selectedProfile.value.supportedProtocols.length > 0) {
    return selectedProfile.value.supportedProtocols
  }
  return ['OpcUa', 'CustomTcp', 'ModbusTcp']
})

function formatProtocolName(p: string): string {
  switch (p) {
    case 'OpcUa':
      return 'OPC UA 工业协议'
    case 'CustomTcp':
      return '自定义 TCP 协议'
    case 'ModbusTcp':
      return 'Modbus TCP 协议'
    default:
      return p
  }
}

function safeString(val: unknown, fallback = '—'): string {
  if (typeof val === 'string') return val
  if (typeof val === 'number' || typeof val === 'boolean') return String(val)
  return fallback
}

const COMMON_POINT_METAS: Record<string, { dataType: string; accessMode: string }> = {
  'Status.Ready': { dataType: 'Boolean', accessMode: 'ReadOnly' },
  'Status.Running': { dataType: 'Boolean', accessMode: 'ReadOnly' },
  'Status.Fault': { dataType: 'Boolean', accessMode: 'ReadOnly' },
  'Status.AutoMode': { dataType: 'Boolean', accessMode: 'ReadOnly' },
  'Status.Stable': { dataType: 'Boolean', accessMode: 'ReadOnly' },
}

const KNOWN_PROFILE_POINT_METAS: Record<string, Record<string, { dataType: string; accessMode: string }>> = {
  'GantryRobot.V1': {
    'Status.Ready': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Running': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Fault': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.AutoMode': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Request.Seq': { dataType: 'UInt32', accessMode: 'ReadWrite' },
    'Response.AcceptedSeq': { dataType: 'UInt32', accessMode: 'ReadOnly' },
    'Response.RejectedSeq': { dataType: 'UInt32', accessMode: 'ReadOnly' },
    'Execution.DoneSeq': { dataType: 'UInt32', accessMode: 'ReadOnly' },
    'Position.X': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.Y': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.Z': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.R': { dataType: 'Double', accessMode: 'ReadOnly' },
  },
  'CodeReader.V1': {
    'Data.LastCode': { dataType: 'String', accessMode: 'ReadOnly' },
    'Data.LastReadTime': { dataType: 'DateTime', accessMode: 'ReadOnly' },
    'Status.Ready': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Fault': { dataType: 'Boolean', accessMode: 'ReadOnly' },
  },
  'Scale.V1': {
    'Data.Weight': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Data.Unit': { dataType: 'String', accessMode: 'ReadOnly' },
    'Status.Stable': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Ready': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Fault': { dataType: 'Boolean', accessMode: 'ReadOnly' },
  },
  'Conveyor.V1': {
    'Status.Running': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Fault': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.AutoMode': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    Speed: { dataType: 'Double', accessMode: 'ReadOnly' },
  },
  'PlcHandshake.V1': {
    'Inspection.QrReqSeq': { dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.ScaleReqSeq': { dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.ScaleBarcode': { dataType: 'String', accessMode: 'ReadOnly' },
    'Inspection.DoneSeq': { dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.DoneDecision': { dataType: 'String', accessMode: 'ReadOnly' },
    'Inspection.RoutingReqSeq': { dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.RoutingBarcode': { dataType: 'String', accessMode: 'ReadOnly' },
    'Inspection.RoutingDoneSeq': { dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.RoutingDoneRoute': { dataType: 'String', accessMode: 'ReadOnly' },
    'Inspection.PickReqSeq': { dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PickBarcode': { dataType: 'String', accessMode: 'ReadOnly' },
    'Inspection.PickArea': { dataType: 'String', accessMode: 'ReadOnly' },
    'Inspection.PickAcceptedSeq': { dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PickDoneSeq': { dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PickDoneResult': { dataType: 'String', accessMode: 'ReadOnly' },
    'Inspection.PlaceAcceptedSeq': { dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PlaceDoneSeq': { dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PlaceDoneResult': { dataType: 'String', accessMode: 'ReadOnly' },
    'Response.QrBarcode': { dataType: 'String', accessMode: 'WriteOnly' },
    'Response.QrRejectReason': { dataType: 'String', accessMode: 'WriteOnly' },
    'Response.QrResultSeq': { dataType: 'Int64', accessMode: 'WriteOnly' },
    'Response.WeightDecision': { dataType: 'String', accessMode: 'WriteOnly' },
    'Response.WeightReason': { dataType: 'String', accessMode: 'WriteOnly' },
    'Response.WeightResultSeq': { dataType: 'Int64', accessMode: 'WriteOnly' },
    'Response.RoutingBarcode': { dataType: 'String', accessMode: 'WriteOnly' },
    'Response.RoutingRejectReason': { dataType: 'String', accessMode: 'WriteOnly' },
    'Response.RoutingResultSeq': { dataType: 'Int64', accessMode: 'WriteOnly' },
    'Response.RoutingRoute': { dataType: 'String', accessMode: 'WriteOnly' },
    'Response.PickTaskSeq': { dataType: 'Int64', accessMode: 'WriteOnly' },
    'Response.PickTaskBarcode': { dataType: 'String', accessMode: 'WriteOnly' },
    'Response.PickTaskArea': { dataType: 'String', accessMode: 'WriteOnly' },
    'Response.PlaceTaskSeq': { dataType: 'Int64', accessMode: 'WriteOnly' },
    'Response.PlaceTaskStationId': { dataType: 'String', accessMode: 'WriteOnly' },
    'Response.PlaceTaskRoute': { dataType: 'String', accessMode: 'WriteOnly' },
    'Response.PlaceTaskPlacement': { dataType: 'String', accessMode: 'WriteOnly' },
  },
  'PalletizerRobot.V1': {
    'Task.A.Request': { dataType: 'Boolean', accessMode: 'WriteOnly' },
    'Task.A.CommandId': { dataType: 'Int32', accessMode: 'WriteOnly' },
    'Task.A.PickCoordX': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.A.PickCoordY': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.A.PickCoordZ': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.A.PickCoordR': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.A.PrePlaceCoordX': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.A.PrePlaceCoordY': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.A.PrePlaceCoordZ': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.A.PrePlaceCoordR': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.A.TargetCoordX': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.A.TargetCoordY': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.A.TargetCoordZ': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.A.TargetCoordR': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.A.BoxCode': { dataType: 'String', accessMode: 'WriteOnly' },
    'Task.A.PalletCode': { dataType: 'String', accessMode: 'WriteOnly' },
    'Task.A.TargetLayer': { dataType: 'Int32', accessMode: 'WriteOnly' },
    'Task.A.TargetBox': { dataType: 'Int32', accessMode: 'WriteOnly' },
    'Task.A.TotalLayers': { dataType: 'Int32', accessMode: 'WriteOnly' },
    'Task.A.TotalBoxes': { dataType: 'Int32', accessMode: 'WriteOnly' },
    'Task.A.SuctionCups': { dataType: 'Int32', accessMode: 'WriteOnly' },
    'Task.A.ReplyRequest': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Task.A.ReplyCommandId': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.A.EchoPickCoordX': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoPickCoordY': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoPickCoordZ': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoPickCoordR': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoPrePlaceCoordX': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoPrePlaceCoordY': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoPrePlaceCoordZ': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoPrePlaceCoordR': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoTargetCoordX': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoTargetCoordY': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoTargetCoordZ': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoTargetCoordR': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.A.EchoBoxCode': { dataType: 'String', accessMode: 'ReadOnly' },
    'Task.A.EchoPalletCode': { dataType: 'String', accessMode: 'ReadOnly' },
    'Task.A.EchoTargetLayer': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.A.EchoTargetBox': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.A.EchoTotalLayers': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.A.EchoTotalBoxes': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.A.EchoSuctionCups': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.A.TaskStatus': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.A.ErrorCode': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.Request': { dataType: 'Boolean', accessMode: 'WriteOnly' },
    'Task.B.CommandId': { dataType: 'Int32', accessMode: 'WriteOnly' },
    'Task.B.PickCoordX': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.B.PickCoordY': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.B.PickCoordZ': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.B.PickCoordR': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.B.PrePlaceCoordX': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.B.PrePlaceCoordY': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.B.PrePlaceCoordZ': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.B.PrePlaceCoordR': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.B.TargetCoordX': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.B.TargetCoordY': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.B.TargetCoordZ': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.B.TargetCoordR': { dataType: 'Double', accessMode: 'WriteOnly' },
    'Task.B.BoxCode': { dataType: 'String', accessMode: 'WriteOnly' },
    'Task.B.PalletCode': { dataType: 'String', accessMode: 'WriteOnly' },
    'Task.B.TargetLayer': { dataType: 'Int32', accessMode: 'WriteOnly' },
    'Task.B.TargetBox': { dataType: 'Int32', accessMode: 'WriteOnly' },
    'Task.B.TotalLayers': { dataType: 'Int32', accessMode: 'WriteOnly' },
    'Task.B.TotalBoxes': { dataType: 'Int32', accessMode: 'WriteOnly' },
    'Task.B.SuctionCups': { dataType: 'Int32', accessMode: 'WriteOnly' },
    'Task.B.ReplyRequest': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Task.B.ReplyCommandId': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.EchoPickCoordX': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoPickCoordY': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoPickCoordZ': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoPickCoordR': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoPrePlaceCoordX': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoPrePlaceCoordY': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoPrePlaceCoordZ': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoPrePlaceCoordR': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoTargetCoordX': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoTargetCoordY': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoTargetCoordZ': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoTargetCoordR': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Task.B.EchoBoxCode': { dataType: 'String', accessMode: 'ReadOnly' },
    'Task.B.EchoPalletCode': { dataType: 'String', accessMode: 'ReadOnly' },
    'Task.B.EchoTargetLayer': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.EchoTargetBox': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.EchoTotalLayers': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.EchoTotalBoxes': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.EchoSuctionCups': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.TaskStatus': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Task.B.ErrorCode': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Watchdog.Heartbeat': { dataType: 'Int32', accessMode: 'WriteOnly' },
    'PalletStation.Codes': { dataType: 'String[]', accessMode: 'WriteOnly' },
    'PalletStation.Statuses': { dataType: 'Boolean[]', accessMode: 'WriteOnly' },
    'PalletStation.TotalLayers': { dataType: 'Int32[]', accessMode: 'WriteOnly' },
    'PalletStation.TotalBoxes': { dataType: 'Int32[]', accessMode: 'WriteOnly' },
    'PalletStation.CurrentLayers': { dataType: 'Int32[]', accessMode: 'WriteOnly' },
    'PalletStation.CurrentBoxes': { dataType: 'Int32[]', accessMode: 'WriteOnly' },
    'Status.Online': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.RunState': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Position.ActualX': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.ActualY': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.ActualZ': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.ActualR': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Pallet.CurrentCode': { dataType: 'String', accessMode: 'ReadOnly' },
    'Pallet.CurrentTotalLayers': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.CurrentTotalBoxes': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.CurrentLayer': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.CurrentBox': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Alarm.A.StopAlarms': { dataType: 'Boolean[]', accessMode: 'ReadOnly' },
    'Alarm.A.WarningAlarms': { dataType: 'Boolean[]', accessMode: 'ReadOnly' },
    'Alarm.B.StopAlarms': { dataType: 'Boolean[]', accessMode: 'ReadOnly' },
    'Alarm.B.WarningAlarms': { dataType: 'Boolean[]', accessMode: 'ReadOnly' },
    'Alarm.A.Dialog': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Alarm.A.ConfirmBtn': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Alarm.A.CancelBtn': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Status.A.CurrentBoxCode': { dataType: 'String', accessMode: 'ReadOnly' },
    'Alarm.B.Dialog': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Alarm.B.ConfirmBtn': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Alarm.B.CancelBtn': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Status.B.CurrentBoxCode': { dataType: 'String', accessMode: 'ReadOnly' },
    'IO.A.Input.Start': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Start': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Stop': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Stop': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.EmergencyStop': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.EmergencyStop': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.AlarmReset': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.AlarmReset': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Interlock': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Interlock': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.CameraAlarm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.CameraAlarm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare1': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare1': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare2': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare2': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare3': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare3': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.MaterialPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.MaterialPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.MaterialPress1': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.MaterialPress1': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.MaterialPress2': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.MaterialPress2': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A101.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B101.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A101.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B101.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A101.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B101.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare4': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare4': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A102.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B102.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A102.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B102.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A102.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B102.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare5': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare5': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A103.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B103.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A103.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B103.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A103.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B103.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare6': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare6': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A104.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B104.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A104.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B104.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A104.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B104.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare7': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare7': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A105.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B105.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A105.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B105.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A105.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B105.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare8': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare8': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A106.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B106.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A106.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B106.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A106.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B106.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare9': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare9': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A107.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B107.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A107.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B107.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A107.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B107.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare10': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare10': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A108.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B108.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A108.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B108.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A108.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B108.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare11': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare11': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A109.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B109.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A109.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B109.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A109.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B109.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare12': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare12': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A110.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B110.Confirm': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A110.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B110.ClearPallet': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.A110.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.B110.PalletPresent': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare13': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare13': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare14': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare14': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare15': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare15': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare16': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare16': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare17': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare17': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare18': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare18': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare19': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare19': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare20': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare20': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare21': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare21': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare22': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare22': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare23': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare23': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare24': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare24': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Input.Spare25': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.B.Input.Spare25': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'IO.A.Output.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.YellowLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.YellowLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Interlock': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Interlock': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare1': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare1': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare2': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare2': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare3': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare3': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A101.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B101.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A101.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B101.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A101.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B101.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A101.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B101.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A102.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B102.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A102.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B102.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A102.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B102.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A102.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B102.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A103.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B103.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A103.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B103.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A103.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B103.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A103.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B103.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A104.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B104.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A104.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B104.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A104.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B104.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A104.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B104.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A105.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B105.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A105.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B105.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A105.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B105.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A105.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B105.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A106.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B106.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A106.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B106.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A106.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B106.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A106.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B106.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A107.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B107.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A107.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B107.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A107.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B107.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A107.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B107.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A108.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B108.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A108.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B108.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A108.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B108.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A108.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B108.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A109.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B109.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A109.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B109.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A109.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B109.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A109.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B109.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A110.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B110.GreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A110.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B110.RedLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A110.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B110.Buzzer': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.A110.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.B110.ButtonGreenLight': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Robot.Vacuum1': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Robot.Vacuum1': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Robot.BreakVacuum1': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Robot.BreakVacuum1': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Robot.Vacuum2': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Robot.Vacuum2': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Robot.BreakVacuum2': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Robot.BreakVacuum2': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Robot.Vacuum3': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Robot.Vacuum3': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Robot.BreakVacuum3': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Robot.BreakVacuum3': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare4': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare4': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare5': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare5': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare6': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare6': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare7': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare7': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare8': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare8': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare9': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare9': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare10': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare10': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare11': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare11': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare12': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare12': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.A.Output.Spare13': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'IO.B.Output.Spare13': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Param.X1.FastSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X1.SlowSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X1.ManualSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X1.Acceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X1.Deceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X1.PositiveSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X1.NegativeSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X1.Calibrate': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Param.Y1.FastSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.SlowSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.ManualSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.Acceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.Deceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.PositiveSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.NegativeSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.Calibrate': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Param.Z1.FastSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.SlowSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.ManualSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.Acceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.Deceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.PositiveSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.NegativeSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.Calibrate': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Param.R1.FastSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.SlowSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.ManualSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.Acceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.Deceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.PositiveSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.NegativeSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.Calibrate': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Param.X2.FastSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.SlowSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.ManualSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.Acceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.Deceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.PositiveSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.NegativeSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.Calibrate': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Param.Y2.FastSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.SlowSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.ManualSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.Acceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.Deceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.PositiveSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.NegativeSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.Calibrate': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Param.Z2.FastSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.SlowSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.ManualSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.Acceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.Deceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.PositiveSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.NegativeSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.Calibrate': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Param.R2.FastSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.SlowSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.ManualSpeed': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.Acceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.Deceleration': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.PositiveSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.NegativeSoftLimit': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.Calibrate': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Param.X1.StandbyPosition': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y1.StandbyPosition': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z1.StandbyPosition': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R1.StandbyPosition': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.X2.StandbyPosition': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Y2.StandbyPosition': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.Z2.StandbyPosition': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Param.R2.StandbyPosition': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Manual.X1.Forward': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.X1.Reverse': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Y1.Forward': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Y1.Reverse': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Z1.Forward': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Z1.Reverse': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.R1.Forward': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.R1.Reverse': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.X2.Forward': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.X2.Reverse': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Y2.Forward': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Y2.Reverse': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Z2.Forward': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.Z2.Reverse': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.R2.Forward': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.R2.Reverse': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.Vacuum1': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.BreakVacuum1': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.Vacuum2': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.BreakVacuum2': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.Vacuum3': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.BreakVacuum3': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.Vacuum1': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.BreakVacuum1': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.Vacuum2': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.BreakVacuum2': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.Vacuum3': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.BreakVacuum3': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.FlowReset': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.AxisEnable': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.StopHmi': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.FlowReset': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.AxisEnable': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.StopHmi': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.JogDistance': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Manual.A.JogMode': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.JogDistance': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Manual.B.JogMode': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.A.TargetCoordX': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Manual.A.TargetCoordY': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Manual.A.TargetCoordZ': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Manual.A.TargetCoordR': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Manual.A.TriggerPositioning': { dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Manual.B.TargetCoordX': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Manual.B.TargetCoordY': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Manual.B.TargetCoordZ': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Manual.B.TargetCoordR': { dataType: 'Double', accessMode: 'ReadWrite' },
    'Manual.B.TriggerPositioning': { dataType: 'Boolean', accessMode: 'ReadWrite' },
  },
}

function formatAccessModeLabel(mode: string): string {
  switch (mode) {
    case 'ReadOnly':
      return '只读'
    case 'WriteOnly':
      return '仅写'
    case 'ReadWrite':
      return '读写'
    default:
      return '未指定'
  }
}

function formatAccessModeTone(mode: string): 'neutral' | 'info' | 'warning' {
  switch (mode) {
    case 'ReadOnly':
      return 'neutral'
    case 'WriteOnly':
      return 'warning'
    case 'ReadWrite':
      return 'info'
    default:
      return 'neutral'
  }
}

function parseBindingToVisual(jsonStr: string): void {
  try {
    const obj = JSON.parse(jsonStr) as Record<string, unknown>
    const pts = (obj.points && typeof obj.points === 'object' ? obj.points : {}) as Record<
      string,
      Record<string, unknown>
    >
    const currentProfileId = deviceProfile.value
    const profileMetas = KNOWN_PROFILE_POINT_METAS[currentProfileId] ?? {}

    visualPoints.value = Object.entries(pts).map(([k, v]) => {
      const node = v.nodeId ?? v.address ?? v.sourceKey ?? v.source
      const meta = profileMetas[k] ?? COMMON_POINT_METAS[k]
      // 准确元数据优先：从当前 Profile 模板定义读取，其次从 Binding 显式声明读取，未知时保持未指定，严禁按名称猜测
      const dType =
        (typeof v.dataType === 'string' && v.dataType.trim().length > 0 ? v.dataType : undefined) ??
        (typeof v.type === 'string' && v.type.trim().length > 0 ? v.type : undefined) ??
        meta?.dataType ??
        '未指定'
      const rawMode =
        (typeof v.accessMode === 'string' && v.accessMode.trim().length > 0 ? v.accessMode : undefined) ??
        (typeof v.AccessMode === 'string' && v.AccessMode.trim().length > 0 ? v.AccessMode : undefined) ??
        meta?.accessMode ??
        'Unspecified'
      return {
        key: k,
        address: safeString(node),
        dataType: dType,
        accessMode: rawMode,
      }
    })
  } catch {
    visualPoints.value = []
  }
}

function applyTimingProfile(rawTiming: unknown): void {
  rawTimingJson.value = rawTiming
    ? typeof rawTiming === 'string'
      ? rawTiming
      : JSON.stringify(rawTiming, null, 2)
    : null

  if (rawTimingJson.value) {
    try {
      const tObj = JSON.parse(rawTimingJson.value) as Record<string, unknown>
      rawTimingObject.value = { ...tObj }
      const pub =
        tObj.publishingIntervalMs ??
        tObj.PublishingIntervalMs ??
        tObj.publishIntervalMs ??
        tObj.PublishIntervalMs
      publishingIntervalMs.value = pub !== undefined && pub !== null ? Number(pub) : null
      const samp = tObj.samplingIntervalMs ?? tObj.SamplingIntervalMs
      samplingIntervalMs.value = samp !== undefined && samp !== null ? Number(samp) : null
      pollIntervalMs.value =
        tObj.pollIntervalMs !== undefined && tObj.pollIntervalMs !== null
          ? Number(tObj.pollIntervalMs)
          : tObj.PollIntervalMs !== undefined && tObj.PollIntervalMs !== null
            ? Number(tObj.PollIntervalMs)
            : null
      requestTimeoutMs.value =
        tObj.requestTimeoutMs !== undefined && tObj.requestTimeoutMs !== null
          ? Number(tObj.requestTimeoutMs)
          : tObj.RequestTimeoutMs !== undefined && tObj.RequestTimeoutMs !== null
            ? Number(tObj.RequestTimeoutMs)
            : null
      reconnectMinMs.value =
        tObj.reconnectMinMs !== undefined && tObj.reconnectMinMs !== null
          ? Number(tObj.reconnectMinMs)
          : tObj.ReconnectMinMs !== undefined && tObj.ReconnectMinMs !== null
            ? Number(tObj.ReconnectMinMs)
            : null
      reconnectMaxMs.value =
        tObj.reconnectMaxMs !== undefined && tObj.reconnectMaxMs !== null
          ? Number(tObj.reconnectMaxMs)
          : tObj.ReconnectMaxMs !== undefined && tObj.ReconnectMaxMs !== null
            ? Number(tObj.ReconnectMaxMs)
            : null
      return
    } catch {
      // 忽略解析错误
    }
  }

  rawTimingObject.value = {}
  publishingIntervalMs.value = null
  samplingIntervalMs.value = null
  pollIntervalMs.value = null
  requestTimeoutMs.value = null
  reconnectMinMs.value = null
  reconnectMaxMs.value = null
}

watch(
  () => props.open,
  (newOpen) => {
    if (!newOpen) return
    validationError.value = null
    activeTab.value = 'connection'
    bindingMode.value = 'visual'

    if (props.device) {
      deviceId.value = props.device.deviceId
      name.value = props.device.name
      deviceType.value = props.device.deviceType
      deviceProfile.value = props.device.deviceProfile
      protocol.value = props.device.protocol
      enabled.value = props.device.enabled
      criticality.value = props.device.criticality
      reason.value = '更新设备台账与连接配置'

      // 解析连接配置
      try {
        const connObj = JSON.parse(props.device.connectionProfile) as Record<string, unknown>
        if (typeof connObj.host === 'string') {
          host.value = connObj.host
        } else {
          host.value = '127.0.0.1'
        }
        if (typeof connObj.port === 'number') {
          port.value = connObj.port
        } else if (typeof connObj.port === 'string') {
          port.value = Number(connObj.port) || 4840
        } else {
          port.value = 4840
        }

        if (connObj.extraOptions && typeof connObj.extraOptions === 'object') {
          const extra = connObj.extraOptions as Record<string, unknown>
          if (typeof extra.endpointUrl === 'string') {
            endpointUrl.value = extra.endpointUrl
          } else {
            endpointUrl.value = ''
          }
          const restOptions: Record<string, unknown> = {}
          for (const [k, v] of Object.entries(extra)) {
            if (k !== 'endpointUrl') {
              restOptions[k] = v
            }
          }
          extraConnectionOptions.value = restOptions
        } else {
          endpointUrl.value = ''
          extraConnectionOptions.value = {}
        }
      } catch {
        host.value = '127.0.0.1'
        port.value = 4840
        endpointUrl.value = ''
        extraConnectionOptions.value = {}
      }

      rawBindingJson.value =
        typeof props.device.bindingProfile === 'string'
          ? props.device.bindingProfile
          : JSON.stringify(props.device.bindingProfile, null, 2)
      parseBindingToVisual(rawBindingJson.value)

      applyTimingProfile(props.device.timingProfile)
    } else {
      deviceId.value = ''
      name.value = ''
      deviceType.value = 'Robot'
      deviceProfile.value = props.profiles[0]?.profileId ?? 'Robot.Palletizer.V1'
      protocol.value = props.profiles[0]?.supportedProtocols[0] ?? 'OpcUa'
      host.value = '127.0.0.1'
      port.value = 4840
      endpointUrl.value = 'opc.tcp://127.0.0.1:4840/'
      enabled.value = true
      criticality.value = 'Normal'
      reason.value = '录入新设备台账与通信参数'
      extraConnectionOptions.value = {}
      rawBindingJson.value = props.profiles[0]?.defaultBindingProfileJson ?? '{}'
      parseBindingToVisual(rawBindingJson.value)
      applyTimingProfile(props.profiles[0]?.defaultTimingProfileJson ?? null)
    }
  },
  { immediate: true },
)

// 变更 Profile 时自动联动默认协议和模板
function onProfileChange(): void {
  const prof = selectedProfile.value
  if (!prof) return
  if (!prof.supportedProtocols.includes(protocol.value)) {
    protocol.value = prof.supportedProtocols[0] ?? 'OpcUa'
  }
  try {
    const defaultConn = JSON.parse(prof.defaultConnectionProfileJson) as Record<string, unknown>
    if (typeof defaultConn.host === 'string') {
      host.value = defaultConn.host
    }
    if (typeof defaultConn.port === 'number') {
      port.value = defaultConn.port
    } else if (typeof defaultConn.port === 'string') {
      port.value = Number(defaultConn.port) || port.value
    }
    if (defaultConn.extraOptions && typeof defaultConn.extraOptions === 'object') {
      const extra = defaultConn.extraOptions as Record<string, unknown>
      if (typeof extra.endpointUrl === 'string') {
        endpointUrl.value = extra.endpointUrl
      }
    }
  } catch {
    // 忽略模板解析异常
  }
  rawBindingJson.value = prof.defaultBindingProfileJson
  parseBindingToVisual(rawBindingJson.value)
  applyTimingProfile(prof.defaultTimingProfileJson)
}

// 地址与终结点同步建议
function syncOpcUaEndpoint(): void {
  if (protocol.value === 'OpcUa') {
    endpointUrl.value = `opc.tcp://${host.value.trim()}:${String(port.value)}/`
  }
}

function handleSave(): void {
  validationError.value = null

  const trimmedId = deviceId.value.trim()
  const trimmedName = name.value.trim()
  const trimmedHost = host.value.trim()
  const trimmedReason = reason.value.trim()

  if (!trimmedId) {
    validationError.value = '设备编号不能为空。'
    activeTab.value = 'connection'
    return
  }
  if (!/^[a-zA-Z0-9_-]+$/.test(trimmedId)) {
    validationError.value = '设备编号仅允许字母、数字、下划线及连字符。'
    activeTab.value = 'connection'
    return
  }
  if (!trimmedName) {
    validationError.value = '设备名称不能为空。'
    activeTab.value = 'connection'
    return
  }
  if (!deviceType.value) {
    validationError.value = '请选择设备分类。'
    activeTab.value = 'connection'
    return
  }
  if (!deviceProfile.value) {
    validationError.value = '请选择设备描述模板。'
    activeTab.value = 'connection'
    return
  }
  if (!trimmedHost) {
    validationError.value = '主机地址不能为空。'
    activeTab.value = 'connection'
    return
  }
  if (enabled.value && trimmedHost.toUpperCase() === 'TODO_SITE_CONFIRMATION') {
    validationError.value = '已启用的设备禁止填写占位主机地址（TODO_SITE_CONFIRMATION）。'
    activeTab.value = 'connection'
    return
  }
  if (port.value < 1 || port.value > 65535) {
    validationError.value = '端口号必须在 1～65535 之间。'
    activeTab.value = 'connection'
    return
  }

  // OPC UA 校验
  if (protocol.value === 'OpcUa' && endpointUrl.value) {
    try {
      const uri = new URL(endpointUrl.value)
      if (uri.hostname.toLowerCase() !== trimmedHost.toLowerCase()) {
        validationError.value = `终结点主机（${uri.hostname}）与配置主机（${trimmedHost}）不一致。`
        activeTab.value = 'connection'
        return
      }
      if (uri.port && Number(uri.port) !== port.value) {
        validationError.value = `终结点端口（${uri.port}）与配置端口（${String(port.value)}）不一致。`
        activeTab.value = 'connection'
        return
      }
    } catch {
      validationError.value = 'OPC UA 终结点 URL 格式不合法。'
      activeTab.value = 'connection'
      return
    }
  }

  if (!trimmedReason) {
    validationError.value = '请填写本次设备配置变更原因。'
    activeTab.value = 'connection'
    return
  }

  // 构造连接 Profile
  const connectionProfile: Record<string, unknown> = {
    host: trimmedHost,
    port: port.value,
  }
  if (protocol.value === 'OpcUa') {
    connectionProfile.extraOptions = {
      ...extraConnectionOptions.value,
      endpointUrl: endpointUrl.value.trim() || `opc.tcp://${trimmedHost}:${String(port.value)}/`,
    }
  } else if (Object.keys(extraConnectionOptions.value).length > 0) {
    connectionProfile.extraOptions = extraConnectionOptions.value
  }

  let bindingObj: Record<string, unknown> = {}
  try {
    bindingObj = JSON.parse(rawBindingJson.value) as Record<string, unknown>
  } catch {
    validationError.value = '底层绑定配置文件（Binding Profile）格式错误，非有效 JSON。'
    activeTab.value = 'binding'
    return
  }

  const toNullableInt = (val: unknown): number | null => {
    if (val === null || val === undefined) return null
    if (typeof val === 'string' && val.trim() === '') return null
    const num = Number(val)
    return isNaN(num) ? null : Math.round(num)
  }

  const pubVal = toNullableInt(publishingIntervalMs.value)
  const sampVal = toNullableInt(samplingIntervalMs.value)
  const pollVal = toNullableInt(pollIntervalMs.value)
  const reqVal = toNullableInt(requestTimeoutMs.value)
  const recMinVal = toNullableInt(reconnectMinMs.value)
  const recMaxVal = toNullableInt(reconnectMaxMs.value)

  let timingProfilePayload: Record<string, unknown> | null = null

  // 检查用户是否主动输入了任何有效时序配置
  const hasUserConfiguredTiming =
    pubVal !== null ||
    sampVal !== null ||
    pollVal !== null ||
    reqVal !== null ||
    recMinVal !== null ||
    recMaxVal !== null

  if (rawTimingJson.value !== null || hasUserConfiguredTiming) {
    const timingObj: Record<string, unknown> = { ...rawTimingObject.value }
    delete timingObj.publishIntervalMs
    delete timingObj.PublishIntervalMs
    delete timingObj.publishingIntervalMs
    delete timingObj.PublishingIntervalMs
    delete timingObj.samplingIntervalMs
    delete timingObj.SamplingIntervalMs
    delete timingObj.pollIntervalMs
    delete timingObj.PollIntervalMs
    delete timingObj.requestTimeoutMs
    delete timingObj.RequestTimeoutMs
    delete timingObj.reconnectMinMs
    delete timingObj.ReconnectMinMs
    delete timingObj.reconnectMaxMs
    delete timingObj.ReconnectMaxMs
    delete timingObj.queueSize
    delete timingObj.QueueSize

    if (pubVal !== null) timingObj.publishingIntervalMs = pubVal
    if (sampVal !== null) timingObj.samplingIntervalMs = sampVal
    if (pollVal !== null) timingObj.pollIntervalMs = pollVal
    if (reqVal !== null) timingObj.requestTimeoutMs = reqVal
    if (recMinVal !== null) timingObj.reconnectMinMs = recMinVal
    if (recMaxVal !== null) timingObj.reconnectMaxMs = recMaxVal

    if (Object.keys(timingObj).length > 0) {
      timingProfilePayload = timingObj
    } else if (rawTimingJson.value !== null) {
      timingProfilePayload = {}
    }
  }

  const payload: DeviceLedgerSavePayload = {
    deviceId: trimmedId,
    name: trimmedName,
    deviceType: deviceType.value,
    deviceProfile: deviceProfile.value,
    protocol: protocol.value,
    connectionProfile,
    bindingProfile: bindingObj,
    timingProfile: timingProfilePayload,
    enabled: enabled.value,
    criticality: criticality.value,
  }

  emit('save', { payload, reason: trimmedReason })
}
</script>

<template>
  <div v-if="open" class="dialog-mask" role="dialog" aria-modal="true" aria-labelledby="dialog-title">
    <div class="dialog-container">
      <header class="dialog-header">
        <h2 id="dialog-title">{{ isEdit ? '编辑设备配置草稿' : '新建设备台账' }}</h2>
        <button class="dialog-close" type="button" @click="$emit('close')">×</button>
      </header>

      <!-- 三分区导航 Tab -->
      <nav class="dialog-tabs">
        <button
          type="button"
          class="tab-btn"
          :class="{ active: activeTab === 'connection' }"
          @click="activeTab = 'connection'"
        >
          1. 基础连接与通信
        </button>
        <button
          type="button"
          class="tab-btn"
          :class="{ active: activeTab === 'binding' }"
          @click="activeTab = 'binding'"
        >
          2. 点位映射与操作 (Binding)
        </button>
        <button
          type="button"
          class="tab-btn"
          :class="{ active: activeTab === 'timing' }"
          @click="activeTab = 'timing'"
        >
          3. 采集时序与队列 (Timing)
        </button>
      </nav>

      <div class="dialog-body">
        <article v-if="validationError || error" class="card form-error" role="alert">
          {{ validationError || error }}
        </article>

        <!-- Tab 1: 基础连接与通信配置 -->
        <section v-show="activeTab === 'connection'" class="form-grid">
          <div class="form-item">
            <label for="deviceId">设备编号 <span class="required">*</span></label>
            <input
              id="deviceId"
              v-model="deviceId"
              class="dps-input"
              :disabled="isEdit"
              placeholder="例如 ROBOT-01"
            />
          </div>

          <div class="form-item">
            <label for="name">设备名称 <span class="required">*</span></label>
            <input id="name" v-model="name" class="dps-input" placeholder="例如 1号码垛机器人" />
          </div>

          <div class="form-item">
            <label for="deviceType">设备分类 <span class="required">*</span></label>
            <select id="deviceType" v-model="deviceType" class="dps-select">
              <option value="Robot">码垛机器人</option>
              <option value="Conveyor">输送线系统</option>
              <option value="Camera">工业条码相机</option>
              <option value="BarcodeScanner">条码扫码器</option>
              <option value="Scale">在线称重机</option>
              <option value="Plc">PLC控制器</option>
            </select>
          </div>

          <div class="form-item">
            <label for="deviceProfile">描述模板 <span class="required">*</span></label>
            <select id="deviceProfile" v-model="deviceProfile" class="dps-select" @change="onProfileChange">
              <option v-for="prof in profiles" :key="prof.profileId" :value="prof.profileId">
                {{ prof.displayName }}
              </option>
            </select>
          </div>

          <div class="form-item">
            <label for="protocol">通信协议 <span class="required">*</span></label>
            <select id="protocol" v-model="protocol" class="dps-select">
              <option v-for="p in availableProtocols" :key="p" :value="p">
                {{ formatProtocolName(p) }}
              </option>
            </select>
          </div>

          <div class="form-item">
            <label for="criticality">关键度等级</label>
            <select id="criticality" v-model="criticality" class="dps-select">
              <option value="Normal">普通设备</option>
              <option value="Critical">关键核心设备</option>
            </select>
          </div>

          <div v-if="protocol === 'ModbusTcp'" class="form-item form-item--full modbus-tbc-warning">
            <div class="warning-banner">
              ⚠️ 现场点表未签署（BLOCKED_TBC）：物理 Modbus 设备在生产环境下将严格阻断激活，仅允许模拟器联调。
            </div>
          </div>

          <div class="form-item form-item--full">
            <fieldset class="connection-fieldset">
              <legend>通信连接参数</legend>
              <div class="connection-grid">
                <div class="form-item">
                  <label for="host">主机 IP / 域名 <span class="required">*</span></label>
                  <input
                    id="host"
                    v-model="host"
                    class="dps-input"
                    placeholder="192.168.1.10"
                    @blur="syncOpcUaEndpoint"
                  />
                </div>
                <div class="form-item">
                  <label for="port">端口号 <span class="required">*</span></label>
                  <input
                    id="port"
                    v-model.number="port"
                    type="number"
                    class="dps-input"
                    @blur="syncOpcUaEndpoint"
                  />
                </div>
                <div v-if="protocol === 'OpcUa'" class="form-item form-item--full">
                  <label for="endpointUrl">OPC UA 终结点 URI</label>
                  <div class="endpoint-input-row">
                    <input
                      id="endpointUrl"
                      v-model="endpointUrl"
                      class="dps-input"
                      placeholder="opc.tcp://192.168.1.10:4840/"
                    />
                    <IndustrialButton type="button" @click="syncOpcUaEndpoint">自动对齐</IndustrialButton>
                  </div>
                  <small class="form-tip">终结点的主机与端口必须与上方配置完全保持一致。</small>
                </div>
              </div>
            </fieldset>
          </div>

          <div class="form-item">
            <label class="checkbox-label">
              <input v-model="enabled" type="checkbox" />
              <span>启用此设备连接</span>
            </label>
          </div>

          <div class="form-item form-item--full">
            <label for="reason">变更原因说明 <span class="required">*</span></label>
            <input
              id="reason"
              v-model="reason"
              class="dps-input"
              placeholder="请说明本次修改原因（用于安全审计）"
            />
          </div>
        </section>

        <!-- Tab 2: 点位与操作映射 (Binding Profile) -->
        <section v-show="activeTab === 'binding'" class="tab-panel">
          <div class="sub-bar">
            <span>点位物理映射配置</span>
            <div class="mode-switch">
              <button
                type="button"
                class="mode-btn"
                :class="{ active: bindingMode === 'visual' }"
                @click="bindingMode = 'visual'"
              >
                结构化列表
              </button>
              <button
                type="button"
                class="mode-btn"
                :class="{ active: bindingMode === 'json' }"
                @click="bindingMode = 'json'"
              >
                专家级 JSON
              </button>
            </div>
          </div>

          <div v-if="bindingMode === 'visual'" class="points-visual-list">
            <div v-if="visualPoints.length === 0" class="empty-hint">
              当前模板尚未解析到点位配置，可切换至专家级 JSON 模式进行自定义配置。
            </div>
            <table v-else class="visual-table">
              <thead>
                <tr>
                  <th>点位标识</th>
                  <th>物理地址 / NodeId</th>
                  <th>数据类型</th>
                  <th>访问模式</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="pt in visualPoints" :key="pt.key">
                  <td class="mono font-bold">{{ pt.key }}</td>
                  <td class="mono">{{ pt.address }}</td>
                  <td>{{ pt.dataType }}</td>
                  <td>
                    <StatusTag
                      :tone="formatAccessModeTone(pt.accessMode)"
                      :label="formatAccessModeLabel(pt.accessMode)"
                    />
                  </td>
                </tr>
              </tbody>
            </table>
          </div>

          <div v-else class="json-editor-wrap">
            <textarea
              v-model="rawBindingJson"
              class="dps-textarea mono"
              rows="12"
              placeholder='{ "points": {}, "operations": {} }'
            />
            <small class="form-tip">保存时将自动校验 JSON 语法与 Profile 编译规则。</small>
          </div>
        </section>

        <!-- Tab 3: 采集时序与队列 (Timing Profile) -->
        <section v-show="activeTab === 'timing'" class="tab-panel">
          <div class="timing-grid">
            <div class="form-item">
              <label for="publishInterval">数据发布周期 (毫秒)</label>
              <input
                id="publishInterval"
                v-model.number="publishingIntervalMs"
                type="number"
                class="dps-input"
                min="10"
                max="60000"
                placeholder="留空使用协议默认"
              />
              <small class="form-tip">设备运行时向 DPS 派发最新值的时间间隔。</small>
            </div>

            <div class="form-item">
              <label for="samplingInterval">数据采样周期 (毫秒)</label>
              <input
                id="samplingInterval"
                v-model.number="samplingIntervalMs"
                type="number"
                class="dps-input"
                min="5"
                max="10000"
                placeholder="留空使用协议默认"
              />
              <small class="form-tip">底层驱动从物理硬件读取点位状态的扫描周期。</small>
            </div>

            <div class="form-item">
              <label for="pollInterval">设备轮询周期 (毫秒)</label>
              <input
                id="pollInterval"
                v-model.number="pollIntervalMs"
                type="number"
                class="dps-input"
                min="10"
                max="60000"
                placeholder="留空使用协议默认"
              />
              <small class="form-tip">轮询拉取协议的主动扫描周期（如 Modbus）。</small>
            </div>

            <div class="form-item">
              <label for="requestTimeout">通信请求超时 (毫秒)</label>
              <input
                id="requestTimeout"
                v-model.number="requestTimeoutMs"
                type="number"
                class="dps-input"
                min="50"
                max="120000"
                placeholder="留空使用协议默认"
              />
              <small class="form-tip">底层单次读写请求超时限制。</small>
            </div>

            <div class="form-item">
              <label for="reconnectMin">重连最小退避 (毫秒)</label>
              <input
                id="reconnectMin"
                v-model.number="reconnectMinMs"
                type="number"
                class="dps-input"
                min="10"
                max="60000"
                placeholder="留空使用协议默认"
              />
              <small class="form-tip">网络断开后初次重连的退避基准。</small>
            </div>

            <div class="form-item">
              <label for="reconnectMax">重连最大退避 (毫秒)</label>
              <input
                id="reconnectMax"
                v-model.number="reconnectMaxMs"
                type="number"
                class="dps-input"
                min="50"
                max="300000"
                placeholder="留空使用协议默认"
              />
              <small class="form-tip">退避重试的最大时间上限。</small>
            </div>
          </div>
        </section>
      </div>

      <footer class="dialog-footer">
        <IndustrialButton type="button" @click="$emit('close')">取消</IndustrialButton>
        <IndustrialButton tone="primary" :busy="saving" type="button" @click="handleSave">
          保存草稿
        </IndustrialButton>
      </footer>
    </div>
  </div>
</template>

<style scoped>
.dialog-mask {
  position: fixed;
  inset: 0;
  z-index: 1000;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgb(0 0 0 / 65%);
}

.dialog-container {
  width: min(760px, 94vw);
  max-height: 90vh;
  display: flex;
  flex-direction: column;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 6px;
  box-shadow: 0 10px 40px rgb(0 0 0 / 45%);
}

.dialog-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 14px 18px;
  border-bottom: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

.dialog-header h2 {
  margin: 0;
  font-size: 16px;
  font-weight: 600;
}

.dialog-close {
  background: transparent;
  border: none;
  font-size: 22px;
  color: var(--dps-muted);
  cursor: pointer;
}

.dialog-tabs {
  display: flex;
  border-bottom: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

.tab-btn {
  padding: 10px 16px;
  background: transparent;
  border: none;
  border-bottom: 2px solid transparent;
  color: var(--dps-muted);
  font-size: 13px;
  font-weight: 500;
  cursor: pointer;
  transition: all 0.15s ease;
}

.tab-btn:hover {
  color: var(--dps-text);
}

.tab-btn.active {
  color: var(--dps-accent);
  border-bottom-color: var(--dps-accent);
  background: var(--dps-surface);
}

.dialog-body {
  flex: 1;
  overflow-y: auto;
  padding: 16px 20px;
}

.form-error {
  margin-bottom: 14px;
  padding: 8px 12px;
  background: rgb(239 68 68 / 10%);
  color: var(--dps-danger);
  border: 1px solid rgb(239 68 68 / 25%);
  border-radius: 4px;
  font-size: 13px;
}

.form-grid {
  display: grid;
  grid-template-columns: repeat(2, 1fr);
  gap: 12px 16px;
}

.form-item {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.form-item--full {
  grid-column: span 2;
}

.required {
  color: var(--dps-danger);
}

.dps-input,
.dps-select,
.dps-textarea {
  height: 34px;
  padding: 0 10px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  color: inherit;
  font: inherit;
  box-sizing: border-box;
}

.dps-textarea {
  height: auto;
  padding: 8px 10px;
  resize: vertical;
  font-size: 13px;
  line-height: 1.4;
}

.connection-fieldset {
  margin: 0;
  padding: 12px 14px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface-2);
}

.connection-fieldset legend {
  padding: 0 6px;
  font-size: 13px;
  font-weight: 600;
  color: var(--dps-muted);
}

.connection-grid {
  display: grid;
  grid-template-columns: repeat(2, 1fr);
  gap: 10px 14px;
}

.endpoint-input-row {
  display: flex;
  gap: 8px;
}

.endpoint-input-row input {
  flex: 1;
}

.form-tip {
  font-size: 12px;
  color: var(--dps-muted);
}

.warning-banner {
  padding: 8px 12px;
  background: rgb(234 179 8 / 10%);
  color: var(--dps-warning);
  border: 1px solid rgb(234 179 8 / 25%);
  border-radius: 4px;
  font-size: 12px;
}

.checkbox-label {
  display: flex;
  align-items: center;
  gap: 8px;
  cursor: pointer;
  user-select: none;
}

/* Tab 2 样式 */
.tab-panel {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.sub-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding-bottom: 8px;
  border-bottom: 1px solid var(--dps-border);
  font-size: 13px;
  font-weight: 600;
}

.mode-switch {
  display: flex;
  background: var(--dps-surface-2);
  border-radius: 4px;
  padding: 2px;
  gap: 4px;
}

.mode-btn {
  padding: 4px 10px;
  border: none;
  background: transparent;
  border-radius: 3px;
  font-size: 12px;
  color: var(--dps-muted);
  cursor: pointer;
}

.mode-btn.active {
  background: var(--dps-surface);
  color: var(--dps-text);
  font-weight: 600;
  box-shadow: 0 1px 3px rgb(0 0 0 / 20%);
}

.visual-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 13px;
}

.visual-table th,
.visual-table td {
  padding: 8px 10px;
  border-bottom: 1px solid var(--dps-border);
  text-align: left;
}

.visual-table th {
  background: var(--dps-surface-2);
  color: var(--dps-muted);
}

.empty-hint {
  padding: 24px;
  text-align: center;
  color: var(--dps-muted);
  font-size: 13px;
}

.json-editor-wrap {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.timing-grid {
  display: grid;
  grid-template-columns: 1fr;
  gap: 14px;
}

.mono {
  font-family: var(--dps-font-mono, monospace);
}

.font-bold {
  font-weight: 600;
}

.dialog-footer {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 10px;
  padding: 12px 18px;
  border-top: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}
</style>
