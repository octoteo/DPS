<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { computed, onMounted, ref, watch } from 'vue'
import { router } from '@/router'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { useToast } from '@/app/use-toast'
import ExcelImportModal, { type ImportPreviewItem } from '@/components/ExcelImportModal.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type {
  BomDetailResponse,
  BomHeaderPageResponse,
  BomHeaderResponse,
  BomImportConflictStrategy,
  BomImportItemPayload,
  BomItemResponse,
  UnboundFinishedMaterialPageResponse,
} from '@/contracts/bom'
import type { CommandRequest, CommandStatus } from '@/contracts/commands'
import type { Material } from '@/contracts/domain'
import type { CommandType } from '@/security/command-gates'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'
import { exportToExcel, type ExcelColumnDef } from '@/utils/excel-transfer'

type BomExcelRow = {
  bomCode: string | null
  packagingMaterialCode: string
  finishedMaterialCode: string
  packQuantity: number
  nominalGrossWeightKg: number | null
  nominalNetWeightKg: number | null
  isEnabled: string | boolean | null
  notes: string | null
}

const bomExcelColumns: ExcelColumnDef<BomExcelRow>[] = [
  {
    key: 'bomCode',
    header: 'BOM 编码',
    aliases: ['方案编码', 'BOM编码', 'bomCode'],
    type: 'string',
    example: 'BOM-PKG-540-20',
    width: 22,
  },
  {
    key: 'packagingMaterialCode',
    header: '包装物料编码',
    aliases: ['包装编码', '包装物料编码', '纸箱编码', 'packagingCode', 'packagingMaterialCode'],
    required: true,
    type: 'string',
    example: 'PKG-540-360',
    width: 20,
  },
  {
    key: 'finishedMaterialCode',
    header: '成品物料编码',
    aliases: ['成品编码', '物料编码', '产品编码', 'finishedCode', 'finishedMaterialCode'],
    required: true,
    type: 'string',
    example: 'FG-001',
    width: 20,
  },
  {
    key: 'packQuantity',
    header: '装箱数量',
    aliases: ['装箱数', '数量', 'qty', 'packQuantity'],
    required: true,
    type: 'number',
    example: 20,
    width: 12,
  },
  {
    key: 'nominalGrossWeightKg',
    header: '单箱标称毛重(kg)',
    aliases: ['标称毛重', '单箱毛重', '毛重', 'grossWeightKg', 'nominalGrossWeightKg'],
    type: 'number',
    example: 12.5,
    width: 18,
  },
  {
    key: 'nominalNetWeightKg',
    header: '单箱标称净重(kg)',
    aliases: ['标称净重', '单箱净重', '净重', 'netWeightKg', 'nominalNetWeightKg'],
    type: 'number',
    example: 11.3,
    width: 18,
  },
  {
    key: 'isEnabled',
    header: '启用状态',
    aliases: ['启用', '状态', 'enabled', 'isEnabled'],
    type: 'string',
    example: '启用',
    width: 12,
  },
  {
    key: 'notes',
    header: '备注',
    aliases: ['说明', 'note', 'notes'],
    type: 'string',
    example: '标准装箱规格',
    width: 22,
  },
]

const services = useServices()
const runtime = useRuntimeStore()
const toast = useToast()

// 权限与命令门禁
const createHeaderGate = useCommandGate('Bom.CreateHeader')
const updateHeaderGate = useCommandGate('Bom.UpdateHeader')
const deleteHeaderGate = useCommandGate('Bom.DeleteHeader')
const batchDeleteHeadersGate = useCommandGate('Bom.BatchDeleteHeaders')
const addItemGate = useCommandGate('Bom.AddItem')
const updateItemGate = useCommandGate('Bom.UpdateItem')
const removeItemGate = useCommandGate('Bom.RemoveItem')
const batchRemoveItemsGate = useCommandGate('Bom.BatchRemoveItems')
const batchImportGate = useCommandGate('Bom.BatchImport')

// 左侧列表状态
const loading = ref(false)
const detailLoading = ref(false)
const submitting = ref(false)
const exporting = ref(false)
const error = ref<string | null>(null)
const keyword = ref('')
const enabledFilter = ref<'ALL' | 'true' | 'false'>('ALL')
const recipeFilter = ref<'ALL' | 'true' | 'false'>('ALL')
const currentPage = ref(1)
const pageSize = ref(20)

const headerPage = ref<BomHeaderPageResponse>({
  items: [],
  page: 1,
  pageSize: 20,
  total: 0,
  kpi: {
    totalHeaderCount: 0,
    enabledHeaderCount: 0,
    boundFinishedMaterialCount: 0,
    unboundFinishedMaterialCount: 0,
    recipeCoverageCount: 0,
  },
})

const selectedBomId = ref<string | null>(null)
const selectedDetail = ref<BomDetailResponse | null>(null)
const selectedHeaderIds = ref<string[]>([])

// 右侧明细筛选项与多选
const detailSearch = ref('')
const onlyEnabledItems = ref(false)
const selectedItemIds = ref<string[]>([])

// 基础物料缓存（供新建头与加明细选用，及 Excel 预检）
const allMaterials = ref<Material[]>([])

// 新建/编辑 BOM 头弹窗
const headerModalOpen = ref(false)
const editingHeader = ref<BomHeaderResponse | null>(null)
const headerPkgId = ref('')
const headerBomCode = ref('')
const headerPackQuantity = ref(1)
const headerNominalGross = ref<string>('')
const headerNominalNet = ref<string>('')
const headerIsEnabled = ref(true)
const headerNotes = ref('')
const headerFormError = ref<string | null>(null)

// 添加/编辑 BOM 明细弹窗
const itemModalOpen = ref(false)
const editingItem = ref<BomItemResponse | null>(null)
const itemFinishedId = ref('')
const itemIsEnabled = ref(true)
const itemNotes = ref('')
const itemReassignConflict = ref(false)
const itemFormError = ref<string | null>(null)

// 统一删除确认弹窗（支持头部/明细、单条/批量、软停用/彻底物理删除）
const removeModalOpen = ref(false)
const removeScope = ref<'header' | 'item'>('item')
const removeTargets = ref<
  Array<{
    id: string
    code: string
    name: string
    version: number
    enabled: boolean
    enabledItemCount?: number
  }>
>([])
const removePhysical = ref(false)
const removeReason = ref('')
const removeError = ref<string | null>(null)

// Excel 导入弹窗
const importModalOpen = ref(false)
const importStrategy = ref<BomImportConflictStrategy>('Fail')
const importError = ref<string | null>(null)

// 未挂接成品物料弹窗
const unboundModalOpen = ref(false)
const unboundLoading = ref(false)
const unboundKeyword = ref('')
const unboundPage = ref(1)
const unboundData = ref<UnboundFinishedMaterialPageResponse>({
  items: [],
  page: 1,
  pageSize: 20,
  total: 0,
})

const packagingMaterials = computed(() => allMaterials.value.filter((m) => m.kind === 'Packaging'))

const finishedMaterials = computed(() => allMaterials.value.filter((m) => m.kind === 'FinishedGoods'))

const availablePackagingForCreate = computed(() => packagingMaterials.value)

const selectedPkgForCreate = computed(
  () => packagingMaterials.value.find((m) => m.id === headerPkgId.value) ?? null,
)

const selectedFinishedForItem = computed(() => {
  if (editingItem.value) {
    return finishedMaterials.value.find((m) => m.id === editingItem.value?.finishedMaterialId) ?? null
  }
  return finishedMaterials.value.find((m) => m.id === itemFinishedId.value) ?? null
})

const filteredDetailItems = computed(() => {
  if (!selectedDetail.value) return []
  const q = detailSearch.value.trim().toLowerCase()
  return selectedDetail.value.items.filter((item) => {
    if (onlyEnabledItems.value && !item.isEnabled) return false
    if (!q) return true
    return (
      item.finishedMaterialCode.toLowerCase().includes(q) ||
      item.finishedMaterialName.toLowerCase().includes(q) ||
      (item.finishedMaterialSpec?.toLowerCase().includes(q) ?? false)
    )
  })
})

const allHeadersChecked = computed(() => {
  if (headerPage.value.items.length === 0) return false
  return headerPage.value.items.every((h) => selectedHeaderIds.value.includes(h.bomId))
})

const allDetailItemsChecked = computed(() => {
  if (filteredDetailItems.value.length === 0) return false
  return filteredDetailItems.value.every((i) => selectedItemIds.value.includes(i.itemId))
})

const materialByCode = computed(() => {
  const map = new Map<string, Material>()
  for (const m of allMaterials.value) {
    map.set(m.code.toUpperCase(), m)
  }
  return map
})

let listGeneration = 0
let detailGeneration = 0

async function loadMaterials(): Promise<void> {
  try {
    const res = await services.query.materials({ page: 1, pageSize: 200 })
    allMaterials.value = res.items
  } catch {
    // 静默忽略缓存刷新错误
  }
}

async function loadHeaders(preserveSelection = true): Promise<void> {
  const gen = ++listGeneration
  loading.value = true
  error.value = null
  try {
    const res = await services.query.boms({
      page: currentPage.value,
      pageSize: pageSize.value,
      keyword: keyword.value.trim() || undefined,
      isEnabled: enabledFilter.value === 'ALL' ? undefined : enabledFilter.value === 'true',
      hasRecipe: recipeFilter.value === 'ALL' ? undefined : recipeFilter.value === 'true',
    })
    if (gen !== listGeneration) return
    headerPage.value = res
    const visibleIds = new Set(res.items.map((h) => h.bomId))
    selectedHeaderIds.value = selectedHeaderIds.value.filter((id) => visibleIds.has(id))

    if (preserveSelection && selectedBomId.value && visibleIds.has(selectedBomId.value)) {
      await loadDetail(selectedBomId.value)
    } else if (res.items.length > 0) {
      const firstId = res.items[0]?.bomId ?? null
      selectedBomId.value = firstId
      if (firstId) {
        await loadDetail(firstId)
      }
    } else {
      selectedBomId.value = null
      selectedDetail.value = null
      selectedItemIds.value = []
    }
  } catch (err) {
    if (gen !== listGeneration) return
    error.value = err instanceof ApplicationError ? err.problem.detail : '加载物料清单失败，请稍后重试'
  } finally {
    if (gen === listGeneration) loading.value = false
  }
}

async function loadDetail(bomId: string): Promise<void> {
  const gen = ++detailGeneration
  detailLoading.value = true
  try {
    const res = await services.query.bomDetail(bomId)
    if (gen !== detailGeneration) return
    selectedDetail.value = res
    const validItemIds = new Set(res.items.map((i) => i.itemId))
    selectedItemIds.value = selectedItemIds.value.filter((id) => validItemIds.has(id))
  } catch (err) {
    if (gen !== detailGeneration) return
    if (err instanceof ApplicationError && err.problem.status === 404) {
      selectedDetail.value = null
      selectedBomId.value = null
    } else {
      error.value = err instanceof ApplicationError ? err.problem.detail : '加载 BOM 详情失败'
    }
  } finally {
    if (gen === detailGeneration) detailLoading.value = false
  }
}

async function selectHeader(header: BomHeaderResponse): Promise<void> {
  selectedBomId.value = header.bomId
  selectedItemIds.value = []
  await loadDetail(header.bomId)
}

function toggleAllHeaders(event: Event): void {
  const checked = (event.target as HTMLInputElement).checked
  selectedHeaderIds.value = checked ? headerPage.value.items.map((h) => h.bomId) : []
}

function toggleHeaderCheck(bomId: string): void {
  if (selectedHeaderIds.value.includes(bomId)) {
    selectedHeaderIds.value = selectedHeaderIds.value.filter((id) => id !== bomId)
  } else {
    selectedHeaderIds.value = [...selectedHeaderIds.value, bomId]
  }
}

function toggleAllItems(event: Event): void {
  const checked = (event.target as HTMLInputElement).checked
  selectedItemIds.value = checked ? filteredDetailItems.value.map((i) => i.itemId) : []
}

function toggleItemCheck(itemId: string): void {
  if (selectedItemIds.value.includes(itemId)) {
    selectedItemIds.value = selectedItemIds.value.filter((id) => id !== itemId)
  } else {
    selectedItemIds.value = [...selectedItemIds.value, itemId]
  }
}

async function submitAndWait(
  commandType: CommandType,
  payload: unknown,
  expectedVersion?: number,
): Promise<CommandStatus> {
  const req: CommandRequest<unknown> = {
    commandId: createUuid(),
    payload,
    clientTimestamp: new Date().toISOString(),
    ...(expectedVersion !== undefined ? { expectedVersion } : {}),
  }
  const receipt = await services.commands.submit(commandType, req)
  for (let i = 0; i < 60; i += 1) {
    const status = await services.commands.get(receipt.commandId)
    if (status.state === 'Completed') return status
    if (status.state === 'Failed' || status.state === 'Rejected' || status.state === 'Unknown') {
      throw new ApplicationError({
        type: 'about:blank',
        title: '命令执行失败',
        status: 409,
        code: status.failureCode ?? 'CommandFailed',
        detail: status.failureDetail || '命令执行失败，请检查业务校验信息。',
        correlationId: status.correlationId,
      })
    }
    await new Promise((resolve) => window.setTimeout(resolve, 50))
  }
  throw new Error('命令响应超时，请稍后刷新查看最新结果。')
}

// ---- BOM 头部新建/编辑 ----
function suggestBomCodeForPackaging(pkgCode: string): string {
  const existingCodes = new Set(headerPage.value.items.map((h) => h.bomCode.toUpperCase()))
  const base = `BOM-${pkgCode}`
  if (!existingCodes.has(base.toUpperCase())) return base
  for (let i = 2; i <= 99; i++) {
    const candidate = `${base}-${String(i)}`
    if (!existingCodes.has(candidate.toUpperCase())) return candidate
  }
  return base
}

function openCreateHeaderModal(): void {
  void loadMaterials()
  editingHeader.value = null
  const firstPkg = availablePackagingForCreate.value[0]
  headerPkgId.value = firstPkg?.id ?? ''
  headerBomCode.value = firstPkg ? suggestBomCodeForPackaging(firstPkg.code) : ''
  headerPackQuantity.value = 1
  headerNominalGross.value = ''
  headerNominalNet.value = ''
  headerIsEnabled.value = selectedPkgForCreate.value?.status !== 'Inactive'
  headerNotes.value = ''
  headerFormError.value = null
  headerModalOpen.value = true
}

function openEditHeaderModal(header: BomHeaderResponse): void {
  editingHeader.value = header
  headerPkgId.value = header.packagingMaterialId
  headerBomCode.value = header.bomCode
  headerPackQuantity.value = header.packQuantity
  headerNominalGross.value = header.nominalGrossWeightKg !== null ? String(header.nominalGrossWeightKg) : ''
  headerNominalNet.value = header.nominalNetWeightKg !== null ? String(header.nominalNetWeightKg) : ''
  headerIsEnabled.value = header.isEnabled
  headerNotes.value = header.notes ?? ''
  headerFormError.value = null
  headerModalOpen.value = true
}

watch(headerPkgId, (newId) => {
  if (editingHeader.value) return
  const pkg = packagingMaterials.value.find((m) => m.id === newId)
  if (pkg) {
    headerBomCode.value = suggestBomCodeForPackaging(pkg.code)
    if (pkg.status === 'Inactive') {
      headerIsEnabled.value = false
    }
  }
})

function applyEstimatedGrossWeight(): void {
  const net = Number.parseFloat(headerNominalNet.value)
  if (!Number.isFinite(net) || net <= 0) {
    headerFormError.value = '请先填写有效的单箱标称净重（大于 0），再自动计算估算毛重'
    return
  }
  const tare = editingHeader.value?.tareWeightKg ?? selectedPkgForCreate.value?.tareWeightKg ?? 0
  headerNominalGross.value = (net + tare).toFixed(3).replace(/\.?0+$/, '')
  headerFormError.value = null
}

async function submitHeaderForm(): Promise<void> {
  headerFormError.value = null
  const packQty = Math.trunc(headerPackQuantity.value)
  if (!Number.isFinite(packQty) || packQty < 1) {
    headerFormError.value = '装箱数量必须为大于或等于 1 的整数'
    return
  }

  const gross = headerNominalGross.value.trim() ? Number(headerNominalGross.value.trim()) : null
  const net = headerNominalNet.value.trim() ? Number(headerNominalNet.value.trim()) : null
  if (gross !== null && (!Number.isFinite(gross) || gross <= 0)) {
    headerFormError.value = '单箱标称毛重若填写，必须大于 0'
    return
  }
  if (net !== null && (!Number.isFinite(net) || net <= 0)) {
    headerFormError.value = '单箱标称净重若填写，必须大于 0'
    return
  }
  if (gross !== null && net !== null && gross < net) {
    headerFormError.value = '单箱标称毛重不能小于单箱标称净重'
    return
  }

  submitting.value = true
  try {
    if (editingHeader.value) {
      await submitAndWait(
        'Bom.UpdateHeader',
        {
          bomId: editingHeader.value.bomId,
          bomCode: headerBomCode.value.trim() || null,
          packQuantity: packQty,
          nominalGrossWeightKg: gross,
          nominalNetWeightKg: net,
          isEnabled: headerIsEnabled.value,
          notes: headerNotes.value.trim() || null,
        },
        editingHeader.value.version,
      )
      toast.success('BOM 头部已更新')
    } else {
      if (!headerPkgId.value) {
        headerFormError.value = '请选择要建档的包装物料'
        submitting.value = false
        return
      }
      await submitAndWait('Bom.CreateHeader', {
        packagingMaterialId: headerPkgId.value,
        bomCode: headerBomCode.value.trim() || null,
        packQuantity: packQty,
        nominalGrossWeightKg: gross,
        nominalNetWeightKg: net,
        isEnabled: headerIsEnabled.value,
        notes: headerNotes.value.trim() || null,
      })
      toast.success('已创建 BOM 头部')
    }
    headerModalOpen.value = false
    await loadHeaders(true)
  } catch (err) {
    headerFormError.value = err instanceof ApplicationError ? err.problem.detail : '保存 BOM 头部失败'
  } finally {
    submitting.value = false
  }
}

// ---- BOM 明细新增/编辑 ----
function openAddItemModal(preselectFinishedId?: string): void {
  void loadMaterials()
  editingItem.value = null
  itemFinishedId.value = preselectFinishedId ?? ''
  const targetMat = preselectFinishedId
    ? finishedMaterials.value.find((m) => m.id === preselectFinishedId)
    : null
  const headerInactive = selectedDetail.value?.header.packagingMaterialStatus === 'Inactive'
  itemIsEnabled.value = !headerInactive && targetMat?.status !== 'Inactive'
  itemNotes.value = ''
  itemReassignConflict.value = false
  itemFormError.value = null
  itemModalOpen.value = true
}

function openEditItemModal(item: BomItemResponse): void {
  void loadMaterials()
  editingItem.value = item
  itemFinishedId.value = item.finishedMaterialId
  itemIsEnabled.value = item.isEnabled
  itemNotes.value = item.notes ?? ''
  itemReassignConflict.value = false
  itemFormError.value = null
  itemModalOpen.value = true
}

watch(itemFinishedId, (newId) => {
  if (editingItem.value || !newId) return
  const fg = finishedMaterials.value.find((m) => m.id === newId)
  if (fg?.status === 'Inactive') {
    itemIsEnabled.value = false
  }
})

async function submitItemForm(): Promise<void> {
  if (!selectedDetail.value) return
  itemFormError.value = null

  submitting.value = true
  try {
    if (editingItem.value) {
      await submitAndWait(
        'Bom.UpdateItem',
        {
          itemId: editingItem.value.itemId,
          isEnabled: itemIsEnabled.value,
          notes: itemNotes.value.trim() || null,
          reassignFromConflict: itemReassignConflict.value,
        },
        editingItem.value.version,
      )
      toast.success('BOM 成品明细已更新')
    } else {
      if (!itemFinishedId.value) {
        itemFormError.value = '请选择成品物料'
        submitting.value = false
        return
      }
      await submitAndWait('Bom.AddItem', {
        bomId: selectedDetail.value.header.bomId,
        finishedMaterialId: itemFinishedId.value,
        isEnabled: itemIsEnabled.value,
        notes: itemNotes.value.trim() || null,
        reassignFromConflict: itemReassignConflict.value,
      })
      toast.success('已添加成品物料至当前 BOM')
    }
    itemModalOpen.value = false
    await loadHeaders(true)
  } catch (err) {
    itemFormError.value = err instanceof ApplicationError ? err.problem.detail : '保存 BOM 明细失败'
  } finally {
    submitting.value = false
  }
}

// ---- 删除确认（单条/批量、头部/明细）----
function openRemoveHeaderModal(targets: BomHeaderResponse[]): void {
  removeScope.value = 'header'
  removeTargets.value = targets.map((h) => ({
    id: h.bomId,
    code: h.bomCode,
    name: `${h.packagingMaterialCode} · ${h.packagingMaterialName}`,
    version: h.version,
    enabled: h.isEnabled,
    enabledItemCount: h.enabledItemCount,
  }))
  const anyEnabled = targets.some((h) => h.isEnabled)
  removePhysical.value = !anyEnabled
  removeReason.value = ''
  removeError.value = null
  removeModalOpen.value = true
}

function openRemoveItemsModal(targets: BomItemResponse[]): void {
  removeScope.value = 'item'
  removeTargets.value = targets.map((i) => ({
    id: i.itemId,
    code: i.finishedMaterialCode,
    name: i.finishedMaterialName,
    version: i.version,
    enabled: i.isEnabled,
  }))
  const anyEnabled = targets.some((i) => i.isEnabled)
  removePhysical.value = !anyEnabled
  removeReason.value = ''
  removeError.value = null
  removeModalOpen.value = true
}

const headerPhysicalBlockedCount = computed(() =>
  removeScope.value === 'header'
    ? removeTargets.value.filter((t) => (t.enabledItemCount ?? 0) > 0).length
    : 0,
)

async function submitRemove(): Promise<void> {
  removeError.value = null
  if (removeTargets.value.length === 0) return

  if (removeScope.value === 'header' && removePhysical.value && headerPhysicalBlockedCount.value > 0) {
    removeError.value = `所选中有 ${String(headerPhysicalBlockedCount.value)} 个 BOM 头部仍包含启用中的成品明细，禁止直接物理删除；请先停用/移除明细或选用软停用。`
    return
  }

  submitting.value = true
  try {
    const firstTarget = removeTargets.value[0]
    if (!firstTarget) return
    if (removeScope.value === 'header') {
      if (removeTargets.value.length === 1) {
        await submitAndWait(
          'Bom.DeleteHeader',
          {
            bomId: firstTarget.id,
            physicalDelete: removePhysical.value,
            reason: removeReason.value.trim() || null,
          },
          firstTarget.version,
        )
      } else {
        await submitAndWait('Bom.BatchDeleteHeaders', {
          headers: removeTargets.value.map((t) => ({ bomId: t.id, expectedVersion: t.version })),
          physicalDelete: removePhysical.value,
          reason: removeReason.value.trim() || null,
        })
      }
      selectedHeaderIds.value = []
      toast.success(removePhysical.value ? '已彻底物理删除选中 BOM 头部' : '已软停用选中 BOM 头部')
    } else if (selectedDetail.value) {
      if (removeTargets.value.length === 1) {
        await submitAndWait(
          'Bom.RemoveItem',
          {
            itemId: firstTarget.id,
            physicalDelete: removePhysical.value,
            reason: removeReason.value.trim() || null,
          },
          firstTarget.version,
        )
      } else {
        await submitAndWait('Bom.BatchRemoveItems', {
          bomId: selectedDetail.value.header.bomId,
          items: removeTargets.value.map((t) => ({ itemId: t.id, expectedVersion: t.version })),
          physicalDelete: removePhysical.value,
          reason: removeReason.value.trim() || null,
        })
      }
      selectedItemIds.value = []
      toast.success(removePhysical.value ? '已彻底移除选中 BOM 明细' : '已软停用选中 BOM 明细')
    }
    removeModalOpen.value = false
    await loadHeaders(true)
  } catch (err) {
    removeError.value = err instanceof ApplicationError ? err.problem.detail : '执行删除/停用失败'
  } finally {
    submitting.value = false
  }
}

// ---- Excel 导入导出 ----
function parseEnabledCell(val: unknown): boolean {
  if (typeof val === 'boolean') return val
  if (val === null || val === undefined) return true
  if (typeof val !== 'string' && typeof val !== 'number') return true
  const text = String(val).trim().toLowerCase()
  if (!text) return true
  return !['false', '0', 'no', 'n', '停用', '禁用', '否'].includes(text)
}

function buildBomSchemeKey(row: BomExcelRow): string {
  const explicit = row.bomCode?.trim().toUpperCase()
  if (explicit) return `CODE:${explicit}`
  const pkg = row.packagingMaterialCode.trim().toUpperCase()
  const qty = Math.trunc(row.packQuantity)
  const gross = row.nominalGrossWeightKg ?? ''
  const net = row.nominalNetWeightKg ?? ''
  return `SPEC:${pkg}|${String(qty)}|${String(gross)}|${String(net)}`
}

function evaluateBomImport(rows: BomExcelRow[]): ImportPreviewItem<BomExcelRow>[] {
  const activeFinishedToScheme = new Map<string, string>()
  const duplicateActiveFinished = new Set<string>()

  for (const row of rows) {
    const fgCode = row.finishedMaterialCode.trim().toUpperCase()
    const pkgCode = row.packagingMaterialCode.trim().toUpperCase()
    const enabled = parseEnabledCell(row.isEnabled)
    if (!fgCode || !pkgCode || !enabled) continue
    const schemeKey = buildBomSchemeKey(row)
    const existingScheme = activeFinishedToScheme.get(fgCode)
    if (existingScheme && existingScheme !== schemeKey) {
      duplicateActiveFinished.add(fgCode)
    } else {
      activeFinishedToScheme.set(fgCode, schemeKey)
    }
  }

  return rows.map((row) => {
    const pkgCode = row.packagingMaterialCode.trim()
    const fgCode = row.finishedMaterialCode.trim()
    const pkgMat = materialByCode.value.get(pkgCode.toUpperCase())
    const fgMat = materialByCode.value.get(fgCode.toUpperCase())

    if (!pkgMat) {
      return { row, action: 'error', note: `包装物料「${pkgCode}」不存在于基础物料库` }
    }
    if (pkgMat.kind !== 'Packaging') {
      return { row, action: 'error', note: `物料「${pkgCode}」不是包装物料` }
    }
    if (!fgMat) {
      return { row, action: 'error', note: `成品物料「${fgCode}」不存在于基础物料库` }
    }
    if (fgMat.kind !== 'FinishedGoods') {
      return { row, action: 'error', note: `物料「${fgCode}」不是成品物料` }
    }
    if (duplicateActiveFinished.has(fgCode.toUpperCase()) && parseEnabledCell(row.isEnabled)) {
      return {
        row,
        action: 'error',
        note: `同一文件内启用成品「${fgCode}」被重复分配到多个不同 BOM 方案，违反全厂唯一归属约束`,
      }
    }
    if (!Number.isFinite(row.packQuantity) || Math.trunc(row.packQuantity) < 1) {
      return { row, action: 'error', note: '装箱数量必须为大于或等于 1 的整数' }
    }
    if (
      row.nominalGrossWeightKg !== null &&
      row.nominalNetWeightKg !== null &&
      row.nominalGrossWeightKg < row.nominalNetWeightKg
    ) {
      return { row, action: 'error', note: '标称毛重不能小于标称净重' }
    }

    const explicitCode = row.bomCode?.trim().toUpperCase()
    const headerExists = headerPage.value.items.some((h) =>
      explicitCode
        ? h.bomCode.toUpperCase() === explicitCode
        : h.packagingMaterialCode.toUpperCase() === pkgCode.toUpperCase() &&
          h.packQuantity === Math.trunc(row.packQuantity) &&
          h.nominalGrossWeightKg === row.nominalGrossWeightKg &&
          h.nominalNetWeightKg === row.nominalNetWeightKg,
    )
    const inactiveHint =
      pkgMat.status === 'Inactive' || fgMat.status === 'Inactive'
        ? '（包含停用物料，导入时将自动置为停用）'
        : ''

    return {
      row,
      action: headerExists ? 'update' : 'insert',
      note: `${headerExists ? '按 BOM 方案聚合追加/更新明细' : '自动新建 BOM 方案并导入明细'}${inactiveHint}`,
    }
  })
}

async function handleImportConfirm(rows: BomExcelRow[]): Promise<void> {
  importError.value = null
  submitting.value = true
  try {
    const items: BomImportItemPayload[] = rows.map((r) => ({
      bomCode: r.bomCode ? r.bomCode.trim() : null,
      packagingMaterialCode: r.packagingMaterialCode.trim(),
      finishedMaterialCode: r.finishedMaterialCode.trim(),
      packQuantity: Math.trunc(r.packQuantity),
      nominalGrossWeightKg: r.nominalGrossWeightKg,
      nominalNetWeightKg: r.nominalNetWeightKg,
      isEnabled: parseEnabledCell(r.isEnabled),
      notes: r.notes ? r.notes.trim() : null,
    }))
    await submitAndWait('Bom.BatchImport', {
      items,
      conflictStrategy: importStrategy.value,
    })
    importModalOpen.value = false
    toast.success(`已成功批量导入 ${String(items.length)} 条 BOM 记录`)
    await loadHeaders(true)
  } catch (err) {
    importError.value = err instanceof ApplicationError ? err.problem.detail : '批量导入失败，请核对文件内容'
  } finally {
    submitting.value = false
  }
}

function handleExportExcel(): void {
  exporting.value = true
  try {
    const exportRows: BomExcelRow[] = []
    if (selectedDetail.value) {
      const h = selectedDetail.value.header
      for (const item of selectedDetail.value.items) {
        exportRows.push({
          bomCode: h.bomCode,
          packagingMaterialCode: h.packagingMaterialCode,
          finishedMaterialCode: item.finishedMaterialCode,
          packQuantity: h.packQuantity,
          nominalGrossWeightKg: h.nominalGrossWeightKg,
          nominalNetWeightKg: h.nominalNetWeightKg,
          isEnabled: item.isEnabled ? '启用' : '停用',
          notes: item.notes,
        })
      }
    }
    if (exportRows.length === 0) {
      toast.info('当前选中 BOM 无明细可导出，请先选中含明细的 BOM')
      return
    }
    const code = selectedDetail.value?.header.bomCode ?? '物料清单'
    exportToExcel(`${code}-明细`, '装箱BOM', bomExcelColumns, exportRows)
    toast.success(`已导出 ${String(exportRows.length)} 条明细`)
  } finally {
    exporting.value = false
  }
}

// ---- 未挂接成品物料弹窗 ----
async function openUnboundModal(): Promise<void> {
  unboundModalOpen.value = true
  unboundPage.value = 1
  await loadUnboundFinished()
}

async function loadUnboundFinished(): Promise<void> {
  unboundLoading.value = true
  try {
    unboundData.value = await services.query.bomUnboundFinishedMaterials({
      page: unboundPage.value,
      pageSize: 20,
      keyword: unboundKeyword.value.trim() || undefined,
    })
  } finally {
    unboundLoading.value = false
  }
}

function quickBindFromUnbound(materialId: string): void {
  unboundModalOpen.value = false
  if (selectedDetail.value) {
    openAddItemModal(materialId)
  } else {
    toast.info('请先在左侧选择或创建一个 BOM 头部')
  }
}

function dimensionText(h: BomHeaderResponse): string {
  if (h.lengthMm === null || h.widthMm === null || h.heightMm === null) return '尺寸待维护'
  return `${String(h.lengthMm)}×${String(h.widthMm)}×${String(h.heightMm)} mm`
}

function statusText(status: string): string {
  if (status === 'Active') return '正常'
  if (status === 'Inactive') return '已停用'
  return '待完善'
}

function goToRecipes(): void {
  void router.push('/recipes')
}

watch([keyword, enabledFilter, recipeFilter], () => {
  currentPage.value = 1
  void loadHeaders(false)
})

watch(
  () => runtime.bomProjectionRevision,
  () => {
    void loadHeaders(true)
  },
)

onMounted(() => {
  void loadMaterials()
  void loadHeaders(false)
})
</script>

<template>
  <div class="bom-page">
    <!-- 顶部标题与操作条 -->
    <header class="bom-header">
      <div class="bom-header__title-group">
        <h1>物料清单</h1>
        <p class="bom-subtitle">维护包装物料与成品的对应关系，关联码垛配方与称重基准</p>
      </div>
      <div class="bom-header__actions">
        <IndustrialButton
          variant="primary"
          size="compact"
          :disabled="!createHeaderGate.allowed"
          :title="createHeaderGate.disabledReason ?? undefined"
          @click="openCreateHeaderModal"
        >
          + 新建 BOM
        </IndustrialButton>
        <IndustrialButton
          variant="default"
          size="compact"
          :disabled="!batchImportGate.allowed"
          :title="batchImportGate.disabledReason ?? undefined"
          @click="importModalOpen = true"
        >
          Excel 批量导入
        </IndustrialButton>
        <IndustrialButton variant="default" size="compact" :loading="exporting" @click="handleExportExcel">
          导出当前明细
        </IndustrialButton>
        <IndustrialButton variant="default" size="compact" :loading="loading" @click="loadHeaders(true)">
          刷新
        </IndustrialButton>
      </div>
    </header>

    <!-- KPI 摘要卡片 -->
    <section class="bom-kpi-grid" aria-label="BOM 核心统计">
      <div class="kpi-card">
        <span class="kpi-label">BOM 头部</span>
        <div class="kpi-value-row font-mono">
          <strong>{{ headerPage.kpi.enabledHeaderCount }}</strong>
          <span class="kpi-sub">/ {{ headerPage.kpi.totalHeaderCount }} 启用</span>
        </div>
      </div>
      <div class="kpi-card">
        <span class="kpi-label">已挂接有效成品</span>
        <div class="kpi-value-row font-mono">
          <strong>{{ headerPage.kpi.boundFinishedMaterialCount }}</strong>
          <span class="kpi-sub">种成品已确定装箱路径</span>
        </div>
      </div>
      <button type="button" class="kpi-card kpi-card--clickable" @click="openUnboundModal">
        <span class="kpi-label">未挂接成品物料</span>
        <div class="kpi-value-row font-mono">
          <strong :class="{ 'kpi-warn': headerPage.kpi.unboundFinishedMaterialCount > 0 }">
            {{ headerPage.kpi.unboundFinishedMaterialCount }}
          </strong>
          <span class="kpi-sub kpi-link">点击排查未绑成品 →</span>
        </div>
      </button>
      <div class="kpi-card">
        <span class="kpi-label">配方覆盖</span>
        <div class="kpi-value-row font-mono">
          <strong>{{ headerPage.kpi.recipeCoverageCount }}</strong>
          <span class="kpi-sub">/ {{ headerPage.kpi.totalHeaderCount }} 已发布配方</span>
        </div>
      </div>
    </section>

    <p v-if="error" class="inline-alert error-alert" role="alert">{{ error }}</p>

    <!-- 主工作区：左侧 BOM 头部列表 + 右侧 BOM 详情及成品明细 -->
    <div class="bom-workspace">
      <!-- 左侧 BOM 头部面板 -->
      <aside class="panel-card bom-list-pane">
        <div class="pane-head">
          <div class="pane-title-row">
            <span class="pane-title">BOM 列表</span>
            <span class="pane-count font-mono">{{ headerPage.total }}</span>
          </div>
          <div class="list-filters">
            <input
              v-model="keyword"
              type="text"
              class="form-input"
              placeholder="搜 BOM / 包装物料 / 成品编码"
            />
            <div class="filter-select-row">
              <select v-model="enabledFilter" class="form-select">
                <option value="ALL">全部状态</option>
                <option value="true">仅看启用</option>
                <option value="false">仅看停用</option>
              </select>
              <select v-model="recipeFilter" class="form-select">
                <option value="ALL">配方覆盖</option>
                <option value="true">已有配方</option>
                <option value="false">缺配方</option>
              </select>
            </div>
          </div>
          <div v-if="selectedHeaderIds.length > 0" class="batch-bar">
            <span class="batch-count">已选 {{ selectedHeaderIds.length }} 项</span>
            <IndustrialButton
              variant="danger-outline"
              size="dense"
              :disabled="!batchDeleteHeadersGate.allowed"
              @click="
                openRemoveHeaderModal(headerPage.items.filter((h) => selectedHeaderIds.includes(h.bomId)))
              "
            >
              批量停用/删除
            </IndustrialButton>
            <button type="button" class="link-btn" @click="selectedHeaderIds = []">清空</button>
          </div>
          <label v-if="headerPage.items.length > 0" class="select-all-row">
            <input type="checkbox" :checked="allHeadersChecked" @change="toggleAllHeaders" />
            <span>全选当前页 BOM</span>
          </label>
        </div>

        <div class="header-list-scroll">
          <div v-if="loading && headerPage.items.length === 0" class="empty-box">正在加载 BOM...</div>
          <div v-else-if="headerPage.items.length === 0" class="empty-box">暂无匹配的 BOM</div>
          <div
            v-for="h in headerPage.items"
            :key="h.bomId"
            class="bom-header-item"
            :class="{
              'bom-header-item--active': selectedBomId === h.bomId,
              'bom-header-item--disabled': !h.isEnabled,
            }"
            @click="selectHeader(h)"
          >
            <div class="header-item-top">
              <label class="checkbox-hit" @click.stop>
                <input
                  type="checkbox"
                  :checked="selectedHeaderIds.includes(h.bomId)"
                  @change="toggleHeaderCheck(h.bomId)"
                />
              </label>
              <span class="bom-code font-mono">{{ h.bomCode }}</span>
              <StatusTag :tone="h.isEnabled ? 'success' : 'warning'" :label="h.isEnabled ? '启用' : '停用'" />
            </div>
            <div class="header-item-pkg">
              <span class="pkg-code font-mono">{{ h.packagingMaterialCode }}</span>
              <span class="pkg-name">{{ h.packagingMaterialName }}</span>
            </div>
            <div class="header-item-meta font-mono">
              <span>{{ h.packQuantity }} 装</span>
              <span>毛重 {{ h.nominalGrossWeightKg !== null ? `${h.nominalGrossWeightKg} kg` : '—' }}</span>
            </div>
            <div class="header-item-foot">
              <span class="item-count-badge font-mono"
                >成品 {{ h.enabledItemCount }}/{{ h.totalItemCount }}</span
              >
              <span
                class="recipe-badge"
                :class="h.publishedRecipeVersionId ? 'recipe-badge--ok' : 'recipe-badge--missing'"
              >
                {{ h.publishedRecipeCode || '缺已发布配方' }}
              </span>
            </div>
          </div>
        </div>

        <div class="pane-footer">
          <IndustrialPagination
            :page="currentPage"
            :page-size="pageSize"
            :total="headerPage.total"
            @update:page="
              (p) => {
                currentPage = p
                void loadHeaders(false)
              }
            "
            @update:page-size="
              (s) => {
                pageSize = s
                currentPage = 1
                void loadHeaders(false)
              }
            "
          />
        </div>
      </aside>

      <!-- 右侧 BOM 详情及成品明细面板 -->
      <section class="panel-card bom-detail-pane">
        <div v-if="!selectedDetail && !detailLoading" class="empty-detail">
          <p>请在左侧选择一个 BOM 查看关联成品明细，或点击右上角「新建 BOM」。</p>
        </div>

        <template v-else-if="selectedDetail">
          <!-- 头部摘要信息卡 -->
          <div class="detail-header-card">
            <div class="detail-header-top">
              <div class="detail-title-wrap">
                <h2 class="font-mono">{{ selectedDetail.header.bomCode }}</h2>
                <StatusTag
                  :tone="selectedDetail.header.isEnabled ? 'success' : 'warning'"
                  :label="selectedDetail.header.isEnabled ? '启用中' : '已停用'"
                />
                <StatusTag
                  v-if="selectedDetail.header.packagingMaterialStatus === 'Inactive'"
                  tone="danger"
                  label="包装物料已停用"
                />
              </div>
              <div class="detail-header-actions">
                <IndustrialButton
                  variant="default"
                  size="compact"
                  :disabled="!updateHeaderGate.allowed"
                  @click="openEditHeaderModal(selectedDetail.header)"
                >
                  编辑头部
                </IndustrialButton>
                <IndustrialButton
                  variant="danger-outline"
                  size="compact"
                  :disabled="!deleteHeaderGate.allowed"
                  @click="openRemoveHeaderModal([selectedDetail.header])"
                >
                  {{ selectedDetail.header.isEnabled ? '停用/删除头部' : '物理删除头部' }}
                </IndustrialButton>
                <IndustrialButton
                  variant="primary"
                  size="compact"
                  :disabled="!addItemGate.allowed"
                  @click="openAddItemModal()"
                >
                  + 添加成品明细
                </IndustrialButton>
              </div>
            </div>

            <div class="detail-meta-grid">
              <div class="meta-cell">
                <span class="meta-label">包装物料</span>
                <span class="meta-value">
                  <span class="font-mono">{{ selectedDetail.header.packagingMaterialCode }}</span>
                  · {{ selectedDetail.header.packagingMaterialName }}
                </span>
              </div>
              <div class="meta-cell">
                <span class="meta-label">物理尺寸 / 皮重</span>
                <span class="meta-value font-mono">
                  {{ dimensionText(selectedDetail.header) }} · 皮重
                  {{
                    selectedDetail.header.tareWeightKg !== null
                      ? `${selectedDetail.header.tareWeightKg} kg`
                      : '未维护'
                  }}
                </span>
              </div>
              <div class="meta-cell">
                <span class="meta-label">装箱规格 / 标称重量</span>
                <span class="meta-value font-mono">
                  {{ selectedDetail.header.packQuantity }} 个/箱 · 毛重
                  {{
                    selectedDetail.header.nominalGrossWeightKg !== null
                      ? `${selectedDetail.header.nominalGrossWeightKg.toFixed(3)} kg`
                      : '—'
                  }}
                  · 净重
                  {{
                    selectedDetail.header.nominalNetWeightKg !== null
                      ? `${selectedDetail.header.nominalNetWeightKg.toFixed(3)} kg`
                      : '—'
                  }}
                </span>
              </div>
              <div class="meta-cell">
                <span class="meta-label">关联码垛配方</span>
                <span class="meta-value">
                  <template v-if="selectedDetail.header.publishedRecipeVersionId">
                    <span class="font-mono recipe-link-text">{{
                      selectedDetail.header.publishedRecipeCode
                    }}</span>
                    <span> · {{ selectedDetail.header.publishedRecipeName }}</span>
                    <button type="button" class="link-btn" @click="goToRecipes">前往配方 →</button>
                  </template>
                  <template v-else>
                    <span class="recipe-missing-text">尚未发布对应码垛配方</span>
                    <button type="button" class="link-btn" @click="goToRecipes">去配置 →</button>
                  </template>
                </span>
              </div>
              <div class="meta-cell">
                <span class="meta-label">备注</span>
                <span class="meta-value">{{ selectedDetail.header.notes || '—' }}</span>
              </div>
            </div>
          </div>

          <!-- 明细过滤与批量条 -->
          <div class="items-toolbar">
            <div class="items-toolbar__left">
              <span class="items-title">适用成品物料明细 ({{ filteredDetailItems.length }})</span>
              <div v-if="selectedItemIds.length > 0" class="batch-bar">
                <span class="batch-count">已选 {{ selectedItemIds.length }} 项</span>
                <IndustrialButton
                  variant="danger-outline"
                  size="dense"
                  :disabled="!batchRemoveItemsGate.allowed"
                  @click="
                    openRemoveItemsModal(
                      selectedDetail.items.filter((i) => selectedItemIds.includes(i.itemId)),
                    )
                  "
                >
                  批量停用/移除
                </IndustrialButton>
                <button type="button" class="link-btn" @click="selectedItemIds = []">清空</button>
              </div>
            </div>
            <div class="items-toolbar__right">
              <label class="toggle-inline">
                <input v-model="onlyEnabledItems" type="checkbox" />
                <span>仅看启用中</span>
              </label>
              <input
                v-model="detailSearch"
                type="text"
                class="form-input detail-search-input"
                placeholder="搜索成品编码 / 名称 / 规格"
              />
            </div>
          </div>

          <!-- 明细表 -->
          <div class="detail-table-wrap">
            <table class="bom-table">
              <thead>
                <tr>
                  <th class="col-check">
                    <input type="checkbox" :checked="allDetailItemsChecked" @change="toggleAllItems" />
                  </th>
                  <th>成品物料编码</th>
                  <th>品名与规格</th>
                  <th>物料状态</th>
                  <th>BOM 行状态</th>
                  <th>备注</th>
                  <th>操作</th>
                </tr>
              </thead>
              <tbody>
                <tr v-if="filteredDetailItems.length === 0">
                  <td colspan="7" class="empty-cell">当前 BOM 暂无匹配的成品物料明细</td>
                </tr>
                <tr v-for="item in filteredDetailItems" :key="item.itemId">
                  <td class="col-check">
                    <input
                      type="checkbox"
                      :checked="selectedItemIds.includes(item.itemId)"
                      @change="toggleItemCheck(item.itemId)"
                    />
                  </td>
                  <td class="font-mono">{{ item.finishedMaterialCode }}</td>
                  <td>
                    <div class="fg-name">{{ item.finishedMaterialName }}</div>
                    <div v-if="item.finishedMaterialSpec" class="fg-spec">
                      {{ item.finishedMaterialSpec }}
                    </div>
                  </td>
                  <td>
                    <StatusTag
                      :tone="
                        item.finishedMaterialStatus === 'Active'
                          ? 'success'
                          : item.finishedMaterialStatus === 'Inactive'
                            ? 'danger'
                            : 'warning'
                      "
                      :label="statusText(item.finishedMaterialStatus)"
                    />
                  </td>
                  <td>
                    <StatusTag
                      :tone="item.isEnabled ? 'success' : 'warning'"
                      :label="item.isEnabled ? '启用' : '停用'"
                    />
                  </td>
                  <td class="col-notes" :title="item.notes ?? ''">{{ item.notes || '—' }}</td>
                  <td class="col-actions">
                    <button
                      type="button"
                      class="row-action-btn"
                      :disabled="!updateItemGate.allowed"
                      @click="openEditItemModal(item)"
                    >
                      编辑
                    </button>
                    <button
                      type="button"
                      class="row-action-btn row-action-btn--danger"
                      :disabled="!removeItemGate.allowed"
                      @click="openRemoveItemsModal([item])"
                    >
                      {{ item.isEnabled ? '停用/移除' : '物理删除' }}
                    </button>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </template>
      </section>
    </div>

    <!-- 新建/编辑 BOM 头部弹窗 -->
    <div
      v-if="headerModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      @click.self="headerModalOpen = false"
    >
      <div class="modal-card modal-card--md">
        <header class="modal-header">
          <h2>{{ editingHeader ? '编辑 BOM 头部' : '新建 BOM 头部' }}</h2>
          <button class="modal-close" aria-label="关闭" @click="headerModalOpen = false">×</button>
        </header>
        <div class="modal-body">
          <p v-if="headerFormError" class="inline-alert error-alert" role="alert">{{ headerFormError }}</p>

          <label v-if="!editingHeader" class="form-field">
            <span>选择包装物料 *</span>
            <select v-model="headerPkgId" class="form-select">
              <option value="">-- 请选择包装物料 --</option>
              <option v-for="pkg in availablePackagingForCreate" :key="pkg.id" :value="pkg.id">
                {{ pkg.code }} · {{ pkg.name }} ({{ statusText(pkg.status) }})
              </option>
            </select>
          </label>
          <div v-else class="readonly-box">
            <span class="readonly-label">关联包装物料</span>
            <span class="font-mono"
              >{{ editingHeader.packagingMaterialCode }} · {{ editingHeader.packagingMaterialName }}</span
            >
          </div>

          <div v-if="!editingHeader && selectedPkgForCreate" class="pkg-preview-box font-mono">
            <span
              >尺寸：{{ selectedPkgForCreate.lengthMm ?? '—' }}×{{ selectedPkgForCreate.widthMm ?? '—' }}×{{
                selectedPkgForCreate.heightMm ?? '—'
              }}
              mm</span
            >
            <span>空箱皮重：{{ selectedPkgForCreate.tareWeightKg ?? '未维护' }} kg</span>
          </div>

          <label class="form-field">
            <span>BOM 编码 *</span>
            <input
              v-model="headerBomCode"
              type="text"
              class="form-input font-mono"
              placeholder="默认 BOM-{包装物料编码}"
            />
          </label>

          <div class="form-grid-2">
            <label class="form-field">
              <span>每箱装箱数量 *</span>
              <input
                v-model.number="headerPackQuantity"
                type="number"
                min="1"
                step="1"
                class="form-input font-mono"
              />
            </label>
            <label class="form-field">
              <span>单箱标称净重 (kg)</span>
              <input
                v-model="headerNominalNet"
                type="text"
                class="form-input font-mono"
                placeholder="如 11.3"
              />
            </label>
          </div>

          <div class="form-field">
            <span>单箱标称毛重 (kg)</span>
            <div class="input-with-btn">
              <input
                v-model="headerNominalGross"
                type="text"
                class="form-input font-mono"
                placeholder="S1 称重基准，如 12.5"
              />
              <IndustrialButton variant="default" size="compact" @click="applyEstimatedGrossWeight">
                净重 + 皮重估算
              </IndustrialButton>
            </div>
          </div>

          <label class="checkbox-field">
            <input
              v-model="headerIsEnabled"
              type="checkbox"
              :disabled="
                (editingHeader?.packagingMaterialStatus ?? selectedPkgForCreate?.status) === 'Inactive'
              "
            />
            <span>
              启用该 BOM 头部
              <small
                v-if="(editingHeader?.packagingMaterialStatus ?? selectedPkgForCreate?.status) === 'Inactive'"
                class="text-danger"
              >
                （关联包装物料已停用，禁止启用）
              </small>
            </span>
          </label>

          <label class="form-field">
            <span>备注</span>
            <input v-model="headerNotes" type="text" class="form-input" placeholder="可选工艺备注" />
          </label>
        </div>
        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" @click="headerModalOpen = false"
            >取消</IndustrialButton
          >
          <IndustrialButton variant="primary" size="compact" :loading="submitting" @click="submitHeaderForm">
            保存
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 添加/编辑 BOM 明细弹窗 -->
    <div
      v-if="itemModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      @click.self="itemModalOpen = false"
    >
      <div class="modal-card modal-card--md">
        <header class="modal-header">
          <h2>{{ editingItem ? '编辑 BOM 成品明细' : '添加成品物料至当前 BOM' }}</h2>
          <button class="modal-close" aria-label="关闭" @click="itemModalOpen = false">×</button>
        </header>
        <div class="modal-body">
          <p v-if="itemFormError" class="inline-alert error-alert" role="alert">{{ itemFormError }}</p>

          <label v-if="!editingItem" class="form-field">
            <span>选择成品物料 *</span>
            <select v-model="itemFinishedId" class="form-select">
              <option value="">-- 请选择成品物料 --</option>
              <option v-for="fg in finishedMaterials" :key="fg.id" :value="fg.id">
                {{ fg.code }} · {{ fg.name }} {{ fg.spec ? `(${fg.spec})` : '' }} [{{
                  statusText(fg.status)
                }}]
              </option>
            </select>
          </label>
          <div v-else class="readonly-box">
            <span class="readonly-label">成品物料</span>
            <span class="font-mono"
              >{{ editingItem.finishedMaterialCode }} · {{ editingItem.finishedMaterialName }}</span
            >
          </div>

          <label class="checkbox-field">
            <input
              v-model="itemIsEnabled"
              type="checkbox"
              :disabled="
                selectedDetail?.header.packagingMaterialStatus === 'Inactive' ||
                selectedFinishedForItem?.status === 'Inactive'
              "
            />
            <span>
              启用该明细用于产线解析
              <small v-if="selectedFinishedForItem?.status === 'Inactive'" class="text-danger">
                （成品物料已停用，仅允许保留停用追溯）
              </small>
            </span>
          </label>

          <label v-if="itemIsEnabled" class="checkbox-field">
            <input v-model="itemReassignConflict" type="checkbox" />
            <span>若该成品目前启用归属其他包装物料，自动停用原冲突明细并迁移至当前 BOM</span>
          </label>

          <label class="form-field">
            <span>备注</span>
            <input v-model="itemNotes" type="text" class="form-input" placeholder="可选装配备注" />
          </label>
        </div>
        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" @click="itemModalOpen = false"
            >取消</IndustrialButton
          >
          <IndustrialButton variant="primary" size="compact" :loading="submitting" @click="submitItemForm">
            保存明细
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 单条/批量删除双模式确认弹窗 -->
    <div
      v-if="removeModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      @click.self="removeModalOpen = false"
    >
      <div class="modal-card modal-card--md">
        <header class="modal-header">
          <h2>
            {{
              removeScope === 'header'
                ? removeTargets.length > 1
                  ? `批量处理 BOM 头部 (${removeTargets.length} 项)`
                  : '删除 / 停用 BOM 头部'
                : removeTargets.length > 1
                  ? `批量处理 BOM 成品明细 (${removeTargets.length} 项)`
                  : '移除 / 停用 BOM 成品明细'
            }}
          </h2>
          <button class="modal-close" aria-label="关闭" @click="removeModalOpen = false">×</button>
        </header>
        <div class="modal-body">
          <p v-if="removeError" class="inline-alert error-alert" role="alert">{{ removeError }}</p>

          <div class="remove-targets-list">
            <div v-for="t in removeTargets.slice(0, 8)" :key="t.id" class="remove-target-row">
              <span class="font-mono">{{ t.code }}</span>
              <span>{{ t.name }}</span>
              <StatusTag :tone="t.enabled ? 'success' : 'warning'" :label="t.enabled ? '启用中' : '已停用'" />
            </div>
            <div v-if="removeTargets.length > 8" class="remove-more">
              其余 {{ removeTargets.length - 8 }} 项已纳入本次处理…
            </div>
          </div>

          <div class="mode-selector">
            <label class="mode-option">
              <input v-model="removePhysical" type="radio" :value="false" />
              <div>
                <strong>软停用（推荐）</strong>
                <p>将状态置为停用，释放成品唯一归属占用，同时完整保留工艺变更历史。</p>
              </div>
            </label>
            <label class="mode-option mode-option--danger">
              <input v-model="removePhysical" type="radio" :value="true" />
              <div>
                <strong>彻底物理删除（不可恢复）</strong>
                <p>
                  {{
                    removeScope === 'header'
                      ? '永久移除空 BOM 头部及已停用的历史子行；若仍存在启用中明细则禁止删除。'
                      : '从数据库中彻底移除该明细行，无法再恢复追溯。'
                  }}
                </p>
              </div>
            </label>
          </div>

          <label class="form-field">
            <span>操作原因（可选）</span>
            <input
              v-model="removeReason"
              type="text"
              class="form-input"
              placeholder="如：物料停用 / 工艺调整"
            />
          </label>
        </div>
        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" @click="removeModalOpen = false"
            >取消</IndustrialButton
          >
          <IndustrialButton
            :variant="removePhysical ? 'danger' : 'primary'"
            size="compact"
            :loading="submitting"
            @click="submitRemove"
          >
            {{ removePhysical ? '确认物理删除' : '确认软停用' }}
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 未挂接成品物料排查弹窗 -->
    <div
      v-if="unboundModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      @click.self="unboundModalOpen = false"
    >
      <div class="modal-card modal-card--lg">
        <header class="modal-header">
          <h2>全厂未挂接有效 BOM 的成品物料 ({{ unboundData.total }})</h2>
          <button class="modal-close" aria-label="关闭" @click="unboundModalOpen = false">×</button>
        </header>
        <div class="modal-body">
          <div class="unbound-search-bar">
            <input
              v-model="unboundKeyword"
              type="text"
              class="form-input"
              placeholder="搜索成品物料编码、品名或规格"
              @keyup.enter="
                () => {
                  unboundPage = 1
                  void loadUnboundFinished()
                }
              "
            />
            <IndustrialButton
              variant="primary"
              size="compact"
              :loading="unboundLoading"
              @click="
                () => {
                  unboundPage = 1
                  void loadUnboundFinished()
                }
              "
            >
              查询
            </IndustrialButton>
          </div>
          <div class="unbound-table-wrap">
            <table class="bom-table">
              <thead>
                <tr>
                  <th>成品编码</th>
                  <th>品名</th>
                  <th>规格</th>
                  <th>状态</th>
                  <th>操作</th>
                </tr>
              </thead>
              <tbody>
                <tr v-if="unboundData.items.length === 0">
                  <td colspan="5" class="empty-cell">所有成品物料均已配置有效 BOM</td>
                </tr>
                <tr v-for="m in unboundData.items" :key="m.materialId">
                  <td class="font-mono">{{ m.code }}</td>
                  <td>{{ m.name }}</td>
                  <td>{{ m.spec || '—' }}</td>
                  <td>
                    <StatusTag
                      :tone="m.status === 'Active' ? 'success' : 'warning'"
                      :label="statusText(m.status)"
                    />
                  </td>
                  <td>
                    <button
                      type="button"
                      class="row-action-btn"
                      :disabled="!selectedDetail || !addItemGate.allowed"
                      @click="quickBindFromUnbound(m.materialId)"
                    >
                      添加到当前 BOM
                    </button>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>
        <footer class="modal-footer">
          <IndustrialPagination
            :page="unboundPage"
            :page-size="20"
            :total="unboundData.total"
            @update:page="
              (p) => {
                unboundPage = p
                void loadUnboundFinished()
              }
            "
          />
          <IndustrialButton variant="default" size="compact" @click="unboundModalOpen = false"
            >关闭</IndustrialButton
          >
        </footer>
      </div>
    </div>

    <!-- Excel 扁平表批量导入弹窗 -->
    <ExcelImportModal
      :open="importModalOpen"
      title="Excel 批量导入 BOM"
      template-file-name="物料清单导入模板"
      sheet-name="物料清单"
      :columns="bomExcelColumns"
      :submitting="submitting"
      :error-message="importError"
      :preview-evaluator="evaluateBomImport"
      hint-text="支持扁平表导入：系统按「包装物料编码」自动分组建头，再批量写入成品明细；若同份文件内将同一启用成品分配到不同包装物料，预览时将直接标红阻断。"
      @close="importModalOpen = false"
      @confirm="handleImportConfirm"
    />
  </div>
</template>

<style scoped>
.bom-page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 12px 16px;
  overflow: hidden;
  box-sizing: border-box;
}

.bom-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.bom-header__title-group h1 {
  margin: 0;
  font-size: 18px;
  font-weight: 700;
  color: var(--dps-text, #1f1b16);
}

.bom-subtitle {
  margin: 2px 0 0;
  font-size: 12px;
  color: var(--text-muted, #6b6257);
}

.bom-header__actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.bom-kpi-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 10px;
}

.kpi-card {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 10px 12px;
  background: var(--dps-surface, #fff);
  border: 1px solid var(--border-color, #dfd8cc);
  border-radius: 6px;
  text-align: left;
  min-width: 0;
}

.kpi-card--clickable {
  cursor: pointer;
}

.kpi-card--clickable:hover {
  border-color: var(--dps-accent, #b45309);
}

.kpi-label {
  font-size: 12px;
  color: var(--text-muted, #6b6257);
}

.kpi-value-row {
  display: flex;
  align-items: baseline;
  gap: 6px;
  min-width: 0;
}

.kpi-value-row strong {
  font-size: 20px;
  color: var(--dps-text, #1f1b16);
}

.kpi-warn {
  color: #b45309 !important;
}

.kpi-sub {
  font-size: 11px;
  color: var(--text-muted, #6b6257);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.kpi-link {
  color: var(--dps-accent, #b45309);
}

.bom-workspace {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: 330px minmax(0, 1fr);
  gap: 12px;
  overflow: hidden;
}

.panel-card {
  display: flex;
  flex-direction: column;
  min-height: 0;
  min-width: 0;
  background: var(--dps-surface, #fff);
  border: 1px solid var(--border-color, #dfd8cc);
  border-radius: 6px;
  overflow: hidden;
}

.pane-head {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 10px 12px;
  border-bottom: 1px solid var(--border-color, #dfd8cc);
  background: var(--dps-surface-2, #f7f4ed);
}

.pane-title-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.pane-title {
  font-size: 14px;
  font-weight: 600;
}

.pane-count {
  font-size: 12px;
  padding: 2px 8px;
  border-radius: 10px;
  background: var(--border-color, #dfd8cc);
}

.list-filters {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.filter-select-row {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 6px;
}

.form-input,
.form-select {
  height: var(--dps-input-height, 36px);
  padding: 0 10px;
  border: 1px solid var(--border-color, #cfc6b6);
  border-radius: 5px;
  background: var(--dps-surface, #fff);
  color: inherit;
  font-size: 13px;
  box-sizing: border-box;
  min-width: 0;
}

.batch-bar {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 4px 8px;
  border-radius: 4px;
  background: #fef3c7;
  font-size: 12px;
}

.batch-count {
  font-weight: 600;
  color: #92400e;
}

.link-btn {
  border: none;
  background: none;
  padding: 0 4px;
  color: var(--dps-accent, #b45309);
  cursor: pointer;
  font-size: 12px;
  text-decoration: underline;
}

.select-all-row {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  color: var(--text-muted, #6b6257);
  cursor: pointer;
}

.header-list-scroll {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  padding: 8px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.bom-header-item {
  padding: 10px;
  border: 1px solid var(--border-color, #dfd8cc);
  border-radius: 5px;
  background: var(--dps-surface, #fff);
  cursor: pointer;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.bom-header-item:hover {
  border-color: var(--dps-accent, #b45309);
}

.bom-header-item--active {
  border-color: var(--dps-accent, #b45309);
  background: #fffbeb;
  box-shadow: inset 3px 0 0 var(--dps-accent, #b45309);
}

.bom-header-item--disabled {
  opacity: 0.72;
}

.header-item-top {
  display: flex;
  align-items: center;
  gap: 6px;
}

.bom-code {
  flex: 1;
  font-weight: 600;
  font-size: 13px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.header-item-pkg {
  display: flex;
  align-items: baseline;
  gap: 6px;
  font-size: 12px;
  overflow: hidden;
}

.pkg-code {
  font-weight: 600;
}

.pkg-name {
  color: var(--text-muted, #6b6257);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.header-item-meta {
  display: flex;
  justify-content: space-between;
  font-size: 11px;
  color: var(--text-muted, #6b6257);
}

.header-item-foot {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-top: 2px;
  font-size: 11px;
}

.item-count-badge {
  color: var(--dps-text, #1f1b16);
  font-weight: 600;
}

.recipe-badge {
  padding: 1px 6px;
  border-radius: 4px;
  font-size: 11px;
}

.recipe-badge--ok {
  background: #dcfce7;
  color: #166534;
}

.recipe-badge--missing {
  background: #fee2e2;
  color: #991b1b;
}

.pane-footer {
  padding: 6px 10px;
  border-top: 1px solid var(--border-color, #dfd8cc);
}

.empty-detail,
.empty-box {
  padding: 28px 16px;
  text-align: center;
  color: var(--text-muted, #6b6257);
  font-size: 13px;
}

.detail-header-card {
  padding: 12px 14px;
  border-bottom: 1px solid var(--border-color, #dfd8cc);
  background: var(--dps-surface-2, #f7f4ed);
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.detail-header-top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
}

.detail-title-wrap {
  display: flex;
  align-items: center;
  gap: 8px;
}

.detail-title-wrap h2 {
  margin: 0;
  font-size: 16px;
}

.detail-header-actions {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
}

.detail-meta-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 8px 16px;
}

.meta-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.meta-label {
  font-size: 11px;
  color: var(--text-muted, #6b6257);
}

.meta-value {
  font-size: 13px;
  color: var(--dps-text, #1f1b16);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.recipe-link-text {
  color: #15803d;
  font-weight: 600;
}

.recipe-missing-text {
  color: #b45309;
}

.items-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  padding: 8px 14px;
  border-bottom: 1px solid var(--border-color, #dfd8cc);
  flex-wrap: wrap;
}

.items-toolbar__left,
.items-toolbar__right {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.items-title {
  font-size: 13px;
  font-weight: 600;
}

.toggle-inline {
  display: flex;
  align-items: center;
  gap: 4px;
  font-size: 12px;
  cursor: pointer;
}

.detail-search-input {
  width: 210px;
}

.detail-table-wrap,
.unbound-table-wrap {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.bom-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
}

.bom-table thead th {
  position: sticky;
  top: 0;
  z-index: 2;
  background: var(--dps-surface-2, #f7f4ed);
  padding: 8px 10px;
  text-align: left;
  border-bottom: 1px solid var(--border-color, #dfd8cc);
  white-space: nowrap;
}

.bom-table td {
  padding: 8px 10px;
  border-bottom: 1px solid var(--border-color, #ebe5da);
  white-space: nowrap;
}

.col-check {
  width: 34px;
  text-align: center !important;
}

.fg-name {
  font-weight: 500;
}

.fg-spec {
  font-size: 11px;
  color: var(--text-muted, #6b6257);
}

.col-notes {
  max-width: 160px;
  overflow: hidden;
  text-overflow: ellipsis;
}

.col-actions {
  display: flex;
  gap: 8px;
}

.row-action-btn {
  border: 1px solid var(--border-color, #cfc6b6);
  background: var(--dps-surface, #fff);
  border-radius: 4px;
  padding: 3px 8px;
  font-size: 12px;
  cursor: pointer;
}

.row-action-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.row-action-btn--danger {
  color: #b91c1c;
  border-color: #fca5a5;
}

.empty-cell {
  text-align: center;
  padding: 24px !important;
  color: var(--text-muted, #6b6257);
}

.inline-alert {
  padding: 8px 12px;
  border-radius: 5px;
  font-size: 13px;
  margin: 0;
}

.error-alert {
  background: #fef2f2;
  color: #991b1b;
  border: 1px solid #fecaca;
}

.modal-backdrop {
  position: fixed;
  inset: 0;
  z-index: 1000;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgb(20 17 13 / 48%);
  padding: 16px;
}

.modal-card {
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--border-color, #cfc4b0);
  border-radius: 8px;
  display: flex;
  flex-direction: column;
  max-height: 88vh;
  overflow: hidden;
  width: 100%;
}

.modal-card--md {
  max-width: 520px;
}

.modal-card--lg {
  max-width: 760px;
}

.modal-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 12px 16px;
  border-bottom: 1px solid var(--border-color, #dfd8cc);
}

.modal-header h2 {
  margin: 0;
  font-size: 16px;
}

.modal-close {
  border: none;
  background: none;
  font-size: 20px;
  cursor: pointer;
}

.modal-body {
  padding: 14px 16px;
  display: flex;
  flex-direction: column;
  gap: 12px;
  overflow-y: auto;
}

.modal-footer {
  padding: 10px 16px;
  border-top: 1px solid var(--border-color, #dfd8cc);
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 8px;
}

.form-field {
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 13px;
}

.form-grid-2 {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 10px;
}

.input-with-btn {
  display: flex;
  gap: 8px;
}

.input-with-btn .form-input {
  flex: 1;
}

.checkbox-field {
  display: flex;
  align-items: flex-start;
  gap: 8px;
  font-size: 13px;
  cursor: pointer;
}

.readonly-box,
.pkg-preview-box {
  display: flex;
  justify-content: space-between;
  padding: 8px 10px;
  border-radius: 5px;
  background: var(--dps-surface-2, #f7f4ed);
  font-size: 12px;
}

.readonly-label {
  color: var(--text-muted, #6b6257);
}

.text-danger {
  color: #b91c1c;
}

.remove-targets-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
  max-height: 140px;
  overflow-y: auto;
  padding: 8px;
  background: var(--dps-surface-2, #f7f4ed);
  border-radius: 5px;
}

.remove-target-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  font-size: 12px;
}

.mode-selector {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.mode-option {
  display: flex;
  align-items: flex-start;
  gap: 8px;
  padding: 8px 10px;
  border: 1px solid var(--border-color, #dfd8cc);
  border-radius: 5px;
  cursor: pointer;
  font-size: 12px;
}

.mode-option p {
  margin: 2px 0 0;
  color: var(--text-muted, #6b6257);
}

.mode-option--danger {
  border-color: #fca5a5;
}

.unbound-search-bar {
  display: flex;
  gap: 8px;
}

.unbound-search-bar .form-input {
  flex: 1;
}
</style>
