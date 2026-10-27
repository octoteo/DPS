<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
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

// 门禁权限
const bindGate = useCommandGate('Label.BindMaterial')
const createGate = useCommandGate('Label.Create')
const removeGate = useCommandGate('Label.Remove')
const updateGate = useCommandGate('Label.Update')

let requestGeneration = 0
let refreshTimer: number | null = null

const materialsMap = computed(() => new Map(activeMaterials.value.map((m) => [m.code, m])))

const eligibleRecipes = computed(() =>
  publishedRecipes.value.filter(
    (item) => item.lifecycle === 'Published' && item.productionEligibility.status === 'Eligible',
  ),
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
  // 1. 若强制显示全部可用配方或未选择物料，返回全部可用配方
  if (showAll || !materialCode) {
    return eligibleRecipes.value.map((recipe) => ({
      recipe,
      isMatch: true,
      matchType: 'none',
      score: 0.5,
      deviationMm: 0,
      desc: '',
    }))
  }

  // 2. 匹配该物料产成品编码的配方
  const materialMatchingRecipes = eligibleRecipes.value.filter((r) => r.finishedMaterialCode === materialCode)
  const targetRecipes = materialMatchingRecipes.length > 0 ? materialMatchingRecipes : eligibleRecipes.value
  const isDedicatedMaterial = materialMatchingRecipes.length > 0

  const hasDimensions = !!(targetL && targetW && targetH && targetL > 0 && targetW > 0 && targetH > 0)

  if (!hasDimensions) {
    return targetRecipes.map((recipe) => ({
      recipe,
      isMatch: true,
      matchType: isDedicatedMaterial ? 'code_only' : 'none',
      score: isDedicatedMaterial ? 0.8 : 0.5,
      deviationMm: 0,
      desc: isDedicatedMaterial ? t('labels.matchCodeOnly') : '',
    }))
  }

  const candidates: RecipeMatchCandidate[] = []

  for (const recipe of targetRecipes) {
    // 优先从 materialsMap 中找 packagingMaterialCode 对应的包装箱物料尺寸，兜底产成品物料尺寸
    const pkgMat = materialsMap.value.get(recipe.packagingMaterialCode)
    const finMat = materialsMap.value.get(recipe.finishedMaterialCode)
    const refMat = pkgMat || finMat

    const rL = refMat?.lengthMm ?? refMat?.dimensionsMm?.length ?? null
    const rW = refMat?.widthMm ?? refMat?.dimensionsMm?.width ?? null
    const rH = refMat?.heightMm ?? refMat?.dimensionsMm?.height ?? null

    if (rL == null || rW == null || rH == null) {
      candidates.push({
        recipe,
        isMatch: true,
        matchType: 'code_only',
        score: 0.8,
        deviationMm: 0,
        desc: t('labels.matchCodeOnly'),
      })
      continue
    }

    // 几何判定 (高度刚性，长宽允许水平 90° 旋转等价)
    const diffH = Math.abs(rH - targetH)
    if (diffH > toleranceMm) {
      continue
    }

    const diffLDirect = Math.abs(rL - targetL)
    const diffWDirect = Math.abs(rW - targetW)
    const directMatch = diffLDirect <= toleranceMm && diffWDirect <= toleranceMm

    const diffLRotated = Math.abs(rL - targetW)
    const diffWRotated = Math.abs(rW - targetL)
    const rotatedMatch = diffLRotated <= toleranceMm && diffWRotated <= toleranceMm

    if (directMatch && rotatedMatch) {
      const dev = Math.min(diffLDirect + diffWDirect + diffH, diffLRotated + diffWRotated + diffH)
      candidates.push({
        recipe,
        isMatch: true,
        matchType: 'exact',
        score: Math.max(0, 1 - dev / (3 * toleranceMm)),
        deviationMm: dev,
        desc: t('labels.matchExact'),
      })
    } else if (directMatch) {
      const dev = diffLDirect + diffWDirect + diffH
      candidates.push({
        recipe,
        isMatch: true,
        matchType: 'exact',
        score: Math.max(0, 1 - dev / (3 * toleranceMm)),
        deviationMm: dev,
        desc: t('labels.matchExact'),
      })
    } else if (rotatedMatch) {
      const dev = diffLRotated + diffWRotated + diffH
      candidates.push({
        recipe,
        isMatch: true,
        matchType: 'rotated',
        score: Math.max(0, 0.95 - dev / (3 * toleranceMm)),
        deviationMm: dev,
        desc: t('labels.matchRotated'),
      })
    }
  }

  return candidates.sort((a, b) => {
    if (b.score !== a.score) return b.score - a.score
    if (a.deviationMm !== b.deviationMm) return a.deviationMm - b.deviationMm
    return b.recipe.revision - a.recipe.revision
  })
}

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
  createShowAllRecipes.value = false
  createModalOpen.value = true
  actionMessage.value = null
  error.value = null
}

function closeCreateModal(): void {
  createModalOpen.value = false
}

async function submitCreateLabel(): Promise<void> {
  const barcode = newBarcode.value.trim()
  if (!barcode) return
  submitting.value = true
  error.value = null
  actionMessage.value = null

  try {
    await services.commands.submit('Label.Create', {
      commandId: crypto.randomUUID(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode,
        recipeVersionId: newRecipeVersionId.value || null,
        grossWeightKg: newGrossWeightKg.value,
        netWeightKg: newNetWeightKg.value,
      },
    })
    actionMessage.value = `${t('labels.createSuccess')}（${barcode}）`
    closeCreateModal()
    await loadLabels()
  } catch (cause) {
    error.value = message(cause, t('labels.createFailed'))
  } finally {
    submitting.value = false
  }
}

// ---- 修改/换绑标签流程 ----
function openEditModal(item: InFlightLabelSummary): void {
  editTarget.value = item
  editShowAllRecipes.value = false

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
  editRecipeVersionId.value = matched?.id ?? ''
  editGrossWeightKg.value = item.grossWeightKg
  editNetWeightKg.value = item.netWeightKg
  editModalOpen.value = true
  actionMessage.value = null
  error.value = null
}

function closeEditModal(): void {
  editModalOpen.value = false
  editTarget.value = null
}

async function submitUpdateLabel(): Promise<void> {
  if (!editTarget.value) return
  submitting.value = true
  error.value = null
  actionMessage.value = null

  try {
    await services.commands.submit('Label.Update', {
      commandId: crypto.randomUUID(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode: editTarget.value.barcode,
        recipeVersionId: editRecipeVersionId.value || null,
        grossWeightKg: editGrossWeightKg.value,
        netWeightKg: editNetWeightKg.value,
      },
    })
    actionMessage.value = `${t('labels.updateSuccess')}（${editTarget.value.barcode}）`
    closeEditModal()
    await loadLabels()
  } catch (cause) {
    error.value = message(cause, t('labels.updateFailed'))
  } finally {
    submitting.value = false
  }
}

// ---- 作废/移出在途纸箱流程 ----
function openRemoveModal(item: InFlightLabelSummary): void {
  removeTarget.value = item
  removeReason.value = ''
  removeModalOpen.value = true
  actionMessage.value = null
  error.value = null
}

function closeRemoveModal(): void {
  removeModalOpen.value = false
  removeTarget.value = null
}

async function submitRemoveLabel(): Promise<void> {
  if (!removeTarget.value) return
  submitting.value = true
  error.value = null
  actionMessage.value = null

  try {
    await services.commands.submit('Label.Remove', {
      commandId: crypto.randomUUID(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode: removeTarget.value.barcode,
        reason: removeReason.value.trim() || undefined,
      },
    })
    actionMessage.value = `${t('labels.removeSuccess')}（${removeTarget.value.barcode}）`
    closeRemoveModal()
    await loadLabels()
  } catch (cause) {
    error.value = message(cause, t('labels.removeFailed'))
  } finally {
    submitting.value = false
  }
}

// ---- 快捷补录物料流程 ----
function openBindModal(item: InFlightLabelSummary): void {
  bindTarget.value = item
  bindShowAllRecipes.value = false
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
}

async function submitBindMaterial(): Promise<void> {
  if (!bindTarget.value || !bindRecipeVersionId.value) return
  submitting.value = true
  error.value = null
  actionMessage.value = null

  try {
    await services.commands.submit('Label.BindMaterial', {
      commandId: crypto.randomUUID(),
      clientTimestamp: new Date().toISOString(),
      payload: {
        barcode: bindTarget.value.barcode,
        recipeVersionId: bindRecipeVersionId.value,
      },
    })
    actionMessage.value = `${t('labels.bindSuccess')}（${bindTarget.value.barcode}）`
    closeBindModal()
    await loadLabels()
  } catch (cause) {
    error.value = message(cause, t('labels.bindFailed'))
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
        <p class="subtitle">{{ t('labels.subtitle') }}</p>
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
              v-for="item in displayItems"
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
          <!-- 条码录入 -->
          <div class="form-group">
            <label for="create-barcode" class="form-label">{{ t('labels.barcode') }} *</label>
            <input
              id="create-barcode"
              v-model="newBarcode"
              type="text"
              class="form-input"
              placeholder="请输入条码标识（如 BOX-1001）"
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

          <!-- 动态自适应配方联动与选择 -->
          <div class="form-group">
            <div class="form-label-row">
              <label for="create-recipe" class="form-label">{{ t('labels.selectRecipe') }}</label>
              <span
                v-if="newRecipeCandidates.length === 1 && newRecipeVersionId && !createShowAllRecipes"
                class="badge-auto-select"
              >
                ✓ {{ t('labels.autoSelectedTip') }}
              </span>
            </div>

            <select
              v-if="newRecipeCandidates.length > 0"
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

            <div v-else class="empty-candidate-alert">
              <span>
                {{
                  t('labels.noMatchingRecipeForDimensions', {
                    dimensions: `${newLengthMm || '—'} × ${newWidthMm || '—'} × ${newHeightMm || '—'} mm`,
                  })
                }}
              </span>
              <button type="button" class="btn-link" @click="createShowAllRecipes = true">
                {{ t('labels.showAllRecipes') }}
              </button>
            </div>
          </div>

          <!-- 标称毛重 / 净重 -->
          <div class="form-grid-2">
            <div class="form-group">
              <label for="create-gross" class="form-label">{{ t('labels.grossWeight') }}</label>
              <input
                id="create-gross"
                v-model.number="newGrossWeightKg"
                type="number"
                step="0.01"
                min="0"
                class="form-input"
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
                class="form-input"
                placeholder="例如 11.50"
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

          <!-- 动态自适应配方联动与选择 -->
          <div class="form-group">
            <div class="form-label-row">
              <label for="edit-recipe" class="form-label">{{ t('labels.selectRecipe') }}</label>
              <span
                v-if="editRecipeCandidates.length === 1 && editRecipeVersionId && !editShowAllRecipes"
                class="badge-auto-select"
              >
                ✓ {{ t('labels.autoSelectedTip') }}
              </span>
            </div>

            <select
              v-if="editRecipeCandidates.length > 0"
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

            <div v-else class="empty-candidate-alert">
              <span>
                {{
                  t('labels.noMatchingRecipeForDimensions', {
                    dimensions: `${editLengthMm || '—'} × ${editWidthMm || '—'} × ${editHeightMm || '—'} mm`,
                  })
                }}
              </span>
              <button type="button" class="btn-link" @click="editShowAllRecipes = true">
                {{ t('labels.showAllRecipes') }}
              </button>
            </div>
          </div>

          <div class="form-grid-2">
            <div class="form-group">
              <label for="edit-gross" class="form-label">{{ t('labels.grossWeight') }}</label>
              <input
                id="edit-gross"
                v-model.number="editGrossWeightKg"
                type="number"
                step="0.01"
                min="0"
                class="form-input"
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
                class="form-input"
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

          <!-- 动态自适应配方联动与选择 -->
          <div class="form-group">
            <div class="form-label-row">
              <label for="bind-recipe" class="form-label">{{ t('labels.selectRecipe') }}</label>
              <span
                v-if="bindRecipeCandidates.length === 1 && bindRecipeVersionId && !bindShowAllRecipes"
                class="badge-auto-select"
              >
                ✓ {{ t('labels.autoSelectedTip') }}
              </span>
            </div>

            <select
              v-if="bindRecipeCandidates.length > 0"
              id="bind-recipe"
              v-model="bindRecipeVersionId"
              class="form-select"
            >
              <option value="" disabled>{{ t('labels.selectRecipePlaceholder') }}</option>
              <option v-for="cand in bindRecipeCandidates" :key="cand.recipe.id" :value="cand.recipe.id">
                {{ cand.recipe.code }} - {{ cand.recipe.name }} (修订 {{ cand.recipe.revision }})
                {{ cand.desc ? ` [${cand.desc}]` : '' }}
              </option>
            </select>

            <div v-else class="empty-candidate-alert">
              <span>
                {{
                  t('labels.noMatchingRecipeForDimensions', {
                    dimensions: `${bindLengthMm || '—'} × ${bindWidthMm || '—'} × ${bindHeightMm || '—'} mm`,
                  })
                }}
              </span>
              <button type="button" class="btn-link" @click="bindShowAllRecipes = true">
                {{ t('labels.showAllRecipes') }}
              </button>
            </div>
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
  gap: 16px;
  padding: 16px;
}

.page-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.page-head h1 {
  margin: 0;
  font-size: 20px;
  font-weight: 600;
  color: var(--color-text-primary, #1e293b);
}

.subtitle {
  margin: 4px 0 0;
  font-size: 13px;
  color: var(--color-text-secondary, #64748b);
}

.page-actions {
  display: flex;
  gap: 8px;
}

.pending-warning-banner {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 12px 16px;
  background-color: var(--color-warning-subtle, #fefce8);
  border: 1px solid var(--color-warning-border, #fef08a);
  border-radius: 6px;
  color: var(--color-warning-text, #854d0e);
}

.banner-icon {
  display: flex;
  align-items: center;
  color: var(--color-warning, #eab308);
}

.summary-cards {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
  gap: 16px;
}

.summary-card {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 14px 18px;
  background-color: var(--color-surface, #fff);
  border: 1px solid var(--color-border, #e2e8f0);
  border-radius: 6px;
}

.summary-card.card-warn {
  border-color: var(--color-warning, #eab308);
  background-color: var(--color-warning-subtle, #fefce8);
}

.card-label {
  font-size: 12px;
  color: var(--color-text-secondary, #64748b);
}

.card-value {
  font-size: 24px;
  font-weight: 700;
  color: var(--color-text-primary, #0f172a);
}

.mes-status {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 14px;
  font-weight: 500;
}

.status-indicator {
  width: 10px;
  height: 10px;
  border-radius: 50%;
}

.indicator-online {
  background-color: var(--color-success, #22c55e);
  box-shadow: 0 0 6px rgb(34 197 94 / 50%);
}

.indicator-offline {
  background-color: var(--color-danger, #ef4444);
  box-shadow: 0 0 6px rgb(239 68 68 / 50%);
}

.card {
  background-color: var(--color-surface, #fff);
  border: 1px solid var(--color-border, #e2e8f0);
  border-radius: 6px;
}

.table-card {
  display: flex;
  flex-direction: column;
}

.card__head {
  padding: 12px 16px;
  border-bottom: 1px solid var(--color-border, #e2e8f0);
}

.flex-between {
  display: flex;
  justify-content: space-between;
  align-items: center;
  flex-wrap: wrap;
  gap: 12px;
}

.head-left {
  display: flex;
  align-items: center;
  gap: 8px;
}

.head-title {
  font-size: 15px;
  font-weight: 600;
  color: var(--color-text-primary, #0f172a);
}

.badge-total {
  padding: 2px 8px;
  font-size: 12px;
  font-weight: 500;
  border-radius: 12px;
  background-color: var(--color-muted-bg, #f1f5f9);
  color: var(--color-text-secondary, #475569);
}

.filter-toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.search-box {
  width: 220px;
}

.search-input {
  width: 100%;
  height: 36px;
  padding: 6px 12px;
  font-size: 13px;
  border: 1px solid var(--color-border, #cbd5e1);
  border-radius: 4px;
}

.filter-select {
  height: 36px;
  padding: 6px 10px;
  font-size: 13px;
  border: 1px solid var(--color-border, #cbd5e1);
  border-radius: 4px;
  background-color: var(--color-surface, #fff);
}

.table-container {
  overflow-x: auto;
}

.labels-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 13px;
  text-align: left;
}

.labels-table th {
  padding: 10px 12px;
  font-weight: 600;
  color: var(--color-text-secondary, #475569);
  background-color: var(--color-table-header, #f8fafc);
  border-bottom: 1px solid var(--color-border, #e2e8f0);
  white-space: nowrap;
}

.labels-table td {
  padding: 10px 12px;
  border-bottom: 1px solid var(--color-border, #f1f5f9);
  color: var(--color-text-primary, #1e293b);
  white-space: nowrap;
}

.row-pending {
  background-color: rgb(254 249 195 / 25%);
}

.barcode-cell {
  font-weight: 600;
}

.time-cell {
  color: var(--color-text-secondary, #64748b);
  font-size: 12px;
}

.weight-cell {
  text-align: right;
  padding-right: 18px;
}

.route-badge {
  display: inline-block;
  padding: 2px 6px;
  border-radius: 4px;
  font-size: 12px;
  background-color: var(--color-muted-bg, #f1f5f9);
  color: var(--color-text-secondary, #475569);
}

.route-upper {
  background-color: rgb(219 234 254 / 70%);
  color: #1d4ed8;
}

.route-lower {
  background-color: rgb(224 231 255 / 70%);
  color: #4338ca;
}

.route-manual {
  background-color: rgb(254 240 138 / 50%);
  color: #854d0e;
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
  color: var(--color-text-secondary, #94a3b8);
}

.font-mono {
  font-family: var(--font-mono, monospace);
}

.text-muted {
  color: var(--color-text-muted, #94a3b8);
}

.inline-alert {
  padding: 10px 14px;
  border-radius: 4px;
  font-size: 13px;
  margin: 0;
}

.error-alert {
  background-color: rgb(254 242 242 / 80%);
  border: 1px solid rgb(254 202 202);
  color: #b91c1c;
}

.success-alert {
  background-color: rgb(240 253 244 / 80%);
  border: 1px solid rgb(187 247 208);
  color: #15803d;
}

/* 模态弹窗样式 */
.modal-backdrop {
  position: fixed;
  inset: 0;
  background-color: rgb(0 0 0 / 45%);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
  backdrop-filter: blur(2px);
}

.modal-card {
  width: 100%;
  max-width: 520px;
  background-color: var(--color-surface, #fff);
  border-radius: 8px;
  box-shadow: 0 10px 25px rgb(0 0 0 / 15%);
  overflow: hidden;
  display: flex;
  flex-direction: column;
}

.modal-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 14px 20px;
  border-bottom: 1px solid var(--color-border, #e2e8f0);
}

.modal-header h2 {
  margin: 0;
  font-size: 16px;
  font-weight: 600;
  color: var(--color-text-primary, #0f172a);
}

.danger-title {
  color: #dc2626 !important;
}

.modal-close {
  background: none;
  border: none;
  font-size: 20px;
  line-height: 1;
  color: var(--color-text-secondary, #94a3b8);
  cursor: pointer;
  padding: 4px;
}

.modal-close:hover {
  color: var(--color-text-primary, #0f172a);
}

.modal-body {
  padding: 18px 20px;
  display: flex;
  flex-direction: column;
  gap: 14px;
  max-height: 75vh;
  overflow-y: auto;
}

.modal-footer {
  display: flex;
  justify-content: flex-end;
  gap: 10px;
  padding: 12px 20px;
  border-top: 1px solid var(--color-border, #e2e8f0);
  background-color: var(--color-surface-subtle, #f8fafc);
}

.form-group {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.form-label {
  font-size: 13px;
  font-weight: 500;
  color: var(--color-text-primary, #334155);
}

.form-label-row {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.badge-auto-select {
  font-size: 11px;
  font-weight: 600;
  color: #15803d;
  background-color: #f0fdf4;
  padding: 2px 6px;
  border-radius: 4px;
  border: 1px solid #bbf7d0;
}

.empty-candidate-alert {
  padding: 8px 12px;
  background-color: #fefce8;
  border: 1px solid #fef08a;
  border-radius: 4px;
  font-size: 12px;
  color: #854d0e;
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.btn-link {
  background: none;
  border: none;
  color: #2563eb;
  font-size: 12px;
  text-decoration: underline;
  cursor: pointer;
  padding: 0;
}

.btn-link:hover {
  color: #1d4ed8;
}

.btn-text {
  background: none;
  border: none;
  color: var(--color-text-secondary, #64748b);
  font-size: 12px;
  cursor: pointer;
  padding: 0;
}

.btn-text:hover {
  color: #dc2626;
}

.material-info-card {
  padding: 10px 12px;
  background-color: var(--color-surface-subtle, #f8fafc);
  border: 1px solid var(--color-border, #e2e8f0);
  border-radius: 4px;
}

.material-info-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 6px 12px;
}

.info-item {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
}

.info-label {
  color: var(--color-text-secondary, #64748b);
  white-space: nowrap;
}

.info-value {
  color: var(--color-text-primary, #0f172a);
  font-weight: 500;
}

.form-input,
.form-select {
  width: 100%;
  height: 36px;
  padding: 6px 12px;
  font-size: 13px;
  border: 1px solid var(--color-border, #cbd5e1);
  border-radius: 4px;
  background-color: var(--color-surface, #fff);
  box-sizing: border-box;
}

.form-input:focus,
.form-select:focus {
  outline: none;
  border-color: var(--color-primary, #2563eb);
  box-shadow: 0 0 0 2px rgb(37 99 235 / 15%);
}

.form-grid-2 {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
}

.form-grid-3 {
  display: grid;
  grid-template-columns: 1fr 1fr 1fr;
  gap: 8px;
}

.form-row {
  display: flex;
  justify-content: space-between;
  align-items: center;
  font-size: 13px;
  padding: 6px 0;
  border-bottom: 1px dashed var(--color-border, #e2e8f0);
}

.form-value {
  font-weight: 600;
  color: var(--color-text-primary, #0f172a);
}

.remove-confirm-text {
  margin: 0;
  font-size: 14px;
  color: var(--color-text-primary, #334155);
  line-height: 1.5;
}
</style>
