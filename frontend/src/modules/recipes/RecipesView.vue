<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type {
  AutoLayoutCandidate,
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
import RecipeInspectorPanel from './components/RecipeInspectorPanel.vue'

const services = useServices()
const runtime = useRuntimeStore()
const recipes = ref<RecipeSummary[]>([])
const materials = ref<Material[]>([])
const selectedId = ref<string | null>(null)
const detail = ref<RecipeVersion | null>(null)
const loading = ref(false)
const submitting = ref(false)
const error = ref<string | null>(null)
const command = ref<CommandStatus | null>(null)
const publishConfirmOpen = ref(false)
const activePatternKey = ref('PRIMARY')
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
const currentEvaluation = computed(() =>
  dirty.value ? null : (detail.value?.currentEvaluation ?? detail.value?.publication ?? null),
)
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
  const frozen = currentEvaluation.value?.dependencies.packagingMaterial
  if (frozen) return { length: frozen.lengthMm, width: frozen.widthMm }
  return materials.value.find((item) => item.id === form.packagingMaterialId)?.dimensionsMm ?? null
})
const visualPlacements = computed<VisualPlacement[]>(() => {
  const dimensions = packagingDimensions.value
  if (!dimensions) return []
  return (activePattern.value?.placements ?? []).map((placement) => {
    const rotated = placement.rotation === 'Deg90' || placement.rotation === 'Deg270'
    const length = rotated ? dimensions.width : dimensions.length
    const width = rotated ? dimensions.length : dimensions.width
    return {
      ...placement,
      x: 95 + ((placement.xMm - length / 2) * 570) / 1400,
      y: 55 + ((placement.yMm - width / 2) * 370) / 1200,
      width: (length * 570) / 1400,
      height: (width * 370) / 1200,
    }
  })
})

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

async function initialize(): Promise<void> {
  loading.value = true
  try {
    const [finished, packaging] = await Promise.all([
      services.query.materials({ pageSize: 200, kind: 'FinishedGoods', status: 'Active' }),
      services.query.materials({ pageSize: 200, kind: 'Packaging', status: 'Active' }),
    ])
    materials.value = [...finished.items, ...packaging.items]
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

function assign(recipe: RecipeVersion): void {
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
    patterns: structuredClone(recipe.patterns),
    layerRule: structuredClone(recipe.layerRule),
  })
  activePatternKey.value = recipe.layerRule.primaryPatternKey
  layoutCandidates.value = []
  selectedPlacementId.value = null
  dirty.value = false
  assigningForm = false
}

async function autoLayout(): Promise<void> {
  if (!form.packagingMaterialId || !editable.value) return
  error.value = null
  try {
    const response = await services.query.recipeLayoutCandidates({
      packagingMaterialId: form.packagingMaterialId,
      gapMm: 0,
      labelFace: 'Front',
    })
    const candidate = response.candidates[0]
    if (!candidate) throw new Error('Server 未返回可用的确定性布局候选。')
    layoutCandidates.value = response.candidates
    applyCandidate(candidate)
  } catch (cause) {
    error.value = message(cause, '自动布局失败')
  }
}

function applyCandidate(candidate: AutoLayoutCandidate): void {
  const pattern = activePattern.value
  if (!pattern || !editable.value) return
  pattern.placements = structuredClone(candidate.placements)
  selectedPlacementId.value = pattern.placements[0]?.placementId ?? null
}

function addBox(): void {
  if (!editable.value) return
  const pattern = activePattern.value
  const dimensions = packagingDimensions.value
  if (!pattern || !dimensions) return
  pattern.placements.push({
    placementId: crypto.randomUUID(),
    sequence: pattern.placements.length + 1,
    xMm: dimensions.length / 2,
    yMm: dimensions.width / 2,
    rotation: 'Deg0',
    labelFace: 'Front',
  })
  selectedPlacementId.value = pattern.placements.at(-1)?.placementId ?? null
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

function handleAlignSelected(
  mode: 'center-x' | 'center-y' | 'left' | 'top' | 'right' | 'bottom',
): void {
  const pattern = activePattern.value
  const selected = pattern?.placements.find((item) => item.placementId === selectedPlacementId.value)
  const dimensions = packagingDimensions.value
  if (!selected || !editable.value) return
  const palletLength = 1400
  const palletWidth = 1200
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

function createAlternatingLayer(): void {
  if (!editable.value) return
  if (form.layerRule.kind !== 'Alternating') {
    setRuleKind('Alternating')
  }
  const palletLength = 1400
  const palletWidth = 1200
  const primaryPlacements = primaryPattern.value?.placements ?? []
  const rotationAdd180: Record<string, 'Deg0' | 'Deg90' | 'Deg180' | 'Deg270'> = {
    Deg0: 'Deg180',
    Deg90: 'Deg270',
    Deg180: 'Deg0',
    Deg270: 'Deg90',
  }
  const newPlacements = primaryPlacements.map((p) => ({
    placementId: crypto.randomUUID(),
    sequence: p.sequence,
    xMm: Math.round((palletLength - p.xMm) * 10) / 10,
    yMm: Math.round((palletWidth - p.yMm) * 10) / 10,
    rotation: rotationAdd180[p.rotation] ?? 'Deg0',
    labelFace:
      p.labelFace === 'Front'
        ? 'Back'
        : p.labelFace === 'Back'
          ? 'Front'
          : p.labelFace === 'Left'
            ? 'Right'
            : 'Left',
  }))
  let alternate = form.patterns.find((pattern) => pattern.key === form.layerRule.alternatePatternKey)
  if (!alternate) {
    alternate = { key: 'ALTERNATE', placements: [] }
    form.patterns.push(alternate)
    form.layerRule.alternatePatternKey = 'ALTERNATE'
  }
  alternate.placements = newPlacements
  activePatternKey.value = 'ALTERNATE'
}

function updateBoxPosition(payload: { placementId: string; xMm: number; yMm: number }): void {
  const pattern = activePattern.value
  const placement = pattern?.placements.find((item) => item.placementId === payload.placementId)
  if (!placement) return
  placement.xMm = payload.xMm
  placement.yMm = payload.yMm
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
  if (!placement) return
  if (patch.xMm !== undefined) placement.xMm = patch.xMm
  if (patch.yMm !== undefined) placement.yMm = patch.yMm
  if (patch.rotation !== undefined)
    placement.rotation = patch.rotation as 'Deg0' | 'Deg90' | 'Deg180' | 'Deg270'
  if (patch.labelFace !== undefined) placement.labelFace = patch.labelFace
}

function setRuleKind(kind: 'SinglePatternRepeat' | 'Alternating'): void {
  form.layerRule.kind = kind
  if (kind === 'SinglePatternRepeat') {
    form.layerRule.alternatePatternKey = null
    activePatternKey.value = form.layerRule.primaryPatternKey
    return
  }
  let alternate = form.patterns.find((pattern) => pattern.key === form.layerRule.alternatePatternKey)
  if (!alternate) {
    alternate = {
      key: 'ALTERNATE',
      placements: (primaryPattern.value?.placements ?? []).map((placement) => ({
        ...placement,
        placementId: crypto.randomUUID(),
      })),
    }
    form.patterns.push(alternate)
  }
  form.layerRule.alternatePatternKey = alternate.key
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
        commandId: crypto.randomUUID(),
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
      error.value = `${terminal.failureCode ?? terminal.state}：${terminal.failureDetail ?? '结果需要人工对账。'}`
      return
    }
    const page = await services.query.recipes({ page: 1, pageSize: 200, search: preferredCode })
    recipes.value = page.items
    const next = page.items
      .filter((item) => item.code === preferredCode)
      .sort((left, right) => right.revision - left.revision)[0]
    if (next) await selectRecipe(next.id)
  } catch (cause) {
    if (generation === commandGeneration) error.value = message(cause, `${commandType} 失败`)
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
        :form="form"
        :editable="editable"
        :has-packaging-material="!!form.packagingMaterialId"
        :selected-placement-id="selectedPlacementId"
        :visual-placements="visualPlacements"
        :layer-preview="layerPreview"
        :packaging-dimensions="packagingDimensions"
        @add-box="addBox"
        @remove-box="removeBox"
        @rotate-selected="rotateSelected"
        @align-selected="handleAlignSelected"
        @reorder-boxes="reorderBoxes"
        @create-alternating-layer="createAlternatingLayer"
        @auto-layout="autoLayout"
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
  </div>
</template>

<style scoped>
.recipe-page {
  height: 100%;
  display: grid;
  grid-template-rows: auto auto auto minmax(0, 1fr);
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
  min-height: 0;
  display: grid;
  grid-template-columns: 250px minmax(500px, 1fr) 340px;
  overflow: hidden;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 5px;
}
</style>
