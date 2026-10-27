<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type { Material, RecipeSummary } from '@/contracts/domain'
import type {
  BoxFlowStage,
  InFlightLabelsResponse,
  InFlightLabelSummary,
  PalletRoute,
} from '@/contracts/production'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'

const { t } = useI18n()
const services = useServices()
const runtime = useRuntimeStore()

const labelsData = ref<InFlightLabelsResponse>({
  items: [],
  totalCount: 0,
  total: 0,
  pendingCount: 0,
  mesConnected: false,
})

const publishedRecipes = ref<RecipeSummary[]>([])
const activeMaterials = ref<Material[]>([])
const loading = ref(false)
const submitting = ref(false)
const error = ref<string | null>(null)
const actionMessage = ref<string | null>(null)

// 过滤筛选状态
const searchKeyword = ref('')
const selectedStatusFilter = ref<'ALL' | 'Pending' | 'Bound'>('ALL')
const selectedStageFilter = ref<string>('ALL')

// 新建/手动录入标签模态弹窗状态
const createModalOpen = ref(false)
const newBarcode = ref('')
const newMaterialCode = ref('')
const newLengthMm = ref<number | null>(null)
const newWidthMm = ref<number | null>(null)
const newHeightMm = ref<number | null>(null)
const newRecipeVersionId = ref('')
const newGrossWeightKg = ref<number | null>(null)
const newNetWeightKg = ref<number | null>(null)
const newMeasuredWeightKg = ref<number | null>(null)
const createShowAllRecipes = ref(false)

// 修改/编辑标签模态弹窗状态
const editModalOpen = ref(false)
const editTarget = ref<InFlightLabelSummary | null>(null)
const editMaterialCode = ref('')
const editLengthMm = ref<number | null>(null)
const editWidthMm = ref<number | null>(null)
const editHeightMm = ref<number | null>(null)
const editRecipeVersionId = ref('')
const editGrossWeightKg = ref<number | null>(null)
const editNetWeightKg = ref<number | null>(null)
const editMeasuredWeightKg = ref<number | null>(null)
const editShowAllRecipes = ref(false)

// 作废/移出确认弹窗状态
const removeModalOpen = ref(false)
const removeTarget = ref<InFlightLabelSummary | null>(null)
const removeReason = ref('')

// 快捷补录物料配方模态弹窗状态
const bindModalOpen = ref(false)
const bindTarget = ref<InFlightLabelSummary | null>(null)
const bindMaterialCode = ref('')
const bindLengthMm = ref<number | null>(null)
const bindWidthMm = ref<number | null>(null)
const bindHeightMm = ref<number | null>(null)
const bindRecipeVersionId = ref('')
const bindShowAllRecipes = ref(false)

// 模态弹窗内部专用错误提示
const createError = ref<string | null>(null)
const editError = ref<string | null>(null)
const bindError = ref<string | null>(null)
const removeError = ref<string | null>(null)

// 门禁权限
const bindGate = useCommandGate('Label.BindMaterial')
const createGate = useCommandGate('Label.Create')
const removeGate = useCommandGate('Label.Remove')
const updateGate = useCommandGate('Label.Update')

let requestGeneration = 0
let refreshTimer: number | null = null

const materialsMap = computed(() => new Map(activeMaterials.value.map((m) => [m.code, m])))

const eligibleRecipes = computed(() =>
  publishedRecipes.value.filter((item) => item.lifecycle === 'Published'),
)

// ---- 自适应配方与几何尺寸匹配规则引擎 ----
interface RecipeMatchCandidate {
  recipe: RecipeSummary
  isMatch: boolean
  matchType: 'exact' | 'rotated' | 'code_only' | 'none'
  score: number
  deviationMm: number
  desc: string
}

function resolveAdaptiveRecipes(
  materialCode: string | null | undefined,
  targetL: number | null | undefined,
  targetW: number | null | undefined,
  targetH: number | null | undefined,
  showAll = false,
  toleranceMm = 5.0,
): RecipeMatchCandidate[] {
  if (!eligibleRecipes.value.length) return []

  // 若未指定物料且未指定尺寸，或显式请求 showAll，返回全部可用配方
  if (showAll || (!materialCode && !targetL && !targetW && !targetH)) {
    return eligibleRecipes.value.map((recipe) => ({
      recipe,
      isMatch: true,
      matchType: 'none',
      score: 0.5,
      deviationMm: 0,
      desc: '',
    }))
  }

  const hasDimensions = !!(targetL && targetW && targetH && targetL > 0 && targetW > 0 && targetH > 0)
  const candidates: RecipeMatchCandidate[] = []

  for (const recipe of eligibleRecipes.value) {
    // 双向比对：产成品物料编码 或 外包装箱物料编码
    const isMaterialMatch = !!(
      materialCode &&
      (recipe.finishedMaterialCode === materialCode || recipe.packagingMaterialCode === materialCode)
    )

    if (!hasDimensions) {
      candidates.push({
        recipe,
        isMatch: isMaterialMatch,
        matchType: isMaterialMatch ? 'code_only' : 'none',
        score: isMaterialMatch ? 0.85 : 0.4,
        deviationMm: 0,
        desc: isMaterialMatch ? t('labels.matchCodeOnly') : '',
      })
      continue
    }

    // 参考包装尺寸（优先包装物料，兜底产成品物料）
    const pkgMat = materialsMap.value.get(recipe.packagingMaterialCode)
    const finMat = materialsMap.value.get(recipe.finishedMaterialCode)
    const refMat = pkgMat || finMat
    const rL = refMat?.lengthMm ?? refMat?.dimensionsMm?.length ?? null
    const rW = refMat?.widthMm ?? refMat?.dimensionsMm?.width ?? null
    const rH = refMat?.heightMm ?? refMat?.dimensionsMm?.height ?? null

    if (rL == null || rW == null || rH == null) {
      candidates.push({
        recipe,
        isMatch: isMaterialMatch,
        matchType: isMaterialMatch ? 'code_only' : 'none',
        score: isMaterialMatch ? 0.8 : 0.4,
        deviationMm: 0,
        desc: isMaterialMatch ? t('labels.matchCodeOnly') : '',
      })
      continue
    }

    // 几何尺寸容差与水平 90° 旋转等价判定
    const diffH = Math.abs(rH - targetH)
    const diffLDirect = Math.abs(rL - targetL)
    const diffWDirect = Math.abs(rW - targetW)
    const directMatch = diffH <= toleranceMm && diffLDirect <= toleranceMm && diffWDirect <= toleranceMm

    const diffLRotated = Math.abs(rL - targetW)
    const diffWRotated = Math.abs(rW - targetL)
    const rotatedMatch = diffH <= toleranceMm && diffLRotated <= toleranceMm && diffWRotated <= toleranceMm

    if (directMatch || rotatedMatch) {
      const dev = directMatch ? diffLDirect + diffWDirect + diffH : diffLRotated + diffWRotated + diffH
      const baseScore = isMaterialMatch ? 1.0 : 0.75
      candidates.push({
        recipe,
        isMatch: true,
        matchType: directMatch ? 'exact' : 'rotated',
        score: Math.max(0.6, baseScore - dev / (3 * toleranceMm)),
        deviationMm: dev,
        desc: directMatch ? t('labels.matchExact') : t('labels.matchRotated'),
      })
    } else {
      candidates.push({
        recipe,
        isMatch: isMaterialMatch,
        matchType: isMaterialMatch ? 'code_only' : 'none',
        score: isMaterialMatch ? 0.65 : 0.35,
        deviationMm: 999,
        desc: isMaterialMatch ? t('labels.matchCodeOnly') : '',
      })
    }
  }

  return candidates.sort((a, b) => {
    if (b.score !== a.score) return b.score - a.score
    if (a.deviationMm !== b.deviationMm) return a.deviationMm - b.deviationMm
    return b.recipe.revision - a.recipe.revision
  })
}

// 是否具备高置信度精确推荐配方
const hasNewRecipeExactMatch = computed(() => (newRecipeCandidates.value[0]?.score ?? 0) >= 0.85)
const hasEditRecipeExactMatch = computed(() => (editRecipeCandidates.value[0]?.score ?? 0) >= 0.85)
const hasBindRecipeExactMatch = computed(() => (bindRecipeCandidates.value[0]?.score ?? 0) >= 0.85)

// 动态计算创建弹窗的配方候选列表
const newRecipeCandidates = computed(() =>
  resolveAdaptiveRecipes(
    newMaterialCode.value,
    newLengthMm.value,
    newWidthMm.value,
    newHeightMm.value,
    createShowAllRecipes.value,
  ),
)

// 动态计算编辑弹窗的配方候选列表
const editRecipeCandidates = computed(() =>
  resolveAdaptiveRecipes(
    editMaterialCode.value,
    editLengthMm.value,
    editWidthMm.value,
    editHeightMm.value,
    editShowAllRecipes.value,
  ),
)

// 动态计算快捷补录弹窗的配方候选列表
const bindRecipeCandidates = computed(() =>
  resolveAdaptiveRecipes(
    bindMaterialCode.value,
    bindLengthMm.value,
    bindWidthMm.value,
    bindHeightMm.value,
    bindShowAllRecipes.value,
  ),
)

// 选中的物料详细实体
const selectedNewMaterial = computed(() =>
  newMaterialCode.value ? materialsMap.value.get(newMaterialCode.value) : null,
)
const selectedEditMaterial = computed(() =>
  editMaterialCode.value ? materialsMap.value.get(editMaterialCode.value) : null,
)
const selectedBindMaterial = computed(() =>
  bindMaterialCode.value ? materialsMap.value.get(bindMaterialCode.value) : null,
)

// 响应式多维过滤在途数据
const labelPage = ref(1)
const labelPageSize = ref(20)
const pagedItems = computed(() => {
  const start = (labelPage.value - 1) * labelPageSize.value
  return displayItems.value.slice(start, start + labelPageSize.value)
})

const displayItems = computed(() => {
  let list = labelsData.value.items
  const kw = searchKeyword.value.trim().toLowerCase()
  if (kw) {
    list = list.filter(
      (item) =>
        item.barcode.toLowerCase().includes(kw) ||
        (item.materialCode && item.materialCode.toLowerCase().includes(kw)) ||
        (item.materialName && item.materialName.toLowerCase().includes(kw)) ||
        (item.recipeCode && item.recipeCode.toLowerCase().includes(kw)),
    )
  }
  if (selectedStatusFilter.value !== 'ALL') {
    list = list.filter((item) => item.materialBindingStatus === selectedStatusFilter.value)
  }
  if (selectedStageFilter.value !== 'ALL') {
    list = list.filter((item) => item.stage === selectedStageFilter.value)
  }
  return list
})

onMounted(async () => {
  await Promise.all([loadLabels(), loadPublishedRecipes(), loadActiveMaterials()])
  refreshTimer = window.setInterval(() => {
    void loadLabels()
  }, 4_000)
})

onBeforeUnmount(() => {
  requestGeneration += 1
  if (refreshTimer !== null) {
    window.clearInterval(refreshTimer)
    refreshTimer = null
  }
})

watch(
  () => runtime.boxFlowProjectionRevision,
  () => void loadLabels(),
)

async function loadLabels(): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  try {
    const res = await services.query.inFlightLabels()
    if (generation !== requestGeneration) return
    labelsData.value = {
      ...res,
      totalCount: res.totalCount,
      total: res.totalCount,
    }
    error.value = null
  } catch (cause) {
    if (generation === requestGeneration) {
      error.value = message(cause, '在途标签数据获取失败')
    }
  } finally {
    if (generation === requestGeneration) {
      loading.value = false
    }
  }
}

async function loadPublishedRecipes(): Promise<void> {
  try {
    const page = await services.query.recipes({
      page: 1,
      pageSize: 200,
      lifecycle: 'Published',
    })
    publishedRecipes.value = page.items
  } catch (cause) {
    console.warn('获取已发布配方失败', cause)
  }
}

async function loadActiveMaterials(): Promise<void> {
  try {
    const page = await services.query.materials({
      page: 1,
      pageSize: 200,
      status: 'Active',
    })
    activeMaterials.value = page.items
  } catch (cause) {
    console.warn('获取物料列表失败', cause)
  }
}

// ---- 格式化与联动工具函数 ----
function formatDimensions(mat: Material | null | undefined): string {
  if (!mat) return '—'
  const l = mat.lengthMm ?? mat.dimensionsMm?.length ?? null
  const w = mat.widthMm ?? mat.dimensionsMm?.width ?? null
  const h = mat.heightMm ?? mat.dimensionsMm?.height ?? null
  if (l != null && w != null && h != null) {
    return `${String(l)}×${String(w)}×${String(h)} mm`
  }
  return '—'
}

// 物料选择变更处理
function onNewMaterialSelected(code: string): void {
  newMaterialCode.value = code
  createShowAllRecipes.value = false
  if (!code) {
    newLengthMm.value = null
    newWidthMm.value = null
    newHeightMm.value = null
    newRecipeVersionId.value = ''
    return
  }
  const mat = materialsMap.value.get(code)
  if (mat) {
    newLengthMm.value = mat.lengthMm ?? mat.dimensionsMm?.length ?? null
    newWidthMm.value = mat.widthMm ?? mat.dimensionsMm?.width ?? null
    newHeightMm.value = mat.heightMm ?? mat.dimensionsMm?.height ?? null

    // 联动重量
    if (mat.tareWeightKg && mat.tareWeightKg > 0) {
      newNetWeightKg.value = mat.tareWeightKg
      if (newGrossWeightKg.value == null) {
        newGrossWeightKg.value = Number((mat.tareWeightKg * 1.05).toFixed(2))
      }
    }

    // 唯一匹配智能自适应选中
    const cands = resolveAdaptiveRecipes(code, newLengthMm.value, newWidthMm.value, newHeightMm.value)
    const top = cands[0]
    if (top) {
      newRecipeVersionId.value = top.recipe.id
      syncRecipeWeight(top.recipe, 'create')
    } else {
      newRecipeVersionId.value = ''
    }
  }
}

function onNewDimensionsChange(): void {
  const cands = resolveAdaptiveRecipes(
    newMaterialCode.value,
    newLengthMm.value,
    newWidthMm.value,
    newHeightMm.value,
    createShowAllRecipes.value,
  )
  const top = cands[0]
  if (top) {
    if (cands.length === 1 || !cands.some((c) => c.recipe.id === newRecipeVersionId.value)) {
      newRecipeVersionId.value = top.recipe.id
      syncRecipeWeight(top.recipe, 'create')
    }
  } else {
    newRecipeVersionId.value = ''
  }
}

function onEditMaterialSelected(code: string): void {
  editMaterialCode.value = code
  editShowAllRecipes.value = false
  if (!code) {
    editLengthMm.value = null
    editWidthMm.value = null
    editHeightMm.value = null
    editRecipeVersionId.value = ''
    return
  }
  const mat = materialsMap.value.get(code)
  if (mat) {
    editLengthMm.value = mat.lengthMm ?? mat.dimensionsMm?.length ?? null
    editWidthMm.value = mat.widthMm ?? mat.dimensionsMm?.width ?? null
    editHeightMm.value = mat.heightMm ?? mat.dimensionsMm?.height ?? null

    if (mat.tareWeightKg && mat.tareWeightKg > 0) {
      editNetWeightKg.value = mat.tareWeightKg
      if (editGrossWeightKg.value == null) {
        editGrossWeightKg.value = Number((mat.tareWeightKg * 1.05).toFixed(2))
      }
    }

    const cands = resolveAdaptiveRecipes(code, editLengthMm.value, editWidthMm.value, editHeightMm.value)
    const top = cands[0]
    if (top) {
      editRecipeVersionId.value = top.recipe.id
      syncRecipeWeight(top.recipe, 'edit')
    } else {
      editRecipeVersionId.value = ''
    }
  }
}

function onEditDimensionsChange(): void {
  const cands = resolveAdaptiveRecipes(
    editMaterialCode.value,
    editLengthMm.value,
    editWidthMm.value,
    editHeightMm.value,
    editShowAllRecipes.value,
  )
  const top = cands[0]
  if (top) {
    if (cands.length === 1 || !cands.some((c) => c.recipe.id === editRecipeVersionId.value)) {
      editRecipeVersionId.value = top.recipe.id
      syncRecipeWeight(top.recipe, 'edit')
    }
  } else {
    editRecipeVersionId.value = ''
  }
}

function onBindMaterialSelected(code: string): void {
  bindMaterialCode.value = code
  bindShowAllRecipes.value = false
  if (!code) {
    bindLengthMm.value = null
    bindWidthMm.value = null
    bindHeightMm.value = null
    bindRecipeVersionId.value = ''
    return
  }
  const mat = materialsMap.value.get(code)
  if (mat) {
    bindLengthMm.value = mat.lengthMm ?? mat.dimensionsMm?.length ?? null
    bindWidthMm.value = mat.widthMm ?? mat.dimensionsMm?.width ?? null
    bindHeightMm.value = mat.heightMm ?? mat.dimensionsMm?.height ?? null

    const cands = resolveAdaptiveRecipes(code, bindLengthMm.value, bindWidthMm.value, bindHeightMm.value)
    const top = cands[0]
    if (top) {
      bindRecipeVersionId.value = top.recipe.id
    } else {
      bindRecipeVersionId.value = ''
    }
  }
}

function onBindDimensionsChange(): void {
  const cands = resolveAdaptiveRecipes(
    bindMaterialCode.value,
    bindLengthMm.value,
    bindWidthMm.value,
    bindHeightMm.value,
    bindShowAllRecipes.value,
  )
  const top = cands[0]
  if (top) {
    if (cands.length === 1 || !cands.some((c) => c.recipe.id === bindRecipeVersionId.value)) {
      bindRecipeVersionId.value = top.recipe.id
    }
  } else {
    bindRecipeVersionId.value = ''
  }
}

function syncRecipeWeight(recipe: RecipeSummary, mode: 'create' | 'edit'): void {
  if (recipe.nominalPackedUnitWeightKg && recipe.nominalPackedUnitWeightKg > 0) {
    if (mode === 'create') {
      newGrossWeightKg.value = recipe.nominalPackedUnitWeightKg
      if (newNetWeightKg.value == null) {
        newNetWeightKg.value = Number((recipe.nominalPackedUnitWeightKg * 0.95).toFixed(2))
      }
    } else {
      editGrossWeightKg.value = recipe.nominalPackedUnitWeightKg
      if (editNetWeightKg.value == null) {
        editNetWeightKg.value = Number((recipe.nominalPackedUnitWeightKg * 0.95).toFixed(2))
      }
    }
  }
}

function onNewRecipeChange(recipeId: string): void {
  const recipe = publishedRecipes.value.find((r) => r.id === recipeId)
  if (recipe) {
    syncRecipeWeight(recipe, 'create')
  }
}

function onEditRecipeChange(recipeId: string): void {
  const recipe = publishedRecipes.value.find((r) => r.id === recipeId)
  if (recipe) {
    syncRecipeWeight(recipe, 'edit')
  }
}

async function reconcile(commandId: string, maxAttempts = 150): Promise<CommandStatus> {
  for (let attempt = 0; attempt < maxAttempts; attempt += 1) {
    const current = await services.commands.get(commandId)
    if (['Completed', 'Rejected', 'Failed', 'TimedOut', 'Cancelled', 'Unknown'].includes(current.state)) {
      return current
    }
    await new Promise((resolve) => window.setTimeout(resolve, 100))
  }
  throw new Error('命令执行等待超时，服务端仍在处理中。')
}

function resolveTerminalError(terminal: CommandStatus, fallback: string): string {
  if (terminal.failureDetail) return terminal.failureDetail
  if (terminal.failureCode) return `[${terminal.failureCode}] ${fallback}`
  return fallback
}

// ---- 新建/手动录入标签流程 ----
function openCreateModal(): void {
  newBarcode.value = ''
  newMaterialCode.value = ''
  newLengthMm.value = null
  newWidthMm.value = null
  newHeightMm.value = null
  newRecipeVersionId.value = ''
  newGrossWeightKg.value = null
  newNetWeightKg.value = null
  newMeasuredWeightKg.value = null
  createShowAllRecipes.value = false
  createError.value = null
  createModalOpen.value = true
  actionMessage.value = null
  error.value = null
}

function closeCreateModal(): void {
  createModalOpen.value = false
  createError.value = null
}

async function submitCreateLabel(): Promise<void> {
  const barcode = newBarcode.value.trim()
  if (!barcode) {
    createError.value = t('labels.createBarcodeRequired')
    return
  }
  submitting.value = true
  createError.value = null
  error.value = null
  actionMessage.value = null

  try {
    await services.auth.refreshAntiforgery()
    const commandId = crypto.randomUUID()
    await services.commands.submit('Label.Create', {
      commandId,
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode,
        recipeVersionId: newRecipeVersionId.value || null,
        grossWeightKg: newGrossWeightKg.value,
        netWeightKg: newNetWeightKg.value,
        measuredWeightKg: newMeasuredWeightKg.value,
      },
    })
    const terminal = await reconcile(commandId)
    if (terminal.state !== 'Completed') {
      throw new Error(resolveTerminalError(terminal, t('labels.createFailed')))
    }
    actionMessage.value = `${t('labels.createSuccess')}（${barcode}）`
    closeCreateModal()
    await loadLabels()
  } catch (cause) {
    const errText = message(cause, t('labels.createFailed'))
    createError.value = errText
    error.value = errText
  } finally {
    submitting.value = false
  }
}

// ---- 修改/换绑标签流程 ----
function openEditModal(item: InFlightLabelSummary): void {
  editTarget.value = item
  editShowAllRecipes.value = false
  editError.value = null

  // 初始化物料与尺寸
  const matCode = item.materialCode || ''
  editMaterialCode.value = matCode
  const mat = materialsMap.value.get(matCode)
  if (mat) {
    editLengthMm.value = mat.lengthMm ?? mat.dimensionsMm?.length ?? null
    editWidthMm.value = mat.widthMm ?? mat.dimensionsMm?.width ?? null
    editHeightMm.value = mat.heightMm ?? mat.dimensionsMm?.height ?? null
  } else {
    editLengthMm.value = null
    editWidthMm.value = null
    editHeightMm.value = null
  }

  // 查找匹配的配方ID
  const matched = publishedRecipes.value.find((r) => r.code === item.recipeCode)
  editRecipeVersionId.value = matched?.id ?? eligibleRecipes.value[0]?.id ?? ''
  editGrossWeightKg.value = item.grossWeightKg
  editNetWeightKg.value = item.netWeightKg
  editMeasuredWeightKg.value = item.weightKg ?? item.measuredWeightKg ?? null
  editModalOpen.value = true
  actionMessage.value = null
  error.value = null
}

function closeEditModal(): void {
  editModalOpen.value = false
  editTarget.value = null
  editError.value = null
}

async function submitUpdateLabel(): Promise<void> {
  if (!editTarget.value) return
  submitting.value = true
  editError.value = null
  error.value = null
  actionMessage.value = null

  try {
    await services.auth.refreshAntiforgery()
    const commandId = crypto.randomUUID()
    await services.commands.submit('Label.Update', {
      commandId,
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode: editTarget.value.barcode,
        recipeVersionId: editRecipeVersionId.value || null,
        grossWeightKg: editGrossWeightKg.value,
        netWeightKg: editNetWeightKg.value,
        measuredWeightKg: editMeasuredWeightKg.value,
      },
    })
    const terminal = await reconcile(commandId)
    if (terminal.state !== 'Completed') {
      throw new Error(resolveTerminalError(terminal, t('labels.updateFailed')))
    }
    actionMessage.value = `${t('labels.updateSuccess')}（${editTarget.value.barcode}）`
    closeEditModal()
    await loadLabels()
  } catch (cause) {
    const errText = message(cause, t('labels.updateFailed'))
    editError.value = errText
    error.value = errText
  } finally {
    submitting.value = false
  }
}

// ---- 作废/移出在途纸箱流程 ----
function openRemoveModal(item: InFlightLabelSummary): void {
  removeTarget.value = item
  removeReason.value = ''
  removeError.value = null
  removeModalOpen.value = true
  actionMessage.value = null
  error.value = null
}

function closeRemoveModal(): void {
  removeModalOpen.value = false
  removeTarget.value = null
  removeError.value = null
}

async function submitRemoveLabel(): Promise<void> {
  if (!removeTarget.value) return
  submitting.value = true
  removeError.value = null
  error.value = null
  actionMessage.value = null

  try {
    await services.auth.refreshAntiforgery()
    const commandId = crypto.randomUUID()
    await services.commands.submit('Label.Remove', {
      commandId,
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode: removeTarget.value.barcode,
        reason: removeReason.value.trim() || undefined,
      },
    })
    const terminal = await reconcile(commandId)
    if (terminal.state !== 'Completed') {
      throw new Error(resolveTerminalError(terminal, t('labels.removeFailed')))
    }
    actionMessage.value = `${t('labels.removeSuccess')}（${removeTarget.value.barcode}）`
    closeRemoveModal()
    await loadLabels()
  } catch (cause) {
    const errText = message(cause, t('labels.removeFailed'))
    removeError.value = errText
    error.value = errText
  } finally {
    submitting.value = false
  }
}

// ---- 快捷补录物料流程 ----
function openBindModal(item: InFlightLabelSummary): void {
  bindTarget.value = item
  bindShowAllRecipes.value = false
  bindError.value = null
  const matCode = item.materialCode || ''
  bindMaterialCode.value = matCode
  const mat = materialsMap.value.get(matCode)
  if (mat) {
    bindLengthMm.value = mat.lengthMm ?? mat.dimensionsMm?.length ?? null
    bindWidthMm.value = mat.widthMm ?? mat.dimensionsMm?.width ?? null
    bindHeightMm.value = mat.heightMm ?? mat.dimensionsMm?.height ?? null
  } else {
    bindLengthMm.value = null
    bindWidthMm.value = null
    bindHeightMm.value = null
  }

  const cands = resolveAdaptiveRecipes(matCode, bindLengthMm.value, bindWidthMm.value, bindHeightMm.value)
  bindRecipeVersionId.value = cands[0]?.recipe.id ?? eligibleRecipes.value[0]?.id ?? ''
  bindModalOpen.value = true
  actionMessage.value = null
  error.value = null
}

function closeBindModal(): void {
  bindModalOpen.value = false
  bindTarget.value = null
  bindRecipeVersionId.value = ''
  bindError.value = null
}

async function submitBindMaterial(): Promise<void> {
  if (!bindTarget.value || !bindRecipeVersionId.value) return
  submitting.value = true
  bindError.value = null
  error.value = null
  actionMessage.value = null

  try {
    await services.auth.refreshAntiforgery()
    const commandId = crypto.randomUUID()
    await services.commands.submit('Label.BindMaterial', {
      commandId,
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode: bindTarget.value.barcode,
        recipeVersionId: bindRecipeVersionId.value,
      },
    })
    const terminal = await reconcile(commandId)
    if (terminal.state !== 'Completed') {
      throw new Error(resolveTerminalError(terminal, t('labels.bindFailed')))
    }
    actionMessage.value = `${t('labels.bindSuccess')}（${bindTarget.value.barcode}）`
    closeBindModal()
    await loadLabels()
  } catch (cause) {
    const errText = message(cause, t('labels.bindFailed'))
    bindError.value = errText
    error.value = errText
  } finally {
    submitting.value = false
  }
}

// ---- 辅助逻辑与展示 ----
function canRemove(item: InFlightLabelSummary): boolean {
  return !['Picking', 'HeldByRobot', 'Placing', 'Placed', 'RejectedNg'].includes(item.stage)
}

function canEdit(item: InFlightLabelSummary): boolean {
  return !['Picking', 'HeldByRobot', 'Placing', 'Placed', 'RejectedNg'].includes(item.stage)
}

function routeText(route: PalletRoute | null): string {
  if (route === 'Upper') return t('labels.upperRoute')
  if (route === 'Lower') return t('labels.lowerRoute')
  if (route === 'Manual') return t('labels.manualRoute')
  return '—'
}

function stageText(stage: BoxFlowStage): string {
  switch (stage) {
    case 'Identified':
      return t('labels.stageIdentified')
    case 'Weighing':
      return t('labels.stageWeighing')
    case 'Judged':
      return t('labels.stageJudged')
    case 'Weighed':
      return t('labels.stageWeighed')
    case 'RejectedNg':
      return t('labels.stageRejectedNg')
    case 'Routing':
      return t('labels.stageRouting')
    case 'RouteCommitted':
      return t('labels.stageRouteCommitted')
    case 'Routed':
      return t('labels.stageRouted')
    case 'Picking':
      return t('labels.stagePicking')
    case 'HeldByRobot':
      return t('labels.stageHeldByRobot')
    case 'Placing':
      return t('labels.stagePlacing')
    case 'Placed':
      return t('labels.stagePlaced')
    case 'Blocked':
      return t('labels.stageBlocked')
    default:
      return stage
  }
}

function stageTone(stage: BoxFlowStage): 'neutral' | 'info' | 'success' | 'warning' | 'danger' {
  switch (stage) {
    case 'Blocked':
    case 'RejectedNg':
      return 'danger'
    case 'Placed':
      return 'success'
    case 'Routing':
    case 'RouteCommitted':
    case 'Routed':
    case 'Picking':
    case 'HeldByRobot':
    case 'Placing':
      return 'info'
    default:
      return 'neutral'
  }
}

function weightDisplay(val: number | null | undefined): string {
  return val !== null && val !== undefined ? `${val.toFixed(2)} kg` : '—'
}

function message(cause: unknown, fallback: string): string {
  if (cause instanceof ApplicationError) {
    return `${cause.problem.code}：${cause.problem.detail || cause.problem.title}`
  }
  return cause instanceof Error ? cause.message : fallback
}
</script>

<template>
  <div class="page labels-page">
    <header class="page-head">
      <div>
        <h1>{{ t('labels.title') }}</h1>
      </div>
      <div class="page-actions">
        <IndustrialButton
          variant="primary"
          size="compact"
          :disabled="!createGate.allowed"
          @click="openCreateModal"
        >
          + {{ t('labels.createLabel') }}
        </IndustrialButton>
        <IndustrialButton variant="default" size="compact" :loading="loading" @click="loadLabels">
          {{ t('common.refresh') }}
        </IndustrialButton>
      </div>
    </header>

    <!-- 待补录告警横幅 -->
    <div v-if="labelsData.pendingCount > 0" class="pending-warning-banner" role="alert">
      <div class="banner-icon">
        <svg viewBox="0 0 24 24" width="20" height="20" fill="currentColor">
          <path d="M12 2L1 21h22L12 2zm1 14h-2v-2h2v2zm0-4h-2V8h2v4z" />
        </svg>
      </div>
      <div class="banner-content">
        <strong>{{ t('labels.pendingWarning', { count: labelsData.pendingCount }) }}</strong>
      </div>
    </div>

    <!-- 统计指示行 -->
    <div class="summary-cards">
      <div class="summary-card">
        <span class="card-label">{{ t('labels.totalInFlight') }}</span>
        <span class="card-value font-mono">{{ labelsData.totalCount }}</span>
      </div>

      <div class="summary-card" :class="{ 'card-warn': labelsData.pendingCount > 0 }">
        <span class="card-label">{{ t('labels.pendingCount') }}</span>
        <span class="card-value font-mono">{{ labelsData.pendingCount }}</span>
      </div>

      <div class="summary-card">
        <span class="card-label">{{ t('labels.mesStatusTitle') }}</span>
        <div class="mes-status">
          <span
            class="status-indicator"
            :class="labelsData.mesConnected ? 'indicator-online' : 'indicator-offline'"
          />
          <span class="status-text">
            {{ labelsData.mesConnected ? t('labels.mesConnected') : t('labels.mesDisconnected') }}
          </span>
        </div>
      </div>
    </div>

    <!-- 提示与反馈 -->
    <p v-if="error" class="inline-alert error-alert" role="alert">{{ error }}</p>
    <p v-if="actionMessage" class="inline-alert success-alert" role="status">{{ actionMessage }}</p>

    <!-- 主表格卡片与检索栏 -->
    <section class="card table-card">
      <div class="card__head flex-between">
        <div class="head-left">
          <span class="head-title">{{ t('labels.tableTitle') }}</span>
          <span class="badge-total">{{ t('labels.boxCount', { count: displayItems.length }) }}</span>
        </div>

        <!-- 过滤与搜索控件区 -->
        <div class="filter-toolbar">
          <div class="search-box">
            <input
              v-model="searchKeyword"
              type="text"
              class="form-input search-input"
              :placeholder="t('labels.searchPlaceholder')"
            />
          </div>

          <div class="filter-item">
            <select v-model="selectedStatusFilter" class="form-select filter-select">
              <option value="ALL">{{ t('labels.filterAll') }}</option>
              <option value="Pending">{{ t('labels.pending') }}</option>
              <option value="Bound">{{ t('labels.bound') }}</option>
            </select>
          </div>

          <div class="filter-item">
            <select v-model="selectedStageFilter" class="form-select filter-select">
              <option value="ALL">{{ t('labels.filterAllStages') }}</option>
              <option value="Identified">{{ t('labels.stageIdentified') }}</option>
              <option value="Weighing">{{ t('labels.stageWeighing') }}</option>
              <option value="Judged">{{ t('labels.stageJudged') }}</option>
              <option value="Weighed">{{ t('labels.stageWeighed') }}</option>
              <option value="Routing">{{ t('labels.stageRouting') }}</option>
              <option value="RouteCommitted">{{ t('labels.stageRouteCommitted') }}</option>
              <option value="Routed">{{ t('labels.stageRouted') }}</option>
              <option value="Picking">{{ t('labels.stagePicking') }}</option>
              <option value="HeldByRobot">{{ t('labels.stageHeldByRobot') }}</option>
              <option value="Placing">{{ t('labels.stagePlacing') }}</option>
            </select>
          </div>
        </div>
      </div>

      <div class="table-container">
        <table class="labels-table" :aria-busy="loading">
          <thead>
            <tr>
              <th>{{ t('labels.barcode') }}</th>
              <th>{{ t('labels.identifiedAt') }}</th>
              <th>{{ t('labels.grossWeight') }}</th>
              <th>{{ t('labels.netWeight') }}</th>
              <th>{{ t('labels.measuredWeight') }}</th>
              <th>{{ t('labels.stage') }}</th>
              <th>{{ t('labels.bindingStatus') }}</th>
              <th>{{ t('labels.recipeCode') }}</th>
              <th>{{ t('labels.route') }}</th>
              <th class="actions-col">{{ t('common.actions') }}</th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="item in pagedItems"
              :key="item.barcode"
              :class="{ 'row-pending': item.materialBindingStatus === 'Pending' }"
            >
              <td class="font-mono barcode-cell">{{ item.barcode }}</td>
              <td class="font-mono time-cell">{{ item.identifiedAt }}</td>
              <td class="font-mono weight-cell">{{ weightDisplay(item.grossWeightKg) }}</td>
              <td class="font-mono weight-cell">{{ weightDisplay(item.netWeightKg) }}</td>
              <td class="font-mono weight-cell">
                {{ weightDisplay(item.weightKg ?? item.measuredWeightKg) }}
              </td>
              <td>
                <StatusTag :tone="stageTone(item.stage)" :label="stageText(item.stage)" />
              </td>
              <td>
                <StatusTag
                  :tone="item.materialBindingStatus === 'Pending' ? 'warning' : 'success'"
                  :label="item.materialBindingStatus === 'Pending' ? t('labels.pending') : t('labels.bound')"
                />
              </td>
              <td class="font-mono">
                <span v-if="item.materialName || item.recipeCode">
                  {{ item.materialName || item.recipeCode }}
                </span>
                <span v-else class="text-muted">{{ t('labels.unbound') }}</span>
              </td>
              <td>
                <span
                  class="route-badge"
                  :class="{
                    'route-manual': item.route === 'Manual',
                    'route-upper': item.route === 'Upper',
                    'route-lower': item.route === 'Lower',
                  }"
                >
                  {{ routeText(item.route) }}
                </span>
              </td>
              <td class="actions-col">
                <div class="row-actions">
                  <!-- 快捷关联配方 -->
                  <IndustrialButton
                    v-if="item.materialBindingStatus === 'Pending'"
                    variant="primary"
                    size="dense"
                    :disabled="!bindGate.allowed"
                    @click="openBindModal(item)"
                  >
                    {{ t('labels.bindMaterial') }}
                  </IndustrialButton>

                  <!-- 修改换绑 -->
                  <IndustrialButton
                    variant="default"
                    size="dense"
                    :disabled="!updateGate.allowed || !canEdit(item)"
                    :title="canEdit(item) ? '' : '机械手作业中禁止修改'"
                    @click="openEditModal(item)"
                  >
                    {{ t('labels.editLabel') }}
                  </IndustrialButton>

                  <!-- 作废移出 -->
                  <IndustrialButton
                    variant="danger"
                    size="dense"
                    :disabled="!removeGate.allowed || !canRemove(item)"
                    :title="canRemove(item) ? '' : '机械手作业中严禁移除'"
                    @click="openRemoveModal(item)"
                  >
                    {{ t('labels.removeLabel') }}
                  </IndustrialButton>
                </div>
              </td>
            </tr>
            <tr v-if="!loading && displayItems.length === 0">
              <td colspan="10" class="empty-state">{{ t('labels.emptyText') }}</td>
            </tr>
          </tbody>
        </table>
      </div>
      <footer class="pager">
        <IndustrialPagination
          :page="labelPage"
          :page-size="labelPageSize"
          :total="displayItems.length"
          :loading="loading"
          unit-label="箱"
          layout="full"
          @update:page="(p) => (labelPage = p)"
          @update:page-size="
            (s) => {
              labelPageSize = s
              labelPage = 1
            }
          "
        />
      </footer>
    </section>

    <!-- 1. 新建/手动录入标签模态弹窗 -->
    <div
      v-if="createModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-labelledby="create-modal-title"
    >
      <div class="modal-card">
        <header class="modal-header">
          <h2 id="create-modal-title">{{ t('labels.createLabelTitle') }}</h2>
          <button class="modal-close" aria-label="关闭" @click="closeCreateModal">×</button>
        </header>

        <div class="modal-body">
          <p v-if="createError" class="inline-alert error-alert" role="alert">{{ createError }}</p>
          <!-- 条码录入 -->
          <div class="form-group">
            <label for="create-barcode" class="form-label">{{ t('labels.barcode') }} *</label>
            <input
              id="create-barcode"
              v-model="newBarcode"
              type="text"
              class="form-input"
              :placeholder="t('labels.createBarcodePlaceholder')"
            />
          </div>

          <!-- 物料信息选择 -->
          <div class="form-group">
            <div class="form-label-row">
              <label for="create-material" class="form-label">{{ t('labels.selectMaterial') }}</label>
              <button
                v-if="newMaterialCode"
                type="button"
                class="btn-text"
                @click="onNewMaterialSelected('')"
              >
                {{ t('labels.clearMaterial') }}
              </button>
            </div>
            <select
              id="create-material"
              v-model="newMaterialCode"
              class="form-select"
              @change="onNewMaterialSelected(newMaterialCode)"
            >
              <option value="">{{ t('labels.selectMaterialPlaceholder') }}</option>
              <option v-for="mat in activeMaterials" :key="mat.id" :value="mat.code">
                [{{ mat.code }}] {{ mat.name }} ({{ formatDimensions(mat) }})
              </option>
            </select>
          </div>

          <!-- 选中物料详细卡片 -->
          <div v-if="selectedNewMaterial" class="material-info-card">
            <div class="material-info-grid">
              <div class="info-item">
                <span class="info-label">{{ t('labels.materialCode') }}:</span>
                <span class="info-value font-mono">{{ selectedNewMaterial.code }}</span>
              </div>
              <div class="info-item">
                <span class="info-label">{{ t('labels.materialName') }}:</span>
                <span class="info-value">{{ selectedNewMaterial.name }}</span>
              </div>
              <div v-if="selectedNewMaterial.spec" class="info-item">
                <span class="info-label">{{ t('labels.materialSpec') }}:</span>
                <span class="info-value">{{ selectedNewMaterial.spec }}</span>
              </div>
              <div class="info-item">
                <span class="info-label">{{ t('labels.nominalDimensions') }}:</span>
                <span class="info-value font-mono">{{ formatDimensions(selectedNewMaterial) }}</span>
              </div>
            </div>
          </div>

          <!-- 长宽高尺寸微调 -->
          <div class="form-group">
            <label class="form-label">{{ t('labels.dimensionsMm') }}</label>
            <div class="form-grid-3">
              <div>
                <input
                  id="create-length"
                  v-model.number="newLengthMm"
                  type="number"
                  step="1"
                  min="1"
                  class="form-input font-mono"
                  placeholder="长 (mm)"
                  @input="onNewDimensionsChange"
                />
              </div>
              <div>
                <input
                  id="create-width"
                  v-model.number="newWidthMm"
                  type="number"
                  step="1"
                  min="1"
                  class="form-input font-mono"
                  placeholder="宽 (mm)"
                  @input="onNewDimensionsChange"
                />
              </div>
              <div>
                <input
                  id="create-height"
                  v-model.number="newHeightMm"
                  type="number"
                  step="1"
                  min="1"
                  class="form-input font-mono"
                  placeholder="高 (mm)"
                  @input="onNewDimensionsChange"
                />
              </div>
            </div>
          </div>

          <!-- 码垛配方 -->
          <div class="form-group">
            <div class="form-label-row">
              <label for="create-recipe" class="form-label">{{ t('labels.selectRecipe') }}</label>
              <span v-if="hasNewRecipeExactMatch" class="badge-auto-select">
                ✓ {{ t('labels.autoSelectedTip') }}
              </span>
            </div>

            <div v-if="newMaterialCode && !hasNewRecipeExactMatch" class="empty-candidate-alert">
              <span>{{ t('labels.noMatchingRecipeForDimensions') }}</span>
            </div>

            <select
              id="create-recipe"
              v-model="newRecipeVersionId"
              class="form-select"
              @change="onNewRecipeChange(newRecipeVersionId)"
            >
              <option value="">{{ t('labels.selectRecipePlaceholder') }}</option>
              <option v-for="cand in newRecipeCandidates" :key="cand.recipe.id" :value="cand.recipe.id">
                {{ cand.recipe.code }} - {{ cand.recipe.name }} (修订 {{ cand.recipe.revision }})
                {{ cand.desc ? ` [${cand.desc}]` : '' }}
              </option>
            </select>
          </div>

          <!-- 重量参数录入：标称毛重、标称净重、实测称重 -->
          <div class="form-grid-3">
            <div class="form-group">
              <label for="create-gross" class="form-label">{{ t('labels.grossWeight') }}</label>
              <input
                id="create-gross"
                v-model.number="newGrossWeightKg"
                type="number"
                step="0.01"
                min="0"
                class="form-input font-mono"
                placeholder="例如 12.50"
              />
            </div>
            <div class="form-group">
              <label for="create-net" class="form-label">{{ t('labels.netWeight') }}</label>
              <input
                id="create-net"
                v-model.number="newNetWeightKg"
                type="number"
                step="0.01"
                min="0"
                class="form-input font-mono"
                placeholder="例如 11.50"
              />
            </div>
            <div class="form-group">
              <label for="create-measured" class="form-label">{{ t('labels.measuredWeight') }}</label>
              <input
                id="create-measured"
                v-model.number="newMeasuredWeightKg"
                type="number"
                step="0.01"
                min="0"
                class="form-input font-mono"
                placeholder="例如 12.48"
              />
            </div>
          </div>
        </div>

        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" :disabled="submitting" @click="closeCreateModal">
            {{ t('common.cancel') }}
          </IndustrialButton>
          <IndustrialButton
            variant="primary"
            size="compact"
            :loading="submitting"
            :disabled="!newBarcode.trim() || !createGate.allowed"
            @click="submitCreateLabel"
          >
            {{ t('common.confirm') }}
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 2. 修改标签与换绑物料模态弹窗 -->
    <div
      v-if="editModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-labelledby="edit-modal-title"
    >
      <div class="modal-card">
        <header class="modal-header">
          <h2 id="edit-modal-title">{{ t('labels.editLabelTitle') }}</h2>
          <button class="modal-close" aria-label="关闭" @click="closeEditModal">×</button>
        </header>

        <div class="modal-body">
          <p v-if="editError" class="inline-alert error-alert" role="alert">{{ editError }}</p>
          <div class="form-row">
            <span class="form-label">{{ t('labels.barcode') }}</span>
            <span class="form-value font-mono">{{ editTarget?.barcode }}</span>
          </div>

          <!-- 物料信息选择 -->
          <div class="form-group">
            <div class="form-label-row">
              <label for="edit-material" class="form-label">{{ t('labels.selectMaterial') }}</label>
              <button
                v-if="editMaterialCode"
                type="button"
                class="btn-text"
                @click="onEditMaterialSelected('')"
              >
                {{ t('labels.clearMaterial') }}
              </button>
            </div>
            <select
              id="edit-material"
              v-model="editMaterialCode"
              class="form-select"
              @change="onEditMaterialSelected(editMaterialCode)"
            >
              <option value="">{{ t('labels.selectMaterialPlaceholder') }}</option>
              <option v-for="mat in activeMaterials" :key="mat.id" :value="mat.code">
                [{{ mat.code }}] {{ mat.name }} ({{ formatDimensions(mat) }})
              </option>
            </select>
          </div>

          <!-- 选中物料详细卡片 -->
          <div v-if="selectedEditMaterial" class="material-info-card">
            <div class="material-info-grid">
              <div class="info-item">
                <span class="info-label">{{ t('labels.materialCode') }}:</span>
                <span class="info-value font-mono">{{ selectedEditMaterial.code }}</span>
              </div>
              <div class="info-item">
                <span class="info-label">{{ t('labels.materialName') }}:</span>
                <span class="info-value">{{ selectedEditMaterial.name }}</span>
              </div>
              <div v-if="selectedEditMaterial.spec" class="info-item">
                <span class="info-label">{{ t('labels.materialSpec') }}:</span>
                <span class="info-value">{{ selectedEditMaterial.spec }}</span>
              </div>
              <div class="info-item">
                <span class="info-label">{{ t('labels.nominalDimensions') }}:</span>
                <span class="info-value font-mono">{{ formatDimensions(selectedEditMaterial) }}</span>
              </div>
            </div>
          </div>

          <!-- 长宽高尺寸微调 -->
          <div class="form-group">
            <label class="form-label">{{ t('labels.dimensionsMm') }}</label>
            <div class="form-grid-3">
              <div>
                <input
                  id="edit-length"
                  v-model.number="editLengthMm"
                  type="number"
                  step="1"
                  min="1"
                  class="form-input font-mono"
                  placeholder="长 (mm)"
                  @input="onEditDimensionsChange"
                />
              </div>
              <div>
                <input
                  id="edit-width"
                  v-model.number="editWidthMm"
                  type="number"
                  step="1"
                  min="1"
                  class="form-input font-mono"
                  placeholder="宽 (mm)"
                  @input="onEditDimensionsChange"
                />
              </div>
              <div>
                <input
                  id="edit-height"
                  v-model.number="editHeightMm"
                  type="number"
                  step="1"
                  min="1"
                  class="form-input font-mono"
                  placeholder="高 (mm)"
                  @input="onEditDimensionsChange"
                />
              </div>
            </div>
          </div>

          <!-- 码垛配方 -->
          <div class="form-group">
            <div class="form-label-row">
              <label for="edit-recipe" class="form-label">{{ t('labels.selectRecipe') }}</label>
              <span v-if="hasEditRecipeExactMatch" class="badge-auto-select">
                ✓ {{ t('labels.autoSelectedTip') }}
              </span>
            </div>

            <div v-if="editMaterialCode && !hasEditRecipeExactMatch" class="empty-candidate-alert">
              <span>{{ t('labels.noMatchingRecipeForDimensions') }}</span>
            </div>

            <select
              id="edit-recipe"
              v-model="editRecipeVersionId"
              class="form-select"
              @change="onEditRecipeChange(editRecipeVersionId)"
            >
              <option value="">{{ t('labels.selectRecipePlaceholder') }}</option>
              <option v-for="cand in editRecipeCandidates" :key="cand.recipe.id" :value="cand.recipe.id">
                {{ cand.recipe.code }} - {{ cand.recipe.name }} (修订 {{ cand.recipe.revision }})
                {{ cand.desc ? ` [${cand.desc}]` : '' }}
              </option>
            </select>
          </div>

          <!-- 重量参数录入：标称毛重、标称净重、实测称重 -->
          <div class="form-grid-3">
            <div class="form-group">
              <label for="edit-gross" class="form-label">{{ t('labels.grossWeight') }}</label>
              <input
                id="edit-gross"
                v-model.number="editGrossWeightKg"
                type="number"
                step="0.01"
                min="0"
                class="form-input font-mono"
              />
            </div>
            <div class="form-group">
              <label for="edit-net" class="form-label">{{ t('labels.netWeight') }}</label>
              <input
                id="edit-net"
                v-model.number="editNetWeightKg"
                type="number"
                step="0.01"
                min="0"
                class="form-input font-mono"
              />
            </div>
            <div class="form-group">
              <label for="edit-measured" class="form-label">{{ t('labels.measuredWeight') }}</label>
              <input
                id="edit-measured"
                v-model.number="editMeasuredWeightKg"
                type="number"
                step="0.01"
                min="0"
                class="form-input font-mono"
              />
            </div>
          </div>
        </div>

        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" :disabled="submitting" @click="closeEditModal">
            {{ t('common.cancel') }}
          </IndustrialButton>
          <IndustrialButton
            variant="primary"
            size="compact"
            :loading="submitting"
            :disabled="!updateGate.allowed"
            @click="submitUpdateLabel"
          >
            {{ t('common.confirm') }}
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 3. 作废/移出确认模态弹窗 -->
    <div
      v-if="removeModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-labelledby="remove-modal-title"
    >
      <div class="modal-card">
        <header class="modal-header">
          <h2 id="remove-modal-title" class="danger-title">{{ t('labels.removeLabelTitle') }}</h2>
          <button class="modal-close" aria-label="关闭" @click="closeRemoveModal">×</button>
        </header>

        <div class="modal-body">
          <p v-if="removeError" class="inline-alert error-alert" role="alert">{{ removeError }}</p>
          <p class="remove-confirm-text">
            {{ t('labels.removeConfirmText', { barcode: removeTarget?.barcode }) }}
          </p>

          <div class="form-group">
            <label for="remove-reason" class="form-label">{{ t('labels.removeReason') }}</label>
            <input
              id="remove-reason"
              v-model="removeReason"
              type="text"
              class="form-input"
              :placeholder="t('labels.removeReasonPlaceholder')"
            />
          </div>
        </div>

        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" :disabled="submitting" @click="closeRemoveModal">
            {{ t('common.cancel') }}
          </IndustrialButton>
          <IndustrialButton
            variant="danger"
            size="compact"
            :loading="submitting"
            :disabled="!removeGate.allowed"
            @click="submitRemoveLabel"
          >
            {{ t('labels.removeLabel') }}
          </IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 4. 快捷补录配方模态弹窗 -->
    <div
      v-if="bindModalOpen"
      class="modal-backdrop"
      role="dialog"
      aria-modal="true"
      aria-labelledby="bind-modal-title"
    >
      <div class="modal-card">
        <header class="modal-header">
          <h2 id="bind-modal-title">{{ t('labels.bindMaterialTitle') }}</h2>
          <button class="modal-close" aria-label="关闭" @click="closeBindModal">×</button>
        </header>

        <div class="modal-body">
          <p v-if="bindError" class="inline-alert error-alert" role="alert">{{ bindError }}</p>
          <div class="form-row">
            <span class="form-label">{{ t('labels.barcode') }}</span>
            <span class="form-value font-mono">{{ bindTarget?.barcode }}</span>
          </div>

          <div class="form-row">
            <span class="form-label">{{ t('labels.grossWeight') }}</span>
            <span class="form-value font-mono">
              {{ weightDisplay(bindTarget?.grossWeightKg) }}
            </span>
          </div>

          <!-- 物料信息选择 -->
          <div class="form-group">
            <div class="form-label-row">
              <label for="bind-material" class="form-label">{{ t('labels.selectMaterial') }}</label>
              <button
                v-if="bindMaterialCode"
                type="button"
                class="btn-text"
                @click="onBindMaterialSelected('')"
              >
                {{ t('labels.clearMaterial') }}
              </button>
            </div>
            <select
              id="bind-material"
              v-model="bindMaterialCode"
              class="form-select"
              @change="onBindMaterialSelected(bindMaterialCode)"
            >
              <option value="">{{ t('labels.selectMaterialPlaceholder') }}</option>
              <option v-for="mat in activeMaterials" :key="mat.id" :value="mat.code">
                [{{ mat.code }}] {{ mat.name }} ({{ formatDimensions(mat) }})
              </option>
            </select>
          </div>

          <!-- 选中物料详细卡片 -->
          <div v-if="selectedBindMaterial" class="material-info-card">
            <div class="material-info-grid">
              <div class="info-item">
                <span class="info-label">{{ t('labels.materialCode') }}:</span>
                <span class="info-value font-mono">{{ selectedBindMaterial.code }}</span>
              </div>
              <div class="info-item">
                <span class="info-label">{{ t('labels.materialName') }}:</span>
                <span class="info-value">{{ selectedBindMaterial.name }}</span>
              </div>
              <div v-if="selectedBindMaterial.spec" class="info-item">
                <span class="info-label">{{ t('labels.materialSpec') }}:</span>
                <span class="info-value">{{ selectedBindMaterial.spec }}</span>
              </div>
              <div class="info-item">
                <span class="info-label">{{ t('labels.nominalDimensions') }}:</span>
                <span class="info-value font-mono">{{ formatDimensions(selectedBindMaterial) }}</span>
              </div>
            </div>
          </div>

          <!-- 长宽高尺寸微调 -->
          <div class="form-group">
            <label class="form-label">{{ t('labels.dimensionsMm') }}</label>
            <div class="form-grid-3">
              <div>
                <input
                  id="bind-length"
                  v-model.number="bindLengthMm"
                  type="number"
                  step="1"
                  min="1"
                  class="form-input font-mono"
                  placeholder="长 (mm)"
                  @input="onBindDimensionsChange"
                />
              </div>
              <div>
                <input
                  id="bind-width"
                  v-model.number="bindWidthMm"
                  type="number"
                  step="1"
                  min="1"
                  class="form-input font-mono"
                  placeholder="宽 (mm)"
                  @input="onBindDimensionsChange"
                />
              </div>
              <div>
                <input
                  id="bind-height"
                  v-model.number="bindHeightMm"
                  type="number"
                  step="1"
                  min="1"
                  class="form-input font-mono"
                  placeholder="高 (mm)"
                  @input="onBindDimensionsChange"
                />
              </div>
            </div>
          </div>

          <!-- 码垛配方 -->
          <div class="form-group">
            <div class="form-label-row">
              <label for="bind-recipe" class="form-label">{{ t('labels.selectRecipe') }}</label>
              <span v-if="hasBindRecipeExactMatch" class="badge-auto-select">
                ✓ {{ t('labels.autoSelectedTip') }}
              </span>
            </div>

            <div v-if="bindMaterialCode && !hasBindRecipeExactMatch" class="empty-candidate-alert">
              <span>{{ t('labels.noMatchingRecipeForDimensions') }}</span>
            </div>

            <select id="bind-recipe" v-model="bindRecipeVersionId" class="form-select">
              <option value="" disabled>{{ t('labels.selectRecipePlaceholder') }}</option>
              <option v-for="cand in bindRecipeCandidates" :key="cand.recipe.id" :value="cand.recipe.id">
                {{ cand.recipe.code }} - {{ cand.recipe.name }} (修订 {{ cand.recipe.revision }})
                {{ cand.desc ? ` [${cand.desc}]` : '' }}
              </option>
            </select>
          </div>
        </div>

        <footer class="modal-footer">
          <IndustrialButton variant="default" size="compact" :disabled="submitting" @click="closeBindModal">
            {{ t('common.cancel') }}
          </IndustrialButton>
          <IndustrialButton
            variant="primary"
            size="compact"
            :loading="submitting"
            :disabled="!bindRecipeVersionId || !bindGate.allowed"
            @click="submitBindMaterial"
          >
            {{ t('common.confirm') }}
          </IndustrialButton>
        </footer>
      </div>
    </div>
  </div>
</template>

<style scoped>
.labels-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
  padding: 14px 16px;
  background: var(--dps-desktop);
  color: var(--dps-text);
  font-family: var(--dps-font-body);
}

.page-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.page-head h1 {
  margin: 0;
  font-size: 18px;
  font-weight: 750;
  font-family: var(--dps-font-display);
  letter-spacing: 0.02em;
  color: var(--dps-text);
}

.page-actions {
  display: flex;
  gap: 8px;
}

/* 待补录告警横幅 */
.pending-warning-banner {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 10px 14px;
  background-color: color-mix(in srgb, var(--dps-warning) 12%, var(--dps-surface));
  border: 1px solid color-mix(in srgb, var(--dps-warning) 45%, var(--dps-border));
  border-left: 4px solid var(--dps-warning);
  border-radius: var(--dps-radius);
  color: var(--dps-warning);
}

.banner-icon {
  display: flex;
  align-items: center;
  color: var(--dps-warning);
  flex-shrink: 0;
}

/* 工业级统计 KPI 卡片 */
.summary-cards {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(220px, 1fr));
  gap: 12px;
}

.summary-card {
  display: flex;
  flex-direction: column;
  justify-content: center;
  gap: 6px;
  padding: 12px 16px;
  background-color: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius);
  box-shadow: 0 2px 6px rgb(45 37 27 / 4%);
}

.summary-card.card-warn {
  border-color: color-mix(in srgb, var(--dps-warning) 50%, var(--dps-border));
  background-color: color-mix(in srgb, var(--dps-warning) 8%, var(--dps-surface));
}

.card-label {
  font-size: 11px;
  font-weight: 650;
  color: var(--dps-muted);
  text-transform: uppercase;
  letter-spacing: 0.04em;
}

.card-value {
  font: 700 24px/1 var(--dps-font-display);
  color: var(--dps-text);
}

.mes-status {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 13px;
  font-weight: 600;
  color: var(--dps-text);
}

.status-indicator {
  width: 10px;
  height: 10px;
  border-radius: 50%;
  flex-shrink: 0;
}

.indicator-online {
  background-color: var(--dps-success);
  box-shadow: 0 0 6px color-mix(in srgb, var(--dps-success) 60%, transparent);
}

.indicator-offline {
  background-color: var(--dps-danger);
  box-shadow: 0 0 6px color-mix(in srgb, var(--dps-danger) 60%, transparent);
}

/* 工控主卡片 */
.card {
  background-color: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius);
  box-shadow: 0 2px 8px rgb(45 37 27 / 4%);
}

.table-card {
  display: flex;
  flex-direction: column;
}

.card__head {
  padding: 8px 14px;
  border-bottom: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

.flex-between {
  display: flex;
  justify-content: space-between;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px;
}

.head-left {
  display: flex;
  align-items: center;
  gap: 8px;
}

.head-title {
  font-size: 14px;
  font-weight: 700;
  font-family: var(--dps-font-display);
  color: var(--dps-text);
}

.badge-total {
  padding: 2px 7px;
  font-size: 11px;
  font-weight: 600;
  font-family: var(--dps-font-mono);
  border-radius: 10px;
  background-color: var(--dps-surface-3);
  color: var(--dps-muted);
  border: 1px solid var(--dps-border);
}

.filter-toolbar {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.search-box {
  width: 200px;
}

.search-input {
  width: 100%;
  height: 36px;
  min-height: 36px;
  padding: 0 10px;
  font-size: 12px;
  color: var(--dps-text);
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  box-sizing: border-box;
}

.filter-select {
  height: 36px;
  min-height: 36px;
  padding: 0 10px;
  font-size: 12px;
  color: var(--dps-text);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  background-color: var(--dps-surface);
  box-sizing: border-box;
}

.search-input:focus,
.filter-select:focus {
  outline: none;
  border-color: var(--dps-primary);
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--dps-primary) 20%, transparent);
}

.table-container {
  overflow-x: auto;
}

/* 工业表格样式 */
.labels-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
  text-align: left;
}

.labels-table th {
  padding: 8px 10px;
  height: 38px;
  font-weight: 650;
  color: var(--dps-muted);
  background-color: var(--dps-surface-3);
  border-bottom: 1px solid var(--dps-border);
  white-space: nowrap;
}

.labels-table td {
  padding: 7px 10px;
  height: 40px;
  border-bottom: 1px solid var(--dps-border);
  color: var(--dps-text);
  white-space: nowrap;
}

.labels-table tbody tr:hover {
  background: color-mix(in srgb, var(--dps-primary) 5%, transparent);
}

.row-pending {
  background-color: color-mix(in srgb, var(--dps-warning) 10%, transparent);
}

.barcode-cell {
  font-weight: 700;
  color: var(--dps-text);
}

.time-cell {
  color: var(--dps-muted);
  font-size: 11px;
}

.weight-cell {
  text-align: right;
  padding-right: 14px;
}

.route-badge {
  display: inline-block;
  padding: 2px 6px;
  border-radius: 3px;
  font-size: 11px;
  font-weight: 600;
  background-color: var(--dps-surface-2);
  color: var(--dps-muted);
  border: 1px solid var(--dps-border);
}

.route-upper {
  background-color: color-mix(in srgb, var(--dps-info) 14%, var(--dps-surface));
  color: var(--dps-info);
  border-color: color-mix(in srgb, var(--dps-info) 30%, var(--dps-border));
}

.route-lower {
  background-color: color-mix(in srgb, var(--dps-primary) 14%, var(--dps-surface));
  color: var(--dps-primary-strong);
  border-color: color-mix(in srgb, var(--dps-primary) 30%, var(--dps-border));
}

.route-manual {
  background-color: color-mix(in srgb, var(--dps-warning) 14%, var(--dps-surface));
  color: var(--dps-warning);
  border-color: color-mix(in srgb, var(--dps-warning) 30%, var(--dps-border));
}

.actions-col {
  text-align: right;
}

.row-actions {
  display: flex;
  justify-content: flex-end;
  gap: 6px;
}

.empty-state {
  text-align: center;
  padding: 32px 16px;
  color: var(--dps-muted);
  font-size: 13px;
}

.font-mono {
  font-family: var(--dps-font-mono);
}

.text-muted {
  color: var(--dps-muted);
}

.inline-alert {
  padding: 9px 12px;
  border-radius: var(--dps-radius);
  font-size: 12px;
  margin: 0;
}

.error-alert {
  color: var(--dps-danger);
  background: color-mix(in srgb, var(--dps-danger) 8%, var(--dps-surface));
  border: 1px solid color-mix(in srgb, var(--dps-danger) 30%, var(--dps-border));
}

.success-alert {
  color: var(--dps-success);
  background: color-mix(in srgb, var(--dps-success) 8%, var(--dps-surface));
  border: 1px solid color-mix(in srgb, var(--dps-success) 30%, var(--dps-border));
}

/* 工业模态弹窗样式 */
.modal-backdrop {
  position: fixed;
  inset: 0;
  background-color: rgb(0 0 0 / 50%);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
  backdrop-filter: blur(2px);
}

.modal-card {
  width: 100%;
  max-width: 560px;
  background-color: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 6px);
  box-shadow: var(--dps-shadow);
  overflow: hidden;
  display: flex;
  flex-direction: column;
}

.modal-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 12px 18px;
  background: var(--dps-surface-2);
  border-bottom: 1px solid var(--dps-border);
}

.modal-header h2 {
  margin: 0;
  font-size: 15px;
  font-weight: 700;
  font-family: var(--dps-font-display);
  color: var(--dps-text);
}

.danger-title {
  color: var(--dps-danger) !important;
}

.modal-close {
  background: none;
  border: none;
  font-size: 20px;
  line-height: 1;
  color: var(--dps-muted);
  cursor: pointer;
  padding: 2px 6px;
  border-radius: 3px;
}

.modal-close:hover {
  color: var(--dps-text);
  background: var(--dps-surface-3);
}

.modal-body {
  padding: 16px 18px;
  display: flex;
  flex-direction: column;
  gap: 12px;
  max-height: 75vh;
  overflow-y: auto;
}

.modal-footer {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
  padding: 10px 18px;
  border-top: 1px solid var(--dps-border);
  background-color: var(--dps-surface-2);
}

.form-group {
  display: flex;
  flex-direction: column;
  gap: 5px;
  min-width: 0;
}

.form-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-text);
}

.form-label-row {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.badge-auto-select {
  font-size: 11px;
  font-weight: 600;
  color: var(--dps-success);
  background-color: color-mix(in srgb, var(--dps-success) 12%, var(--dps-surface));
  padding: 1px 5px;
  border-radius: 3px;
  border: 1px solid color-mix(in srgb, var(--dps-success) 30%, var(--dps-border));
}

.empty-candidate-alert {
  padding: 7px 10px;
  background-color: color-mix(in srgb, var(--dps-warning) 10%, var(--dps-surface));
  border: 1px solid color-mix(in srgb, var(--dps-warning) 30%, var(--dps-border));
  border-radius: var(--dps-radius);
  font-size: 11px;
  color: var(--dps-warning);
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.btn-link {
  background: none;
  border: none;
  color: var(--dps-primary);
  font-size: 12px;
  text-decoration: underline;
  cursor: pointer;
  padding: 0;
}

.btn-link:hover {
  color: var(--dps-primary-strong);
}

.btn-text {
  background: none;
  border: none;
  color: var(--dps-muted);
  font-size: 11px;
  cursor: pointer;
  padding: 0;
}

.btn-text:hover {
  color: var(--dps-danger);
}

.material-info-card {
  padding: 9px 12px;
  background-color: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius);
}

.material-info-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 5px 10px;
}

.info-item {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  min-width: 0;
}

.info-label {
  color: var(--dps-muted);
  white-space: nowrap;
}

.info-value {
  color: var(--dps-text);
  font-weight: 600;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.form-input,
.form-select {
  width: 100%;
  min-height: 36px;
  height: 36px;
  padding: 0 10px;
  font-size: 12px;
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  background-color: var(--dps-surface-2);
  color: var(--dps-text);
  box-sizing: border-box;
}

.form-input:focus,
.form-select:focus {
  outline: none;
  border-color: var(--dps-primary);
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--dps-primary) 20%, transparent);
}

.form-grid-2 {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 10px;
}

.form-grid-3 {
  display: grid;
  grid-template-columns: 1fr 1fr 1fr;
  gap: 8px;
}

.form-grid-2 > *,
.form-grid-3 > * {
  min-width: 0;
}

.form-row {
  display: flex;
  justify-content: space-between;
  align-items: center;
  font-size: 12px;
  padding: 5px 0;
  border-bottom: 1px dashed var(--dps-border);
}

.form-value {
  font-weight: 600;
  color: var(--dps-text);
}

.remove-confirm-text {
  margin: 0;
  font-size: 13px;
  color: var(--dps-text);
  line-height: 1.5;
}

.pager {
  padding: 8px 12px;
  border-top: 1px solid var(--dps-border);
}
</style>
