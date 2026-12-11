<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, reactive, ref, watch } from 'vue'
import { useGlobalVirtualKeyboard } from '@/app/use-global-virtual-keyboard'
import { useServices } from '@/app/use-services'
import DataTable from '@/components/DataTable.vue'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { Pallet } from '@/contracts/domain'
import type {
  PalletCycle,
  PalletCycleStatus,
  PalletRouteDomain,
  PalletStation,
  PalletStationState,
  ProductionOrderSummary,
  StationConfigPayload,
} from '@/contracts/production'
import OverviewKpiGrid from '@/modules/overview/components/OverviewKpiGrid.vue'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'
import { formatCommandError, submitAndReconcile } from '@/utils/command-reconcile'
import { createUuid } from '@/utils/uuid'

const services = useServices()
const runtime = useRuntimeStore()

// 主视图切换：默认展示每日托盘码垛单据台账，可切换工位实时监控
const activeTab = ref<'orders' | 'stations'>('orders')
const stationView = ref<'matrix' | 'table'>('matrix')

// 托盘管理启用托盘主数据（用于单据开工、工位配置与筛选必选）
const activePallets = ref<Pallet[]>([])
const palletLoadWarning = ref('')

// 生产单据台账状态（使用本地产线日历日期，避免凌晨 00:00~08:00 因 UTC 偏差导致当日单据不显示）
function formatLocalDate(date: Date): string {
  const year = String(date.getFullYear())
  const month = String(date.getMonth() + 1).padStart(2, '0')
  const day = String(date.getDate()).padStart(2, '0')
  return `${year}-${month}-${day}`
}
const todayIso = formatLocalDate(new Date())
const orderBusinessDate = ref(todayIso)
const orderStatus = ref<PalletCycleStatus | ''>('')
const orderPalletId = ref('')
const orderKeyword = ref('')
const orderPage = ref(1)
const orderPageSize = ref(20)
const orderTotal = ref(0)
const orders = ref<PalletCycle[]>([])
const orderSummary = ref<ProductionOrderSummary>({
  totalOrders: 0,
  activeOrders: 0,
  completedOrders: 0,
  totalBoxes: 0,
})
const loadingOrders = ref(false)
const orderError = ref('')

// 选中单据详情抽屉
const selectedOrderId = ref<string | null>(null)
const orderDetail = ref<PalletCycle | null>(null)
const loadingOrderDetail = ref(false)
const orderDetailLayer = ref(1)

// 新建码垛单据弹窗
const createOrderOpen = ref(false)
const createOrderForm = reactive({
  palletId: '',
  palletStationId: '',
  finishedMaterialCode: '',
})

// 工位监控状态
const stations = ref<PalletStation[]>([])
const selectedId = ref<string | null>(null)
const detail = ref<PalletStation | null>(null)
const zone = ref('')
const state = ref<PalletStationState | ''>('')
const keyword = ref('')
const loading = ref(false)
const loadingDetail = ref(false)
const busy = ref(false)
const error = ref('')
const detailError = ref('')
const notice = ref('')
const layer = ref(1)
const material = ref('')
const selectedStationPalletId = ref('')
const editor = ref<'register' | 'configure' | null>(null)
const confirmation = ref<'request' | 'confirm' | 'presence' | null>(null)
const confirmationTargetStation = ref<PalletStation | null>(null)

let listGeneration = 0
let detailGeneration = 0
let orderListGeneration = 0
let orderDetailGeneration = 0

const keyboard = useGlobalVirtualKeyboard()
const keyboardHeight = ref(0)
const panelStyle = computed(() => ({ insetBlockEnd: String(keyboardHeight.value) + 'px' }))
let keyboardObserver: ResizeObserver | undefined
watch(keyboard.visible, async (visible) => {
  keyboardObserver?.disconnect()
  keyboardHeight.value = 0
  if (!visible) return
  await nextTick()
  const element = document.querySelector('.industrial-virtual-keyboard')
  if (!element || !keyboard.visible.value) return
  keyboardObserver = new ResizeObserver(() => {
    keyboardHeight.value = element.getBoundingClientRect().height
  })
  keyboardObserver.observe(element)
})
onBeforeUnmount(() => keyboardObserver?.disconnect())

const defaultConfig: StationConfigPayload = {
  palletStationId: '',
  routeDomain: 'ManualOrAgv',
  zoneName: '',
  displayOrder: 0,
  isEnabled: true,
  dispatchMode: 'Auto',
  lockedMaterialCode: null,
  palletId: null,
}
const form = reactive<StationConfigPayload>({ ...defaultConfig })
const states: Record<PalletStationState, string> = {
  Empty: '空闲',
  Active: '码放中',
  Full: '满垛',
  Clearing: '清线中',
  Reconciling: '待核对',
  Blocked: '已阻断',
}
const cycleStatuses: Record<PalletCycleStatus, string> = {
  Active: '码放中',
  Clearing: '清线中',
  Completed: '满垛完成',
  ForceEnded: '提前结垛',
  Terminated: '已终止',
}
const routes: Record<PalletRouteDomain, string> = {
  Upper: '上层',
  Lower: '下层',
  ManualOrAgv: '人工或自动导引车',
}
const timeFormat = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'short', timeStyle: 'short' })

const readyStations = computed(() =>
  stations.value.filter((s) => s.state === 'Empty' && s.isEnabled && s.isPalletPresent),
)
const zones = computed(() => [...new Set(stations.value.map((station) => station.zoneName))])
const filtered = computed(() => {
  const term = keyword.value.trim().toLocaleLowerCase()
  return stations.value.filter((station) => {
    const cycle = station.currentCycle
    return (
      (!zone.value || station.zoneName === zone.value) &&
      (!state.value || station.state === state.value) &&
      [
        station.palletStationId,
        station.pallet?.code,
        station.pallet?.name,
        cycle?.documentNo,
        cycle?.finishedMaterialCode,
        cycle?.finishedMaterialName,
        cycle?.recipe.recipeCode,
      ].some((value) => value?.toLocaleLowerCase().includes(term))
    )
  })
})

const cards = computed(() =>
  [
    {
      label: orderBusinessDate.value ? '当日单据' : '单据总数',
      value: orderSummary.value.totalOrders,
      unit: '单',
    },
    { label: '码放中', value: orderSummary.value.activeOrders, unit: '单' },
    { label: '已完工', value: orderSummary.value.completedOrders, unit: '单' },
    { label: '累计码放', value: orderSummary.value.totalBoxes, unit: '箱' },
    { label: '空盘就绪工位', value: readyStations.value.length, unit: '个' },
  ].map((card) => ({ ...card, value: String(card.value), foot: '', alert: false })),
)

const orderRows = computed(() =>
  orders.value.map((cycle) => ({
    id: cycle.palletCycleId,
    documentNo: cycle.documentNo || '—',
    pallet: cyclePalletLabel(cycle),
    material: [cycle.finishedMaterialName, cycle.finishedMaterialCode].filter(Boolean).join(' · '),
    recipe: cycle.recipe.recipeCode,
    progress: `${String(cycle.totalPlacedCount)}/${String(cycle.recipe.totalBoxes)} 箱 · ${String(cycle.currentLayer)}/${String(cycle.recipe.layerCount)} 层`,
    status: cycleStatuses[cycle.status],
    statusTone: cycleTone(cycle.status),
    stationId: cycle.palletStationId,
    startedAt: timeFormat.format(new Date(cycle.startedAt)),
    endedAt: cycle.endedAt ? timeFormat.format(new Date(cycle.endedAt)) : '—',
  })),
)

const orderColumns: { key: keyof (typeof orderRows.value)[number]; label: string }[] = [
  { key: 'documentNo', label: '单据编号' },
  { key: 'pallet', label: '托盘' },
  { key: 'material', label: '成品' },
  { key: 'recipe', label: '配方' },
  { key: 'progress', label: '码放进度' },
  { key: 'status', label: '状态' },
  { key: 'stationId', label: '工位' },
  { key: 'startedAt', label: '开始时间' },
  { key: 'endedAt', label: '完工时间' },
]

const rows = computed(() =>
  filtered.value.map((station) => ({
    id: station.palletStationId,
    zone: station.zoneName,
    route: routes[station.routeDomain],
    status: statusLabel(station),
    statusTone: stationTone(station),
    presence: presenceLabel(station),
    pallet: stationPalletLabel(station),
    material: materialLabel(station),
    recipe: station.currentCycle?.recipe.recipeCode ?? '—',
    progress: progressLabel(station),
    mode: dispatchLabel(station),
  })),
)
const columns: { key: keyof (typeof rows.value)[number]; label: string }[] = [
  { key: 'id', label: '工位' },
  { key: 'zone', label: '工区' },
  { key: 'route', label: '执行域' },
  { key: 'status', label: '状态' },
  { key: 'presence', label: '托盘在位' },
  { key: 'pallet', label: '绑定托盘' },
  { key: 'material', label: '成品' },
  { key: 'recipe', label: '配方' },
  { key: 'progress', label: '码放进度' },
  { key: 'mode', label: '调度' },
]

const layerPositions = computed(
  () => detail.value?.currentCycle?.recipe.positions.filter((pos) => pos.layerNumber === layer.value) ?? [],
)
const placed = computed(
  () => new Set(detail.value?.currentCycle?.placements.map((pos) => pos.globalSequence)),
)
const orderDetailPositions = computed(
  () => orderDetail.value?.recipe.positions.filter((pos) => pos.layerNumber === orderDetailLayer.value) ?? [],
)
const orderDetailPlaced = computed(
  () => new Set(orderDetail.value?.placements.map((pos) => pos.globalSequence)),
)
const orderDetailStation = computed(() => {
  const cycle = orderDetail.value
  return cycle ? (stations.value.find((s) => s.palletStationId === cycle.palletStationId) ?? null) : null
})

const expectedVersion = () =>
  confirmationTargetStation.value?.stateVersion ?? detail.value?.stateVersion ?? null
const target = { targetStateEvidence: true, expectedVersion }
const registerGate = useCommandGate('Station.Register', { targetStateEvidence: true })
const configGate = useCommandGate('Station.UpdateConfig', target)
const presenceGate = useCommandGate('Station.SetPalletPresence', { ...target, reason: '确认托盘在位状态' })
const startGate = useCommandGate('Pallet.StartCycle', { targetStateEvidence: true })
const clearGate = useCommandGate('Pallet.RequestClear', { ...target, reason: '申请出垛清线' })
const clearedGate = useCommandGate('Pallet.ConfirmCleared', {
  ...target,
  reason: '确认托盘离位',
  goodFreshDeviceEvidence: true,
})
const configDisabled = computed(
  () =>
    !form.palletStationId.trim() ||
    !form.zoneName.trim() ||
    form.displayOrder < 0 ||
    (form.dispatchMode === 'Locked' && !form.lockedMaterialCode?.trim()),
)

function palletOptionLabel(pallet: Pallet) {
  const dims = pallet.dimensionsMm
    ? ` (${String(pallet.dimensionsMm.length)}×${String(pallet.dimensionsMm.width)}×${String(pallet.dimensionsMm.height)}mm)`
    : ''
  return `${pallet.code} · ${pallet.name}${dims}`
}
function stationPalletLabel(station: PalletStation) {
  if (!station.pallet) return '未指定'
  return `${station.pallet.code} · ${station.pallet.name}`
}
function cyclePalletLabel(cycle: PalletCycle) {
  if (!cycle.palletCode && !cycle.palletName) return '未指定'
  const dims =
    cycle.palletLengthMm && cycle.palletWidthMm && cycle.palletHeightMm
      ? ` (${String(cycle.palletLengthMm)}×${String(cycle.palletWidthMm)}×${String(cycle.palletHeightMm)}mm)`
      : ''
  return [cycle.palletCode, cycle.palletName].filter(Boolean).join(' · ') + dims
}
function statusLabel(station: PalletStation) {
  return station.isEnabled ? states[station.state] : '已停用'
}

/** 工位状态语义色。 */
type StatusTone = 'success' | 'warning' | 'danger' | 'neutral'

/**
 * 工位状态 → 语义色调。
 *
 * 依据 DESIGN.md §1.2「报警永远拥有最高视觉优先级」：现场阻断属于硬故障，
 * 必须使用危险色而非中性灰，否则与普通空闲状态视觉权重相同，操作员难以即时发现。
 * 满垛 / 清线中 / 待核对属于需要关注的中间态，使用警示色。
 */
function stationTone(station: PalletStation): StatusTone {
  if (!station.isEnabled) return 'neutral'
  if (station.state === 'Blocked') return 'danger'
  if (station.state === 'Active') return 'success'
  if (station.state === 'Full' || station.state === 'Clearing' || station.state === 'Reconciling')
    return 'warning'
  return 'neutral'
}

/**
 * 单据状态 → 语义色调。
 *
 * 正式完工与正在码放属于预期正向流转（成功色）；清线与提前结垛是需要关注的
 * 非正常收尾（警示色）；人为终止属于异常终结，必须使用危险色引起追溯关注。
 */
function cycleTone(status: PalletCycleStatus): StatusTone {
  if (status === 'Terminated') return 'danger'
  if (status === 'Active' || status === 'Completed') return 'success'
  return 'warning'
}
function presenceLabel(station: PalletStation) {
  return station.isPalletPresent ? (station.state === 'Empty' ? '空盘就绪' : '托盘在位') : '未放盘'
}
function materialLabel(station: PalletStation) {
  const cycle = station.currentCycle
  return cycle ? [cycle.finishedMaterialName, cycle.finishedMaterialCode].filter(Boolean).join(' · ') : '—'
}
function cartonLabel(station: PalletStation) {
  const recipe = station.currentCycle?.recipe
  if (!recipe) return '—'
  if (
    !recipe.packagingMaterialLengthMm ||
    !recipe.packagingMaterialWidthMm ||
    !recipe.packagingMaterialHeightMm
  )
    return recipe.packagingMaterialCode
  return `${String(recipe.packagingMaterialLengthMm)} × ${String(recipe.packagingMaterialWidthMm)} × ${String(recipe.packagingMaterialHeightMm)}`
}
function progressLabel(station: PalletStation) {
  const cycle = station.currentCycle
  return cycle
    ? `${String(cycle.totalPlacedCount)}/${String(cycle.recipe.totalBoxes)} 箱 · ${String(cycle.currentLayer)}/${String(cycle.recipe.layerCount)} 层`
    : '—'
}
function dispatchLabel(station: PalletStation) {
  return station.dispatchMode === 'Locked' ? `锁定 · ${station.lockedMaterialCode ?? '待配置'}` : '自动认领'
}
function canOpenConfirmation(gate: typeof clearGate.value) {
  return gate.allowed || gate.code === 'RecentReauthenticationRequired'
}

async function loadActivePallets() {
  try {
    const result = await services.query.pallets({ page: 1, pageSize: 200, status: 'Active' })
    activePallets.value = result.items
    palletLoadWarning.value = ''
  } catch {
    activePallets.value = []
    palletLoadWarning.value = '未能读取托盘管理列表（请确认拥有托盘查看权限），当前仅显示已绑定托盘。'
  }
}

async function refreshOrders() {
  const generation = ++orderListGeneration
  loadingOrders.value = true
  try {
    const result = await services.query.productionOrders({
      page: orderPage.value,
      pageSize: orderPageSize.value,
      businessDate: orderBusinessDate.value || undefined,
      status: orderStatus.value || undefined,
      palletId: orderPalletId.value || undefined,
      search: orderKeyword.value.trim() || undefined,
    })
    if (generation === orderListGeneration) {
      orders.value = result.items
      orderTotal.value = result.total
      orderSummary.value = result.summary
      orderError.value = ''
    }
  } catch (cause) {
    if (generation === orderListGeneration)
      orderError.value = formatCommandError(cause, '生产单据加载失败，请重试。')
  } finally {
    if (generation === orderListGeneration) loadingOrders.value = false
  }
}

async function refreshOrderDetail(cycleId: string) {
  const generation = ++orderDetailGeneration
  loadingOrderDetail.value = true
  try {
    const result = await services.query.productionOrder(cycleId)
    if (generation === orderDetailGeneration && selectedOrderId.value === cycleId) {
      orderDetail.value = result
    }
  } catch (cause) {
    if (generation === orderDetailGeneration)
      detailError.value = formatCommandError(cause, '单据详情加载失败。')
  } finally {
    if (generation === orderDetailGeneration) loadingOrderDetail.value = false
  }
}

function openOrderDetail(cycleId: string) {
  selectedOrderId.value = cycleId
  orderDetail.value = null
  detailError.value = ''
  orderDetailLayer.value = 1
  void refreshOrderDetail(cycleId)
}

function closeOrderDetail() {
  selectedOrderId.value = null
  orderDetail.value = null
  orderDetailGeneration += 1
}

function openCreateOrder() {
  detailError.value = ''
  const firstReady = readyStations.value[0]
  createOrderForm.palletStationId = firstReady?.palletStationId ?? ''
  createOrderForm.palletId = firstReady?.pallet?.palletId ?? activePallets.value[0]?.id ?? ''
  createOrderForm.finishedMaterialCode = ''
  createOrderOpen.value = true
}

watch(
  () => createOrderForm.palletStationId,
  (stationId) => {
    const st = stations.value.find((s) => s.palletStationId === stationId)
    if (st?.pallet?.palletId) createOrderForm.palletId = st.pallet.palletId
  },
)

async function submitCreateOrder() {
  const targetStation = stations.value.find((s) => s.palletStationId === createOrderForm.palletStationId)
  if (!targetStation || !createOrderForm.palletId || !createOrderForm.finishedMaterialCode.trim()) return
  await runCommand(
    'Pallet.StartCycle',
    {
      palletStationId: targetStation.palletStationId,
      finishedMaterialCode: createOrderForm.finishedMaterialCode.trim(),
      palletId: createOrderForm.palletId,
    },
    targetStation.stateVersion,
  )
  if (!detailError.value) createOrderOpen.value = false
}

async function refreshList() {
  const generation = ++listGeneration
  loading.value = true
  try {
    const result = await services.query.palletStations()
    if (generation === listGeneration) {
      stations.value = result
      error.value = ''
      const summary = result.find((station) => station.palletStationId === selectedId.value)
      if (summary && detail.value && summary.stateVersion !== detail.value.stateVersion)
        void refreshDetail(summary.palletStationId)
    }
  } catch (cause) {
    if (generation === listGeneration) error.value = formatCommandError(cause, '工位列表加载失败，请重试。')
  } finally {
    if (generation === listGeneration) loading.value = false
  }
}
async function refreshDetail(id: string) {
  const generation = ++detailGeneration
  loadingDetail.value = true
  try {
    const result = await services.query.palletStation(id)
    if (generation === detailGeneration && selectedId.value === id) {
      detail.value = result
      selectedStationPalletId.value = result.pallet?.palletId ?? ''
    }
  } catch (cause) {
    if (generation === detailGeneration)
      detailError.value = formatCommandError(cause, '工位详情加载失败，请重试。')
  } finally {
    if (generation === detailGeneration) loadingDetail.value = false
  }
}
function openDetail(id: string) {
  selectedId.value = id
  detail.value = null
  detailError.value = ''
  layer.value = 1
  material.value = ''
  selectedStationPalletId.value = ''
  void refreshDetail(id)
}
function closeDetail() {
  selectedId.value = null
  detail.value = null
  detailGeneration += 1
}
function openEditor(mode: 'register' | 'configure') {
  const station = mode === 'configure' ? detail.value : null
  Object.assign(
    form,
    station
      ? {
          palletStationId: station.palletStationId,
          routeDomain: station.routeDomain,
          zoneName: station.zoneName,
          displayOrder: station.displayOrder,
          isEnabled: station.isEnabled,
          dispatchMode: station.dispatchMode,
          lockedMaterialCode: station.lockedMaterialCode,
          palletId: station.pallet?.palletId ?? null,
        }
      : { ...defaultConfig },
  )
  detailError.value = ''
  editor.value = mode
}
type StationCommand =
  | 'Station.Register'
  | 'Station.UpdateConfig'
  | 'Station.SetPalletPresence'
  | 'Pallet.StartCycle'
  | 'Pallet.RequestClear'
  | 'Pallet.ConfirmCleared'
async function runCommand(type: StationCommand, payload: object, expected?: number, reason?: string) {
  if (busy.value) return
  busy.value = true
  detailError.value = ''
  notice.value = ''
  try {
    await services.auth.refreshAntiforgery()
    await submitAndReconcile(
      services,
      type,
      {
        commandId: createUuid(),
        payload,
        clientTimestamp: new Date().toISOString(),
        ...(expected === undefined ? {} : { expectedVersion: expected }),
        ...(reason ? { reason } : {}),
      },
      {
        prerequisites: {
          targetStateEvidence: true,
          goodFreshDeviceEvidence: type === 'Pallet.ConfirmCleared',
        },
      },
    )
    editor.value = null
    confirmation.value = null
    confirmationTargetStation.value = null
    notice.value = '生产操作已完成。'
    await Promise.all([refreshList(), refreshOrders()])
    if (selectedId.value) await refreshDetail(selectedId.value)
    if (selectedOrderId.value) await refreshOrderDetail(selectedOrderId.value)
  } catch (cause) {
    detailError.value = formatCommandError(cause, '生产操作失败，请核对工位与托盘状态。')
  } finally {
    busy.value = false
  }
}
function saveConfig() {
  if (configDisabled.value) return
  void runCommand(
    editor.value === 'register' ? 'Station.Register' : 'Station.UpdateConfig',
    { ...form, palletId: form.palletId || null },
    editor.value === 'register' ? undefined : detail.value?.stateVersion,
  )
}
function setPresence(reason: string) {
  const station = confirmationTargetStation.value ?? detail.value
  if (station)
    void runCommand(
      'Station.SetPalletPresence',
      {
        palletStationId: station.palletStationId,
        isPalletPresent: !station.isPalletPresent,
        palletId: selectedStationPalletId.value || station.pallet?.palletId || null,
      },
      station.stateVersion,
      reason,
    )
}
function startCycle() {
  const station = detail.value
  const palletId = selectedStationPalletId.value || station?.pallet?.palletId
  if (station && material.value.trim() && palletId)
    void runCommand(
      'Pallet.StartCycle',
      {
        palletStationId: station.palletStationId,
        finishedMaterialCode: material.value.trim(),
        palletId,
      },
      station.stateVersion,
    )
}
function openConfirmation(kind: 'request' | 'confirm' | 'presence', targetStation: PalletStation | null) {
  confirmationTargetStation.value = targetStation
  confirmation.value = kind
}
const confirmationCurrentState = computed(() => {
  const station = confirmationTargetStation.value ?? detail.value
  if (!station) return ''
  return confirmation.value === 'presence' ? presenceLabel(station) : states[station.state]
})
const confirmationImpact = computed(() =>
  confirmation.value === 'presence'
    ? '更新工位空盘物理在位状态后，将影响自动调度与手动开单可用性。'
    : confirmation.value === 'request'
      ? '申请出垛清线后，该工位将停止接收新的来料分配。'
      : '确认托盘离位后，该工位将复位为空闲且未放盘状态，当前单据转为已完工。',
)
function clearPallet(reason: string) {
  const station = confirmationTargetStation.value ?? detail.value
  if (!station) return
  const payload = { palletStationId: station.palletStationId }
  if (confirmation.value === 'presence') setPresence(reason)
  else if (confirmation.value === 'request')
    void runCommand('Pallet.RequestClear', payload, station.stateVersion, reason)
  else
    void runCommand(
      'Pallet.ConfirmCleared',
      { ...payload, physicalPalletAbsentConfirmed: true, plcResult: '操作员确认托盘已移走' },
      station.stateVersion,
      reason,
    )
}
function changeOrderPageSize(size: number) {
  orderPageSize.value = size
  orderPage.value = 1
}

watch(
  () => [orderBusinessDate.value, orderStatus.value, orderPalletId.value, orderKeyword.value],
  () => {
    orderPage.value = 1
    void refreshOrders()
  },
)
watch([orderPage, orderPageSize], () => void refreshOrders())
watch(
  () => runtime.palletProjectionRevision,
  () => {
    void refreshList()
    void refreshOrders()
  },
)
watch(
  () => runtime.live,
  (live, previous) => {
    if (live || previous === undefined) {
      void loadActivePallets()
      void refreshList()
      void refreshOrders()
      if (selectedId.value) void refreshDetail(selectedId.value)
      if (selectedOrderId.value) void refreshOrderDetail(selectedOrderId.value)
    }
  },
  { immediate: true },
)
</script>

<template>
  <div class="page production-page">
    <header class="page-head">
      <div>
        <h1>生产管理</h1>
        <p>每日托盘码垛单据台账与工位实时监控</p>
      </div>
      <div class="page-actions">
        <div class="seg-pill" role="group" aria-label="生产管理视图">
          <button
            type="button"
            :class="{ active: activeTab === 'orders' }"
            :aria-pressed="activeTab === 'orders'"
            @click="activeTab = 'orders'"
          >
            码垛单据台账
          </button>
          <button
            type="button"
            :class="{ active: activeTab === 'stations' }"
            :aria-pressed="activeTab === 'stations'"
            @click="activeTab = 'stations'"
          >
            工位实时监控
          </button>
        </div>
        <IndustrialButton
          v-if="activeTab === 'orders'"
          variant="primary"
          :disabled="!startGate.allowed"
          :disabled-reason="startGate.disabledReason"
          @click="openCreateOrder"
          >新建码垛单据</IndustrialButton
        >
        <IndustrialButton
          v-else
          variant="primary"
          :disabled="!registerGate.allowed"
          :disabled-reason="registerGate.disabledReason"
          @click="openEditor('register')"
          >新增扩展工位</IndustrialButton
        >
      </div>
    </header>

    <OverviewKpiGrid :cards="cards" />

    <p v-if="palletLoadWarning" class="production-message" role="status">{{ palletLoadWarning }}</p>
    <p v-if="notice" class="production-message" role="status">{{ notice }}</p>

    <!-- 筛选工具栏卡片：对齐 DESIGN.md §2.3 紧凑级 36px 标尺与设备日志页 filter-card 结构 -->
    <section v-if="activeTab === 'orders'" class="card filter-card" aria-label="单据筛选">
      <div class="filter-row">
        <div class="filter-field">
          <label class="filter-label" for="order-business-date">业务日期</label>
          <input
            id="order-business-date"
            v-model="orderBusinessDate"
            type="date"
            class="filter-input"
            aria-label="业务日期"
          />
          <IndustrialButton v-if="orderBusinessDate" size="compact" @click="orderBusinessDate = ''"
            >全部日期</IndustrialButton
          >
        </div>

        <div class="filter-field">
          <label class="filter-label" for="order-status">单据状态</label>
          <select id="order-status" v-model="orderStatus" class="filter-select">
            <option value="">全部状态</option>
            <option v-for="(label, id) in cycleStatuses" :key="id" :value="id">{{ label }}</option>
          </select>
        </div>

        <div class="filter-field">
          <label class="filter-label" for="order-pallet">托盘</label>
          <select id="order-pallet" v-model="orderPalletId" class="filter-select">
            <option value="">全部托盘</option>
            <option v-for="pallet in activePallets" :key="pallet.id" :value="pallet.id">
              {{ pallet.code }} · {{ pallet.name }}
            </option>
          </select>
        </div>

        <div class="filter-field search-field">
          <label class="filter-label" for="order-keyword">搜索</label>
          <input
            id="order-keyword"
            v-model="orderKeyword"
            class="filter-input"
            placeholder="单据编号、托盘编码、成品或工位"
          />
        </div>
      </div>
    </section>

    <!-- 主数据表格卡片：单据台账（对齐设备日志页 card__head + 内置分页结构） -->
    <article v-if="activeTab === 'orders'" class="card data-card" aria-label="托盘码垛单据台账">
      <header class="card__head data-card__head">
        <div class="head-title">
          <span>托盘码垛单据台账</span>
          <span class="count-badge mono">{{ orderTotal }} 条</span>
        </div>
      </header>
      <p v-if="orderError" class="production-message" role="alert">
        {{ orderError }} <IndustrialButton size="compact" @click="refreshOrders">重试</IndustrialButton>
      </p>
      <p v-if="!orderRows.length" class="production-message">
        {{ loadingOrders ? '正在加载生产单据…' : '当前筛选条件下暂无托盘码垛单据' }}
      </p>
      <DataTable
        v-else
        class="station-table"
        label="托盘码垛单据台账"
        wrap-cells
        :columns="orderColumns"
        :rows="orderRows"
        row-key="id"
      >
        <template #cell-documentNo="{ row }">
          <IndustrialButton size="dense" class="mono" @click="openOrderDetail(row.id)">
            {{ row.documentNo }}
          </IndustrialButton>
        </template>
        <template #cell-pallet="{ row }">
          <span class="mono">{{ row.pallet }}</span>
        </template>
        <template #cell-recipe="{ row }">
          <span class="mono">{{ row.recipe }}</span>
        </template>
        <template #cell-progress="{ row }">
          <span class="mono">{{ row.progress }}</span>
        </template>
        <template #cell-status="{ row }">
          <StatusTag :tone="row.statusTone" :label="row.status" />
        </template>
        <template #cell-stationId="{ row }">
          <span class="mono">{{ row.stationId }}</span>
        </template>
        <template #cell-startedAt="{ row }">
          <span class="mono">{{ row.startedAt }}</span>
        </template>
        <template #cell-endedAt="{ row }">
          <span class="mono">{{ row.endedAt }}</span>
        </template>
      </DataTable>
      <footer class="data-card__footer">
        <IndustrialPagination
          v-if="orderTotal > 0"
          :page="orderPage"
          :page-size="orderPageSize"
          :total="orderTotal"
          :loading="loadingOrders"
          size="compact"
          layout="full"
          unit-label="单"
          @update:page="orderPage = $event"
          @update:page-size="changeOrderPageSize"
        />
      </footer>
    </article>

    <!-- 工位监控筛选卡片：与单据台账保持同一 filter-card 结构 -->
    <section v-if="activeTab === 'stations'" class="card filter-card" aria-label="工位筛选">
      <div class="filter-row">
        <div class="filter-field">
          <label class="filter-label" for="station-zone">工区</label>
          <select id="station-zone" v-model="zone" class="filter-select">
            <option value="">全部工区</option>
            <option v-for="item in zones" :key="item">{{ item }}</option>
          </select>
        </div>

        <div class="filter-field">
          <label class="filter-label" for="station-state">状态</label>
          <select id="station-state" v-model="state" class="filter-select">
            <option value="">全部状态</option>
            <option v-for="(label, id) in states" :key="id" :value="id">{{ label }}</option>
          </select>
        </div>

        <div class="filter-field search-field">
          <label class="filter-label" for="station-keyword">搜索</label>
          <input
            id="station-keyword"
            v-model="keyword"
            class="filter-input"
            placeholder="工位、托盘、成品或配方"
          />
        </div>

        <div class="filter-actions">
          <div class="seg-pill" role="group" aria-label="工位视图">
            <button
              type="button"
              :class="{ active: stationView === 'matrix' }"
              :aria-pressed="stationView === 'matrix'"
              @click="stationView = 'matrix'"
            >
              可视化矩阵
            </button>
            <button
              type="button"
              :class="{ active: stationView === 'table' }"
              :aria-pressed="stationView === 'table'"
              @click="stationView = 'table'"
            >
              高密度列表
            </button>
          </div>
        </div>
      </div>
    </section>

    <!-- 工位数据卡片：矩阵与高密度列表共用同一外壳，保持卡片标题栏一致 -->
    <article v-if="activeTab === 'stations'" class="card data-card" aria-label="托盘工位">
      <header class="card__head data-card__head">
        <div class="head-title">
          <span>{{ stationView === 'matrix' ? '工位实时矩阵' : '托盘工位列表' }}</span>
          <span class="count-badge mono">{{ filtered.length }} 个</span>
        </div>
      </header>
      <p v-if="error" class="production-message" role="alert">
        {{ error }} <IndustrialButton size="compact" @click="refreshList">重试</IndustrialButton>
      </p>
      <p v-if="!filtered.length" class="production-message">
        {{ loading ? '正在加载工位…' : '没有符合条件的工位' }}
      </p>
      <div v-else-if="stationView === 'matrix'" class="station-matrix">
        <button
          v-for="station in filtered"
          :key="station.palletStationId"
          class="station-card"
          type="button"
          @click="openDetail(station.palletStationId)"
        >
          <div class="station-heading">
            <strong class="mono">{{ station.palletStationId }}</strong>
            <StatusTag :tone="stationTone(station)" :label="statusLabel(station)" />
          </div>
          <div class="station-subtitle">
            {{ station.zoneName }} · {{ routes[station.routeDomain] }} · {{ presenceLabel(station) }}
          </div>
          <dl>
            <dt>托盘</dt>
            <dd class="mono">{{ stationPalletLabel(station) }}</dd>
            <dt>成品</dt>
            <dd>{{ materialLabel(station) }}</dd>
            <dt>箱规</dt>
            <dd class="mono">{{ cartonLabel(station) }}</dd>
            <dt>配方</dt>
            <dd class="mono">{{ station.currentCycle?.recipe.recipeCode ?? '—' }}</dd>
            <dt>进度</dt>
            <dd class="mono">{{ progressLabel(station) }}</dd>
            <dt>调度</dt>
            <dd>{{ dispatchLabel(station) }}</dd>
          </dl>
        </button>
      </div>
      <DataTable
        v-else
        class="station-table"
        label="托盘工位列表"
        wrap-cells
        :columns="columns"
        :rows="rows"
        row-key="id"
      >
        <template #cell-id="{ row }"
          ><IndustrialButton size="dense" class="mono" @click="openDetail(row.id)">{{
            row.id
          }}</IndustrialButton></template
        >

        <template #cell-status="{ row }">
          <StatusTag :tone="row.statusTone" :label="row.status" />
        </template>
        <template #cell-pallet="{ row }"
          ><span class="mono">{{ row.pallet }}</span></template
        >
        <template #cell-recipe="{ row }"
          ><span class="mono">{{ row.recipe }}</span></template
        >
        <template #cell-progress="{ row }"
          ><span class="mono">{{ row.progress }}</span></template
        >
      </DataTable>
    </article>

    <Teleport to="body">
      <!-- 新建码垛单据弹窗 -->
      <div
        v-if="createOrderOpen"
        class="panel-backdrop"
        :style="panelStyle"
        data-keyboard-dismiss-on-click
        @click.self="!busy && (createOrderOpen = false)"
      >
        <form
          class="station-editor"
          role="dialog"
          aria-modal="true"
          aria-label="新建码垛单据"
          @submit.prevent="submitCreateOrder"
        >
          <h2>新建码垛单据</h2>
          <div class="station-form">
            <label class="full-row">
              选择托盘（托盘管理）
              <select v-model="createOrderForm.palletId" required>
                <option value="" disabled>请选择启用状态的托盘</option>
                <option v-for="pallet in activePallets" :key="pallet.id" :value="pallet.id">
                  {{ palletOptionLabel(pallet) }}
                </option>
              </select>
            </label>
            <label>
              放置工位（空盘就绪）
              <select v-model="createOrderForm.palletStationId" required>
                <option value="" disabled>请选择已就绪工位</option>
                <option v-for="st in readyStations" :key="st.palletStationId" :value="st.palletStationId">
                  {{ st.palletStationId }}（{{ st.zoneName }}）
                </option>
              </select>
            </label>
            <label>
              成品物料编码
              <input
                v-model="createOrderForm.finishedMaterialCode"
                required
                maxlength="128"
                placeholder="输入成品编码"
              />
            </label>
          </div>
          <p v-if="!readyStations.length" class="hint-text">
            当前暂无空盘就绪的空闲工位，请先到「工位实时监控」确认空盘就绪后再开单。
          </p>
          <p v-if="detailError" role="alert">{{ detailError }}</p>
          <div class="editor-actions">
            <IndustrialButton size="compact" :disabled="busy" @click="createOrderOpen = false"
              >取消</IndustrialButton
            >
            <IndustrialButton
              type="submit"
              size="compact"
              variant="primary"
              :disabled="
                !startGate.allowed ||
                !createOrderForm.palletId ||
                !createOrderForm.palletStationId ||
                !createOrderForm.finishedMaterialCode.trim()
              "
              :disabled-reason="startGate.disabledReason"
              :busy="busy"
              >确认开单并开工</IndustrialButton
            >
          </div>
        </form>
      </div>

      <!-- 单据详情抽屉 -->
      <div
        v-if="selectedOrderId && !confirmation"
        class="panel-backdrop"
        :style="panelStyle"
        data-keyboard-dismiss-on-click
        @click.self="closeOrderDetail"
      >
        <aside
          class="station-drawer"
          role="dialog"
          aria-modal="true"
          aria-label="生产单据详情"
          @keydown.esc="closeOrderDetail"
        >
          <header class="drawer-head">
            <h2>
              单据 <span class="mono">{{ orderDetail?.documentNo || '读取中…' }}</span>
            </h2>
            <IndustrialButton size="compact" @click="closeOrderDetail">关闭</IndustrialButton>
          </header>
          <p v-if="detailError" role="alert">{{ detailError }}</p>
          <p v-if="loadingOrderDetail && !orderDetail" role="status">正在读取单据详情…</p>
          <template v-if="orderDetail">
            <dl>
              <dt>单据编号</dt>
              <dd class="mono">{{ orderDetail.documentNo || '—' }}</dd>
              <dt>业务日期</dt>
              <dd class="mono">{{ orderDetail.businessDate || '—' }}</dd>
              <dt>单据状态</dt>
              <dd>{{ cycleStatuses[orderDetail.status] }}</dd>
              <dt>关联托盘</dt>
              <dd class="mono">{{ cyclePalletLabel(orderDetail) }}</dd>
              <dt>最大载重</dt>
              <dd class="mono">
                {{ orderDetail.palletMaxLoadKg ? `${String(orderDetail.palletMaxLoadKg)} kg` : '—' }}
              </dd>
              <dt>所在工位</dt>
              <dd class="mono">{{ orderDetail.palletStationId }}</dd>
              <dt>成品</dt>
              <dd>
                {{
                  [orderDetail.finishedMaterialName, orderDetail.finishedMaterialCode]
                    .filter(Boolean)
                    .join(' · ')
                }}
              </dd>
              <dt>配方</dt>
              <dd class="mono">{{ orderDetail.recipe.recipeCode }}</dd>
              <dt>码放进度</dt>
              <dd class="mono">
                {{ orderDetail.totalPlacedCount }}/{{ orderDetail.recipe.totalBoxes }} 箱 ·
                {{ orderDetail.currentLayer }}/{{ orderDetail.recipe.layerCount }} 层
              </dd>
            </dl>
            <div
              v-if="
                orderDetailStation &&
                (orderDetailStation.state === 'Active' ||
                  orderDetailStation.state === 'Full' ||
                  orderDetailStation.state === 'Clearing')
              "
              class="station-actions"
            >
              <IndustrialButton
                v-if="orderDetailStation.state === 'Active' || orderDetailStation.state === 'Full'"
                size="compact"
                :disabled="!canOpenConfirmation(clearGate)"
                :disabled-reason="clearGate.disabledReason"
                @click="openConfirmation('request', orderDetailStation)"
                >申请出垛清线</IndustrialButton
              >
              <IndustrialButton
                v-if="orderDetailStation.state === 'Clearing'"
                size="compact"
                :disabled="!canOpenConfirmation(clearedGate)"
                :disabled-reason="clearedGate.disabledReason"
                @click="openConfirmation('confirm', orderDetailStation)"
                >确认托盘离位</IndustrialButton
              >
            </div>
            <h3>层排布</h3>
            <label
              >层号
              <select v-model.number="orderDetailLayer">
                <option v-for="index in orderDetail.recipe.layerCount" :key="index" :value="index">
                  第 {{ index }} 层
                </option>
              </select></label
            >
            <table class="layout-table">
              <thead>
                <tr>
                  <th>箱位</th>
                  <th>横向（毫米）</th>
                  <th>纵向（毫米）</th>
                  <th>高度（毫米）</th>
                  <th>状态</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="position in orderDetailPositions" :key="position.placementId">
                  <td>{{ position.globalSequence }}</td>
                  <td>{{ position.xMm }}</td>
                  <td>{{ position.yMm }}</td>
                  <td>{{ position.zMm }}</td>
                  <td>{{ orderDetailPlaced.has(position.globalSequence) ? '已码放' : '待码放' }}</td>
                </tr>
              </tbody>
            </table>
          </template>
        </aside>
      </div>

      <!-- 工位详情抽屉 -->
      <div
        v-if="selectedId && !editor"
        class="panel-backdrop"
        :style="panelStyle"
        data-keyboard-dismiss-on-click
        @click.self="closeDetail"
      >
        <aside
          class="station-drawer"
          role="dialog"
          aria-modal="true"
          aria-label="工位详情"
          @keydown.esc="closeDetail"
        >
          <header class="drawer-head">
            <h2>
              工位 <span class="mono">{{ selectedId }}</span>
            </h2>
            <IndustrialButton size="compact" @click="closeDetail">关闭</IndustrialButton>
          </header>
          <p v-if="detailError && !confirmation" role="alert">{{ detailError }}</p>
          <p v-if="loadingDetail && !detail" role="status">正在读取工位详情…</p>
          <template v-if="detail">
            <p>
              {{ detail.zoneName }} · {{ routes[detail.routeDomain] }} · {{ statusLabel(detail) }} ·
              {{ presenceLabel(detail) }}
            </p>
            <div v-if="detail.state === 'Empty'" class="station-actions">
              <label class="pallet-picker">
                选用托盘（托盘管理）
                <select v-model="selectedStationPalletId">
                  <option value="">请选择启用托盘</option>
                  <option v-for="pallet in activePallets" :key="pallet.id" :value="pallet.id">
                    {{ palletOptionLabel(pallet) }}
                  </option>
                </select>
              </label>
              <IndustrialButton
                size="compact"
                :disabled="!configGate.allowed"
                :disabled-reason="configGate.disabledReason"
                @click="openEditor('configure')"
                >工位配置</IndustrialButton
              >
              <IndustrialButton
                size="compact"
                :disabled="!canOpenConfirmation(presenceGate)"
                :disabled-reason="presenceGate.disabledReason"
                :busy="busy"
                @click="openConfirmation('presence', detail)"
                >{{ detail.isPalletPresent ? '取消空盘就绪' : '确认空盘就绪' }}</IndustrialButton
              >
              <form
                v-if="detail.isPalletPresent && detail.isEnabled"
                class="start-form"
                @submit.prevent="startCycle"
              >
                <label
                  >成品编码 <input v-model="material" maxlength="128" placeholder="输入成品物料编码"
                /></label>
                <IndustrialButton
                  type="submit"
                  size="compact"
                  variant="primary"
                  :disabled="
                    !startGate.allowed ||
                    !material.trim() ||
                    !(selectedStationPalletId || detail.pallet?.palletId)
                  "
                  :disabled-reason="startGate.disabledReason"
                  :busy="busy"
                  >指定成品开工</IndustrialButton
                >
              </form>
            </div>
            <template v-if="detail.currentCycle">
              <dl>
                <dt>单据编号</dt>
                <dd class="mono">{{ detail.currentCycle.documentNo || '—' }}</dd>
                <dt>托盘</dt>
                <dd class="mono">{{ cyclePalletLabel(detail.currentCycle) }}</dd>
                <dt>成品</dt>
                <dd>{{ materialLabel(detail) }}</dd>
                <dt>配方</dt>
                <dd class="mono">{{ detail.currentCycle.recipe.recipeCode }}</dd>
                <dt>纸箱规格</dt>
                <dd class="mono">{{ cartonLabel(detail) }}</dd>
                <dt>进度</dt>
                <dd class="mono">{{ progressLabel(detail) }}</dd>
              </dl>
              <IndustrialButton
                v-if="detail.state === 'Active' || detail.state === 'Full'"
                size="compact"
                :disabled="!canOpenConfirmation(clearGate)"
                :disabled-reason="clearGate.disabledReason"
                @click="openConfirmation('request', detail)"
                >申请出垛清线</IndustrialButton
              >
              <IndustrialButton
                v-if="detail.state === 'Clearing'"
                size="compact"
                :disabled="!canOpenConfirmation(clearedGate)"
                :disabled-reason="clearedGate.disabledReason"
                @click="openConfirmation('confirm', detail)"
                >确认托盘离位</IndustrialButton
              >
              <h3>层排布</h3>
              <label
                >层号
                <select v-model.number="layer">
                  <option v-for="index in detail.currentCycle.recipe.layerCount" :key="index" :value="index">
                    第 {{ index }} 层
                  </option>
                </select></label
              >
              <table class="layout-table">
                <thead>
                  <tr>
                    <th>箱位</th>
                    <th>横向（毫米）</th>
                    <th>纵向（毫米）</th>
                    <th>高度（毫米）</th>
                    <th>状态</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="position in layerPositions" :key="position.placementId">
                    <td>{{ position.globalSequence }}</td>
                    <td>{{ position.xMm }}</td>
                    <td>{{ position.yMm }}</td>
                    <td>{{ position.zMm }}</td>
                    <td>{{ placed.has(position.globalSequence) ? '已码放' : '待码放' }}</td>
                  </tr>
                </tbody>
              </table>
            </template>
          </template>
        </aside>
      </div>

      <!-- 工位配置/登记弹窗 -->
      <div
        v-if="editor"
        class="panel-backdrop"
        :style="panelStyle"
        data-keyboard-dismiss-on-click
        @click.self="!busy && (editor = null)"
      >
        <form
          class="station-editor"
          role="dialog"
          aria-modal="true"
          :aria-label="editor === 'register' ? '新增扩展工位' : '工位配置'"
          @submit.prevent="saveConfig"
        >
          <h2>{{ editor === 'register' ? '新增扩展工位' : '工位配置' }}</h2>
          <div class="station-form">
            <label
              >工位号<input
                v-model="form.palletStationId"
                required
                maxlength="32"
                :readonly="editor === 'configure'"
            /></label>
            <label>工区<input v-model="form.zoneName" required maxlength="64" /></label>
            <label
              >执行域<select
                v-model="form.routeDomain"
                :disabled="editor === 'configure' && detail?.plcIndex != null"
              >
                <option v-for="(name, key) in routes" :key="key" :value="key">{{ name }}</option>
              </select></label
            >
            <label
              >显示顺序<input v-model.number="form.displayOrder" type="number" min="0" step="1" required
            /></label>
            <label
              >可用状态<select v-model="form.isEnabled">
                <option :value="true">启用</option>
                <option :value="false">停用</option>
              </select></label
            >
            <label
              >调度模式<select v-model="form.dispatchMode">
                <option value="Auto">自动认领</option>
                <option value="Locked">锁定成品</option>
              </select></label
            >
            <label class="full-row">
              默认关联托盘（托盘管理）
              <select v-model="form.palletId">
                <option :value="null">暂不指定</option>
                <option v-for="pallet in activePallets" :key="pallet.id" :value="pallet.id">
                  {{ palletOptionLabel(pallet) }}
                </option>
              </select>
            </label>
            <label v-if="form.dispatchMode === 'Locked'" class="full-row"
              >锁定成品编码<input v-model="form.lockedMaterialCode" required maxlength="128"
            /></label>
          </div>
          <p v-if="detailError" role="alert">{{ detailError }}</p>
          <div class="editor-actions">
            <IndustrialButton size="compact" :disabled="busy" @click="editor = null">取消</IndustrialButton>
            <IndustrialButton
              type="submit"
              size="compact"
              variant="primary"
              :disabled="configDisabled"
              :busy="busy"
              >保存</IndustrialButton
            >
          </div>
        </form>
      </div>
    </Teleport>
    <HighRiskConfirmDialog
      :open="confirmation !== null"
      :title="
        confirmation === 'presence'
          ? '确认空盘状态'
          : confirmation === 'request'
            ? '申请出垛清线'
            : '确认托盘离位'
      "
      :target="confirmationTargetStation?.palletStationId ?? selectedId ?? ''"
      :current-state="confirmationCurrentState"
      :impact="confirmationImpact"
      :requires-reason="true"
      :requires-reauthentication="
        (confirmation === 'presence' ? presenceGate : confirmation === 'request' ? clearGate : clearedGate)
          .code === 'RecentReauthenticationRequired'
      "
      :busy="busy"
      :error="detailError || null"
      @close=";((confirmation = null), (confirmationTargetStation = null))"
      @confirm="clearPallet"
    />
  </div>
</template>

<style scoped>
.production-page {
  min-width: 0;
  display: grid;
  align-content: start;
  gap: 12px;
}

/* 全局 .page-head 自带 12px 下边距，与父级 grid 的 gap 叠加会使头部间距翻倍，
   因此在本页内显式归零，由父级 gap 统一分发间距（遵循布局主权归父级的原则）。 */
.production-page > .page-head {
  margin-bottom: 0;
}

/* DESIGN.md §2.3 致密级标尺为 28px ~ 30px。全局 .seg-pill 在 ≤1366px 视口下
   为适配标题栏被压缩至 26px，但本页胶囊位于页面头部操作轨而非标题栏，
   由父级显式绑定致密级下限，保证两级视口下交互尺寸一致。 */
.production-page .seg-pill {
  height: var(--dps-control-height-dense, 28px);
}

/* ── 筛选工具栏卡片 ──
   与设备日志页 filter-card 保持同一视觉与交互契约：独立卡片、标签与控件同行、
   控件统一 36px 紧凑级标尺并置于 --dps-surface-2 辅助面。 */
.filter-card {
  min-width: 0;
  padding: 10px 14px;
}

.filter-row {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
  min-width: 0;
}

.filter-field {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}

.filter-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-muted);
  white-space: nowrap;
}

.filter-select,
.filter-input {
  min-height: var(--dps-input-height, 36px);
  height: var(--dps-input-height, 36px);
  padding: 0 10px;
  font-size: 13px;
  color: var(--dps-text);
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius);
  outline: none;
  box-sizing: border-box;
  transition: border-color 0.15s ease;
}

.filter-select:focus,
.filter-input:focus {
  border-color: var(--dps-primary);
}

/* 搜索框吸收剩余宽度，并允许在窄视口自由收缩，防止撑裂筛选行 */
.search-field {
  flex: 1 1 180px;
}

.search-field .filter-input {
  width: 100%;
  min-width: 0;
}

/* 右侧动作区（视图切换胶囊）由 margin-left: auto 推到行尾 */
.filter-actions {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  margin-left: auto;
}

/* ── 主数据表格卡片 ── */
.data-card {
  min-width: 0;
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.data-card__head {
  background: var(--dps-surface-2);
}

.head-title {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 13px;
  font-weight: 700;
  color: var(--dps-text);
}

.count-badge {
  font-size: 11px;
  color: var(--dps-muted);
  font-weight: 500;
}

/* 分页区：卡片底部独立区域，以上边框与表格内容分隔 */
.data-card__footer {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 8px;
  padding: 9px 12px;
  border-top: 1px solid var(--dps-border);
}

/* 抽屉内部头部：左标题 + 右关闭按钮 */
.drawer-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 12px;
}

.drawer-head h2,
.station-editor h2 {
  margin: 0;
}

.station-form label,
.pallet-picker {
  display: grid;
  gap: 4px;
  min-width: 0;
}

.station-actions,
.editor-actions,
.start-form {
  display: flex;
  align-items: end;
  gap: 8px;
  flex-wrap: wrap;
}

.production-message,
.hint-text {
  padding: 0 12px;
  margin: 0;
  color: var(--dps-muted);
}

.station-matrix {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 240px), 1fr));
  gap: 10px;
  padding: 0 12px 12px;
}

.station-card {
  min-width: 0;
  text-align: start;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  color: inherit;
  border-radius: 4px;
  padding: 12px;
  cursor: pointer;
}

.station-card:hover {
  border-color: var(--dps-primary);
}

.station-heading {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.station-subtitle {
  color: var(--dps-muted);
  margin: 6px 0;
}

dl {
  display: grid;
  grid-template-columns: max-content minmax(0, 1fr);
  gap: 4px 10px;
}

dt {
  color: var(--dps-muted);
}

dd {
  margin: 0;
  overflow-wrap: anywhere;
}

.station-table {
  min-width: 0;
}

.panel-backdrop {
  position: fixed;
  inset: 0;
  z-index: 100;
  display: flex;
  justify-content: end;
  background: var(--dps-overlay, rgb(0 0 0 / 35%));
}

.station-drawer,
.station-editor {
  background: var(--dps-surface);

  /* 工控抽屉与弹窗的文字色使用全局内容色 --dps-text；
     原先引用的 --dps-ink 在全库未定义，会退化为继承色，导致深色主题下对比度不稳定。 */
  color: var(--dps-text);
  min-width: 0;
  padding: 18px;

  /* DESIGN.md §4.3：检视面板只允许纵向滚动，水平方向必须隐藏，
     防止等宽编号或长物料名把抽屉撑出横向滚动条。 */
  overflow-x: hidden;
  overflow-y: auto;
}

/* DESIGN.md §4.3：检视抽屉宽度固定于 320px ~ 360px 区间。
   本页单据详情需容纳 9 项字段与 5 列层排布表，取规范上限 360px。 */
.station-drawer {
  width: min(100%, 360px);
}

.station-editor {
  margin: clamp(12px, 6vh, 48px) auto auto;
  width: min(calc(100% - 28px), 560px);
  max-height: calc(100% - 64px);
  border-radius: 4px;
}

/* DESIGN.md §4.3：表单网格标准两列、间距 8px，同行控件高度强对齐 */
.station-form {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 8px;
  margin: 14px 0;
}

.full-row {
  grid-column: span 2;
}

.station-form input,
.station-form select,
.start-form input,
.pallet-picker select,
.station-drawer select {
  min-width: 0;
  max-width: 100%;
  box-sizing: border-box;
  height: var(--dps-input-height, 36px);
}

.editor-actions {
  justify-content: end;
}

.layout-table {
  width: 100%;
  border-collapse: collapse;
  margin-top: 12px;
  table-layout: fixed;
}

.layout-table th,
.layout-table td {
  text-align: start;
  padding: 7px;
  border-bottom: 1px solid var(--dps-border);
  overflow-wrap: anywhere;
}

.layout-table td {
  font-family: var(--dps-font-mono);
}

.mono {
  font-family: var(--dps-font-mono);
}
</style>
