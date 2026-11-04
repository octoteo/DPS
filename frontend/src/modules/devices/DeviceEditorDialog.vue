<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useServices } from '@/app/use-services'
import type { DeviceConnectionProbeRequest, DeviceConnectionProbeResponse } from '@/contracts/devices'
import IndustrialButton from '@/components/IndustrialButton.vue'
import { useDictStore } from '@/stores/dict.store'
import type { DeviceLedgerItem, DeviceLedgerSavePayload, DeviceProfileTemplate } from '@/contracts/production'
import { resolvePointChineseName } from './point-naming'

export interface VisualPointItem {
  _rowId: string
  _originalKey?: string
  key: string
  name: string
  address: string
  dataType: string
  accessMode: string
}

export interface DictOption {
  value: string
  label: string
}

const FALLBACK_DATA_TYPE_OPTIONS: DictOption[] = [
  { value: 'Boolean', label: '布尔型 (Boolean)' },
  { value: 'Int16', label: '16位整型 (Int16)' },
  { value: 'UInt16', label: '16位无符号整型 (UInt16)' },
  { value: 'Int32', label: '32位整型 (Int32)' },
  { value: 'UInt32', label: '32位无符号整型 (UInt32)' },
  { value: 'Int64', label: '64位长整型 (Int64)' },
  { value: 'UInt64', label: '64位无符号长整型 (UInt64)' },
  { value: 'Float', label: '单精度浮点 (Float)' },
  { value: 'Double', label: '双精度浮点 (Double)' },
  { value: 'String', label: '字符串 (String)' },
  { value: 'Byte', label: '字节 (Byte)' },
  { value: 'DateTime', label: '日期时间 (DateTime)' },
  { value: 'Boolean[]', label: '布尔数组 (Boolean[])' },
  { value: 'Int32[]', label: '32位整型数组 (Int32[])' },
  { value: 'String[]', label: '字符串数组 (String[])' },
  { value: '未指定', label: '未指定 (Unspecified)' },
]

const FALLBACK_ACCESS_MODE_OPTIONS: DictOption[] = [
  { value: 'ReadOnly', label: '只读 (ReadOnly)' },
  { value: 'WriteOnly', label: '只写 (WriteOnly)' },
  { value: 'ReadWrite', label: '读写 (ReadWrite)' },
  { value: 'Unspecified', label: '未指定 (Unspecified)' },
]

const props = defineProps<{
  open: boolean
  device: DeviceLedgerItem | null
  profiles: DeviceProfileTemplate[]
  saving: boolean
  error: string | null
}>()

let services: ReturnType<typeof useServices> | null = null
try {
  services = useServices()
} catch {
  // 单测或独立挂载未注入服务时优雅降级
}
const testingProbe = ref(false)
const probeResult = ref<DeviceConnectionProbeResponse | null>(null)

async function handleTestConnection(): Promise<void> {
  if (!services) {
    probeResult.value = {
      success: false,
      latencyMs: 0,
      message: '系统服务未就绪，无法发起测试。',
    }
    return
  }
  const trimmedHost = host.value.trim()
  if (!trimmedHost) {
    probeResult.value = {
      success: false,
      latencyMs: 0,
      message: '请先填写主机 IP 或域名。',
    }
    return
  }
  if (!port.value || port.value < 1 || port.value > 65535) {
    probeResult.value = {
      success: false,
      latencyMs: 0,
      message: '请先填写 1～65535 之间的有效端口号。',
    }
    return
  }

  testingProbe.value = true
  probeResult.value = null
  try {
    try {
      await services.auth.refreshAntiforgery()
    } catch {
      // 保持降级容错
    }
    const probeReq: DeviceConnectionProbeRequest = {
      protocol: protocol.value,
      host: trimmedHost,
      port: port.value,
      timeoutMs: 3000,
    }
    if (protocol.value === 'OpcUa' && endpointUrl.value.trim()) {
      probeReq.endpointUrl = endpointUrl.value.trim()
    }
    const res = await services.query.probeDeviceConnection(probeReq)
    probeResult.value = res
  } catch (cause) {
    probeResult.value = {
      success: false,
      latencyMs: 0,
      message: cause instanceof Error ? cause.message : '连通性测试请求执行异常。',
    }
  } finally {
    testingProbe.value = false
  }
}

const emit = defineEmits<{
  (e: 'close'): void
  (e: 'save', payload: { payload: DeviceLedgerSavePayload; reason: string }): void
}>()

const dictStore = useDictStore()

onMounted(() => {
  void dictStore.loadSnapshot('PointDataType').catch(() => undefined)
  void dictStore.loadSnapshot('PointAccessMode').catch(() => undefined)
})

const dataTypeOptions = computed<DictOption[]>(() => {
  const dictItems = dictStore.getOptions('PointDataType')
  if (dictItems.length > 0) {
    return dictItems.map((item) => ({ value: item.value, label: item.label }))
  }
  return FALLBACK_DATA_TYPE_OPTIONS
})

const accessModeOptions = computed<DictOption[]>(() => {
  const dictItems = dictStore.getOptions('PointAccessMode')
  if (dictItems.length > 0) {
    return dictItems.map((item) => ({ value: item.value, label: item.label }))
  }
  return FALLBACK_ACCESS_MODE_OPTIONS
})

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
const visualPoints = ref<VisualPointItem[]>([])
const pointSearchQuery = ref<string>('')

const filteredVisualPoints = computed(() => {
  const q = pointSearchQuery.value.trim().toLowerCase()
  if (!q) return visualPoints.value
  return visualPoints.value.filter(
    (pt) =>
      pt.key.toLowerCase().includes(q) ||
      pt.name.toLowerCase().includes(q) ||
      pt.address.toLowerCase().includes(q),
  )
})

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

export interface PointMetaDef {
  name?: string
  dataType: string
  accessMode: string
}

const COMMON_POINT_METAS: Record<string, PointMetaDef> = {
  'Status.Ready': { name: '设备就绪状态', dataType: 'Boolean', accessMode: 'ReadOnly' },
  'Status.Running': { name: '设备运行状态', dataType: 'Boolean', accessMode: 'ReadOnly' },
  'Status.Fault': { name: '设备故障报警', dataType: 'Boolean', accessMode: 'ReadOnly' },
  'Status.AutoMode': { name: '自动运行模式', dataType: 'Boolean', accessMode: 'ReadOnly' },
  'Status.Stable': { name: '测量稳定状态', dataType: 'Boolean', accessMode: 'ReadOnly' },
}

const KNOWN_PROFILE_POINT_METAS: Record<string, Record<string, PointMetaDef>> = {
  'GantryRobot.V1': {
    'Status.Ready': { name: '设备就绪状态', dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Running': { name: '设备运行状态', dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Fault': { name: '设备故障报警', dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.AutoMode': { name: '自动运行模式', dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Request.Seq': { name: '请求流水号', dataType: 'UInt32', accessMode: 'ReadWrite' },
    'Response.AcceptedSeq': { name: '受理流水号', dataType: 'UInt32', accessMode: 'ReadOnly' },
    'Response.RejectedSeq': { name: '拒绝流水号', dataType: 'UInt32', accessMode: 'ReadOnly' },
    'Execution.DoneSeq': { name: '完成流水号', dataType: 'UInt32', accessMode: 'ReadOnly' },
    'Position.X': { name: 'X轴坐标', dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.Y': { name: 'Y轴坐标', dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.Z': { name: 'Z轴坐标', dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.R': { name: 'R轴坐标', dataType: 'Double', accessMode: 'ReadOnly' },
  },
  'CodeReader.V1': {
    'Data.LastCode': { name: '最新读取条码', dataType: 'String', accessMode: 'ReadOnly' },
    'Data.LastReadTime': { name: '最后读取时间', dataType: 'DateTime', accessMode: 'ReadOnly' },
    'Status.Ready': { name: '扫码器就绪状态', dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Fault': { name: '扫码器故障报警', dataType: 'Boolean', accessMode: 'ReadOnly' },
  },
  'Scale.V1': {
    'Data.Weight': { name: '当前称重读数', dataType: 'Double', accessMode: 'ReadOnly' },
    'Data.Unit': { name: '称重计量单位', dataType: 'String', accessMode: 'ReadOnly' },
    'Status.Stable': { name: '称重稳定信号', dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Ready': { name: '称重机就绪状态', dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Fault': { name: '称重机故障报警', dataType: 'Boolean', accessMode: 'ReadOnly' },
  },
  'Conveyor.V1': {
    'Watchdog.Heartbeat': { name: '本站通讯心跳', dataType: 'Int16', accessMode: 'ReadWrite' },
    'Station3011.ScanRequest': { name: '3011扫码请求', dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Station3011.Barcode': { name: '3011条码', dataType: 'String', accessMode: 'ReadWrite' },
    'Station3011.ScanResult': { name: '3011扫码结果', dataType: 'Int16', accessMode: 'ReadWrite' },
    'Station3011.Status': { name: '3011工位状态', dataType: 'Int16', accessMode: 'ReadOnly' },
    'Station3012.ScaleRequest': { name: '3012称重请求', dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Station3012.Weight': { name: '3012重量', dataType: 'Single', accessMode: 'ReadWrite' },
    'Station3012.WeightResult': { name: '3012称重结果', dataType: 'Int16', accessMode: 'ReadWrite' },
    'Station3012.Status': { name: '3012工位状态', dataType: 'Int16', accessMode: 'ReadOnly' },
    'Station3022.ScanRequest': { name: '3022扫码请求', dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Station3022.Barcode': { name: '3022条码', dataType: 'String', accessMode: 'ReadWrite' },
    'Station3022.ScanResult': { name: '3022扫码结果', dataType: 'Int16', accessMode: 'ReadWrite' },
    'Station3022.Status': { name: '3022工位状态', dataType: 'Int16', accessMode: 'ReadOnly' },
    'Station3026.RoutingDirection': { name: '3026分流方向', dataType: 'Int16', accessMode: 'ReadWrite' },
    'Station3026.RoutingResult': { name: '3026分流结果', dataType: 'Int16', accessMode: 'ReadWrite' },
    'Station3026.Status': { name: '3026工位状态', dataType: 'Int16', accessMode: 'ReadOnly' },
    'Station3028.PickRequest': { name: '3028取料请求', dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Station3028.Barcode': { name: '3028条码', dataType: 'String', accessMode: 'ReadWrite' },
    'Station3028.PickComplete': { name: '3028取料完成', dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Station3028.Status': { name: '3028工位状态', dataType: 'Int16', accessMode: 'ReadOnly' },
    'Station3032.PickRequest': { name: '3032取料请求', dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Station3032.Barcode': { name: '3032条码', dataType: 'String', accessMode: 'ReadWrite' },
    'Station3032.PickComplete': { name: '3032取料完成', dataType: 'Boolean', accessMode: 'ReadWrite' },
    'Station3032.Status': { name: '3032工位状态', dataType: 'Int16', accessMode: 'ReadOnly' },
    'Recipe.Length': { name: '配方长度', dataType: 'Single', accessMode: 'ReadWrite' },
    'Recipe.Width': { name: '配方宽度', dataType: 'Single', accessMode: 'ReadWrite' },
    'Recipe.Height': { name: '配方高度', dataType: 'Single', accessMode: 'ReadWrite' },
    'Recipe.Pattern': { name: '配方花样', dataType: 'Int32', accessMode: 'ReadWrite' },
    'Recipe.Quantity': { name: '配方件数', dataType: 'Int32', accessMode: 'ReadWrite' },
    'Recipe.ReadLength': { name: '配方读取长度', dataType: 'Single', accessMode: 'ReadOnly' },
    'Recipe.ReadWidth': { name: '配方读取宽度', dataType: 'Single', accessMode: 'ReadOnly' },
    'Recipe.ReadHeight': { name: '配方读取高度', dataType: 'Single', accessMode: 'ReadOnly' },
    'Recipe.ReadPattern': { name: '配方读取花样', dataType: 'Int32', accessMode: 'ReadOnly' },
    'Recipe.ReadQuantity': { name: '配方读取件数', dataType: 'Int32', accessMode: 'ReadOnly' },
    'Recipe.ReadProductModel': { name: '读取产品型号', dataType: 'String', accessMode: 'ReadOnly' },
    'Recipe.ReadProductSpec': { name: '读取产品规格', dataType: 'String', accessMode: 'ReadOnly' },
    'Recipe.ReadProductColor': { name: '读取产品颜色', dataType: 'String', accessMode: 'ReadOnly' },
    'Recipe.ReadPackagingMethod': { name: '读取包装方式', dataType: 'String', accessMode: 'ReadOnly' },
    'Recipe.ReadPackagingSpec': { name: '读取包装规格', dataType: 'String', accessMode: 'ReadOnly' },
    'Status.Running': { name: '输送线运行状态', dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.Fault': { name: '输送线故障报警', dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.AutoMode': { name: '输送线自动模式', dataType: 'Boolean', accessMode: 'ReadOnly' },
    Speed: { name: '输送线当前速度', dataType: 'Double', accessMode: 'ReadOnly' },
  },
  'PlcHandshake.V1': {
    'Inspection.QrReqSeq': { name: '扫码触发请求号', dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.ScaleReqSeq': { name: '称重触发请求号', dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.ScaleBarcode': { name: '称重核验条码', dataType: 'String', accessMode: 'ReadOnly' },
    'Inspection.DoneSeq': { name: '质检完成请求号', dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.DoneDecision': { name: '质检判定结果', dataType: 'String', accessMode: 'ReadOnly' },
    'Inspection.RoutingReqSeq': { name: '分流分配请求号', dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.RoutingBarcode': { name: '分流核验条码', dataType: 'String', accessMode: 'ReadOnly' },
    'Inspection.RoutingDoneSeq': { name: '分流完成请求号', dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.RoutingDoneRoute': { name: '分流执行路由', dataType: 'String', accessMode: 'ReadOnly' },
    'Inspection.PickReqSeq': { name: '抓取取料请求号', dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PickBarcode': { name: '抓取核验条码', dataType: 'String', accessMode: 'ReadOnly' },
    'Inspection.PickArea': { name: '抓取目标库区', dataType: 'String', accessMode: 'ReadOnly' },
    'Inspection.PickAcceptedSeq': { name: '抓取受理请求号', dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PickDoneSeq': { name: '抓取完成请求号', dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PickDoneResult': { name: '抓取完成结果', dataType: 'String', accessMode: 'ReadOnly' },
    'Inspection.PlaceAcceptedSeq': { name: '放置受理请求号', dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PlaceDoneSeq': { name: '放置完成请求号', dataType: 'Int64', accessMode: 'ReadOnly' },
    'Inspection.PlaceDoneResult': { name: '放置完成结果', dataType: 'String', accessMode: 'ReadOnly' },
    'Response.QrBarcode': { name: '扫码应答条码内容', dataType: 'String', accessMode: 'WriteOnly' },
    'Response.QrRejectReason': { name: '扫码异常拒绝原因', dataType: 'String', accessMode: 'WriteOnly' },
    'Response.QrResultSeq': { name: '扫码结果确认序号', dataType: 'Int64', accessMode: 'WriteOnly' },
    'Response.WeightDecision': { name: '称重判定结果指令', dataType: 'String', accessMode: 'WriteOnly' },
    'Response.WeightReason': { name: '称重异常原因说明', dataType: 'String', accessMode: 'WriteOnly' },
    'Response.WeightResultSeq': { name: '称重结果确认序号', dataType: 'Int64', accessMode: 'WriteOnly' },
    'Response.RoutingBarcode': { name: '分流应答校验条码', dataType: 'String', accessMode: 'WriteOnly' },
    'Response.RoutingRejectReason': { name: '分流异常拒绝原因', dataType: 'String', accessMode: 'WriteOnly' },
    'Response.RoutingResultSeq': { name: '分流结果确认序号', dataType: 'Int64', accessMode: 'WriteOnly' },
    'Response.RoutingRoute': { name: '分流目标指定路线', dataType: 'String', accessMode: 'WriteOnly' },
    'Response.PickTaskSeq': { name: '取料指令任务序号', dataType: 'Int64', accessMode: 'WriteOnly' },
    'Response.PickTaskBarcode': { name: '取料指令核验条码', dataType: 'String', accessMode: 'WriteOnly' },
    'Response.PickTaskArea': { name: '取料指令目标库区', dataType: 'String', accessMode: 'WriteOnly' },
    'Response.PlaceTaskSeq': { name: '放料指令任务序号', dataType: 'Int64', accessMode: 'WriteOnly' },
    'Response.PlaceTaskStationId': { name: '放料指令目标工位', dataType: 'String', accessMode: 'WriteOnly' },
    'Response.PlaceTaskRoute': { name: '放料指令目标路线', dataType: 'String', accessMode: 'WriteOnly' },
    'Response.PlaceTaskPlacement': { name: '放料指令摆放规则', dataType: 'String', accessMode: 'WriteOnly' },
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
    // A区专属 (正交体系)
    'Status.A.Online': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.A.RunState': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Position.A.ActualX': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.A.ActualY': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.A.ActualZ': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.A.ActualR': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Pallet.A.CurrentCode': { dataType: 'String', accessMode: 'ReadOnly' },
    'Pallet.A.CurrentTotalLayers': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.A.CurrentTotalBoxes': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.A.CurrentLayer': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.A.CurrentBox': { dataType: 'Int32', accessMode: 'ReadOnly' },

    // B区专属 (正交体系)
    'Status.B.Online': { dataType: 'Boolean', accessMode: 'ReadOnly' },
    'Status.B.RunState': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Position.B.ActualX': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.B.ActualY': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.B.ActualZ': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Position.B.ActualR': { dataType: 'Double', accessMode: 'ReadOnly' },
    'Pallet.B.CurrentCode': { dataType: 'String', accessMode: 'ReadOnly' },
    'Pallet.B.CurrentTotalLayers': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.B.CurrentTotalBoxes': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.B.CurrentLayer': { dataType: 'Int32', accessMode: 'ReadOnly' },
    'Pallet.B.CurrentBox': { dataType: 'Int32', accessMode: 'ReadOnly' },

    // 兼容别名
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

function switchBindingMode(mode: 'visual' | 'json'): void {
  if (mode === 'visual' && bindingMode.value === 'json') {
    // 从 JSON 切换至结构化列表时，必须先校验并同步最新 JSON，防止脏数据覆盖
    try {
      parseBindingToVisual(rawBindingJson.value)
      validationError.value = null
    } catch {
      validationError.value =
        '底层绑定配置文件（Binding Profile）格式错误，非有效 JSON，请先在 JSON 模式中修复。'
      return
    }
  }
  bindingMode.value = mode
}

let rowIdSeed = 0
function generateRowId(): string {
  return `pt_row_${String(++rowIdSeed)}_${Date.now().toString(36)}`
}

function handleKeyRename(pt: VisualPointItem, newKeyInput?: string): void {
  const rawKey = newKeyInput !== undefined && newKeyInput.trim() !== '' ? newKeyInput : pt.key
  const newKey = rawKey.trim()
  const oldKey = pt._originalKey ?? pt.key

  if (newKey === oldKey) {
    pt.key = oldKey
    return
  }

  if (!newKey) {
    validationError.value = '点位标识不能为空。'
    pt.key = oldKey
    return
  }

  const isDuplicate = visualPoints.value.some((item) => item._rowId !== pt._rowId && item.key === newKey)
  if (isDuplicate) {
    validationError.value = `点位标识“${newKey}”已存在，不可重复。`
    pt.key = oldKey
    return
  }

  validationError.value = null
  pt.key = newKey
  pt._originalKey = newKey

  // 若当前点位名称为空、等于旧键名或属于旧键名的自动翻译名称，则智能推荐新键名的中文名称
  const oldExpectedName = resolvePointChineseName(oldKey, deviceProfile.value)
  if (!pt.name || pt.name === oldKey || pt.name === oldExpectedName) {
    pt.name = resolvePointChineseName(newKey, deviceProfile.value)
  }

  // 无损同步底层 rawBindingJson 的 key
  try {
    const bindingObj = (JSON.parse(rawBindingJson.value) || {}) as Record<string, unknown>
    if (!bindingObj.points || typeof bindingObj.points !== 'object') {
      bindingObj.points = {}
    }
    const pts = bindingObj.points as Record<string, unknown>
    const currentEntry = pts[oldKey]
    Reflect.deleteProperty(pts, oldKey)

    if (currentEntry !== undefined) {
      if (typeof currentEntry === 'object' && currentEntry !== null) {
        pts[newKey] = currentEntry
      } else {
        const nodeId =
          typeof currentEntry === 'string'
            ? currentEntry
            : typeof currentEntry === 'number' || typeof currentEntry === 'boolean'
              ? String(currentEntry)
              : 'null'
        pts[newKey] = {
          name: pt.name,
          nodeId,
          dataType: pt.dataType,
          accessMode: pt.accessMode,
        }
      }
    } else {
      pts[newKey] = {
        name: pt.name,
        nodeId: pt.address,
        dataType: pt.dataType,
        accessMode: pt.accessMode,
      }
    }
    rawBindingJson.value = JSON.stringify(bindingObj, null, 2)
  } catch {
    // 忽略异常
  }
}

function syncVisualPointName(key: string, newName: string): void {
  const target = visualPoints.value.find((pt) => pt.key === key)
  if (target) {
    target.name = newName
  }

  try {
    const bindingObj = (JSON.parse(rawBindingJson.value) || {}) as Record<string, unknown>
    if (!bindingObj.points || typeof bindingObj.points !== 'object') {
      bindingObj.points = {}
    }
    const pts = bindingObj.points as Record<string, unknown>
    const currentEntry = pts[key]

    if (typeof currentEntry === 'string') {
      pts[key] = {
        name: newName,
        nodeId: currentEntry,
        dataType: target?.dataType ?? '未指定',
        accessMode: target?.accessMode ?? 'Unspecified',
      }
    } else if (currentEntry && typeof currentEntry === 'object') {
      const entryObj = { ...(currentEntry as Record<string, unknown>) }
      entryObj.name = newName
      pts[key] = entryObj
    } else {
      pts[key] = {
        name: newName,
        nodeId: target?.address ?? '',
        dataType: target?.dataType ?? '未指定',
        accessMode: target?.accessMode ?? 'Unspecified',
      }
    }
    rawBindingJson.value = JSON.stringify(bindingObj, null, 2)
  } catch {
    // 忽略异常
  }
}

function syncVisualPointAddress(key: string, newAddress: string): void {
  const target = visualPoints.value.find((pt) => pt.key === key)
  if (target) {
    target.address = newAddress
  }

  try {
    const bindingObj = (JSON.parse(rawBindingJson.value) || {}) as Record<string, unknown>
    if (!bindingObj.points || typeof bindingObj.points !== 'object') {
      bindingObj.points = {}
    }
    const pts = bindingObj.points as Record<string, unknown>
    const currentEntry = pts[key]

    if (typeof currentEntry === 'string') {
      pts[key] = newAddress
    } else if (currentEntry && typeof currentEntry === 'object') {
      const entryObj = { ...(currentEntry as Record<string, unknown>) }
      if ('nodeId' in entryObj || protocol.value === 'OpcUa') {
        entryObj.nodeId = newAddress
      } else if ('address' in entryObj || protocol.value === 'ModbusTcp') {
        const num = Number(newAddress)
        entryObj.address = !isNaN(num) && newAddress.trim() !== '' ? num : newAddress
      } else if ('source' in entryObj || protocol.value === 'CustomTcp') {
        entryObj.source = newAddress
      } else {
        entryObj.nodeId = newAddress
      }
      pts[key] = entryObj
    } else {
      if (protocol.value === 'OpcUa') {
        pts[key] = { kind: 'Point', name: target?.name ?? key, nodeId: newAddress }
      } else if (protocol.value === 'ModbusTcp') {
        const num = Number(newAddress)
        pts[key] = {
          kind: 'Point',
          name: target?.name ?? key,
          address: !isNaN(num) && newAddress.trim() !== '' ? num : newAddress,
        }
      } else {
        pts[key] = { kind: 'Point', name: target?.name ?? key, source: newAddress }
      }
    }

    rawBindingJson.value = JSON.stringify(bindingObj, null, 2)
  } catch {
    // 忽略未闭合语法过程中的临时同步异常
  }
}

function syncVisualPointDataType(key: string, newDataType: string): void {
  const target = visualPoints.value.find((pt) => pt.key === key)
  if (target) {
    target.dataType = newDataType
  }

  try {
    const bindingObj = (JSON.parse(rawBindingJson.value) || {}) as Record<string, unknown>
    if (!bindingObj.points || typeof bindingObj.points !== 'object') {
      bindingObj.points = {}
    }
    const pts = bindingObj.points as Record<string, unknown>
    const currentEntry = pts[key]

    if (typeof currentEntry === 'string') {
      pts[key] = {
        name: target?.name ?? key,
        nodeId: currentEntry,
        dataType: newDataType,
        accessMode: target?.accessMode ?? 'Unspecified',
      }
    } else if (currentEntry && typeof currentEntry === 'object') {
      const entryObj = { ...(currentEntry as Record<string, unknown>) }
      entryObj.dataType = newDataType
      pts[key] = entryObj
    } else {
      pts[key] = {
        name: target?.name ?? key,
        nodeId: target?.address ?? '',
        dataType: newDataType,
        accessMode: target?.accessMode ?? 'Unspecified',
      }
    }
    rawBindingJson.value = JSON.stringify(bindingObj, null, 2)
  } catch {
    // 忽略异常
  }
}

function syncVisualPointAccessMode(key: string, newAccessMode: string): void {
  const target = visualPoints.value.find((pt) => pt.key === key)
  if (target) {
    target.accessMode = newAccessMode
  }

  try {
    const bindingObj = (JSON.parse(rawBindingJson.value) || {}) as Record<string, unknown>
    if (!bindingObj.points || typeof bindingObj.points !== 'object') {
      bindingObj.points = {}
    }
    const pts = bindingObj.points as Record<string, unknown>
    const currentEntry = pts[key]

    if (typeof currentEntry === 'string') {
      pts[key] = {
        name: target?.name ?? key,
        nodeId: currentEntry,
        dataType: target?.dataType ?? '未指定',
        accessMode: newAccessMode,
      }
    } else if (currentEntry && typeof currentEntry === 'object') {
      const entryObj = { ...(currentEntry as Record<string, unknown>) }
      entryObj.accessMode = newAccessMode
      pts[key] = entryObj
    } else {
      pts[key] = {
        name: target?.name ?? key,
        nodeId: target?.address ?? '',
        dataType: target?.dataType ?? '未指定',
        accessMode: newAccessMode,
      }
    }
    rawBindingJson.value = JSON.stringify(bindingObj, null, 2)
  } catch {
    // 忽略异常
  }
}

function addNewPoint(): void {
  let counter = visualPoints.value.length + 1
  let newKey = `CustomPoint_${String(counter)}`
  while (visualPoints.value.some((pt) => pt.key === newKey)) {
    counter++
    newKey = `CustomPoint_${String(counter)}`
  }

  const newRow: VisualPointItem = {
    _rowId: generateRowId(),
    _originalKey: newKey,
    key: newKey,
    name: `自定义点位 ${String(counter)}`,
    address: '',
    dataType: 'Int32',
    accessMode: 'ReadWrite',
  }

  visualPoints.value.push(newRow)

  try {
    const bindingObj = (JSON.parse(rawBindingJson.value) || {}) as Record<string, unknown>
    if (!bindingObj.points || typeof bindingObj.points !== 'object') {
      bindingObj.points = {}
    }
    const pts = bindingObj.points as Record<string, unknown>
    pts[newKey] = {
      name: newRow.name,
      nodeId: '',
      dataType: newRow.dataType,
      accessMode: newRow.accessMode,
    }
    rawBindingJson.value = JSON.stringify(bindingObj, null, 2)
  } catch {
    // 忽略异常
  }
}

function removePoint(key: string): void {
  const index = visualPoints.value.findIndex((pt) => pt.key === key)
  if (index >= 0) {
    visualPoints.value.splice(index, 1)
  }

  try {
    const bindingObj = (JSON.parse(rawBindingJson.value) || {}) as Record<string, unknown>
    if (bindingObj.points && typeof bindingObj.points === 'object') {
      const pts = bindingObj.points as Record<string, unknown>
      Reflect.deleteProperty(pts, key)
      rawBindingJson.value = JSON.stringify(bindingObj, null, 2)
    }
  } catch {
    // 忽略异常
  }
}

function resetPointsToProfileTemplate(): void {
  const prof = selectedProfile.value
  if (!prof || !prof.defaultBindingProfileJson) return
  rawBindingJson.value = prof.defaultBindingProfileJson
  parseBindingToVisual(rawBindingJson.value)
  pointSearchQuery.value = ''
}

function parseBindingToVisual(jsonStr: string): void {
  try {
    const obj = JSON.parse(jsonStr) as Record<string, unknown>
    const pts = (obj.points && typeof obj.points === 'object' ? obj.points : {}) as Record<
      string,
      Record<string, unknown> | string | null
    >
    const currentProfileId = deviceProfile.value
    const profileMetas = KNOWN_PROFILE_POINT_METAS[currentProfileId] ?? {}

    // 尽量保持现有行的 _rowId，防止编辑点位标识时重新渲染导致输入框焦点丢失
    const existingRowIdMap = new Map<string, string>()
    for (const p of visualPoints.value) {
      existingRowIdMap.set(p.key, p._rowId)
    }

    visualPoints.value = Object.entries(pts).map(([k, v]) => {
      let node: unknown = ''
      let nameVal: string | undefined
      let dTypeVal: string | undefined
      let rawModeVal: string | undefined

      if (typeof v === 'string') {
        node = v
      } else if (v !== null && typeof v === 'object') {
        node = v.nodeId ?? v.address ?? v.sourceKey ?? v.source
        if (typeof v.name === 'string' && v.name.trim().length > 0) nameVal = v.name
        else if (typeof v.description === 'string' && v.description.trim().length > 0) nameVal = v.description
        if (typeof v.dataType === 'string' && v.dataType.trim().length > 0) dTypeVal = v.dataType
        else if (typeof v.type === 'string' && v.type.trim().length > 0) dTypeVal = v.type
        if (typeof v.accessMode === 'string' && v.accessMode.trim().length > 0) rawModeVal = v.accessMode
        else if (typeof v.AccessMode === 'string' && v.AccessMode.trim().length > 0) rawModeVal = v.AccessMode
      }

      const meta = profileMetas[k] ?? COMMON_POINT_METAS[k]
      const ptName = nameVal ?? meta?.name ?? resolvePointChineseName(k, currentProfileId)
      const dType = dTypeVal ?? meta?.dataType ?? '未指定'
      const rawMode = rawModeVal ?? meta?.accessMode ?? 'Unspecified'

      return {
        _rowId: existingRowIdMap.get(k) ?? generateRowId(),
        _originalKey: k,
        key: k,
        name: ptName,
        address: safeString(node, ''),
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

// 地址与终结点同步建议（智能保留路径与查询参数，仅更新 host 与 port）
function syncOpcUaEndpoint(forceResetRoot = false): void {
  if (protocol.value !== 'OpcUa') return
  const trimmedHost = host.value.trim()
  const currentPort = port.value
  if (!trimmedHost) return

  if (forceResetRoot || !endpointUrl.value) {
    endpointUrl.value = `opc.tcp://${trimmedHost}:${String(currentPort)}/`
    return
  }

  try {
    const rawUrl = endpointUrl.value.startsWith('opc.tcp://')
      ? endpointUrl.value
      : `opc.tcp://${endpointUrl.value.replace(/^[^:]+:\/\//, '')}`
    const parsed = new URL(rawUrl)
    parsed.protocol = 'opc.tcp:'
    parsed.hostname = trimmedHost
    parsed.port = String(currentPort)
    endpointUrl.value = parsed.toString()
  } catch {
    endpointUrl.value = `opc.tcp://${trimmedHost}:${String(currentPort)}/`
  }
}

// 监听主机、端口或协议变动，自动平滑同步 OPC UA 终结点
watch([host, port, protocol, endpointUrl], () => {
  probeResult.value = null
})

watch([host, port, protocol], ([newHost, newPort, newProto]) => {
  if (newProto === 'OpcUa' && newHost && newPort) {
    syncOpcUaEndpoint(false)
  }
})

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

  // OPC UA 终结点校验与智能平滑对齐兜底
  if (protocol.value === 'OpcUa') {
    if (!endpointUrl.value) {
      syncOpcUaEndpoint(true)
    } else {
      try {
        const uri = new URL(endpointUrl.value)
        if (
          uri.hostname.toLowerCase() !== trimmedHost.toLowerCase() ||
          (uri.port && Number(uri.port) !== port.value)
        ) {
          syncOpcUaEndpoint(false)
        }
      } catch {
        syncOpcUaEndpoint(true)
      }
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
                  <input id="host" v-model="host" class="dps-input" placeholder="192.168.1.10" />
                </div>
                <div class="form-item">
                  <label for="port">端口号 <span class="required">*</span></label>
                  <input id="port" v-model.number="port" type="number" class="dps-input" />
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
                    <IndustrialButton type="button" @click="syncOpcUaEndpoint(true)"
                      >自动对齐</IndustrialButton
                    >
                  </div>
                  <small class="form-tip">终结点的主机与端口必须与上方配置完全保持一致。</small>
                </div>

                <!-- 独立手动测试连通性按钮与即时反馈徽章 -->
                <div class="form-item form-item--full probe-action-container">
                  <div class="probe-btn-row">
                    <IndustrialButton
                      type="button"
                      :busy="testingProbe"
                      :disabled="!host || !port || testingProbe"
                      @click="handleTestConnection"
                    >
                      ⚡ 测试连通性
                    </IndustrialButton>
                    <small class="probe-hint-text">
                      直接对当前目标 IP 与端口发起 3 秒有界探针，保存前快速预检硬件物理网络连通状态。
                    </small>
                  </div>

                  <div
                    v-if="probeResult"
                    class="probe-feedback-badge"
                    :class="{
                      'probe-feedback-badge--success': probeResult.success,
                      'probe-feedback-badge--error': !probeResult.success,
                    }"
                    role="status"
                  >
                    <span class="probe-badge-icon">{{ probeResult.success ? '✓' : '✕' }}</span>
                    <div class="probe-badge-content">
                      <div class="probe-badge-title">
                        <strong>{{ probeResult.success ? '连通性测试通过' : '连通性测试未通过' }}</strong>
                        <span class="probe-latency">耗时 {{ probeResult.latencyMs }} 毫秒</span>
                      </div>
                      <p class="probe-badge-message">{{ probeResult.message }}</p>
                      <small v-if="probeResult.details" class="probe-badge-details">{{
                        probeResult.details
                      }}</small>
                    </div>
                  </div>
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
                @click="switchBindingMode('visual')"
              >
                结构化列表
              </button>
              <button
                type="button"
                class="mode-btn"
                :class="{ active: bindingMode === 'json' }"
                @click="switchBindingMode('json')"
              >
                专家级 JSON
              </button>
            </div>
          </div>

          <div v-if="bindingMode === 'visual'" class="points-visual-list">
            <div class="visual-toolbar">
              <div class="search-input-wrap">
                <input
                  v-model="pointSearchQuery"
                  type="text"
                  class="dps-input dps-input--sm"
                  placeholder="搜索点位标识、名称或物理地址..."
                />
                <button
                  v-if="pointSearchQuery"
                  type="button"
                  class="clear-search-btn"
                  title="清空搜索"
                  @click="pointSearchQuery = ''"
                >
                  ✕
                </button>
              </div>
              <div class="toolbar-actions">
                <span class="point-count-badge">
                  共 {{ visualPoints.length }} 项<template v-if="pointSearchQuery"
                    >（筛选出 {{ filteredVisualPoints.length }} 项）</template
                  >
                </span>
                <IndustrialButton
                  type="button"
                  tone="primary"
                  size="sm"
                  title="添加一个自定义设备物理点位"
                  @click="addNewPoint"
                >
                  ➕ 添加点位
                </IndustrialButton>
                <IndustrialButton
                  type="button"
                  tone="neutral"
                  size="sm"
                  title="将所有点位恢复为当前模板的默认物理映射"
                  @click="resetPointsToProfileTemplate"
                >
                  恢复模板默认
                </IndustrialButton>
              </div>
            </div>

            <div v-if="visualPoints.length === 0" class="empty-hint">
              当前模板尚未配置点位，可点击“➕ 添加点位”或切换至专家级 JSON 模式进行配置。
            </div>
            <div v-else-if="filteredVisualPoints.length === 0" class="empty-hint">
              未找到与“{{ pointSearchQuery }}”匹配的点位。
            </div>
            <div v-else class="visual-table-wrap">
              <table class="visual-table">
                <thead>
                  <tr>
                    <th style="width: 22%">点位标识</th>
                    <th style="width: 20%">点位名称</th>
                    <th style="width: 25%">物理地址 / NodeId</th>
                    <th style="width: 15%">数据类型</th>
                    <th style="width: 12%">访问模式</th>
                    <th style="width: 6%; text-align: center">操作</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="pt in filteredVisualPoints" :key="pt._rowId" :data-point-key="pt.key">
                    <td class="key-cell">
                      <input
                        v-model="pt.key"
                        type="text"
                        class="dps-input dps-input--sm mono key-input"
                        placeholder="点位标识 Key"
                        @change="handleKeyRename(pt)"
                      />
                      <span class="sr-only">{{ pt.key }}</span>
                    </td>
                    <td class="name-cell">
                      <input
                        :value="pt.name"
                        type="text"
                        class="dps-input dps-input--sm name-input"
                        placeholder="点位中文业务名称"
                        @input="syncVisualPointName(pt.key, ($event.target as HTMLInputElement).value)"
                      />
                    </td>
                    <td class="address-cell">
                      <input
                        :value="pt.address"
                        type="text"
                        class="dps-input dps-input--sm mono address-input"
                        placeholder="物理 NodeId / 寄存器地址"
                        @input="syncVisualPointAddress(pt.key, ($event.target as HTMLInputElement).value)"
                      />
                    </td>
                    <td class="type-cell">
                      <select
                        :value="pt.dataType"
                        class="dps-select dps-select--sm type-select"
                        @change="syncVisualPointDataType(pt.key, ($event.target as HTMLSelectElement).value)"
                      >
                        <option
                          v-if="!dataTypeOptions.some((o) => o.value === pt.dataType) && pt.dataType"
                          :value="pt.dataType"
                        >
                          {{ pt.dataType }}
                        </option>
                        <option v-for="opt in dataTypeOptions" :key="opt.value" :value="opt.value">
                          {{ opt.label }}
                        </option>
                      </select>
                    </td>
                    <td class="mode-cell">
                      <select
                        :value="pt.accessMode"
                        class="dps-select dps-select--sm mode-select"
                        @change="
                          syncVisualPointAccessMode(pt.key, ($event.target as HTMLSelectElement).value)
                        "
                      >
                        <option v-for="opt in accessModeOptions" :key="opt.value" :value="opt.value">
                          {{ opt.label }}
                        </option>
                      </select>
                    </td>
                    <td class="action-cell">
                      <button
                        type="button"
                        class="row-delete-btn"
                        title="删除该点位"
                        @click="removePoint(pt.key)"
                      >
                        ✕
                      </button>
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>

          <div v-else class="json-editor-wrap">
            <textarea
              v-model="rawBindingJson"
              class="dps-textarea mono"
              rows="12"
              placeholder='{ "points": {}, "operations": {} }'
            />
            <small class="form-tip">保存或切换模式时将自动校验并双向同步结构化列表。</small>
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

.visual-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 8px;
}

.search-input-wrap {
  position: relative;
  flex: 1;
  max-width: 320px;
}

.clear-search-btn {
  position: absolute;
  right: 8px;
  top: 50%;
  transform: translateY(-50%);
  background: none;
  border: none;
  color: var(--dps-muted);
  cursor: pointer;
  font-size: 11px;
  padding: 2px 4px;
}

.clear-search-btn:hover {
  color: var(--dps-text);
}

.toolbar-actions {
  display: flex;
  align-items: center;
  gap: 12px;
}

.point-count-badge {
  font-size: 12px;
  color: var(--dps-muted);
}

.visual-table-wrap {
  max-height: 420px;
  overflow-y: auto;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.visual-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 13px;
}

.visual-table th,
.visual-table td {
  padding: 6px 10px;
  border-bottom: 1px solid var(--dps-border);
  text-align: left;
}

.visual-table th {
  background: var(--dps-surface-2);
  color: var(--dps-muted);
  position: sticky;
  top: 0;
  z-index: 1;
}

.key-cell,
.name-cell,
.type-cell,
.mode-cell,
.address-cell {
  padding: 4px 6px !important;
}

.key-input,
.name-input,
.address-input {
  width: 100%;
  padding: 4px 8px;
  font-size: 12px;
  box-sizing: border-box;
}

.type-select,
.mode-select {
  width: 100%;
  padding: 3px 6px;
  font-size: 12px;
  box-sizing: border-box;
}

.action-cell {
  text-align: center;
  padding: 4px !important;
}

.row-delete-btn {
  background: transparent;
  border: 1px solid transparent;
  border-radius: 3px;
  color: var(--dps-danger, #ef4444);
  cursor: pointer;
  padding: 3px 6px;
  font-size: 12px;
  line-height: 1;
  transition: all 0.15s ease;
}

.row-delete-btn:hover {
  background: var(--dps-danger-bg, rgb(239 68 68 / 10%));
  border-color: var(--dps-danger, #ef4444);
}

.sr-only {
  position: absolute;
  width: 1px;
  height: 1px;
  padding: 0;
  margin: -1px;
  overflow: hidden;
  clip: rect(0, 0, 0, 0);
  white-space: nowrap;
  border-width: 0;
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

.probe-action-container {
  margin-top: 8px;
  padding-top: 10px;
  border-top: 1px dashed var(--dps-border);
}

.probe-btn-row {
  display: flex;
  align-items: center;
  gap: 12px;
}

.probe-hint-text {
  color: var(--dps-muted);
  font-size: 11px;
}

.probe-feedback-badge {
  display: flex;
  align-items: flex-start;
  gap: 10px;
  margin-top: 10px;
  padding: 8px 12px;
  border-radius: 4px;
  font-size: 12px;
  line-height: 1.4;
}

.probe-feedback-badge--success {
  background: color-mix(in srgb, var(--dps-success) 10%, transparent);
  border: 1px solid var(--dps-success);
  color: var(--dps-success);
}

.probe-feedback-badge--error {
  background: color-mix(in srgb, var(--dps-danger) 8%, transparent);
  border: 1px solid var(--dps-danger);
  color: var(--dps-danger);
}

.probe-badge-icon {
  font-size: 14px;
  font-weight: 800;
  line-height: 1.2;
}

.probe-badge-content {
  flex: 1;
}

.probe-badge-title {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 2px;
}

.probe-latency {
  font-size: 11px;
  opacity: 0.85;
}

.probe-badge-message {
  margin: 0;
  font-size: 12px;
}

.probe-badge-details {
  display: block;
  margin-top: 2px;
  font-size: 11px;
  opacity: 0.8;
}
</style>
