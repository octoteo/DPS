<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, reactive, ref, watch } from 'vue'
import { useGlobalVirtualKeyboard } from '@/app/use-global-virtual-keyboard'
import { useServices } from '@/app/use-services'
import DataTable from '@/components/DataTable.vue'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import SearchableSelect from '@/components/SearchableSelect.vue'
import type { SearchableOption } from '@/components/SearchableSelect.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { Pallet } from '@/contracts/domain'
import type { OrderableFinishedMaterialResponse } from '@/contracts/bom'
import type {
  PalletCycle,
  PalletCycleStatus,
  PalletStation,
  ProductionOrderSummary,
} from '@/contracts/production'
import OverviewKpiGrid from '@/modules/overview/components/OverviewKpiGrid.vue'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'
import { formatCommandError, submitAndReconcile } from '@/utils/command-reconcile'
import { createUuid } from '@/utils/uuid'
import { useRowSelection } from '@/composables/use-row-selection'

const services = useServices()
const runtime = useRuntimeStore()

// 本页只承载托盘码垛单据台账，不提供工位实时监控视图

// 托盘管理启用托盘主数据（用于单据开工与筛选）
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

// 可开单成品数据源（口径与后端 Pallet.StartCycle 同源：成品 → 生效 BOM → 包装物料 → 已发布配方）
const orderableMaterials = ref<OrderableFinishedMaterialResponse[]>([])
const orderableLoadError = ref('')
const orderableLoading = ref(false)

/** 成品下拉选项：展示「编码 · 名称」，副标题列出包装编码与配方，便于现场核对。 */
const orderableOptions = computed<SearchableOption[]>(() =>
  orderableMaterials.value.map((item) => ({
    value: item.code,
    label: `${item.code} · ${item.name}`,
    hint: `包装 ${item.packagingMaterialCode} · 配方 ${item.recipeCode}`,
  })),
)

/** 当前已选成品在人读文本中的展示（仅用于按钮与校验提示，不参与业务提交）。 */
const selectedFinishedMaterialLabel = computed(() => {
  const code = createOrderForm.finishedMaterialCode
  if (!code) return ''
  const hit = orderableMaterials.value.find((item) => item.code === code)
  return hit ? `${hit.code} · ${hit.name}` : code
})

// 工位监控状态
const stations = ref<PalletStation[]>([])
const busy = ref(false)
const detailError = ref('')
const notice = ref('')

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

const cycleStatuses: Record<PalletCycleStatus, string> = {
  Active: '码放中',
  Clearing: '清线中',
  Completed: '满垛完成',
  ForceEnded: '提前结垛',
  Terminated: '已终止',
  Deleted: '已删除',
}
const timeFormat = new Intl.DateTimeFormat('zh-CN', { dateStyle: 'short', timeStyle: 'short' })

// 空盘就绪工位 + 已放托盘 + 已绑定启用托盘：开单时可选的合法放置工位。
// 路线 A 要求工位与托盘一一绑定，未绑定托盘的工位无法开工，因此不列入候选，
// 避免操作员选中后才被后端拒绝。
const readyStations = computed(() =>
  stations.value.filter(
    (s) => s.state === 'Empty' && s.isEnabled && s.isPalletPresent && Boolean(s.pallet?.palletId),
  ),
)

// 已就绪但未绑定托盘 / 绑定托盘未启用的工位：用于给操作员明确提示，而不是默默不列出。
const unboundReadyStations = computed(() =>
  stations.value.filter(
    (s) => s.state === 'Empty' && s.isEnabled && s.isPalletPresent && !s.pallet?.palletId,
  ),
)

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
    actions: '',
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
  { key: 'actions', label: '操作' },
]

// ---- 台账多选与编辑/删除 ----
// 多选状态集中由 useRowSelection 管理，翻页后旧页选中项仍保留。
const orderSelection = useRowSelection(
  () => orders.value,
  (cycle) => cycle.palletCycleId,
)
const selectedOrderIds = orderSelection.selectedIds
const allOrdersSelected = orderSelection.allSelected
const someOrdersSelected = orderSelection.someSelected

// 编辑弹窗
const editOrderOpen = ref(false)
const editOrderTarget = ref<PalletCycle | null>(null)
const editOrderError = ref('')
const editForm = reactive({
  documentNo: '',
  palletId: '',
  finishedMaterialCode: '',
  remark: '',
})

/** 目标单据是否已码放。已码放时仅允许改备注，否则物理垛型会与记录脱节。 */
const editOrderHasPlacements = computed(() => (editOrderTarget.value?.totalPlacedCount ?? 0) > 0)

/**
 * 可改绑的托盘候选。
 *
 * 路线 A 规定工位绑定托盘是唯一权威来源；若允许编辑单据改绑到别的托盘，
 * 单据记录的托盘会与工位实际使用的托盘漂移。这里仅保留目标工位当前绑定的启用托盘，
 * 与后端 PalletStartCycle / Pallet.UpdateOrder 的校验保持同一口径。
 */
const editOrderPalletOptions = computed<Pallet[]>(() => {
  const target = editOrderTarget.value
  if (!target) return []
  const station = stations.value.find((s) => s.palletStationId === target.palletStationId)
  const boundId = station?.pallet?.palletId
  if (!boundId) return []
  const bound = activePallets.value.find((p) => p.id === boundId)
  return bound ? [bound] : []
})

// 删除确认弹窗（单条与批量共用）
const deleteOrdersOpen = ref(false)
const deleteOrderTargets = ref<PalletCycle[]>([])
const deletePhysical = ref(false)
const deleteOrdersError = ref('')

const editMaterialOptions = computed(() => {
  const station = stations.value.find((s) => s.palletStationId === editOrderTarget.value?.palletStationId)
  if (station?.dispatchMode !== 'Locked') return orderableOptions.value
  return orderableOptions.value.filter(
    (item) => item.value.toUpperCase() === station.lockedMaterialCode?.toUpperCase(),
  )
})

const editGate = useCommandGate('Pallet.UpdateOrder', { targetStateEvidence: true })
const deleteOrderGate = useCommandGate('Pallet.DeleteOrder', {
  targetStateEvidence: true,
  reason: '删除生产单据',
})
const batchDeleteOrdersGate = useCommandGate('Pallet.BatchDeleteOrders', {
  targetStateEvidence: true,
  reason: '批量删除生产单据',
})

function openEditOrder(id: string): void {
  const cycle = orders.value.find((item) => item.palletCycleId === id)
  if (!cycle) return
  editOrderTarget.value = cycle
  editOrderError.value = ''
  editForm.documentNo = cycle.documentNo ?? ''
  editForm.palletId = cycle.palletId ?? ''
  editForm.finishedMaterialCode = cycle.finishedMaterialCode
  editForm.remark = cycle.remark ?? ''
  editOrderOpen.value = true
  // 成品候选每次重拉：配方可能刚被发布或停用。
  void loadOrderableMaterials()
}

async function submitEditOrder(): Promise<void> {
  const target = editOrderTarget.value
  if (!target) return
  editOrderError.value = ''

  const payload: Record<string, unknown> = { palletCycleId: target.palletCycleId }
  // 仅在真正变化时携带字段，避免无意义地推到新的版本。
  if (editForm.palletId && editForm.palletId !== (target.palletId ?? '')) {
    payload.palletId = editForm.palletId
  }
  if (editForm.finishedMaterialCode.trim() !== target.finishedMaterialCode) {
    payload.finishedMaterialCode = editForm.finishedMaterialCode.trim()
  }
  const nextRemark = editForm.remark.trim()
  if (nextRemark !== (target.remark ?? '')) {
    if (nextRemark) {
      payload.remark = nextRemark
    } else {
      payload.clearRemark = true
    }
  }

  if (Object.keys(payload).length === 1) {
    editOrderOpen.value = false
    return
  }

  try {
    await services.auth.refreshAntiforgery()
    await submitAndReconcile(
      services,
      'Pallet.UpdateOrder',
      {
        commandId: createUuid(),
        expectedVersion: target.version,
        clientTimestamp: new Date().toISOString(),
        payload,
      },
      { prerequisites: { targetStateEvidence: true } },
    )
    editOrderOpen.value = false
    await refreshOrders()
    await refreshStationOptions()
  } catch (cause) {
    editOrderError.value = formatCommandError(cause, '保存单据修改失败，请重试。')
  }
}

function openDeleteOrders(targets: PalletCycle[]): void {
  if (!targets.length) return
  deleteOrderTargets.value = targets
  deleteOrdersError.value = ''
  // 默认软删除：物理删除不可恢复，需操作员主动勾选。
  deletePhysical.value = false
  deleteOrdersOpen.value = true
}

async function submitDeleteOrders(reason: string): Promise<void> {
  const targets = deleteOrderTargets.value
  if (!targets.length) return
  deleteOrdersError.value = ''

  try {
    await services.auth.refreshAntiforgery()
    const single = targets.length === 1 ? targets[0] : undefined
    if (single) {
      // 单条删除：expectedVersion 必填（RequiresExpectedVersion: true），
      // 所以这里显式收窄为 number，而不是传 number | undefined。
      await submitAndReconcile(
        services,
        'Pallet.DeleteOrder',
        {
          commandId: createUuid(),
          expectedVersion: single.version,
          clientTimestamp: new Date().toISOString(),
          reason,
          payload: {
            palletCycleId: single.palletCycleId,
            physicalDelete: deletePhysical.value,
            reason,
          },
        },
        { prerequisites: { targetStateEvidence: true } },
      )
    } else {
      await submitAndReconcile(
        services,
        'Pallet.BatchDeleteOrders',
        {
          commandId: createUuid(),
          clientTimestamp: new Date().toISOString(),
          reason,
          payload: {
            orders: targets.map((cycle) => ({
              palletCycleId: cycle.palletCycleId,
              expectedVersion: cycle.version,
            })),
            physicalDelete: deletePhysical.value,
            reason,
          },
        },
        { prerequisites: { targetStateEvidence: true } },
      )
    }

    deleteOrdersOpen.value = false
    orderSelection.clear()
    await refreshOrders()
    // 删除在产单据会复位工位，必须重拉工位投影才能反映「可重新开单」。
    await refreshStationOptions()
  } catch (cause) {
    deleteOrdersError.value = formatCommandError(cause, '删除单据失败，请重试。')
  }
}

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

/**
 * 当前查看的单据是否仍是该工位正在承载的托盘周期。
 *
 * 存在理由（Why）：工位编号在时间上会被多个托盘周期复用（A101 完成单据 001 →
 * 换托盘 → A101 生产单据 002）。若只按工位编号匹配，查看历史单据 001 时
 * orderDetailStation 会解析到工位当前状态（属于 002），并展示「申请出垛清线」；
 * 操作员点击后会以工位最新 stateVersion 对单据 002 发起清线——
 * 这是对另一张正在生产单据的误操作，会造成现场实物与单据错位。
 *
 * 因此清线/离位操作必须以「工位当前周期 === 正在查看的单据」为前提。
 */
const orderDetailStationIsCurrentCycle = computed(() => {
  const cycle = orderDetail.value
  const station = orderDetailStation.value
  if (!cycle || !station) return false
  return station.currentCycle?.palletCycleId === cycle.palletCycleId
})

/** 历史单据（工位已被后续周期占用）：只允许查看，不得清线。 */
const orderDetailIsHistorical = computed(
  () => orderDetail.value !== null && !orderDetailStationIsCurrentCycle.value,
)

const expectedVersion = () => confirmationTargetStation.value?.stateVersion ?? null
const target = { targetStateEvidence: true, expectedVersion }
const startGate = useCommandGate('Pallet.StartCycle', { targetStateEvidence: true })
const clearGate = useCommandGate('Pallet.RequestClear', { ...target, reason: '申请出垛清线' })
const clearedGate = useCommandGate('Pallet.ConfirmCleared', {
  ...target,
  reason: '确认托盘离位',
  goodFreshDeviceEvidence: true,
})

function cyclePalletLabel(cycle: PalletCycle) {
  if (!cycle.palletCode && !cycle.palletName) return '未指定'
  const dims =
    cycle.palletLengthMm && cycle.palletWidthMm && cycle.palletHeightMm
      ? ` (${String(cycle.palletLengthMm)}×${String(cycle.palletWidthMm)}×${String(cycle.palletHeightMm)}mm)`
      : ''
  return [cycle.palletCode, cycle.palletName].filter(Boolean).join(' · ') + dims
}

/** 单据状态语义色。 */
type StatusTone = 'success' | 'warning' | 'danger' | 'neutral'

/**
 * 单据状态 → 语义色调。
 *
 * 正式完工与正在码放属于预期正向流转（成功色）；清线与提前结垛是需要关注的
 * 非正常收尾（警示色）；人为终止属于异常终结，必须使用危险色引起追溯关注。
 */
function cycleTone(status: PalletCycleStatus): StatusTone {
  if (status === 'Terminated' || status === 'Deleted') return 'danger'
  if (status === 'Active' || status === 'Completed') return 'success'
  return 'warning'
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

/**
 * 加载可开单成品。
 *
 * 这 428 项由后端按“成品 → 生效 BOM → 包装物料 → 已发布配方”严格筛选，
 * 与开工命令的判定完全同源，保证下拉里每一项都真能开单成功。
 */
async function loadOrderableMaterials() {
  orderableLoading.value = true
  try {
    const result = await services.query.orderableFinishedMaterials()
    orderableMaterials.value = result.items
    orderableLoadError.value = ''
  } catch (cause) {
    orderableMaterials.value = []
    orderableLoadError.value = formatCommandError(cause, '可开单成品加载失败，请重试。')
  } finally {
    orderableLoading.value = false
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
  // 为何要同时刷新工位：清线命令用 orderDetailStation.stateVersion 做乐观锁凭证。
  // 若只拉单据不拉工位，工位版本会停在开单前的旧值，操作员点「申请出垛清线」
  // 会因版本不匹配被后端/模拟器拒绝（表现为弹窗点确认后不关闭、无明确报错）。
  void refreshStationOptions()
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
  // 路线 A：托盘完全由工位绑定关系决定，不得用其他托盘兜底。
  // 若工位未绑定托盘，留空并由后端返回明确的中文处置提示，
  // 避免前端默默拿一个无关托盘让操作员误以为可以开单。
  createOrderForm.palletId = firstReady?.pallet?.palletId ?? ''
  createOrderForm.finishedMaterialCode = ''
  createOrderOpen.value = true
  // 每次都重新拉取候选：配方可能在别处被发布/停用，缓存会导致
  // 「列表里还看得到旧成品、但提交已被后端拒绝」。
  void loadOrderableMaterials()
}

watch(
  () => createOrderForm.palletStationId,
  (stationId) => {
    const st = stations.value.find((s) => s.palletStationId === stationId)
    // 始终跟随工位绑定：未绑定时必须清空，否则会把上一个工位的托盘带到新工位。
    createOrderForm.palletId = st?.pallet?.palletId ?? ''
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

// 仅拉取工位投影供开单选位使用（空盘就绪判定与 stateVersion 乐观锁凭证）
async function refreshStationOptions() {
  try {
    const result = await services.query.palletStations()
    stations.value = result
  } catch (cause) {
    stations.value = []
    detailError.value = formatCommandError(cause, '工位列表加载失败，请重试。')
  }
}
type StationCommand = 'Pallet.StartCycle' | 'Pallet.RequestClear' | 'Pallet.ConfirmCleared'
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
    notice.value = '生产操作已完成。'
    await Promise.all([refreshStationOptions(), refreshOrders()])
    if (selectedOrderId.value) await refreshOrderDetail(selectedOrderId.value)
  } catch (cause) {
    detailError.value = formatCommandError(cause, '生产操作失败，请核对工位与托盘状态。')
  } finally {
    busy.value = false
  }
}
// 清线确认：目标为单据所属工位（用于展示与乐观锁 stateVersion）
const confirmation = ref<'request' | 'confirm' | null>(null)
const confirmationTargetStation = ref<PalletStation | null>(null)
function openConfirmation(kind: 'request' | 'confirm', targetStation: PalletStation | null) {
  confirmationTargetStation.value = targetStation
  confirmation.value = kind
  // 乐观锁凭证必须是最新版本：弹窗从打开到点确认之间，工位版本可能已被其他操作推进。
  // 不刷新会因 expectedVersion 过期而被拒绝（现场表现就是「点确认没反应」）。
  void refreshStationOptions().then(() => {
    const latest = stations.value.find(
      (s) => s.palletStationId === confirmationTargetStation.value?.palletStationId,
    )
    if (!latest) return
    confirmationTargetStation.value = latest
    // 刷新后必须再校验一次周期归属：弹窗停留期间工位可能已换托盘并开始新单据。
    // 若此时仍允许提交，就会以最新版本清掉别的托盘周期（与 P1-04 同一类误操作）。
    const cycle = orderDetail.value
    if (cycle && latest.currentCycle?.palletCycleId !== cycle.palletCycleId) {
      confirmation.value = null
      confirmationTargetStation.value = null
      detailError.value = '该单据所属托盘周期已结束，工位当前承载其他单据，已取消清线操作。'
    }
  })
}
const confirmationCurrentState = computed(() => {
  const cycle = orderDetail.value
  return cycle ? cycleStatuses[cycle.status] : ''
})
const confirmationImpact = computed(() =>
  confirmation.value === 'request'
    ? '申请出垛清线后，该工位将停止接收新的来料分配。'
    : '确认托盘离位后，该工位将复位为空闲且未放盘状态，当前单据转为已完工。',
)
function clearPallet(reason: string) {
  const station = confirmationTargetStation.value
  if (!station) return
  // 最后一道防线（提交前）：即便弹窗已打开，也必须确认工位当前周期仍是正在查看的单据。
  // 工位版本会在弹窗停留期间被其他操作推进，仅靠 stateVersion 无法区分「同一周期的新版本」
  // 与「已换成另一个托盘周期」，因此必须显式比对 palletCycleId。
  const cycle = orderDetail.value
  if (!cycle || station.currentCycle?.palletCycleId !== cycle.palletCycleId) {
    confirmation.value = null
    confirmationTargetStation.value = null
    detailError.value = '该单据所属托盘周期已结束，工位当前承载其他单据，已拒绝清线操作。'
    return
  }
  const payload = { palletStationId: station.palletStationId }
  // 无论成功失败都关闭确认弹窗（finally）：失败时若停在弹窗上，操作员只看到
  // 「点了没反应」，而真正的拒绝原因（如工位状态已变化）已被弹窗遮住读不到。
  const closeConfirmation = () => {
    confirmation.value = null
    confirmationTargetStation.value = null
  }
  if (confirmation.value === 'request')
    void runCommand('Pallet.RequestClear', payload, station.stateVersion, reason).finally(closeConfirmation)
  else
    void runCommand(
      'Pallet.ConfirmCleared',
      { ...payload, physicalPalletAbsentConfirmed: true, plcResult: '操作员确认托盘已移走' },
      station.stateVersion,
      reason,
    ).finally(closeConfirmation)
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
    void refreshStationOptions()
    void refreshOrders()
  },
)
watch(
  () => runtime.live,
  (live, previous) => {
    if (live || previous === undefined) {
      void loadActivePallets()
      void refreshStationOptions()
      void refreshOrders()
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
        <p>每日托盘码垛单据台账</p>
      </div>
      <div class="page-actions">
        <IndustrialButton
          variant="primary"
          :disabled="!startGate.allowed"
          :disabled-reason="startGate.disabledReason"
          @click="openCreateOrder"
          >新建码垛单据</IndustrialButton
        >
      </div>
    </header>

    <OverviewKpiGrid :cards="cards" />

    <p v-if="palletLoadWarning" class="production-message" role="status">{{ palletLoadWarning }}</p>
    <p v-if="notice" class="production-message" role="status">{{ notice }}</p>

    <!-- 筛选工具栏卡片：对齐 DESIGN.md §2.3 紧凑级 36px 标尺与设备日志页 filter-card 结构 -->
    <section class="card filter-card" aria-label="单据筛选">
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
    <article class="card data-card" aria-label="托盘码垛单据台账">
      <header class="card__head data-card__head">
        <div class="head-title">
          <span>托盘码垛单据台账</span>
          <span class="count-badge mono">{{ orderTotal }} 条</span>
        </div>
      </header>
      <p v-if="orderError" class="production-message" role="alert">
        {{ orderError }} <IndustrialButton size="compact" @click="refreshOrders">重试</IndustrialButton>
      </p>
      <!-- 批量操作条：仅在有选中项时出现，避免常态占用垂直空间。 -->
      <div v-if="selectedOrderIds.length" class="bulk-bar" role="status">
        <span>已选 {{ selectedOrderIds.length }} 张单据</span>
        <IndustrialButton
          size="compact"
          variant="danger"
          :disabled="!batchDeleteOrdersGate.allowed"
          :disabled-reason="batchDeleteOrdersGate.disabledReason"
          @click="openDeleteOrders(orderSelection.selectedRows())"
        >
          批量删除
        </IndustrialButton>
        <IndustrialButton size="compact" @click="orderSelection.clear()">取消选择</IndustrialButton>
      </div>
      <div v-if="!orderRows.length" class="empty-state" role="status">
        {{ loadingOrders ? '正在加载生产单据…' : '暂无数据' }}
      </div>
      <DataTable
        v-else
        class="station-table"
        label="托盘码垛单据台账"
        wrap-cells
        selectable
        :selected-ids="selectedOrderIds"
        :all-selected="allOrdersSelected"
        :some-selected="someOrdersSelected"
        :columns="orderColumns"
        :rows="orderRows"
        row-key="id"
        @toggle-row="orderSelection.toggle"
        @toggle-all="orderSelection.toggleAll"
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
        <template #cell-actions="{ row }">
          <div class="row-actions">
            <IndustrialButton size="dense" :disabled="!editGate.allowed" @click="openEditOrder(row.id)">
              编辑
            </IndustrialButton>
            <IndustrialButton
              size="dense"
              variant="danger"
              :disabled="!deleteOrderGate.allowed"
              :disabled-reason="deleteOrderGate.disabledReason"
              @click="openDeleteOrders([orders.find((c) => c.palletCycleId === row.id)!])"
            >
              删除
            </IndustrialButton>
          </div>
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
              成品物料
              <SearchableSelect
                v-model="createOrderForm.finishedMaterialCode"
                :options="orderableOptions"
                :disabled="orderableLoading || !orderableOptions.length"
                placeholder="输入编码或名称搜索成品"
                :empty-text="orderableLoading ? '正在加载可开单成品…' : '没有匹配的成品'"
                :selected-label="selectedFinishedMaterialLabel"
                aria-label="成品物料"
              />
            </label>
          </div>
          <p v-if="orderableLoadError" class="hint-text" role="alert">{{ orderableLoadError }}</p>
          <p v-else-if="!orderableLoading && !orderableOptions.length" class="hint-text">
            当前没有可开单的成品，请先在配方管理中发布配方并配置生效的物料清单。
          </p>
          <!-- 提示优先级：未绑定 > 无就绪。若先报「暂无空盘就绪」，会把真正的
               阻断原因（工位未绑定启用托盘）完全掩盖，操作员去手动控制台反复确认
               空盘就绪也无法开单。 -->
          <p v-if="unboundReadyStations.length" class="hint-text" role="status">
            以下工位已空盘就绪但未绑定启用托盘，无法开单：
            {{ unboundReadyStations.map((s) => s.palletStationId).join('、') }}。
            请联系系统管理员在设备台账中为这些工位绑定启用状态的托盘后刷新页面。
          </p>
          <p v-else-if="!readyStations.length" class="hint-text">
            当前暂无空盘就绪的空闲工位，请先在手动控制台确认空盘就绪后再开单。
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

      <!-- 编辑生产单据弹窗 -->
      <div
        v-if="editOrderOpen"
        class="panel-backdrop"
        :style="panelStyle"
        data-keyboard-dismiss-on-click
        @click.self="editOrderOpen = false"
      >
        <form
          class="station-editor"
          role="dialog"
          aria-modal="true"
          aria-label="编辑生产单据"
          @submit.prevent="submitEditOrder"
        >
          <h2>编辑生产单据</h2>
          <div class="station-form">
            <label>
              单据编号（不可修改）
              <input :value="editForm.documentNo" disabled />
            </label>
            <label>
              托盘
              <select
                v-model="editForm.palletId"
                :disabled="editOrderHasPlacements || !editOrderPalletOptions.length"
              >
                <option value="" disabled>请选择已启用托盘</option>
                <option v-for="p in editOrderPalletOptions" :key="p.id" :value="p.id">
                  {{ p.code }} · {{ p.name }}
                </option>
              </select>
            </label>
            <label>
              成品物料
              <SearchableSelect
                v-model="editForm.finishedMaterialCode"
                :options="editMaterialOptions"
                :disabled="orderableLoading || editOrderHasPlacements"
                :empty-text="orderableLoading ? '正在加载可开单成品…' : '没有匹配的成品'"
                :selected-label="selectedFinishedMaterialLabel"
                aria-label="成品物料"
              />
            </label>
            <label>
              备注
              <input v-model="editForm.remark" maxlength="512" placeholder="可填写改产原因等说明" />
            </label>
          </div>
          <p v-if="editOrderHasPlacements" class="hint-text" role="status">
            该单据已码放 {{ editOrderTarget?.totalPlacedCount }} 箱，仅可修改备注。
            如需变更托盘或成品，请先删除本单并重新开单。
          </p>
          <p v-else-if="!editOrderPalletOptions.length" class="hint-text" role="status">
            该工位当前没有可用的已绑定启用托盘，不可变更单据托盘；仍可修改成品或备注。
          </p>
          <p v-if="editOrderError" role="alert">{{ editOrderError }}</p>
          <div class="editor-actions">
            <IndustrialButton size="compact" :disabled="busy" @click="editOrderOpen = false">
              取消
            </IndustrialButton>
            <IndustrialButton type="submit" size="compact" variant="primary" :busy="busy">
              保存修改
            </IndustrialButton>
          </div>
        </form>
      </div>

      <!-- 删除生产单据确认弹窗（单条/批量共用） -->
      <HighRiskConfirmDialog
        :open="deleteOrdersOpen"
        :title="deletePhysical ? '彻底物理删除生产单据' : '软删除生产单据'"
        :target="deleteOrderTargets.map((c) => c.documentNo || c.palletCycleId).join('、')"
        :current-state="`${String(deleteOrderTargets.length)} 张单据`"
        :impact="
          deletePhysical
            ? '永久移除单据及其码放记录，此操作不可撤销；引用该单据的工位将被复位为空闲。'
            : '将单据标记为已删除并保留业务行以维持追溯；引用该单据的工位将被复位为空闲。'
        "
        :requires-reason="true"
        :requires-reauthentication="true"
        default-reason="删除生产单据"
        :external-error="deleteOrdersError"
        @close="deleteOrdersOpen = false"
        @confirm="submitDeleteOrders"
      >
        <label class="physical-toggle">
          <input v-model="deletePhysical" type="checkbox" />
          <strong>彻底物理删除（不可恢复）</strong>
        </label>
        <p class="hint-text">
          {{
            deletePhysical
              ? '将永久移除单据及全部码放记录；若工位仍在引用该单据，将一并复位为空闲。'
              : '仅标记为已删除，业务行保留；台账默认不再显示。'
          }}
        </p>
      </HighRiskConfirmDialog>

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
                orderDetailStationIsCurrentCycle &&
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
            <p v-else-if="orderDetailIsHistorical" class="hint-text" role="status">
              该单据所属托盘周期已结束，工位当前承载其他单据，仅可查看、不可清线。
              如需处理当前生产，请打开该工位正在进行的单据。
            </p>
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
    </Teleport>
    <HighRiskConfirmDialog
      :open="confirmation !== null"
      :title="confirmation === 'request' ? '申请出垛清线' : '确认托盘离位'"
      :target="confirmationTargetStation?.palletStationId ?? ''"
      :current-state="confirmationCurrentState"
      :impact="confirmationImpact"
      :requires-reason="true"
      :requires-reauthentication="
        (confirmation === 'request' ? clearGate : clearedGate).code === 'RecentReauthenticationRequired'
      "
      :external-busy="busy"
      :external-error="detailError || null"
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

/* 空状态：无数据时居中展示，高度与表格区域匹配 */
.empty-state {
  min-height: 220px;
  display: grid;
  place-items: center;
  color: var(--dps-muted);
  text-align: center;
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

/* 行内操作按钮组：紧凑排列，不撑宽表格列。 */
.row-actions {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
}

/* 批量操作条：与表格卡片内边距对齐。 */
.bulk-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 8px 12px;
  margin-bottom: 8px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  font-size: 13px;
}

/* 物理删除开关：醒目但不抢主按钮视觉。 */
.physical-toggle {
  display: flex;
  align-items: center;
  gap: 8px;
  margin: 10px 0 4px;
  font-size: 13px;
  cursor: pointer;
}

.physical-toggle input {
  width: 16px;
  height: 16px;
  cursor: pointer;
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
