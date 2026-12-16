<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { useToast } from '@/app/use-toast'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type {
  AutoLayoutCandidate,
  BoxRotation,
  Material,
  RecipeLifecycle,
  RecipeSaveDraftPayload,
  RecipeSummary,
  RecipeVersion,
} from '@/contracts/domain'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'
import RecipeLibrarySidebar from './components/RecipeLibrarySidebar.vue'
import PalletPatternCanvas, { type VisualPlacement } from './components/PalletPatternCanvas.vue'
import { analyzeRecipeLayout } from './layout-analysis'
import RecipeInspectorPanel from './components/RecipeInspectorPanel.vue'
import {
  centerPatternPlacements,
  formatPatternPlacements,
  getPalletViewport,
  findNextAvailablePosition,
  optimizeLabelsOutward,
  validateLayerGeometry,
  DEFAULT_PROCESS_BENCHMARK,
  type ProcessBenchmarkConfig,
} from './geometry-rules'
import { RECIPE_TEMPLATES, type RecipeTemplateItem } from './recipe-templates'

const services = useServices()
const runtime = useRuntimeStore()
const toast = useToast()
const recipes = ref<RecipeSummary[]>([])
const materials = ref<Material[]>([])
const selectedId = ref<string | null>(null)
const detail = ref<RecipeVersion | null>(null)
const processBenchmark = ref<ProcessBenchmarkConfig>(DEFAULT_PROCESS_BENCHMARK)
const loading = ref(false)
const submitting = ref(false)
const error = ref<string | null>(null)
const command = ref<CommandStatus | null>(null)
const publishConfirmOpen = ref(false)
const templateModalOpen = ref(false)
const filteredTemplates = RECIPE_TEMPLATES.filter((template) => !template.deprecated)
const activePatternKey = ref('PRIMARY')
const editorContextRevision = ref(0)
const layoutCandidates = ref<AutoLayoutCandidate[]>([])
const selectedPlacementId = ref<string | null>(null)
const dirty = ref(false)
let assigningForm = false

const draftGate = useCommandGate('Recipe.SaveDraft', { targetStateEvidence: true })
const revisionGate = useCommandGate('Recipe.CreateRevision', { targetStateEvidence: true })
const publishGate = useCommandGate('Recipe.Publish', { targetStateEvidence: true })
let requestGeneration = 0
let commandGeneration = 0

const form = reactive<RecipeSaveDraftPayload>(emptyRecipe())
const finishedMaterials = computed(() =>
  materials.value.filter((item) => item.kind === 'FinishedGoods' && item.status === 'Active'),
)
const packagingMaterials = computed(() =>
  materials.value.filter(
    (item) =>
      item.kind === 'Packaging' &&
      item.status === 'Active' &&
      (item.enabledForPalletizing || item.dimensionsMm !== null),
  ),
)
const primaryPattern = computed(() =>
  form.patterns.find((pattern) => pattern.key === form.layerRule.primaryPatternKey),
)
const activePattern = computed(() => form.patterns.find((pattern) => pattern.key === activePatternKey.value))
const currentEvaluation = computed(() => (dirty.value ? null : (detail.value?.currentEvaluation ?? null)))
const validationIssues = computed(() => currentEvaluation.value?.issues ?? [])
const totalBoxes = computed(() => {
  if (currentEvaluation.value) return currentEvaluation.value.layout.totalBoxes
  const primaryCount = primaryPattern.value?.placements.length ?? 0
  if (form.layerRule.kind === 'SinglePatternRepeat') return primaryCount * form.layerRule.layerCount
  const alternateCount =
    form.patterns.find((pattern) => pattern.key === form.layerRule.alternatePatternKey)?.placements.length ??
    0
  return (
    Math.ceil(form.layerRule.layerCount / 2) * primaryCount +
    Math.floor(form.layerRule.layerCount / 2) * alternateCount
  )
})
const layerPreview = computed(() =>
  Array.from({ length: form.layerRule.layerCount }, (_, index) => {
    const layerNumber = index + 1
    const patternKey =
      form.layerRule.kind === 'Alternating' && layerNumber % 2 === 0
        ? (form.layerRule.alternatePatternKey ?? form.layerRule.primaryPatternKey)
        : form.layerRule.primaryPatternKey
    const pattern = form.patterns.find((item) => item.key === patternKey)
    return { layerNumber, patternKey, boxCount: pattern?.placements.length ?? 0 }
  }),
)
const editable = computed(
  () => detail.value === null || ['Draft', 'ReviewReady', 'Approved'].includes(detail.value.lifecycle),
)
const packagingDimensions = computed(() => {
  const frozen = (!editable.value ? detail.value?.publication : currentEvaluation.value)?.dependencies
    .packagingMaterial
  if (frozen) return { length: frozen.lengthMm, width: frozen.widthMm, height: frozen.heightMm }
  return materials.value.find((item) => item.id === form.packagingMaterialId)?.dimensionsMm ?? null
})
const physicalConstraints = computed(
  () => detail.value?.currentEvaluation?.constraints ?? detail.value?.publication?.constraints,
)
const designBenchmark = computed<ProcessBenchmarkConfig>(() => {
  const constraints = physicalConstraints.value
  const pallet = (!editable.value ? detail.value?.publication?.constraints : constraints)?.palletSpecification
  return {
    ...processBenchmark.value,
    ...(pallet
      ? {
          pallet: { length: pallet.usableLengthMm, width: pallet.usableWidthMm },
          maxStackHeightMm: pallet.maximumHeightMm,
          maxPayloadKg: pallet.maximumLoadKg,
        }
      : {}),
    boxGapMm: Math.max(constraints?.minimumBoxGapMm ?? 0, processBenchmark.value.boxGapMm ?? 0),
  }
})
const geometryValidation = computed(() =>
  validateLayerGeometry(
    activePattern.value,
    packagingDimensions.value,
    form.layerRule.layerCount,
    form.nominalPackedUnitWeightKg,
    designBenchmark.value,
    totalBoxes.value,
  ),
)
const hasMaterialConflict = computed(() => {
  if (!editable.value || !packagingDimensions.value) return false
  const activeHasConflict =
    (activePattern.value?.placements.length ?? 0) > 0 &&
    (geometryValidation.value.overlappingIds.size > 0 || geometryValidation.value.outOfBoundsIds.size > 0)
  if (activeHasConflict) return true

  // 若处于交错层模式，还需检查另一图层是否存在冲突
  if (form.layerRule.kind === 'Alternating') {
    const otherKey =
      activePatternKey.value === form.layerRule.primaryPatternKey
        ? form.layerRule.alternatePatternKey
        : form.layerRule.primaryPatternKey
    const otherPattern = form.patterns.find((p) => p.key === otherKey)
    if (otherPattern && otherPattern.placements.length > 0) {
      const otherValidation = validateLayerGeometry(
        otherPattern,
        packagingDimensions.value,
        form.layerRule.layerCount,
        form.nominalPackedUnitWeightKg,
        designBenchmark.value,
        totalBoxes.value,
      )
      if (otherValidation.overlappingIds.size > 0 || otherValidation.outOfBoundsIds.size > 0) {
        return true
      }
    }
  }
  return false
})
const visualPlacements = computed<VisualPlacement[]>(() => {
  void editorContextRevision.value
  const dimensions = packagingDimensions.value
  if (!dimensions) return []
  const viewport = getPalletViewport(designBenchmark.value.pallet)
  const scale = viewport.scale
  return (activePattern.value?.placements ?? []).map((placement) => {
    const rotated = placement.rotation === 'Deg90' || placement.rotation === 'Deg270'
    const length = rotated ? dimensions.width : dimensions.length
    const width = rotated ? dimensions.length : dimensions.width
    return {
      ...placement,
      x: viewport.originX + (placement.xMm - length / 2) * scale,
      y: viewport.originY + viewport.height - (placement.yMm + width / 2) * scale,
      width: length * scale,
      height: width * scale,
    }
  })
})
const layoutAnalysis = computed(() =>
  analyzeRecipeLayout(
    form,
    packagingDimensions.value,
    {
      ...designBenchmark.value,
      boxGapMm: physicalConstraints.value?.minimumBoxGapMm ?? designBenchmark.value.boxGapMm,
    },
    physicalConstraints.value?.minimumSupportRatio,
    physicalConstraints.value?.maximumCenterOfMassOffsetMm,
  ),
)

onMounted(() => void initialize())
onBeforeUnmount(() => {
  requestGeneration += 1
  commandGeneration += 1
})
watch(
  () => runtime.recipeProjectionRevision,
  () => void loadRecipes(selectedId.value),
)
watch(
  form,
  () => {
    if (!assigningForm) dirty.value = true
  },
  { deep: true, flush: 'sync' },
)
watch(
  () => form.packagingMaterialId,
  () => {
    layoutCandidates.value = []
  },
)

function applySystemConfigsToBenchmark(items: Array<{ code: string; value: string | null }>): void {
  const getVal = (code: string) => items.find((i) => i.code === code)?.value
  const pLength = Number(getVal('process.pallet.length'))
  const pWidth = Number(getVal('process.pallet.width'))
  const maxHeight = Number(getVal('process.pallet.maxHeight'))
  const maxWeight = Number(getVal('process.pallet.maxWeight'))
  const maxCartonWeight = Number(getVal('process.carton.maxWeight'))
  const overhang = Number(getVal('process.tolerance.overhang'))
  const boxGap = Number(getVal('process.tolerance.boxGap'))
  const enforceLabel = getVal('process.guard.enforceLabelOutward')
  const blockOverlap = getVal('process.guard.blockOverlap')

  processBenchmark.value = {
    pallet: {
      length: pLength > 0 ? pLength : 1400,
      width: pWidth > 0 ? pWidth : 1200,
    },
    maxStackHeightMm: maxHeight > 0 ? maxHeight : undefined,
    maxPayloadKg: maxWeight > 0 ? maxWeight : undefined,
    maxCartonWeightKg: maxCartonWeight > 0 ? maxCartonWeight : undefined,
    overhangToleranceMm: !isNaN(overhang) ? overhang : undefined,
    boxGapMm: !isNaN(boxGap) ? boxGap : undefined,
    enforceLabelOutward: enforceLabel !== undefined ? enforceLabel === 'true' : undefined,
    blockOverlap: blockOverlap !== undefined ? blockOverlap === 'true' : undefined,
  }
}

async function initialize(): Promise<void> {
  loading.value = true
  try {
    const [finished, packaging, sysConfigs] = await Promise.all([
      services.query.materials({ pageSize: 200, kind: 'FinishedGoods', status: 'Active' }),
      services.query.materials({ pageSize: 200, kind: 'Packaging', status: 'Active' }),
      typeof services.query.systemConfigs === 'function'
        ? services.query.systemConfigs({ pageSize: 100 }).catch(() => null)
        : Promise.resolve(null),
    ])
    materials.value = [...finished.items, ...packaging.items]
    if (sysConfigs?.items) {
      applySystemConfigsToBenchmark(sysConfigs.items)
    }
    await loadRecipes()
  } catch (cause) {
    error.value = message(cause, 'Recipe 初始化失败')
  } finally {
    loading.value = false
  }
}

async function loadRecipes(preferredId: string | null = null): Promise<void> {
  const generation = ++requestGeneration
  try {
    const page = await services.query.recipes({ page: 1, pageSize: 200 })
    if (generation !== requestGeneration) return
    recipes.value = page.items
    const nextId =
      preferredId && page.items.some((item) => item.id === preferredId)
        ? preferredId
        : (page.items[0]?.id ?? null)
    if (nextId) await selectRecipe(nextId, generation)
    else newRecipe()
  } catch (cause) {
    if (generation === requestGeneration) error.value = message(cause, 'Recipe Query 失败')
  }
}

async function selectRecipe(id: string, parentGeneration?: number): Promise<void> {
  const generation = parentGeneration ?? ++requestGeneration
  selectedId.value = id
  error.value = null
  try {
    const projection = await services.query.recipe(id)
    if (generation !== requestGeneration) return
    detail.value = projection
    assign(projection)
  } catch (cause) {
    if (generation === requestGeneration) error.value = message(cause, 'Recipe Detail 读取失败')
  }
}

function newRecipe(): void {
  editorContextRevision.value += 1
  requestGeneration += 1
  selectedId.value = null
  detail.value = null
  assigningForm = true
  Object.assign(form, emptyRecipe())
  form.finishedMaterialId = finishedMaterials.value[0]?.id ?? ''
  form.packagingMaterialId = packagingMaterials.value[0]?.id ?? ''
  assigningForm = false
  dirty.value = true
  activePatternKey.value = form.layerRule.primaryPatternKey
  selectedPlacementId.value = null
  command.value = null
  error.value = null
}

function applyTemplate(tpl: RecipeTemplateItem): void {
  try {
    editorContextRevision.value += 1
    requestGeneration += 1
    selectedId.value = null
    detail.value = null
    assigningForm = true
    const payload = tpl.buildPayload(materials.value)
    Object.assign(form, payload)
    assigningForm = false
    dirty.value = true
    activePatternKey.value = form.layerRule.primaryPatternKey
    selectedPlacementId.value = null
    command.value = null
    error.value = null
    templateModalOpen.value = false
  } catch (err) {
    console.error('APPLY_TEMPLATE_ERROR:', err)
  }
}

function assign(recipe: RecipeVersion): void {
  editorContextRevision.value += 1
  assigningForm = true
  Object.assign(form, {
    recipeVersionId: recipe.id,
    recipeId: recipe.recipeId,
    lifecycle: recipe.lifecycle,
    code: recipe.code,
    name: recipe.name,
    finishedMaterialId: recipe.finishedMaterialId,
    packagingMaterialId: recipe.packagingMaterialId,
    nominalPackedUnitWeightKg: recipe.nominalPackedUnitWeightKg,
    patterns:
      recipe.layerRule.kind === 'SinglePatternRepeat'
        ? structuredClone(recipe.patterns).filter((p) => p.key === recipe.layerRule.primaryPatternKey)
        : structuredClone(recipe.patterns),
    layerRule: structuredClone(recipe.layerRule),
  })
  if (form.layerRule.kind === 'SinglePatternRepeat') {
    form.layerRule.alternatePatternKey = null
  }
  activePatternKey.value = recipe.layerRule.primaryPatternKey
  layoutCandidates.value = []
  selectedPlacementId.value = null
  dirty.value = false
  assigningForm = false
}

async function autoLayout(targetBoxes?: number): Promise<void> {
  if (!form.packagingMaterialId || !editable.value) return
  error.value = null
  try {
    const pkg = materials.value.find((item) => item.id === form.packagingMaterialId)
    const response = await services.query.recipeLayoutCandidates({
      packagingMaterialId: form.packagingMaterialId,
      gapMm: Math.max(physicalConstraints.value?.minimumBoxGapMm ?? 0, designBenchmark.value.boxGapMm ?? 0),
      ...(targetBoxes != null && targetBoxes > 0 ? { targetBoxesPerLayer: targetBoxes } : {}),
      allowFallback: true,
      labelFace: pkg?.labelFace ?? 'Front',
      ...(form.layerRule.kind === 'Alternating' ? { layerRuleKind: 'Alternating' } : {}),
      enforceOutwardLabels: designBenchmark.value.enforceLabelOutward ?? true,
    })
    const candidate = response.candidates[0]
    if (!candidate) throw new Error('服务端未返回可用的确定性布局方案。')
    layoutCandidates.value = response.candidates
    applyCandidate(candidate)
  } catch (cause) {
    error.value = message(cause, '自动布局失败')
  }
}

function syncAlternatingLayerFromPrimary(): void {
  const primaryPlacements = primaryPattern.value?.placements ?? []
  if (primaryPlacements.length === 0) return
  const palletLength = designBenchmark.value.pallet.length
  const palletWidth = designBenchmark.value.pallet.width
  const rotationAdd180: Record<BoxRotation, BoxRotation> = {
    Deg0: 'Deg180',
    Deg90: 'Deg270',
    Deg180: 'Deg0',
    Deg270: 'Deg90',
  }
  const newPlacements = primaryPlacements.map((p) => ({
    placementId: createUuid(),
    sequence: p.sequence,
    xMm: Math.round((palletLength - p.xMm) * 10) / 10,
    yMm: Math.round((palletWidth - p.yMm) * 10) / 10,
    rotation: rotationAdd180[p.rotation],
    labelFace: p.labelFace,
  }))
  let alternate = form.patterns.find((pattern) => pattern.key === form.layerRule.alternatePatternKey)
  if (!alternate) {
    const nextKey = defaultAlternateKeyFor(form.layerRule.primaryPatternKey)
    alternate = { key: nextKey, placements: [] }
    form.patterns.push(alternate)
    form.layerRule.alternatePatternKey = nextKey
  }
  alternate.placements.splice(0, alternate.placements.length, ...newPlacements)
}

function applyCandidate(candidate: AutoLayoutCandidate): void {
  if (!editable.value) return
  editorContextRevision.value += 1

  // 在交错层模式下，如果存在成对求解出的交替层排布方案 (alternatePlacements)，分别应用至主图层与交错图层
  if (form.layerRule.kind === 'Alternating') {
    const primary = form.patterns.find((p) => p.key === form.layerRule.primaryPatternKey)
    if (primary) {
      primary.placements = candidate.placements.map((p) => ({
        placementId: p.placementId || createUuid(),
        sequence: p.sequence,
        xMm: p.xMm,
        yMm: p.yMm,
        rotation: p.rotation,
        labelFace: p.labelFace,
      }))
    }
    let alternate = form.patterns.find((pattern) => pattern.key === form.layerRule.alternatePatternKey)
    if (!alternate) {
      const nextKey = defaultAlternateKeyFor(form.layerRule.primaryPatternKey)
      alternate = { key: nextKey, placements: [] }
      form.patterns.push(alternate)
      form.layerRule.alternatePatternKey = nextKey
    }
    if (candidate.alternatePlacements && candidate.alternatePlacements.length > 0) {
      alternate.placements = candidate.alternatePlacements.map((p) => ({
        placementId: p.placementId || createUuid(),
        sequence: p.sequence,
        xMm: p.xMm,
        yMm: p.yMm,
        rotation: p.rotation,
        labelFace: p.labelFace,
      }))
    } else {
      syncAlternatingLayerFromPrimary()
    }
  } else {
    const targetPattern = activePattern.value
    if (targetPattern) {
      targetPattern.placements = candidate.placements.map((p) => ({
        placementId: p.placementId || createUuid(),
        sequence: p.sequence,
        xMm: p.xMm,
        yMm: p.yMm,
        rotation: p.rotation,
        labelFace: p.labelFace,
      }))
    }
  }

  // 必须在交错层同步更新后设置当前选中箱位，确保交错层视图下的首个新箱位 ID 有效对应
  selectedPlacementId.value = activePattern.value?.placements[0]?.placementId ?? null
}

function clearPatternPlacements(): void {
  const pattern = activePattern.value
  if (!pattern || !editable.value) return
  pattern.placements = []
  selectedPlacementId.value = null

  if (form.layerRule.kind === 'Alternating' && pattern.key === form.layerRule.primaryPatternKey) {
    const alternate = form.patterns.find((p) => p.key === form.layerRule.alternatePatternKey)
    if (alternate) {
      alternate.placements = []
    }
  }
}

function addBox(): void {
  if (!editable.value) return
  const pattern = activePattern.value
  const dimensions = packagingDimensions.value
  if (!pattern || !dimensions) return

  // 1. 托盘单层物理容量上限防呆 (严禁无限增加纸箱)
  if (geometryValidation.value.isAtCapacity) {
    error.value = `当前层箱数已达托盘物理承载上限（${String(geometryValidation.value.maxBoxesPerLayer)} 箱），禁止继续添加。`
    return
  }

  // 2. 检查纸箱单体尺寸是否直接超越托盘自身物理范围
  if (dimensions.length > 1400 || dimensions.width > 1200) {
    error.value = '包装纸箱单体尺寸超出 1400×1200mm 托盘物理规格，无法在当前托盘上排布。'
    return
  }

  // 3. 智能寻找不碰撞的有效空位
  const position = findNextAvailablePosition(pattern.placements, dimensions)
  if (!position) {
    error.value = '托盘当前层可用空间已满，无法在无重叠碰撞的前提下容纳新纸箱。请通过自动布局或手动调整间距。'
    return
  }

  // 4. 获取当前包装物料的固有贴标面（优先继承自主数据，保证与物料规则及智能排布一致）
  const pkg = materials.value.find((item) => item.id === form.packagingMaterialId)
  const frozenPkg = currentEvaluation.value?.dependencies.packagingMaterial
  const inherentLabelFace = pkg?.labelFace ?? frozenPkg?.labelFace ?? 'Front'

  error.value = null
  const newPlacementId = createUuid()
  pattern.placements.push({
    placementId: newPlacementId,
    sequence: pattern.placements.length + 1,
    xMm: position.xMm,
    yMm: position.yMm,
    rotation: position.rotation,
    labelFace: inherentLabelFace,
  })

  // 5. 外周标签朝外自适应优化：若新加入纸箱处于外周且启用了防呆守卫，自动对齐朝外
  if (designBenchmark.value.enforceLabelOutward ?? true) {
    pattern.placements = optimizeLabelsOutward(pattern.placements, dimensions, designBenchmark.value.pallet)
  }

  selectedPlacementId.value = newPlacementId
}

function removeBox(placementId: string): void {
  const pattern = activePattern.value
  if (!pattern || !editable.value) return
  pattern.placements = pattern.placements
    .filter((item) => item.placementId !== placementId)
    .map((item, index) => ({ ...item, sequence: index + 1 }))
  if (selectedPlacementId.value === placementId) selectedPlacementId.value = null
}

function moveBox(placementId: string, offset: -1 | 1): void {
  const pattern = activePattern.value
  if (!pattern || !editable.value) return
  const ordered = [...pattern.placements].sort((left, right) => left.sequence - right.sequence)
  const index = ordered.findIndex((item) => item.placementId === placementId)
  const target = index + offset
  if (index < 0 || target < 0 || target >= ordered.length) return
  const current = ordered[index]
  const destination = ordered[target]
  if (!current || !destination) return
  ordered[index] = destination
  ordered[target] = current
  pattern.placements = ordered.map((item, itemIndex) => ({ ...item, sequence: itemIndex + 1 }))
}

function rotateSelected(): void {
  if (!editable.value || !selectedPlacementId.value) return
  const pattern = activePattern.value
  const placement = pattern?.placements.find((item) => item.placementId === selectedPlacementId.value)
  if (!placement) return
  const nextRotation: Record<string, 'Deg0' | 'Deg90' | 'Deg180' | 'Deg270'> = {
    Deg0: 'Deg90',
    Deg90: 'Deg180',
    Deg180: 'Deg270',
    Deg270: 'Deg0',
  }
  placement.rotation = nextRotation[placement.rotation] ?? 'Deg0'
}

function handleAlignSelected(mode: 'center-x' | 'center-y' | 'left' | 'top' | 'right' | 'bottom'): void {
  const pattern = activePattern.value
  const selected = pattern?.placements.find((item) => item.placementId === selectedPlacementId.value)
  const dimensions = packagingDimensions.value
  if (!selected || !editable.value) return
  const palletLength = designBenchmark.value.pallet.length
  const palletWidth = designBenchmark.value.pallet.width
  const rotated = selected.rotation === 'Deg90' || selected.rotation === 'Deg270'
  const boxLength = dimensions ? (rotated ? dimensions.width : dimensions.length) : 0
  const boxWidth = dimensions ? (rotated ? dimensions.length : dimensions.width) : 0

  switch (mode) {
    case 'center-x':
      selected.xMm = palletLength / 2
      break
    case 'center-y':
      selected.yMm = palletWidth / 2
      break
    case 'left':
      selected.xMm = Math.round(boxLength / 2)
      break
    case 'right':
      selected.xMm = Math.round(palletLength - boxLength / 2)
      break
    case 'top':
      selected.yMm = Math.round(boxWidth / 2)
      break
    case 'bottom':
      selected.yMm = Math.round(palletWidth - boxWidth / 2)
      break
  }
}

function reorderBoxes(): void {
  const pattern = activePattern.value
  if (!pattern || !editable.value) return
  pattern.placements.sort((a, b) => {
    if (Math.abs(a.yMm - b.yMm) > 20) {
      return a.yMm - b.yMm
    }
    return a.xMm - b.xMm
  })
  pattern.placements.forEach((item, index) => {
    item.sequence = index + 1
  })
}

function defaultAlternateKeyFor(primaryKey: string): string {
  if (primaryKey === 'A') return 'B'
  if (primaryKey === 'PRIMARY') return 'ALTERNATE'
  return `${primaryKey}_ALT`
}

function createAlternatingLayer(): void {
  if (!editable.value) return
  if (form.layerRule.kind !== 'Alternating') {
    setRuleKind('Alternating')
  }
  syncAlternatingLayerFromPrimary()
  if (form.layerRule.alternatePatternKey) {
    activePatternKey.value = form.layerRule.alternatePatternKey
  }
}

function handleOptimizeLabelsOutward(): void {
  if (!editable.value) return
  const pattern = activePattern.value
  const dimensions = packagingDimensions.value
  if (!pattern || !dimensions || pattern.placements.length === 0) return
  pattern.placements = optimizeLabelsOutward(pattern.placements, dimensions, designBenchmark.value.pallet)
}

function handleCenterPattern(): void {
  if (!editable.value) return
  const pattern = activePattern.value
  const dimensions = packagingDimensions.value
  if (!pattern || !dimensions || pattern.placements.length === 0) return
  pattern.placements = centerPatternPlacements(pattern.placements, dimensions, designBenchmark.value.pallet)
  dirty.value = true
}

function handleClearCurrentPattern(): void {
  const pattern = activePattern.value
  if (!pattern || !editable.value) return
  if (pattern.placements.length === 0) return
  if (!window.confirm('确定要清空当前层的所有纸箱吗？')) return
  pattern.placements = []
  selectedPlacementId.value = null
  dirty.value = true
}

function handleFormatLayout(): void {
  if (!editable.value) return
  const pattern = activePattern.value
  const dimensions = packagingDimensions.value
  if (!pattern || !dimensions || pattern.placements.length === 0) return
  pattern.placements = formatPatternPlacements(
    pattern.placements,
    dimensions,
    designBenchmark.value.pallet,
    physicalConstraints.value?.minimumBoxGapMm ?? designBenchmark.value.boxGapMm ?? 0,
  )
  dirty.value = true
}

function updateBoxPosition(payload: { placementId: string; xMm: number; yMm: number }): void {
  const pattern = activePattern.value
  const placement = pattern?.placements.find((item) => item.placementId === payload.placementId)
  const dimensions = packagingDimensions.value
  if (!placement) return
  if (dimensions) {
    const isRot = placement.rotation === 'Deg90' || placement.rotation === 'Deg270'
    const len = isRot ? dimensions.width : dimensions.length
    const wid = isRot ? dimensions.length : dimensions.width
    const palletL = designBenchmark.value.pallet.length || 1400
    const palletW = designBenchmark.value.pallet.width || 1200
    placement.xMm = Math.round(Math.min(palletL - len / 2, Math.max(len / 2, payload.xMm)) * 10) / 10
    placement.yMm = Math.round(Math.min(palletW - wid / 2, Math.max(wid / 2, payload.yMm)) * 10) / 10
  } else {
    placement.xMm = payload.xMm
    placement.yMm = payload.yMm
  }
}

function updateField(
  field: 'code' | 'name' | 'finishedMaterialId' | 'packagingMaterialId',
  value: string,
): void {
  form[field] = value
}

function updateLayerCount(value: number): void {
  form.layerRule.layerCount = value
}

function updateNominalWeight(value: number | null): void {
  form.nominalPackedUnitWeightKg = value
}

function updatePlacement(
  placementId: string,
  patch: { xMm?: number; yMm?: number; rotation?: string; labelFace?: string },
): void {
  const pattern = activePattern.value
  const placement = pattern?.placements.find((item) => item.placementId === placementId)
  const dimensions = packagingDimensions.value
  if (!placement) return

  if (patch.rotation !== undefined)
    placement.rotation = patch.rotation as 'Deg0' | 'Deg90' | 'Deg180' | 'Deg270'
  if (patch.labelFace !== undefined) placement.labelFace = patch.labelFace

  const isRot = placement.rotation === 'Deg90' || placement.rotation === 'Deg270'
  const len = dimensions ? (isRot ? dimensions.width : dimensions.length) : 0
  const wid = dimensions ? (isRot ? dimensions.length : dimensions.width) : 0

  if (patch.xMm !== undefined) {
    placement.xMm = dimensions
      ? Math.round(Math.min(1400 - len / 2, Math.max(len / 2, patch.xMm)) * 10) / 10
      : patch.xMm
  }
  if (patch.yMm !== undefined) {
    placement.yMm = dimensions
      ? Math.round(Math.min(1200 - wid / 2, Math.max(wid / 2, patch.yMm)) * 10) / 10
      : patch.yMm
  }
}

function setRuleKind(kind: 'SinglePatternRepeat' | 'Alternating'): void {
  form.layerRule.kind = kind
  if (kind === 'SinglePatternRepeat') {
    form.layerRule.alternatePatternKey = null
    activePatternKey.value = form.layerRule.primaryPatternKey
    // 清理无用的交错图层，防止残留在 form.patterns 中被服务端编译器作为独立图层强校验并阻断发布
    form.patterns = form.patterns.filter((p) => p.key === form.layerRule.primaryPatternKey)
    return
  }
  let alternate = form.patterns.find((pattern) => pattern.key === form.layerRule.alternatePatternKey)
  if (!alternate) {
    const existingOther = form.patterns.find((p) => p.key !== form.layerRule.primaryPatternKey)
    if (existingOther) {
      alternate = existingOther
    } else {
      const altKey = defaultAlternateKeyFor(form.layerRule.primaryPatternKey)
      alternate = {
        key: altKey,
        placements: (primaryPattern.value?.placements ?? []).map((placement) => ({
          ...placement,
          placementId: createUuid(),
        })),
      }
      form.patterns.push(alternate)
    }
  }
  form.layerRule.alternatePatternKey = alternate.key
  syncAlternatingLayerFromPrimary()
}

async function saveAs(lifecycle: RecipeLifecycle): Promise<void> {
  if (!draftGate.value.allowed || !editable.value) return
  if (!form.code.trim() || !form.name.trim() || !form.finishedMaterialId || !form.packagingMaterialId) {
    error.value = '编码、名称、Finished Material 与 Packaging Material 均为必填。'
    return
  }
  const payload: RecipeSaveDraftPayload = {
    ...structuredClone(form),
    recipeVersionId: detail.value?.id ?? null,
    recipeId: null,
    lifecycle,
  }
  if (payload.layerRule.kind === 'SinglePatternRepeat') {
    payload.patterns = payload.patterns.filter((p) => p.key === payload.layerRule.primaryPatternKey)
    payload.layerRule.alternatePatternKey = null
  }
  await submitAndReconcile('Recipe.SaveDraft', payload, detail.value?.version, null, payload.code)
}

async function createRevision(reason: string): Promise<void> {
  if (!detail.value || !revisionGate.value.allowed || !reason.trim()) return
  await submitAndReconcile(
    'Recipe.CreateRevision',
    { sourceRecipeVersionId: detail.value.id },
    detail.value.version,
    reason.trim(),
    detail.value.code,
  )
}

function requestPublish(): void {
  if (detail.value?.lifecycle === 'Approved' && publishGate.value.allowed) publishConfirmOpen.value = true
}

async function publish(reason: string): Promise<void> {
  publishConfirmOpen.value = false
  if (!detail.value) return
  await submitAndReconcile(
    'Recipe.Publish',
    { recipeVersionId: detail.value.id },
    detail.value.version,
    reason,
    detail.value.code,
  )
}

async function submitAndReconcile(
  commandType: 'Recipe.SaveDraft' | 'Recipe.CreateRevision' | 'Recipe.Publish',
  payload: unknown,
  expectedVersion: number | undefined,
  reason: string | null,
  preferredCode: string,
): Promise<void> {
  submitting.value = true
  error.value = null
  const generation = ++commandGeneration
  try {
    await services.auth.refreshAntiforgery()
    const receipt = await services.commands.submit(
      commandType,
      {
        commandId: createUuid(),
        ...(expectedVersion === undefined ? {} : { expectedVersion }),
        ...(reason ? { reason } : {}),
        clientTimestamp: new Date().toISOString(),
        payload,
      },
      { targetStateEvidence: true },
    )
    command.value = {
      commandId: receipt.commandId,
      commandType,
      state: receipt.currentState,
      version: receipt.version,
      createdAt: receipt.acceptedAt,
      updatedAt: receipt.acceptedAt,
      correlationId: receipt.correlationId,
      failureCode: null,
      failureDetail: null,
    }
    const terminal = await reconcile(receipt.commandId, generation)
    if (terminal.state !== 'Completed') {
      const errText = `${terminal.failureCode ?? terminal.state}：${terminal.failureDetail ?? '结果需要人工对账。'}`
      error.value = errText
      toast.danger(errText)
      return
    }
    toast.success(`${commandType} 操作成功完成`)
    const page = await services.query.recipes({ page: 1, pageSize: 200, search: preferredCode })
    recipes.value = page.items
    const next = page.items
      .filter((item) => item.code === preferredCode)
      .sort((left, right) => right.revision - left.revision)[0]
    if (next) await selectRecipe(next.id)
  } catch (cause) {
    if (generation === commandGeneration) {
      const errText = message(cause, `${commandType} 失败`)
      error.value = errText
      toast.danger(errText)
    }
  } finally {
    if (generation === commandGeneration) submitting.value = false
  }
}

async function reconcile(commandId: string, generation: number): Promise<CommandStatus> {
  for (let attempt = 0; attempt < 150; attempt += 1) {
    if (generation !== commandGeneration) throw new Error('Command reconciliation cancelled.')
    const current = await services.commands.get(commandId)
    command.value = current
    if (['Completed', 'Rejected', 'Failed', 'TimedOut', 'Cancelled', 'Unknown'].includes(current.state))
      return current
    await new Promise((resolve) => window.setTimeout(resolve, 100))
  }
  throw new Error('Command reconciliation timed out; outcome remains Unknown until Server reconciliation.')
}

function emptyRecipe(): RecipeSaveDraftPayload {
  return {
    recipeVersionId: null,
    recipeId: null,
    lifecycle: 'Draft',
    code: '',
    name: '',
    finishedMaterialId: '',
    packagingMaterialId: '',
    nominalPackedUnitWeightKg: null,
    patterns: [{ key: 'PRIMARY', placements: [] }],
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'PRIMARY',
      alternatePatternKey: null,
      layerCount: 1,
    },
  }
}

function message(cause: unknown, fallback: string): string {
  if (cause instanceof ApplicationError)
    return `${cause.problem.code}：${cause.problem.detail || cause.problem.title}`
  return cause instanceof Error ? cause.message : fallback
}

function commandTitle(cmdType: string): string {
  switch (cmdType) {
    case 'Recipe.SaveDraft':
      return '保存草稿'
    case 'Recipe.CreateRevision':
      return '创建新修订'
    case 'Recipe.Publish':
      return '发布配方'
    default:
      return cmdType
  }
}

function commandStateText(state: string): string {
  switch (state) {
    case 'Completed':
      return '执行成功'
    case 'Failed':
      return '执行失败'
    case 'Rejected':
      return '操作被拒绝'
    case 'TimedOut':
      return '操作超时'
    case 'Accepted':
      return '已受理'
    case 'Pending':
      return '处理中'
    default:
      return state
  }
}
</script>

<template>
  <div class="recipe-page">
    <header class="page-head recipe-head">
      <div>
        <h1>码垛配方</h1>
        <p>工业级托盘码垛图样与层级工艺参数配置</p>
      </div>
      <div class="page-actions">
        <IndustrialButton variant="default" @click="templateModalOpen = true"> 📋 预设模板 </IndustrialButton>
        <IndustrialButton
          :disabled="!draftGate.allowed"
          :disabled-reason="draftGate.disabledReason"
          @click="newRecipe"
          >新建配方</IndustrialButton
        >
        <IndustrialButton
          variant="primary"
          :busy="submitting"
          :disabled="detail?.lifecycle !== 'Approved' || !publishGate.allowed"
          :disabled-reason="publishGate.disabledReason ?? '仅已批准配方可发布。'"
          @click="requestPublish"
          >发布配方</IndustrialButton
        >
      </div>
    </header>

    <article v-if="command" class="command-strip">
      <div class="command-info">
        <span class="command-title">{{ commandTitle(command.commandType) }}</span>
        <span class="command-desc">操作已提交至服务端处理</span>
      </div>
      <StatusTag
        :tone="
          command.state === 'Completed'
            ? 'success'
            : ['Failed', 'Unknown', 'TimedOut', 'Rejected'].includes(command.state)
              ? 'danger'
              : 'warning'
        "
        :label="commandStateText(command.state)"
      />
    </article>
    <p v-if="error" class="recipe-error" role="alert">{{ error }}</p>

    <!-- 物料规格干涉防呆预警横幅 -->
    <aside v-if="hasMaterialConflict" class="material-conflict-banner" role="alert">
      <div class="banner-body">
        <span class="banner-icon">⚠️</span>
        <div class="banner-desc">
          <strong class="banner-title">物料规格变更：已有箱位存在物理干涉或越界</strong>
          <span class="banner-detail"
            >检测到当前包装物料规格已变更，已有箱位产生物理碰撞或超出托盘范围。</span
          >
        </div>
      </div>
      <div class="banner-actions">
        <button type="button" class="banner-action-btn primary" @click="autoLayout()">一键推荐排布</button>
        <button type="button" class="banner-action-btn" @click="clearPatternPlacements()">清空当前层</button>
      </div>
    </aside>

    <div class="recipe-workspace">
      <!-- 1. 左侧配方库列表组件 -->
      <RecipeLibrarySidebar
        :recipes="recipes"
        :selected-id="selectedId"
        :loading="loading"
        @select="selectRecipe"
        @create="newRecipe"
      />

      <!-- 2. 中间二维码垛画布组件 -->
      <PalletPatternCanvas
        v-model:active-pattern-key="activePatternKey"
        :context-revision="editorContextRevision"
        :form="form"
        :editable="editable"
        :has-packaging-material="!!form.packagingMaterialId"
        :selected-placement-id="selectedPlacementId"
        :visual-placements="visualPlacements"
        :layer-preview="layerPreview"
        :packaging-dimensions="packagingDimensions"
        :out-of-bounds-ids="geometryValidation.outOfBoundsIds"
        :overlapping-ids="geometryValidation.overlappingIds"
        :inward-label-ids="geometryValidation.inwardLabelIds"
        :is-at-capacity="geometryValidation.isAtCapacity"
        :max-boxes-per-layer="geometryValidation.maxBoxesPerLayer"
        :pallet-dimensions="designBenchmark.pallet"
        :minimum-box-gap-mm="physicalConstraints?.minimumBoxGapMm ?? null"
        @add-box="addBox"
        @remove-box="removeBox"
        @rotate-selected="rotateSelected"
        @align-selected="handleAlignSelected"
        @center-pattern="handleCenterPattern"
        @clear-pattern="handleClearCurrentPattern"
        @format-layout="handleFormatLayout"
        @reorder-boxes="reorderBoxes"
        @create-alternating-layer="createAlternatingLayer"
        @auto-layout="autoLayout"
        @optimize-labels-outward="handleOptimizeLabelsOutward"
        @select-placement="selectedPlacementId = $event"
        @update-box-position="updateBoxPosition"
        @update-layer-count="updateLayerCount"
      />

      <!-- 3. 右侧参数检视与表单控制面板 -->
      <RecipeInspectorPanel
        v-model:selected-placement-id="selectedPlacementId"
        v-model:active-pattern-key="activePatternKey"
        :form="form"
        :detail="detail"
        :editable="editable"
        :submitting="submitting"
        :dirty="dirty"
        :finished-materials="finishedMaterials"
        :packaging-materials="packagingMaterials"
        :total-boxes="totalBoxes"
        :current-evaluation="currentEvaluation"
        :validation-issues="validationIssues"
        :geometry-validation="geometryValidation"
        :layout-warnings="layoutAnalysis.warnings"
        :layout-statistics="layoutAnalysis.statistics"
        :pallet-dimensions="designBenchmark.pallet"
        :layout-candidates="layoutCandidates"
        :draft-gate="draftGate"
        :revision-gate="revisionGate"
        @set-rule-kind="setRuleKind"
        @update-field="updateField"
        @update-layer-count="updateLayerCount"
        @update-nominal-weight="updateNominalWeight"
        @update-placement="updatePlacement"
        @move-box="moveBox"
        @remove-box="removeBox"
        @apply-candidate="applyCandidate"
        @auto-layout="autoLayout"
        @save-as="saveAs"
        @create-revision="createRevision"
      />
    </div>

    <!-- 高危发布确认弹窗 -->
    <HighRiskConfirmDialog
      :open="publishConfirmOpen"
      title="发布码垛配方"
      :target="detail ? `${detail.code} · r${detail.revision}` : '—'"
      :current-state="detail?.lifecycle === 'Approved' ? '已批准' : (detail?.lifecycle ?? '未就绪')"
      impact="发布后将永久冻结配方关联的物料参数、设备能力规格、整托箱位排布与几何约束，版本不可原位修改。"
      requires-reason
      requires-reauthentication
      @close="publishConfirmOpen = false"
      @confirm="publish"
    />

    <!-- 码垛配方模板选择弹窗 -->
    <div
      v-if="templateModalOpen"
      class="template-dialog-backdrop"
      role="dialog"
      aria-modal="true"
      aria-labelledby="template-dialog-title"
      @click.self="templateModalOpen = false"
    >
      <div class="template-dialog-panel">
        <div class="template-dialog-header">
          <div>
            <h2 id="template-dialog-title" class="template-dialog-title">📋 码垛配方预设模板库</h2>
            <p class="template-dialog-sub">
              涵盖客户已确认生产包装规格 A～L 标准生产基线（共 12 套），支持一键载入工作区二次创作
            </p>
          </div>
          <button
            type="button"
            class="template-close-btn"
            title="关闭弹窗"
            @click="templateModalOpen = false"
          >
            ×
          </button>
        </div>

        <div class="template-cards-grid">
          <div v-for="tpl in filteredTemplates" :key="tpl.id" class="template-card">
            <div class="template-card-head">
              <span class="template-code">{{ tpl.code }}</span>
              <span class="template-type">{{ tpl.patternType }}</span>
            </div>
            <h3 class="template-name">{{ tpl.name }}</h3>
            <p class="template-desc">{{ tpl.description }}</p>

            <div class="template-meta-list">
              <div class="meta-item">
                <span class="meta-label">纸箱规格</span>
                <span class="meta-val mono">{{ tpl.cartonSpec }}</span>
              </div>
              <div class="meta-item">
                <span class="meta-label">单垛箱数</span>
                <span class="meta-val highlight">{{ tpl.layerCount }} 层 · {{ tpl.totalBoxes }} 箱</span>
              </div>
              <div class="meta-item">
                <span class="meta-label">单箱重量</span>
                <span class="meta-val">{{ tpl.unitWeightKg }} kg</span>
              </div>
            </div>

            <div class="template-tags">
              <span v-for="tag in tpl.tags" :key="tag" class="template-tag">{{ tag }}</span>
            </div>

            <div class="template-card-foot">
              <IndustrialButton variant="primary" @click="applyTemplate(tpl)">
                应用并载入工作区
              </IndustrialButton>
            </div>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.recipe-page {
  position: relative;
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  padding: 12px;
}

.recipe-head {
  margin-bottom: 10px;
}

.command-strip,
.recipe-error {
  margin: 0 0 8px;
  padding: 8px 12px;
  border: 1px solid var(--dps-border);
  background: var(--dps-surface);
}

.command-strip {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.recipe-error {
  color: var(--dps-danger);
  border-left: 3px solid var(--dps-danger);
}

.recipe-workspace {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: 250px minmax(0, 1fr) 340px;
  overflow: hidden;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 5px;
}

.recipe-workspace > * {
  min-width: 0;
  min-height: 0;
}

@media (width < 1200px) {
  .recipe-workspace {
    grid-template-columns: minmax(0, 1fr) 340px;
    grid-template-rows: 560px 560px;
    overflow-y: auto;
  }

  .recipe-workspace > .pallet-canvas-workspace {
    grid-column: 1 / -1;
    grid-row: 1;
  }
}

/* 预设模板模态对话框 */
.template-dialog-backdrop {
  position: fixed;
  inset: 0;
  z-index: 1000;
  background: rgb(0 0 0 / 65%);
  backdrop-filter: blur(2px);
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 24px;
}

.template-dialog-panel {
  width: 100%;
  max-width: 1080px;
  max-height: 90vh;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 6px;
  box-shadow: 0 16px 40px rgb(0 0 0 / 35%);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.template-dialog-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  padding: 18px 24px 14px;
  border-bottom: 1px solid var(--dps-border);
  background: var(--dps-surface-subtle);
}

.template-dialog-title {
  margin: 0;
  font-size: 17px;
  font-weight: 700;
  color: var(--dps-text);
  display: flex;
  align-items: center;
  gap: 8px;
}

.template-dialog-sub {
  margin: 4px 0 0;
  font-size: 13px;
  color: var(--dps-muted);
}

.template-close-btn {
  background: transparent;
  border: none;
  font-size: 22px;
  line-height: 1;
  color: var(--dps-muted);
  cursor: pointer;
  padding: 4px 8px;
  border-radius: 4px;
  transition: all 0.15s ease;
}

.template-close-btn:hover {
  color: var(--dps-text);
  background: rgb(255 255 255 / 8%);
}

.template-cards-grid {
  padding: 16px 24px;
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(260px, 1fr));
  gap: 16px;
  overflow-y: auto;
}

.template-card {
  display: flex;
  flex-direction: column;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 6px;
  padding: 16px;
  transition: all 0.2s cubic-bezier(0.4, 0, 0.2, 1);
}

.template-card:hover {
  border-color: var(--dps-accent);
  box-shadow: 0 4px 16px rgb(0 0 0 / 15%);
  transform: translateY(-2px);
}

.template-card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 8px;
}

.template-code {
  font-size: 11px;
  font-family: var(--dps-font-mono);
  color: var(--dps-accent);
  font-weight: 600;
}

.template-type {
  font-size: 11px;
  background: var(--dps-surface-subtle);
  border: 1px solid var(--dps-border);
  padding: 1px 6px;
  border-radius: 3px;
  color: var(--dps-muted);
}

.template-name {
  margin: 0 0 6px;
  font-size: 15px;
  font-weight: 600;
  color: var(--dps-text);
}

.template-desc {
  margin: 0 0 12px;
  font-size: 12px;
  color: var(--dps-muted);
  line-height: 1.45;
  min-height: 35px;
}

.template-meta-list {
  background: var(--dps-surface-subtle);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  padding: 8px 10px;
  margin-bottom: 12px;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.meta-item {
  display: flex;
  align-items: center;
  justify-content: space-between;
  font-size: 12px;
}

.meta-label {
  color: var(--dps-muted);
}

.meta-val {
  font-weight: 500;
  color: var(--dps-text);
}

.meta-val.highlight {
  color: var(--dps-accent);
  font-weight: 600;
}

.template-tags {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  margin-bottom: 16px;
  margin-top: auto;
}

.template-tag {
  font-size: 11px;
  padding: 2px 7px;
  background: rgb(43 114 186 / 12%);
  color: #58a6ff;
  border: 1px solid rgb(88 166 255 / 25%);
  border-radius: 3px;
}

.template-card-foot {
  display: flex;
}

.template-card-foot button {
  width: 100%;
}

/* 物料规格冲突防呆预警悬浮横幅 (脱离文档流，保证 2D 画布视口绝对恒定，同时定位于页头居中区间绝不遮挡工作区按钮) */
.material-conflict-banner {
  position: absolute;
  top: 10px;
  left: 50%;
  transform: translateX(-50%);
  z-index: 100;
  width: max-content;
  max-width: min(720px, calc(100% - 560px));
  height: 38px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 0 12px;
  background: #fffbeb;
  border: 1px solid #fde68a;
  border-radius: 6px;
  box-shadow:
    0 4px 14px rgb(0 0 0 / 10%),
    0 1px 3px rgb(0 0 0 / 5%);
  box-sizing: border-box;
  animation: banner-drop-in 0.2s cubic-bezier(0.16, 1, 0.3, 1);
}

@keyframes banner-drop-in {
  from {
    opacity: 0;
    transform: translate(-50%, -6px);
  }

  to {
    opacity: 1;
    transform: translate(-50%, 0);
  }
}

.banner-body {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
  overflow: hidden;
}

.banner-icon {
  font-size: 16px;
  flex-shrink: 0;
}

.banner-desc {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}

.banner-title {
  font-size: 12px;
  font-weight: 700;
  color: #d46b08;
  white-space: nowrap;
}

.banner-detail {
  font-size: 11px;
  color: #8c6b2d;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

@media (width < 1360px) {
  .banner-detail {
    display: none;
  }
}

.banner-actions {
  display: flex;
  gap: 6px;
  flex-shrink: 0;
}

.banner-action-btn {
  height: 26px;
  padding: 0 10px;
  font-size: 11px;
  font-weight: 600;
  border: 1px solid var(--dps-border, #d9d9d9);
  border-radius: 4px;
  background: var(--dps-surface, #fff);
  color: var(--dps-text, #1f2937);
  box-sizing: border-box;
  cursor: pointer;
  white-space: nowrap;
  transition: all 0.15s;
}

.banner-action-btn:hover {
  border-color: #d46b08;
  color: #d46b08;
}

.banner-action-btn.primary {
  background: #fa8c16;
  border-color: #fa8c16;
  color: #fff;
}

.banner-action-btn.primary:hover {
  background: #d46b08;
  border-color: #d46b08;
}
</style>
