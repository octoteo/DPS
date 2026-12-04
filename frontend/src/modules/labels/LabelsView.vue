<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { router } from '@/router'
import { ApplicationError } from '@/api/http-client'
import type { ResolvedMaterialBomResponse } from '@/contracts/bom'
import { useServices } from '@/app/use-services'
import { useToast } from '@/app/use-toast'
import ExcelImportModal, { type ImportPreviewItem } from '@/components/ExcelImportModal.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import WeightResultCell from '@/components/WeightResultCell.vue'
import type { CommandRequest, CommandStatus } from '@/contracts/commands'
import type { Material } from '@/contracts/domain'
import type {
  BarcodeLabel,
  BarcodeLabelImportItem,
  BarcodeLabelPage,
  LabelSource,
  LabelStatus,
} from '@/contracts/production'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'
import { exportToExcel, type ExcelColumnDef } from '@/utils/excel-transfer'

type LabelExcelRow = {
  barcode: string
  finishedMaterialCode: string | null
  workOrderCode: string | null
  grossWeightKg: number | null
  netWeightKg: number | null
  measuredWeightKg: number | null
  remark: string | null
}

const labelExcelColumns: ExcelColumnDef<LabelExcelRow>[] = [
  {
    key: 'barcode',
    header: '条码号',
    aliases: ['条码', '箱码', 'barcode', 'code'],
    required: true,
    type: 'string',
    example: 'RF2666612381289',
    width: 24,
  },
  {
    key: 'finishedMaterialCode',
    header: '成品物料编码',
    aliases: ['物料编码', '成品编码', 'materialCode', 'finishedMaterialCode'],
    type: 'string',
    example: 'MAT-FG-001',
    width: 20,
  },
  {
    key: 'workOrderCode',
    header: '生产单号',
    aliases: ['生产单号', '生产工单', '工单号', '工单', 'workOrder', 'workOrderCode'],
    type: 'string',
    example: 'WO-20261126-01',
    width: 20,
  },
  {
    key: 'grossWeightKg',
    header: '标称毛重(kg)',
    aliases: ['标称毛重', '毛重', 'grossWeightKg'],
    type: 'number',
    example: 12.5,
    width: 15,
  },
  {
    key: 'netWeightKg',
    header: '标称净重(kg)',
    aliases: ['标称净重', '净重', 'netWeightKg'],
    type: 'number',
    example: 12.0,
    width: 15,
  },
  {
    key: 'measuredWeightKg',
    header: '实际重量(kg)',
    aliases: ['实际重量', '实测重量', '重量', 'weightKg', 'measuredWeightKg'],
    type: 'number',
    example: 12.48,
    width: 15,
  },
  {
    key: 'remark',
    header: '备注',
    aliases: ['说明', 'remark', 'note'],
    type: 'string',
    example: '首批待码垛',
    width: 22,
  },
]

const services = useServices()
const runtime = useRuntimeStore()
const toast = useToast()

const pageData = ref<BarcodeLabelPage>({
  items: [],
  page: 1,
  pageSize: 20,
  total: 0,
  pendingBindingCount: 0,
  boundCount: 0,
  inProgressCount: 0,
  mesConnected: false,
})

const activeMaterials = ref<Material[]>([])
const loading = ref(false)
const submitting = ref(false)
const error = ref<string | null>(null)

// 筛选与分页状态
const searchKeyword = ref('')
const selectedSourceFilter = ref<'ALL' | LabelSource>('ALL')
const selectedBindingFilter = ref<'ALL' | 'Pending' | 'Bound'>('ALL')
const selectedStatusFilter = ref<'ALL' | LabelStatus>('ALL')
const currentPage = ref(1)
const pageSize = ref(20)

// 新增弹窗
const createModalOpen = ref(false)
const createForm = ref({
  barcode: '',
  workOrderCode: '',
  finishedMaterialCode: '',
  grossWeightKg: null as number | null,
  netWeightKg: null as number | null,
  measuredWeightKg: null as number | null,
  remark: '',
})
const createError = ref<string | null>(null)

// 编辑弹窗
const editModalOpen = ref(false)
const editTarget = ref<BarcodeLabel | null>(null)
const editForm = ref({
  workOrderCode: '',
  finishedMaterialCode: '',
  grossWeightKg: null as number | null,
  netWeightKg: null as number | null,
  measuredWeightKg: null as number | null,
  remark: '',
})
const editError = ref<string | null>(null)

// 关联物料弹窗
const bindModalOpen = ref(false)
const bindTarget = ref<BarcodeLabel | null>(null)
const bindMaterialCode = ref('')
const bindError = ref<string | null>(null)
const resolvedBomPreview = ref<ResolvedMaterialBomResponse | null>(null)
const resolvedBomMissing = ref(false)
const resolvedBomLoading = ref(false)

// 删除弹窗（统一支持单条删除与批量删除）
const removeModalOpen = ref(false)
const removeTargets = ref<BarcodeLabel[]>([])
const removeMode = ref<'soft' | 'physical'>('soft')
const removeReason = ref('')
const removeError = ref<string | null>(null)
const selectedBarcodes = ref<string[]>([])

// Excel 批量导入弹窗
const importModalOpen = ref(false)

// MES 工单查询同步弹窗
const mesModalOpen = ref(false)
const mesWorkOrderCode = ref('')
const mesLoading = ref(false)
const mesError = ref<string | null>(null)
const mesPreviewMessage = ref<string | null>(null)
const mesPreviewItems = ref<BarcodeLabelImportItem[]>([])

// 命令门禁
const createGate = useCommandGate('Label.Create')
const updateGate = useCommandGate('Label.Update')
const bindGate = useCommandGate('Label.BindMaterial')
const removeGate = useCommandGate('Label.Remove')
const batchRemoveGate = useCommandGate('Label.BatchRemove')
const importGate = useCommandGate('Label.BatchImport')
const mesSyncGate = useCommandGate('Label.SyncFromMes')

let requestGeneration = 0
let refreshTimer: number | null = null

const finishedMaterials = computed(() => activeMaterials.value.filter((m) => m.kind === 'FinishedGoods'))

const selectedBindMaterial = computed(() => {
  if (!bindMaterialCode.value) return null
  return finishedMaterials.value.find((m) => m.code === bindMaterialCode.value.trim()) || null
})

watch(
  () => [bindModalOpen.value, bindMaterialCode.value] as const,
  async ([isOpen, code]) => {
    const trimmed = code.trim()
    resolvedBomPreview.value = null
    resolvedBomMissing.value = false
    if (!isOpen || !trimmed || typeof services.query.resolveBom !== 'function') {
      return
    }
    resolvedBomLoading.value = true
    try {
      const res = await services.query.resolveBom(trimmed)
      if (bindMaterialCode.value.trim() === trimmed) {
        resolvedBomPreview.value = res
      }
    } catch (err) {
      if (bindMaterialCode.value.trim() === trimmed) {
        if (err instanceof ApplicationError && err.problem.status === 404) {
          resolvedBomMissing.value = true
        }
      }
    } finally {
      resolvedBomLoading.value = false
    }
  },
)

const existingBarcodeMap = computed(() => {
  const map = new Map<string, BarcodeLabel>()
  for (const item of pageData.value.items) {
    map.set(item.barcode, item)
  }
  return map
})

async function loadLabels() {
  const generation = ++requestGeneration
  loading.value = true
  error.value = null
  try {
    const res = await services.query.labels({
      page: currentPage.value,
      pageSize: pageSize.value,
      keyword: searchKeyword.value.trim() || undefined,
      source: selectedSourceFilter.value === 'ALL' ? undefined : selectedSourceFilter.value,
      bindingStatus: selectedBindingFilter.value === 'ALL' ? undefined : selectedBindingFilter.value,
      status: selectedStatusFilter.value === 'ALL' ? undefined : selectedStatusFilter.value,
    })
    if (generation !== requestGeneration) return
    pageData.value = res
    // 列表刷新后同步清理已不存在或处于搬运中禁止删除的失效选中项
    const deletableSet = new Set(res.items.filter(canDelete).map((i) => i.barcode))
    selectedBarcodes.value = selectedBarcodes.value.filter((code) => deletableSet.has(code))
  } catch (err) {
    if (generation !== requestGeneration) return
    error.value = err instanceof Error ? err.message : '加载条码标签列表失败。'
  } finally {
    if (generation === requestGeneration) {
      loading.value = false
    }
  }
}

async function loadMaterials() {
  try {
    const res = await services.query.materials({ page: 1, pageSize: 200, status: 'Active' })
    activeMaterials.value = res.items
  } catch {
    // 忽略主数据辅查瞬时异常
  }
}

function scheduleRefresh() {
  if (refreshTimer) window.clearTimeout(refreshTimer)
  refreshTimer = window.setTimeout(() => {
    void loadLabels()
  }, 250)
}

watch([searchKeyword, selectedSourceFilter, selectedBindingFilter, selectedStatusFilter], () => {
  currentPage.value = 1
  scheduleRefresh()
})

watch([currentPage, pageSize], () => {
  void loadLabels()
})

watch(
  () => runtime.labelProjectionRevision,
  () => {
    scheduleRefresh()
  },
)

onMounted(() => {
  void Promise.all([loadLabels(), loadMaterials()])
})

onBeforeUnmount(() => {
  if (refreshTimer) window.clearTimeout(refreshTimer)
})

function sourceText(source: LabelSource | null | undefined): string {
  if (!source) return '—'
  switch (source) {
    case 'MesSync':
      return 'MES 同步'
    case 'ExcelImport':
      return 'Excel 导入'
    case 'LineScan':
      return '产线扫码'
    case 'Manual':
      return '人工录入'
    default:
      return source
  }
}

function statusText(status: LabelStatus | null | undefined): string {
  if (!status) return '—'
  switch (status) {
    case 'Created':
      return '待上机'
    case 'InProgress':
      return '作业中'
    case 'Completed':
      return '已完工'
    case 'Ng':
      return '异常剔除'
    case 'Voided':
      return '已作废'
    default:
      return status
  }
}

function statusTone(status: LabelStatus): 'neutral' | 'info' | 'success' | 'warning' | 'danger' {
  switch (status) {
    case 'Created':
      return 'neutral'
    case 'InProgress':
      return 'info'
    case 'Completed':
      return 'success'
    case 'Ng':
      return 'danger'
    case 'Voided':
      return 'warning'
    default:
      return 'neutral'
  }
}

function weightDisplay(val: number | null | undefined): string {
  if (val === null || val === undefined) return '—'
  return `${val.toFixed(3)} kg`
}

function formatTime(iso: string | null | undefined): string {
  if (!iso) return '—'
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return iso
  return d.toLocaleString('zh-CN', { hour12: false })
}

function canEdit(item: BarcodeLabel): boolean {
  return (
    item.status !== 'Completed' &&
    item.status !== 'Ng' &&
    item.status !== 'Voided' &&
    item.lineStage !== 'Picking' &&
    item.lineStage !== 'HeldByRobot' &&
    item.lineStage !== 'Placing'
  )
}

function canDelete(item: BarcodeLabel): boolean {
  return item.lineStage !== 'Picking' && item.lineStage !== 'HeldByRobot' && item.lineStage !== 'Placing'
}

let reconcileGeneration = 0

async function reconcile(commandId: string, generation: number): Promise<CommandStatus> {
  if (typeof services.commands.get !== 'function') {
    return {
      commandId,
      commandType: '',
      state: 'Completed',
      version: 1,
      createdAt: '',
      updatedAt: '',
      correlationId: '',
      failureCode: null,
      failureDetail: null,
    }
  }
  for (let attempt = 0; attempt < 150; attempt += 1) {
    if (generation !== reconcileGeneration) throw new Error('命令对账已取消。')
    const current = await services.commands.get(commandId)
    if (['Completed', 'Rejected', 'Failed', 'TimedOut', 'Cancelled', 'Unknown'].includes(current.state)) {
      return current
    }
    await new Promise((resolve) => window.setTimeout(resolve, 100))
  }
  throw new Error('命令对账超时；后端仍可能在处理，请稍后刷新或查看审计日志。')
}

async function submitAndReconcile<T>(
  commandType: Parameters<typeof services.commands.submit>[0],
  request: CommandRequest<T>,
): Promise<CommandStatus> {
  const generation = ++reconcileGeneration
  await services.auth.refreshAntiforgery()
  const receipt = await services.commands.submit(commandType, request)
  const terminal = await reconcile(receipt.commandId, generation)
  if (terminal.state !== 'Completed') {
    const detail = terminal.failureDetail || terminal.failureCode || terminal.state
    throw new Error(detail)
  }
  return terminal
}

function formatError(err: unknown): string {
  if (err instanceof ApplicationError) {
    return err.message || '操作被拒绝'
  }
  return err instanceof Error ? err.message : '操作执行失败'
}

// ---- 新增标签 ----
function openCreateModal() {
  void loadMaterials()
  createForm.value = {
    barcode: '',
    workOrderCode: '',
    finishedMaterialCode: '',
    grossWeightKg: null,
    netWeightKg: null,
    measuredWeightKg: null,
    remark: '',
  }
  createError.value = null
  createModalOpen.value = true
}

async function submitCreate() {
  const barcode = createForm.value.barcode.trim()
  if (!barcode) {
    createError.value = '请输入条码号'
    return
  }
  submitting.value = true
  createError.value = null
  try {
    await submitAndReconcile('Label.Create', {
      commandId: createUuid(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode,
        workOrderCode: createForm.value.workOrderCode.trim() || null,
        finishedMaterialCode: createForm.value.finishedMaterialCode.trim() || null,
        grossWeightKg: createForm.value.grossWeightKg,
        netWeightKg: createForm.value.netWeightKg,
        measuredWeightKg: createForm.value.measuredWeightKg,
        remark: createForm.value.remark.trim() || null,
      },
      reason: `新增条码标签 ${barcode}`,
    })
    createModalOpen.value = false
    toast.success('条码标签已新增')
    await loadLabels()
  } catch (err) {
    createError.value = formatError(err)
  } finally {
    submitting.value = false
  }
}

// ---- 编辑标签 ----
function openEditModal(item: BarcodeLabel) {
  void loadMaterials()
  editTarget.value = item
  editForm.value = {
    workOrderCode: item.workOrderCode ?? '',
    finishedMaterialCode: item.finishedMaterialCode ?? '',
    grossWeightKg: item.grossWeightKg,
    netWeightKg: item.netWeightKg,
    measuredWeightKg: item.weightKg,
    remark: item.remark ?? '',
  }
  editError.value = null
  editModalOpen.value = true
}

async function submitEdit() {
  if (!editTarget.value) return
  submitting.value = true
  editError.value = null
  try {
    await submitAndReconcile('Label.Update', {
      commandId: createUuid(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode: editTarget.value.barcode,
        workOrderCode: editForm.value.workOrderCode.trim() || null,
        finishedMaterialCode: editForm.value.finishedMaterialCode.trim() || null,
        grossWeightKg: editForm.value.grossWeightKg,
        netWeightKg: editForm.value.netWeightKg,
        measuredWeightKg: editForm.value.measuredWeightKg,
        remark: editForm.value.remark.trim() || null,
      },
      reason: `更新条码标签 ${editTarget.value.barcode}`,
    })
    editModalOpen.value = false
    toast.success('条码标签已更新')
    await loadLabels()
  } catch (err) {
    editError.value = formatError(err)
  } finally {
    submitting.value = false
  }
}

// ---- 关联成品物料 ----
function openBindModal(item: BarcodeLabel) {
  void loadMaterials()
  bindTarget.value = item
  bindMaterialCode.value = item.finishedMaterialCode ?? ''
  bindError.value = null
  bindModalOpen.value = true
}

async function submitBind() {
  if (!bindTarget.value) return
  const code = bindMaterialCode.value.trim()
  if (!code) {
    bindError.value = '请选择或输入成品物料编码'
    return
  }
  submitting.value = true
  bindError.value = null
  try {
    await submitAndReconcile('Label.BindMaterial', {
      commandId: createUuid(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode: bindTarget.value.barcode,
        finishedMaterialCode: code,
      },
      reason: `条码 ${bindTarget.value.barcode} 关联成品物料 ${code}`,
    })
    bindModalOpen.value = false
    toast.success('成品物料关联成功')
    await loadLabels()
  } catch (err) {
    bindError.value = formatError(err)
  } finally {
    submitting.value = false
  }
}

// ---- 表格多选与批量删除 ----
const deletableItemsInPage = computed(() => pageData.value.items.filter(canDelete))

const allPageSelected = computed(
  () =>
    deletableItemsInPage.value.length > 0 &&
    deletableItemsInPage.value.every((item) => selectedBarcodes.value.includes(item.barcode)),
)

const somePageSelected = computed(
  () =>
    !allPageSelected.value &&
    deletableItemsInPage.value.some((item) => selectedBarcodes.value.includes(item.barcode)),
)

function toggleSelectAllPage() {
  if (allPageSelected.value) {
    selectedBarcodes.value = []
  } else {
    selectedBarcodes.value = deletableItemsInPage.value.map((item) => item.barcode)
  }
}

function toggleSelectRow(barcode: string) {
  if (selectedBarcodes.value.includes(barcode)) {
    selectedBarcodes.value = selectedBarcodes.value.filter((b) => b !== barcode)
  } else {
    selectedBarcodes.value = [...selectedBarcodes.value, barcode]
  }
}

function clearSelection() {
  selectedBarcodes.value = []
}

// ---- 删除标签（支持单个/批量及软删除/物理删除） ----
const isBatchRemove = computed(() => removeTargets.value.length > 1)

function openRemoveModal(item: BarcodeLabel) {
  openRemoveTargets([item])
}

function openBatchRemoveModal() {
  const targets = pageData.value.items.filter(
    (item) => selectedBarcodes.value.includes(item.barcode) && canDelete(item),
  )
  if (targets.length === 0) return
  openRemoveTargets(targets)
}

function openRemoveTargets(targets: BarcodeLabel[]) {
  removeTargets.value = targets
  removeReason.value = ''
  removeError.value = null
  // 若选中条目全部已处于「已作废」状态，智能默认切换为物理删除；否则默认软删除
  const allVoided = targets.length > 0 && targets.every((item) => item.status === 'Voided')
  removeMode.value = allVoided ? 'physical' : 'soft'
  removeModalOpen.value = true
}

async function submitRemove() {
  if (removeTargets.value.length === 0) return
  submitting.value = true
  removeError.value = null
  const isPhysical = removeMode.value === 'physical'
  const targets = removeTargets.value
  const defaultReason = isPhysical ? '操作员手动彻底物理删除' : '操作员手动置为作废'
  const finalReason = removeReason.value.trim() || defaultReason

  try {
    const singleTarget = targets.length === 1 ? targets[0] : undefined
    if (singleTarget) {
      await submitAndReconcile('Label.Remove', {
        commandId: createUuid(),
        clientTimestamp: new Date().toISOString(),
        payload: {
          barcode: singleTarget.barcode,
          physicalDelete: isPhysical,
          reason: finalReason,
        },
        reason: `${isPhysical ? '物理删除' : '作废'}条码标签 ${singleTarget.barcode}`,
      })
      toast.success(isPhysical ? '条码标签已彻底物理删除' : '条码标签已作废')
    } else {
      const barcodes = targets.map((t) => t.barcode)
      await submitAndReconcile('Label.BatchRemove', {
        commandId: createUuid(),
        clientTimestamp: new Date().toISOString(),
        payload: {
          barcodes,
          physicalDelete: isPhysical,
          reason: finalReason,
        },
        reason: `批量${isPhysical ? '物理删除' : '作废'} ${String(barcodes.length)} 条条码标签`,
      })
      toast.success(
        isPhysical
          ? `已彻底物理删除 ${String(barcodes.length)} 条条码标签`
          : `已批量作废 ${String(barcodes.length)} 条条码标签`,
      )
    }

    const removedSet = new Set(targets.map((t) => t.barcode))
    selectedBarcodes.value = selectedBarcodes.value.filter((code) => !removedSet.has(code))
    removeModalOpen.value = false
    await loadLabels()
  } catch (err) {
    removeError.value = formatError(err)
  } finally {
    submitting.value = false
  }
}

// ---- Excel 导入与导出 ----
const importError = ref<string | null>(null)

function openImportModal() {
  importError.value = null
  importModalOpen.value = true
}

function evaluateExcelPreview(rows: LabelExcelRow[]): ImportPreviewItem<LabelExcelRow>[] {
  const seen = new Set<string>()
  const result: ImportPreviewItem<LabelExcelRow>[] = []
  for (const row of rows) {
    const code = row.barcode.trim()
    if (seen.has(code)) {
      result.push({ row, action: 'skip', note: 'Excel 内重复条码（一物一码）' })
      continue
    }
    seen.add(code)
    const existing = existingBarcodeMap.value.get(code)
    if (!existing) {
      result.push({ row, action: 'insert', note: '新增待上机标签' })
    } else if (
      existing.status === 'Created' ||
      (existing.status === 'InProgress' && existing.materialBindingStatus === 'Pending')
    ) {
      result.push({ row, action: 'update', note: '覆盖更新待上机标签' })
    } else {
      result.push({ row, action: 'skip', note: `已处于「${statusText(existing.status)}」，禁止覆盖` })
    }
  }
  return result
}

async function submitExcelImport(rows: LabelExcelRow[]) {
  submitting.value = true
  importError.value = null
  try {
    await submitAndReconcile('Label.BatchImport', {
      commandId: createUuid(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        source: 'ExcelImport',
        items: rows.map((r) => ({
          barcode: r.barcode,
          workOrderCode: r.workOrderCode,
          finishedMaterialCode: r.finishedMaterialCode,
          grossWeightKg: r.grossWeightKg,
          netWeightKg: r.netWeightKg,
          measuredWeightKg: r.measuredWeightKg,
          remark: r.remark,
        })),
      },
      reason: `Excel 批量导入 ${String(rows.length)} 条条码标签`,
    })
    importModalOpen.value = false
    toast.success(`成功导入 ${String(rows.length)} 条条码标签`)
    await loadLabels()
  } catch (err) {
    importError.value = formatError(err)
    toast.danger(formatError(err))
  } finally {
    submitting.value = false
  }
}

const exporting = ref(false)

async function handleExportExcel() {
  if (exporting.value) return
  exporting.value = true
  try {
    const allItems: BarcodeLabel[] = []
    const exportPageSize = 200
    let page = 1
    let total = 0
    do {
      const res = await services.query.labels({
        page,
        pageSize: exportPageSize,
        keyword: searchKeyword.value.trim() || undefined,
        source: selectedSourceFilter.value === 'ALL' ? undefined : selectedSourceFilter.value,
        bindingStatus: selectedBindingFilter.value === 'ALL' ? undefined : selectedBindingFilter.value,
        status: selectedStatusFilter.value === 'ALL' ? undefined : selectedStatusFilter.value,
      })
      allItems.push(...res.items)
      total = res.total
      if (res.items.length < exportPageSize || allItems.length >= total) break
      page += 1
    } while (page <= 50)

    const exportRows: LabelExcelRow[] = allItems.map((item) => ({
      barcode: item.barcode,
      finishedMaterialCode: item.finishedMaterialCode,
      workOrderCode: item.workOrderCode,
      grossWeightKg: item.grossWeightKg,
      netWeightKg: item.netWeightKg,
      measuredWeightKg: item.weightKg,
      remark: item.remark,
    }))
    exportToExcel(
      `条码标签导出_${new Date().toISOString().slice(0, 10)}`,
      '条码标签',
      labelExcelColumns,
      exportRows,
    )
    toast.success(`已导出 ${String(exportRows.length)} 条条码标签记录`)
  } catch (err) {
    toast.danger(`导出失败：${formatError(err)}`)
  } finally {
    exporting.value = false
  }
}

// ---- MES 生产单查询同步 ----
function openMesModal() {
  mesWorkOrderCode.value = ''
  mesError.value = null
  mesPreviewMessage.value = null
  mesPreviewItems.value = []
  mesModalOpen.value = true
}

async function queryMesWorkOrder() {
  const wo = mesWorkOrderCode.value.trim()
  if (!wo) {
    mesError.value = '请输入生产单号'
    return
  }
  mesLoading.value = true
  mesError.value = null
  mesPreviewMessage.value = null
  mesPreviewItems.value = []
  try {
    const res = await services.query.previewMesWorkOrderLabels(wo)
    if (!res.success) {
      mesError.value = res.message || `MES 查询失败 (HTTP ${String(res.statusCode)})`
      return
    }
    mesPreviewItems.value = res.items
    mesPreviewMessage.value =
      res.items.length > 0
        ? `成功从 MES 拉取生产单「${wo}」共 ${String(res.items.length)} 条条码标签`
        : `生产单「${wo}」在 MES 中暂无条码标签`
  } catch (err) {
    mesError.value = formatError(err)
  } finally {
    mesLoading.value = false
  }
}

async function submitMesSync() {
  if (mesPreviewItems.value.length === 0) return
  submitting.value = true
  mesError.value = null
  try {
    await submitAndReconcile('Label.SyncFromMes', {
      commandId: createUuid(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        workOrderCode: mesWorkOrderCode.value.trim(),
        items: mesPreviewItems.value,
      },
      reason: `从 MES 同步生产单 ${mesWorkOrderCode.value.trim()} 共 ${String(mesPreviewItems.value.length)} 条标签`,
    })
    mesModalOpen.value = false
    toast.success(`已同步 ${String(mesPreviewItems.value.length)} 条 MES 条码标签`)
    await loadLabels()
  } catch (err) {
    mesError.value = formatError(err)
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <div class="page labels-page">
    <header class="page-head">
      <div>
        <h1>条码标签</h1>
        <p class="page-sub">
          统一管理生产条码主数据、MES 生产单标签拉取、Excel 批量导入及成品物料关联（一物一码）。
        </p>
      </div>
      <div class="page-actions">
        <div class="action-group">
          <IndustrialButton
            variant="primary"
            size="compact"
            :disabled="!createGate.allowed"
            @click="openCreateModal"
          >
            + 新增标签
          </IndustrialButton>
          <IndustrialButton
            variant="default"
            size="compact"
            :disabled="!importGate.allowed"
            @click="openImportModal"
          >
            导入 Excel
          </IndustrialButton>
          <IndustrialButton
            variant="default"
            size="compact"
            :disabled="!mesSyncGate.allowed"
            @click="openMesModal"
          >
            从 MES 获取
          </IndustrialButton>
        </div>
        <span class="actions-divider" aria-hidden="true" />
        <div class="action-group">
          <IndustrialButton variant="default" size="compact" :loading="exporting" @click="handleExportExcel">
            导出 Excel
          </IndustrialButton>
          <IndustrialButton variant="default" size="compact" :loading="loading" @click="loadLabels">
            刷新
          </IndustrialButton>
        </div>
      </div>
    </header>

    <div v-if="(pageData.pendingBindingCount ?? 0) > 0" class="pending-warning-banner" role="alert">
      <strong>当前有 {{ pageData.pendingBindingCount }} 条标签待关联成品物料，请及时补全物料关联。</strong>
    </div>

    <div class="summary-cards">
      <div class="summary-card">
        <span class="card-label">标签总数</span>
        <span class="card-value font-mono">{{ pageData.total }}</span>
      </div>
      <div class="summary-card" :class="{ 'card-warn': (pageData.pendingBindingCount ?? 0) > 0 }">
        <span class="card-label">待关联物料</span>
        <span class="card-value font-mono">{{ pageData.pendingBindingCount ?? 0 }}</span>
      </div>
      <div class="summary-card">
        <span class="card-label">已关联物料</span>
        <span class="card-value font-mono">{{ pageData.boundCount ?? 0 }}</span>
      </div>
      <div class="summary-card">
        <span class="card-label">产线作业中</span>
        <span class="card-value font-mono">{{ pageData.inProgressCount ?? 0 }}</span>
      </div>
      <div class="summary-card">
        <span class="card-label">MES 接口状态</span>
        <div class="mes-status">
          <span
            class="status-indicator"
            :class="pageData.mesConnected ? 'indicator-online' : 'indicator-offline'"
          />
          <span class="status-text">{{ pageData.mesConnected ? '在线就绪' : '未连接 / 离线' }}</span>
        </div>
      </div>
    </div>

    <p v-if="error" class="inline-alert error-alert" role="alert">{{ error }}</p>

    <section class="card table-card">
      <div class="card__head flex-between">
        <div class="head-left">
          <span class="head-title">条码标签台账</span>
          <span class="badge-total">共 {{ pageData.total }} 条</span>
          <div v-if="selectedBarcodes.length > 0" class="selection-bar">
            <span class="selection-count">已选 {{ selectedBarcodes.length }} 项</span>
            <IndustrialButton
              variant="danger-outline"
              size="dense"
              :disabled="!batchRemoveGate.allowed"
              @click="openBatchRemoveModal"
            >
              批量删除 ({{ selectedBarcodes.length }})
            </IndustrialButton>
            <button type="button" class="selection-clear-btn" @click="clearSelection">清空</button>
          </div>
        </div>

        <div class="filter-toolbar">
          <input
            v-model="searchKeyword"
            type="text"
            class="form-input search-input"
            placeholder="搜索条码号 / 生产单号 / 物料编码"
          />

          <select v-model="selectedSourceFilter" class="form-select filter-select">
            <option value="ALL">全部来源</option>
            <option value="MesSync">MES 同步</option>
            <option value="ExcelImport">Excel 导入</option>
            <option value="LineScan">产线扫码</option>
            <option value="Manual">人工录入</option>
          </select>

          <select v-model="selectedBindingFilter" class="form-select filter-select">
            <option value="ALL">全部关联状态</option>
            <option value="Pending">待关联</option>
            <option value="Bound">已关联</option>
          </select>

          <select v-model="selectedStatusFilter" class="form-select filter-select">
            <option value="ALL">全部标签状态</option>
            <option value="Created">待上机</option>
            <option value="InProgress">作业中</option>
            <option value="Completed">已完工</option>
            <option value="Ng">异常剔除</option>
            <option value="Voided">已作废</option>
          </select>
        </div>
      </div>

      <div class="table-container">
        <table class="labels-table" :aria-busy="loading">
          <thead>
            <tr>
              <th class="checkbox-col">
                <input
                  type="checkbox"
                  class="row-checkbox"
                  aria-label="全选本页可删除条码"
                  :checked="allPageSelected"
                  :indeterminate="somePageSelected"
                  :disabled="deletableItemsInPage.length === 0"
                  @change="toggleSelectAllPage"
                />
              </th>
              <th>条码号</th>
              <th>生产单号</th>
              <th>成品物料</th>
              <th>来源</th>
              <th>关联状态</th>
              <th>标签状态</th>
              <th>称重结果</th>
              <th>标称毛重</th>
              <th>标称净重</th>
              <th>实际重量</th>
              <th>备注</th>
              <th>更新时间</th>
              <th class="actions-col">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="item in pageData.items"
              :key="item.barcode"
              :class="{
                'row-pending': item.materialBindingStatus === 'Pending',
                'row-selected': selectedBarcodes.includes(item.barcode),
              }"
            >
              <td class="checkbox-col">
                <input
                  type="checkbox"
                  class="row-checkbox"
                  :aria-label="`选择条码 ${item.barcode}`"
                  :checked="selectedBarcodes.includes(item.barcode)"
                  :disabled="!canDelete(item)"
                  :title="canDelete(item) ? '勾选以批量删除' : '机械手作业中禁止删除'"
                  @change="toggleSelectRow(item.barcode)"
                />
              </td>
              <td class="font-mono barcode-cell">{{ item.barcode }}</td>
              <td class="font-mono">{{ item.workOrderCode || '—' }}</td>
              <td>
                <div v-if="item.finishedMaterialCode" class="material-cell">
                  <span class="font-mono">{{ item.finishedMaterialCode }}</span>
                  <span v-if="item.finishedMaterialName" class="material-name">
                    {{ item.finishedMaterialName }}
                  </span>
                </div>
                <span v-else class="text-muted">未关联</span>
              </td>
              <td>{{ sourceText(item.source) }}</td>
              <td>
                <StatusTag
                  :tone="item.materialBindingStatus === 'Pending' ? 'warning' : 'success'"
                  :label="item.materialBindingStatus === 'Pending' ? '待关联' : '已关联'"
                />
              </td>
              <td>
                <StatusTag :tone="statusTone(item.status)" :label="statusText(item.status)" />
              </td>
              <td><WeightResultCell :label="item" /></td>
              <td class="font-mono">{{ weightDisplay(item.grossWeightKg) }}</td>
              <td class="font-mono">{{ weightDisplay(item.netWeightKg) }}</td>
              <td class="font-mono">{{ weightDisplay(item.weightKg) }}</td>
              <td class="remark-cell">{{ item.remark || '—' }}</td>
              <td class="font-mono time-cell">{{ formatTime(item.updatedAt) }}</td>
              <td class="actions-col">
                <div class="row-actions">
                  <IndustrialButton
                    v-if="item.materialBindingStatus === 'Pending' && canEdit(item)"
                    variant="primary"
                    size="dense"
                    :disabled="!bindGate.allowed"
                    @click="openBindModal(item)"
                  >
                    关联物料
                  </IndustrialButton>
                  <IndustrialButton
                    variant="default"
                    size="dense"
                    :disabled="!updateGate.allowed || !canEdit(item)"
                    @click="openEditModal(item)"
                  >
                    编辑
                  </IndustrialButton>
                  <IndustrialButton
                    variant="danger-outline"
                    size="dense"
                    :disabled="!removeGate.allowed || !canDelete(item)"
                    @click="openRemoveModal(item)"
                  >
                    删除
                  </IndustrialButton>
                </div>
              </td>
            </tr>
            <tr v-if="!loading && pageData.items.length === 0">
              <td colspan="14" class="empty-state">暂无匹配的条码标签记录</td>
            </tr>
          </tbody>
        </table>
      </div>

      <footer class="pager">
        <IndustrialPagination
          :page="currentPage"
          :page-size="pageSize"
          :total="pageData.total"
          :loading="loading"
          layout="full"
          @update:page="(p) => (currentPage = p)"
          @update:page-size="
            (s) => {
              pageSize = s
              currentPage = 1
            }
          "
        />
      </footer>
    </section>

    <!-- 新增标签弹窗 -->
    <div
      v-if="createModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      @click.self="createModalOpen = false"
    >
      <div class="modal-card">
        <header class="modal-header">
          <h2>新增条码标签</h2>
          <button class="modal-close" aria-label="关闭" @click="createModalOpen = false">×</button>
        </header>
        <div class="modal-body">
          <p v-if="createError" class="inline-alert error-alert" role="alert">{{ createError }}</p>
          <div class="form-grid">
            <label class="form-field">
              <span>条码号 *</span>
              <input
                v-model="createForm.barcode"
                type="text"
                class="form-input"
                placeholder="扫描或输入唯一条码"
              />
            </label>
            <label class="form-field">
              <span>生产单号</span>
              <input
                v-model="createForm.workOrderCode"
                type="text"
                class="form-input"
                placeholder="如 WO-20261126-01"
              />
            </label>
            <label class="form-field">
              <span>成品物料编码</span>
              <input
                v-model="createForm.finishedMaterialCode"
                list="finished-material-options"
                type="text"
                class="form-input"
                placeholder="选择或输入成品物料编码"
              />
            </label>
            <label class="form-field">
              <span>标称毛重 (kg)</span>
              <input
                v-model.number="createForm.grossWeightKg"
                type="number"
                step="0.001"
                class="form-input"
              />
            </label>
            <label class="form-field">
              <span>标称净重 (kg)</span>
              <input v-model.number="createForm.netWeightKg" type="number" step="0.001" class="form-input" />
            </label>
            <label class="form-field">
              <span>实际重量 (kg)</span>
              <input
                v-model.number="createForm.measuredWeightKg"
                type="number"
                step="0.001"
                class="form-input"
              />
            </label>
            <label class="form-field form-field--full">
              <span>备注</span>
              <input v-model="createForm.remark" type="text" class="form-input" placeholder="可选备注" />
            </label>
          </div>
        </div>
        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" @click="createModalOpen = false"
            >取消</IndustrialButton
          >
          <IndustrialButton variant="primary" size="compact" :loading="submitting" @click="submitCreate">
            确认新增
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 编辑标签弹窗 -->
    <div
      v-if="editModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      @click.self="editModalOpen = false"
    >
      <div class="modal-card">
        <header class="modal-header">
          <h2>编辑标签 · {{ editTarget?.barcode }}</h2>
          <button class="modal-close" aria-label="关闭" @click="editModalOpen = false">×</button>
        </header>
        <div class="modal-body">
          <p v-if="editError" class="inline-alert error-alert" role="alert">{{ editError }}</p>
          <div class="form-grid">
            <label class="form-field">
              <span>生产单号</span>
              <input v-model="editForm.workOrderCode" type="text" class="form-input" />
            </label>
            <label class="form-field">
              <span>成品物料编码</span>
              <input
                v-model="editForm.finishedMaterialCode"
                list="finished-material-options"
                type="text"
                class="form-input"
              />
            </label>
            <label class="form-field">
              <span>标称毛重 (kg)</span>
              <input v-model.number="editForm.grossWeightKg" type="number" step="0.001" class="form-input" />
            </label>
            <label class="form-field">
              <span>标称净重 (kg)</span>
              <input v-model.number="editForm.netWeightKg" type="number" step="0.001" class="form-input" />
            </label>
            <label class="form-field">
              <span>实际重量 (kg)</span>
              <input
                v-model.number="editForm.measuredWeightKg"
                type="number"
                step="0.001"
                class="form-input"
              />
            </label>
            <label class="form-field form-field--full">
              <span>备注</span>
              <input v-model="editForm.remark" type="text" class="form-input" />
            </label>
          </div>
        </div>
        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" @click="editModalOpen = false"
            >取消</IndustrialButton
          >
          <IndustrialButton variant="primary" size="compact" :loading="submitting" @click="submitEdit">
            保存修改
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 快捷关联物料弹窗 -->
    <div
      v-if="bindModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      @click.self="bindModalOpen = false"
    >
      <div class="modal-card modal-card--sm">
        <header class="modal-header">
          <div class="modal-title-wrap">
            <h2>关联成品物料</h2>
            <span class="modal-subtitle font-mono">{{ bindTarget?.barcode }}</span>
          </div>
          <button class="modal-close" aria-label="关闭" @click="bindModalOpen = false">×</button>
        </header>
        <div class="modal-body">
          <p v-if="bindError" class="inline-alert error-alert" role="alert">{{ bindError }}</p>

          <div class="bind-context-card">
            <div class="bind-context-item">
              <span class="bind-context-label">条码号</span>
              <span class="bind-context-value font-mono">{{ bindTarget?.barcode }}</span>
            </div>
            <div class="bind-context-item">
              <span class="bind-context-label">来源 / 状态</span>
              <span class="bind-context-value"
                >{{ sourceText(bindTarget?.source) }} · {{ statusText(bindTarget?.status) }}</span
              >
            </div>
            <div class="bind-context-item">
              <span class="bind-context-label">生产单号</span>
              <span class="bind-context-value font-mono">{{
                bindTarget?.workOrderCode || '未绑定生产单'
              }}</span>
            </div>
            <div class="bind-context-item">
              <span class="bind-context-label">标称 / 实际重量</span>
              <span class="bind-context-value font-mono"
                >{{ weightDisplay(bindTarget?.grossWeightKg) }} /
                {{ weightDisplay(bindTarget?.weightKg) }}</span
              >
            </div>
          </div>

          <label class="form-field">
            <span>选择成品物料 *</span>
            <select v-model="bindMaterialCode" class="form-select bind-select">
              <option value="">-- 请从物料主数据选择成品物料 --</option>
              <option v-for="m in finishedMaterials" :key="m.id" :value="m.code">
                {{ m.code }} - {{ m.name }} {{ m.spec ? `(${m.spec})` : '' }}
              </option>
            </select>
          </label>

          <label class="form-field">
            <span>或直接输入物料编码</span>
            <input
              v-model="bindMaterialCode"
              list="finished-material-options"
              type="text"
              class="form-input"
              placeholder="输入成品物料编码（如 MAT-FG-001）"
              @keyup.enter="submitBind"
            />
          </label>

          <div v-if="selectedBindMaterial" class="selected-material-card">
            <div class="selected-material-head">
              <span class="selected-badge">已匹配物料</span>
              <strong class="selected-material-name">{{ selectedBindMaterial.name }}</strong>
            </div>
            <div class="selected-material-details">
              <span v-if="selectedBindMaterial.spec">规格：{{ selectedBindMaterial.spec }}</span>
              <span v-if="selectedBindMaterial.dimensionsMm">
                尺寸：{{ selectedBindMaterial.dimensionsMm.length }}×{{
                  selectedBindMaterial.dimensionsMm.width
                }}×{{ selectedBindMaterial.dimensionsMm.height }} mm
              </span>
              <span v-if="selectedBindMaterial.tareWeightKg"
                >皮重：{{ selectedBindMaterial.tareWeightKg }} kg</span
              >
            </div>
          </div>

          <div v-if="resolvedBomLoading" class="bom-resolve-card">正在反查装箱 BOM 与码垛配方…</div>
          <div v-else-if="resolvedBomPreview" class="bom-resolve-card bom-resolve-card--ok">
            <div class="bom-resolve-head">
              <strong
                >命中装箱 BOM：<span class="font-mono">{{ resolvedBomPreview.bomCode }}</span></strong
              >
              <button
                type="button"
                class="bom-jump-btn"
                @click="
                  () => {
                    bindModalOpen = false
                    void router.push('/boms')
                  }
                "
              >
                前往 BOM 配置 →
              </button>
            </div>
            <div class="selected-material-details font-mono">
              <span
                >纸箱：{{ resolvedBomPreview.packagingMaterialCode }}（{{
                  resolvedBomPreview.packagingMaterialName
                }}）</span
              >
              <span>装箱数：{{ resolvedBomPreview.packQuantity }}</span>
              <span>标称毛重：{{ resolvedBomPreview.nominalGrossWeightKg ?? '未填' }} kg</span>
            </div>
          </div>
          <div
            v-else-if="resolvedBomMissing && bindMaterialCode.trim()"
            class="bom-resolve-card bom-resolve-card--warn"
          >
            <span>该成品尚未配置有效装箱 BOM，产线 S1/S2 将以非阻断方式旁路放行。</span>
            <button
              type="button"
              class="bom-jump-btn"
              @click="
                () => {
                  bindModalOpen = false
                  void router.push('/boms')
                }
              "
            >
              去配置 BOM →
            </button>
          </div>
        </div>
        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" @click="bindModalOpen = false"
            >取消</IndustrialButton
          >
          <IndustrialButton
            variant="primary"
            size="compact"
            :loading="submitting"
            :disabled="!bindMaterialCode.trim() || submitting"
            @click="submitBind"
          >
            确认关联
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 删除确认弹窗（统一支持单个/批量、软删除/物理删除） -->
    <div
      v-if="removeModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      @click.self="removeModalOpen = false"
    >
      <div class="modal-card modal-card--sm">
        <header class="modal-header">
          <div class="modal-title-wrap">
            <h2>{{ isBatchRemove ? `批量删除条码标签 (${removeTargets.length} 条)` : '删除条码标签' }}</h2>
            <span v-if="!isBatchRemove" class="modal-subtitle font-mono">{{
              removeTargets[0]?.barcode
            }}</span>
          </div>
          <button class="modal-close" aria-label="关闭" @click="removeModalOpen = false">×</button>
        </header>
        <div class="modal-body">
          <p v-if="removeError" class="inline-alert error-alert" role="alert">{{ removeError }}</p>

          <div v-if="isBatchRemove" class="batch-targets-preview">
            <span class="batch-targets-label">即将处理以下 {{ removeTargets.length }} 个条码：</span>
            <div class="batch-targets-chips">
              <span
                v-for="t in removeTargets.slice(0, 8)"
                :key="t.barcode"
                class="batch-target-chip font-mono"
              >
                {{ t.barcode }}
              </span>
              <span v-if="removeTargets.length > 8" class="batch-targets-more">
                等共 {{ removeTargets.length }} 条
              </span>
            </div>
          </div>

          <div class="delete-mode-selector">
            <span class="selector-label">选择删除方式：</span>
            <div class="delete-radio-group">
              <label class="delete-radio-option" :class="{ active: removeMode === 'soft' }">
                <input v-model="removeMode" type="radio" value="soft" />
                <div class="radio-content">
                  <strong class="radio-title">软删除（置为已作废，默认推荐）</strong>
                  <span class="radio-desc"
                    >将条码标记为「已作废」，保留数据库流转主数据与物料关联事实，遵循一物一码不可再次上机，用于追溯审计。</span
                  >
                </div>
              </label>

              <label class="delete-radio-option danger-option" :class="{ active: removeMode === 'physical' }">
                <input v-model="removeMode" type="radio" value="physical" />
                <div class="radio-content">
                  <strong class="radio-title text-danger">物理删除（彻底抹除）</strong>
                  <span class="radio-desc"
                    >从数据库彻底删除该条码标签记录，彻底释放一物一码占用（可用于误扫录入、测试数据清理或允许后续重新录入同一条码）。</span
                  >
                </div>
              </label>
            </div>
          </div>

          <div v-if="removeMode === 'physical'" class="danger-banner" role="alert">
            <strong>高危操作警告：</strong> 物理删除将从数据库完全抹除该条码记录，此操作不可逆！
          </div>

          <label class="form-field">
            <span>{{ removeMode === 'physical' ? '删除原因' : '作废原因' }}</span>
            <input
              v-model="removeReason"
              type="text"
              class="form-input"
              :placeholder="
                removeMode === 'physical' ? '如：测试数据清理 / 误录入纠正' : '如：标签破损 / 生产单取消'
              "
              @keyup.enter="submitRemove"
            />
          </label>
        </div>
        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" @click="removeModalOpen = false"
            >取消</IndustrialButton
          >
          <IndustrialButton
            :variant="removeMode === 'physical' ? 'danger' : 'default'"
            size="compact"
            :loading="submitting"
            @click="submitRemove"
          >
            {{
              removeMode === 'physical'
                ? isBatchRemove
                  ? `确认彻底物理删除 (${removeTargets.length} 条)`
                  : '确认彻底物理删除'
                : isBatchRemove
                  ? `确认批量软删除 (${removeTargets.length} 条)`
                  : '确认软删除（作废）'
            }}
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- MES 生产单条码查询与同步弹窗 -->
    <div
      v-if="mesModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      @click.self="mesModalOpen = false"
    >
      <div class="modal-card">
        <header class="modal-header">
          <h2>从 MES 查询生产单条码标签</h2>
          <button class="modal-close" aria-label="关闭" @click="mesModalOpen = false">×</button>
        </header>
        <div class="modal-body">
          <div class="mes-query-bar">
            <input
              v-model="mesWorkOrderCode"
              type="text"
              class="form-input"
              placeholder="输入生产单号（如 WO-20261126-01）"
              @keyup.enter="queryMesWorkOrder"
            />
            <IndustrialButton
              variant="primary"
              size="compact"
              :loading="mesLoading"
              @click="queryMesWorkOrder"
            >
              查询拉取
            </IndustrialButton>
          </div>
          <p v-if="mesError" class="inline-alert error-alert" role="alert">{{ mesError }}</p>
          <p v-if="mesPreviewMessage" class="inline-alert info-alert">{{ mesPreviewMessage }}</p>

          <div v-if="mesPreviewItems.length > 0" class="mes-preview-wrap">
            <table class="labels-table">
              <thead>
                <tr>
                  <th>条码号</th>
                  <th>生产单号</th>
                  <th>成品物料编码</th>
                  <th>标称毛重</th>
                  <th>标称净重</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="item in mesPreviewItems.slice(0, 50)" :key="item.barcode">
                  <td class="font-mono">{{ item.barcode }}</td>
                  <td class="font-mono">{{ item.workOrderCode || '—' }}</td>
                  <td class="font-mono">{{ item.finishedMaterialCode || '—' }}</td>
                  <td class="font-mono">{{ weightDisplay(item.grossWeightKg) }}</td>
                  <td class="font-mono">{{ weightDisplay(item.netWeightKg) }}</td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" @click="mesModalOpen = false"
            >取消</IndustrialButton
          >
          <IndustrialButton
            variant="primary"
            size="compact"
            :loading="submitting"
            :disabled="mesPreviewItems.length === 0 || submitting"
            @click="submitMesSync"
          >
            同步落库 ({{ mesPreviewItems.length }})
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 通用 Excel 批量导入弹窗 -->
    <ExcelImportModal
      :open="importModalOpen"
      title="批量导入条码标签 (Excel / CSV)"
      template-file-name="条码标签导入模板"
      sheet-name="条码标签"
      :columns="labelExcelColumns"
      :submitting="submitting"
      :error-message="importError"
      :preview-evaluator="evaluateExcelPreview"
      @close="importModalOpen = false"
      @confirm="submitExcelImport"
    />

    <datalist id="finished-material-options">
      <option v-for="m in finishedMaterials" :key="m.id" :value="m.code">{{ m.code }} - {{ m.name }}</option>
    </datalist>
  </div>
</template>

<style scoped>
.labels-page {
  box-sizing: border-box;
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.page-head {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 16px;
  flex-wrap: wrap;
}

.page-sub {
  margin: 4px 0 0;
  font-size: 13px;
  color: var(--text-muted);
}

.page-actions {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.action-group {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.actions-divider {
  width: 1px;
  height: 22px;
  background: var(--dps-border-strong, #cfc4b0);
}

.pending-warning-banner {
  padding: 10px 14px;
  border-radius: 6px;
  background: var(--status-warning-bg, #fff7e6);
  border: 1px solid var(--status-warning-border, #ffd591);
  color: var(--status-warning-fg, #ad6800);
}

.summary-cards {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(170px, 1fr));
  gap: 12px;
}

.summary-card {
  padding: 12px 16px;
  border-radius: 8px;
  border: 1px solid var(--border-color);
  background: var(--surface-card);
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.summary-card.card-warn {
  border-color: var(--status-warning-border, #ffd591);
}

.card-label {
  font-size: 12px;
  color: var(--text-muted);
}

.card-value {
  font-size: 22px;
  font-weight: 700;
}

.mes-status {
  display: flex;
  align-items: center;
  gap: 8px;
}

.status-indicator {
  width: 8px;
  height: 8px;
  border-radius: 50%;
}

.indicator-online {
  background: #16a34a;
}

.indicator-offline {
  background: #9ca3af;
}

.table-card {
  flex: 1;
  min-height: 280px;
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.flex-between {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.head-left {
  display: flex;
  align-items: center;
  gap: 10px;
}

.head-title {
  font-weight: 600;
}

.badge-total {
  font-size: 12px;
  color: var(--text-muted);
}

.filter-toolbar {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
  align-items: center;
}

.form-input,
.form-select {
  height: 36px;
  padding: 0 10px;
  border: 1px solid var(--border-color);
  border-radius: 6px;
  background: var(--surface-input, var(--surface-card));
  color: inherit;
  font-size: 13px;
}

.search-input {
  min-width: 220px;
}

.table-container {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.labels-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 13px;
}

.labels-table th,
.labels-table td {
  padding: 10px 12px;
  border-bottom: 1px solid var(--border-color);
  text-align: left;
  white-space: nowrap;
}

.labels-table thead th {
  position: sticky;
  top: 0;
  z-index: 2;
  background: var(--dps-surface-2, #f7f4ed);
}

.row-pending {
  background: rgb(255 193 7 / 5%);
}

.material-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.material-name {
  font-size: 12px;
  color: var(--text-muted);
}

.remark-cell {
  max-width: 160px;
  overflow: hidden;
  text-overflow: ellipsis;
}

.actions-col {
  text-align: right;
  width: 1%;
}

.row-actions {
  display: flex;
  justify-content: flex-end;
  align-items: center;
  gap: 6px;
}

.empty-state {
  text-align: center;
  padding: 28px;
  color: var(--text-muted);
}

.pager {
  flex-shrink: 0;
  padding: 12px 16px;
  border-top: 1px solid var(--border-color);
}

/* ==========================================================================
   工业模态浮层系统 (Modal System - 严格符合 DESIGN.md)
   ========================================================================== */
.modal-backdrop {
  position: fixed;
  inset: 0;
  z-index: 1000;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgb(20 17 13 / 48%);
  backdrop-filter: blur(2px);
  padding: 16px;
  box-sizing: border-box;
}

.modal-card {
  width: min(640px, 92vw);
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--dps-border-strong, #cfc4b0);
  border-radius: var(--dps-radius, 8px);
  box-shadow: var(--dps-shadow, 0 10px 25px -5px rgb(0 0 0 / 25%));
  display: flex;
  flex-direction: column;
  max-height: min(85vh, calc(100vh - 48px));
  overflow: hidden;
  box-sizing: border-box;
  min-width: 0;
}

.modal-card--sm {
  width: min(500px, 92vw);
}

.modal-header {
  padding: 12px 18px;
  background: var(--dps-surface-2, #f3efe6);
  border-bottom: 1px solid var(--dps-border, #dfd7c8);
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.modal-title-wrap {
  display: flex;
  align-items: baseline;
  gap: 10px;
  flex-wrap: wrap;
}

.modal-header h2 {
  margin: 0;
  font-size: 15px;
  font-weight: 700;
  color: var(--dps-text, #26221c);
}

.modal-subtitle {
  font-size: 13px;
  color: var(--dps-primary, #b8860b);
  font-weight: 600;
}

.modal-close {
  background: transparent;
  border: none;
  font-size: 20px;
  line-height: 1;
  color: var(--text-muted, #7c7467);
  cursor: pointer;
  padding: 4px 8px;
  border-radius: 4px;
}

.modal-close:hover {
  background: var(--dps-surface-3, #e9e3d5);
  color: var(--dps-text, #26221c);
}

.modal-body {
  padding: 16px 18px;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.modal-footer {
  padding: 12px 18px;
  background: var(--dps-surface-2, #f3efe6);
  border-top: 1px solid var(--dps-border, #dfd7c8);
  display: flex;
  justify-content: flex-end;
  gap: 10px;
}

/* 关联成品物料上下文卡片与选中详情 */
.bind-context-card {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 8px 12px;
  padding: 10px 14px;
  border-radius: 6px;
  background: var(--dps-surface-2, #f3efe6);
  border: 1px solid var(--dps-border, #dfd7c8);
}

.bind-context-item {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.bind-context-label {
  font-size: 11.5px;
  color: var(--text-muted, #7c7467);
}

.bind-context-value {
  font-size: 13px;
  font-weight: 600;
  color: var(--dps-text, #26221c);
}

.bind-select {
  width: 100%;
}

.selected-material-card {
  padding: 10px 14px;
  border-radius: 6px;
  background: var(--dps-surface-3, #e9e3d5);
  border: 1px solid var(--dps-border-strong, #cfc4b0);
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.selected-material-head {
  display: flex;
  align-items: center;
  gap: 8px;
}

.selected-badge {
  font-size: 11px;
  padding: 1px 6px;
  border-radius: 4px;
  background: var(--dps-primary, #b8860b);
  color: #fff;
  font-weight: 600;
}

.selected-material-name {
  font-size: 13px;
  color: var(--dps-text, #26221c);
}

.selected-material-details {
  display: flex;
  gap: 12px;
  font-size: 12px;
  color: var(--text-muted, #7c7467);
  flex-wrap: wrap;
}

.form-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
}

.form-field {
  display: flex;
  flex-direction: column;
  gap: 6px;
  font-size: 13px;
  min-width: 0;
}

.form-field--full {
  grid-column: 1 / -1;
}

.mes-query-bar {
  display: flex;
  gap: 8px;
  margin-bottom: 12px;
}

.mes-query-bar .form-input {
  flex: 1;
}

.mes-preview-wrap {
  max-height: 280px;
  overflow: auto;
  border: 1px solid var(--border-color);
  border-radius: 6px;
}

.confirm-desc {
  margin: 0 0 12px;
  font-size: 13px;
  color: var(--text-muted);
}

.info-alert {
  padding: 8px 12px;
  border-radius: 6px;
  background: var(--status-info-bg, #e6f4ff);
  color: var(--status-info-fg, #0958d9);
}

.delete-mode-selector {
  margin-bottom: 12px;
}

.selector-label {
  display: block;
  font-size: 13px;
  font-weight: 600;
  color: var(--text-color);
  margin-bottom: 8px;
}

.delete-radio-group {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.delete-radio-option {
  display: flex;
  align-items: flex-start;
  gap: 10px;
  padding: 10px 12px;
  border: 1px solid var(--border-color);
  border-radius: 6px;
  cursor: pointer;
  transition: all 0.2s ease;
  background: var(--bg-surface, #fff);
}

.delete-radio-option:hover {
  border-color: var(--color-primary, #1890ff);
}

.delete-radio-option.active {
  border-color: var(--color-primary, #1890ff);
  background: rgb(24 144 255 / 4%);
}

.delete-radio-option.danger-option.active {
  border-color: #ff4d4f;
  background: rgb(255 77 79 / 4%);
}

.delete-radio-option input[type='radio'] {
  margin-top: 3px;
}

.radio-content {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.radio-title {
  font-size: 13px;
  font-weight: 600;
  color: var(--text-color);
}

.radio-desc {
  font-size: 12px;
  color: var(--text-muted, #8c8c8c);
  line-height: 1.4;
}

.text-danger {
  color: #ff4d4f !important;
}

.danger-banner {
  margin-top: 10px;
  padding: 8px 12px;
  border-radius: 6px;
  background: #fff2f0;
  border: 1px solid #ffccc7;
  color: #cf1322;
  font-size: 12px;
  line-height: 1.5;
}

/* 表格多选与批量删除控制区 */
.selection-bar {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  padding: 2px 8px;
  border-radius: 6px;
  background: color-mix(in srgb, var(--dps-primary, #b8860b) 8%, var(--dps-surface-2, #f3efe6));
  border: 1px solid color-mix(in srgb, var(--dps-primary, #b8860b) 30%, var(--dps-border, #dfd7c8));
}

.selection-count {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-text, #26221c);
}

.selection-clear-btn {
  background: transparent;
  border: none;
  font-size: 12px;
  color: var(--text-muted, #7c7467);
  cursor: pointer;
  padding: 2px 4px;
}

.selection-clear-btn:hover {
  color: var(--dps-text, #26221c);
  text-decoration: underline;
}

.checkbox-col {
  width: 38px;
  text-align: center !important;
  padding: 8px 6px !important;
}

.row-checkbox {
  width: 15px;
  height: 15px;
  cursor: pointer;
  accent-color: var(--dps-primary, #b8860b);
  vertical-align: middle;
}

.row-checkbox:disabled {
  cursor: not-allowed;
  opacity: 0.4;
}

.row-selected {
  background: color-mix(in srgb, var(--dps-primary, #b8860b) 6%, transparent);
}

.batch-targets-preview {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 10px 12px;
  border-radius: 6px;
  background: var(--dps-surface-2, #f3efe6);
  border: 1px solid var(--dps-border, #dfd7c8);
}

.batch-targets-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--text-muted, #7c7467);
}

.batch-targets-chips {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  align-items: center;
}

.batch-target-chip {
  font-size: 11.5px;
  padding: 2px 7px;
  border-radius: 4px;
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--dps-border-strong, #cfc4b0);
  color: var(--dps-text, #26221c);
}

.batch-targets-more {
  font-size: 12px;
  color: var(--text-muted, #7c7467);
}

.bom-resolve-card {
  padding: 10px 12px;
  border-radius: 6px;
  font-size: 12px;
  display: flex;
  flex-direction: column;
  gap: 6px;
  border: 1px solid var(--dps-border, #dfd7c8);
  background: var(--dps-surface-2, #f3efe6);
}

.bom-resolve-card--ok {
  border-color: #86efac;
  background: #f0fdf4;
}

.bom-resolve-card--warn {
  border-color: #fcd34d;
  background: #fffbeb;
  flex-direction: row;
  align-items: center;
  justify-content: space-between;
}

.bom-resolve-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.bom-jump-btn {
  border: none;
  background: none;
  color: var(--dps-accent, #b45309);
  cursor: pointer;
  font-size: 12px;
  text-decoration: underline;
  padding: 0;
}
</style>
