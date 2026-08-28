<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import NumericKeypadInput from '@/components/NumericKeypadInput.vue'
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
const revisionReason = ref('')
const activePatternKey = ref('PRIMARY')
const layoutCandidates = ref<AutoLayoutCandidate[]>([])
const selectedPlacementId = ref<string | null>(null)
const dirty = ref(false)
let assigningForm = false
let dragging: { placementId: string; svg: SVGSVGElement } | null = null
const draftGate = useCommandGate('Recipe.SaveDraft', { targetStateEvidence: true })
const revisionGate = useCommandGate('Recipe.CreateRevision', { targetStateEvidence: true })
const publishGate = useCommandGate('Recipe.Publish', { targetStateEvidence: true })
let requestGeneration = 0
let commandGeneration = 0

const form = reactive<RecipeSaveDraftPayload>(emptyRecipe())
const selected = computed(() => recipes.value.find((recipe) => recipe.id === selectedId.value) ?? null)
const finishedMaterials = computed(() =>
  materials.value.filter((item) => item.kind === 'FinishedGoods' && item.status === 'Active'),
)
const packagingMaterials = computed(() =>
  materials.value.filter(
    (item) =>
      item.kind === 'Packaging' &&
      item.status === 'Active' &&
      item.enabledForPalletizing &&
      item.palletizingEligibility.eligible,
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
const visualPlacements = computed(() => {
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
  stopDrag()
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

function alignSelected(axis: 'x' | 'y'): void {
  const pattern = activePattern.value
  const selected = pattern?.placements.find((item) => item.placementId === selectedPlacementId.value)
  if (!selected || !editable.value) return
  if (axis === 'x') selected.xMm = 700
  else selected.yMm = 600
}

function beginDrag(event: PointerEvent, placementId: string): void {
  if (!editable.value) return
  const element = event.currentTarget as SVGGElement
  const svg = element.ownerSVGElement
  if (!svg) return
  selectedPlacementId.value = placementId
  dragging = { placementId, svg }
  window.addEventListener('pointermove', dragBox)
  window.addEventListener('pointerup', stopDrag, { once: true })
  event.preventDefault()
}

function dragBox(event: PointerEvent): void {
  if (!dragging) return
  const pattern = activePattern.value
  const placement = pattern?.placements.find((item) => item.placementId === dragging?.placementId)
  const dimensions = packagingDimensions.value
  if (!placement || !dimensions) return
  const bounds = dragging.svg.getBoundingClientRect()
  if (bounds.width <= 0 || bounds.height <= 0) return
  const svgX = ((event.clientX - bounds.left) * 760) / bounds.width
  const svgY = ((event.clientY - bounds.top) * 480) / bounds.height
  const rotated = placement.rotation === 'Deg90' || placement.rotation === 'Deg270'
  const footprintLength = rotated ? dimensions.width : dimensions.length
  const footprintWidth = rotated ? dimensions.length : dimensions.width
  const xMm = ((svgX - 95) * 1400) / 570
  const yMm = ((svgY - 55) * 1200) / 370
  placement.xMm =
    Math.round(Math.min(1400 - footprintLength / 2, Math.max(footprintLength / 2, xMm)) * 10) / 10
  placement.yMm = Math.round(Math.min(1200 - footprintWidth / 2, Math.max(footprintWidth / 2, yMm)) * 10) / 10
}

function stopDrag(): void {
  window.removeEventListener('pointermove', dragBox)
  dragging = null
}

function setRuleKind(): void {
  if (form.layerRule.kind === 'SinglePatternRepeat') {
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

async function createRevision(): Promise<void> {
  if (!detail.value || !revisionGate.value.allowed || !revisionReason.value.trim()) return
  await submitAndReconcile(
    'Recipe.CreateRevision',
    { sourceRecipeVersionId: detail.value.id },
    detail.value.version,
    revisionReason.value.trim(),
    detail.value.code,
  )
  revisionReason.value = ''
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

function eligibilityTone(
  status: RecipeSummary['productionEligibility']['status'],
): 'success' | 'danger' | 'warning' {
  return status === 'Eligible' ? 'success' : status === 'Ineligible' ? 'danger' : 'warning'
}

function message(cause: unknown, fallback: string): string {
  if (cause instanceof ApplicationError)
    return `${cause.problem.code}：${cause.problem.detail || cause.problem.title}`
  return cause instanceof Error ? cause.message : fallback
}
</script>

<template>
  <div class="recipe-page">
    <header class="page-head recipe-head">
      <div>
        <h1>码垛配方</h1>
        <p>DPS-PRD-RECIPE · 确定性 2D Layout · Published Snapshot 不可变</p>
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
          :disabled-reason="publishGate.disabledReason ?? '仅 Approved Recipe 可发布。'"
          @click="requestPublish"
          >发布配方</IndustrialButton
        >
      </div>
    </header>

    <article v-if="command" class="command-strip">
      <span
        ><b>{{ command.commandType }}</b> · <span class="mono">{{ command.commandId }}</span></span
      >
      <StatusTag
        :tone="
          command.state === 'Completed'
            ? 'success'
            : ['Failed', 'Unknown', 'TimedOut'].includes(command.state)
              ? 'danger'
              : 'warning'
        "
        :label="command.state"
      />
    </article>
    <p v-if="error" class="recipe-error" role="alert">{{ error }}</p>

    <div class="recipe-workspace">
      <aside class="recipe-library">
        <div class="panel-title">Recipe Library</div>
        <div v-if="loading" class="empty-state">正在加载 Recipe Projection…</div>
        <button
          v-for="recipe in recipes"
          :key="recipe.id"
          type="button"
          :class="{ active: selected?.id === recipe.id }"
          @click="selectRecipe(recipe.id)"
        >
          <b>{{ recipe.code }} · r{{ recipe.revision }}</b
          ><span>{{ recipe.name }}</span>
          <StatusTag
            :tone="recipe.lifecycle === 'Published' ? 'success' : 'warning'"
            :label="recipe.lifecycle"
          />
          <StatusTag
            :tone="eligibilityTone(recipe.productionEligibility.status)"
            :label="recipe.productionEligibility.status"
          />
        </button>
      </aside>

      <main class="recipe-canvas">
        <div class="recipe-toolbar">
          <IndustrialButton
            variant="ghost"
            :disabled="!editable"
            disabled-reason="Published Recipe 不可编辑。"
            @click="addBox"
            >添加纸箱</IndustrialButton
          >
          <IndustrialButton
            variant="ghost"
            :disabled="!editable || !form.packagingMaterialId"
            disabled-reason="选择 Eligible Packaging Material 后才能自动布局。"
            @click="autoLayout"
            >自动布局</IndustrialButton
          >
          <IndustrialButton
            variant="ghost"
            :disabled="!editable || !selectedPlacementId"
            disabled-reason="先选择一个箱位。"
            @click="alignSelected('x')"
            >水平居中</IndustrialButton
          >
          <IndustrialButton
            variant="ghost"
            :disabled="!editable || !selectedPlacementId"
            disabled-reason="先选择一个箱位。"
            @click="alignSelected('y')"
            >垂直居中</IndustrialButton
          >
          <select v-model="activePatternKey" aria-label="当前 LayerPattern">
            <option v-for="pattern in form.patterns" :key="pattern.key" :value="pattern.key">
              {{ pattern.key }}
            </option>
          </select>
          <span class="grow" /><span class="mono">{{ activePatternKey }} · 1400×1200 nominal</span>
        </div>
        <svg viewBox="0 0 760 480" aria-label="配方二维编辑器">
          <rect x="95" y="55" width="570" height="370" class="pallet-board" />
          <g
            v-for="box in visualPlacements"
            :key="box.placementId"
            :class="{ selected: selectedPlacementId === box.placementId }"
            @pointerdown="beginDrag($event, box.placementId)"
          >
            <rect :x="box.x" :y="box.y" :width="box.width" :height="box.height" rx="3" class="recipe-box" />
            <text :x="box.x + box.width / 2" :y="box.y + box.height / 2">#{{ box.sequence }}</text>
          </g>
        </svg>
        <div class="canvas-hint">
          坐标为 Pallet 2D 中心点；机器人 XYZR 必须由后续 Calibration/Planning 转换，不能直接复用。
        </div>
        <div class="layer-preview" aria-label="整托层规则预览">
          <button
            v-for="layer in layerPreview"
            :key="layer.layerNumber"
            type="button"
            :class="{ active: activePatternKey === layer.patternKey }"
            @click="activePatternKey = layer.patternKey"
          >
            <b>L{{ layer.layerNumber }}</b
            ><span class="layer-meta">{{ layer.patternKey }} · {{ layer.boxCount }} 箱</span>
          </button>
        </div>
      </main>

      <aside class="recipe-inspector">
        <div class="panel-title">Definition / Validation</div>
        <div class="form-grid">
          <label>Recipe Code<input v-model="form.code" :disabled="!editable" maxlength="64" /></label>
          <label>Name<input v-model="form.name" :disabled="!editable" maxlength="128" /></label>
          <label
            >Finished Material<select v-model="form.finishedMaterialId" :disabled="!editable">
              <option value="" disabled>请选择</option>
              <option v-for="material in finishedMaterials" :key="material.id" :value="material.id">
                {{ material.code }} · {{ material.name }}
              </option>
            </select></label
          >
          <label
            >Packaging Material<select v-model="form.packagingMaterialId" :disabled="!editable">
              <option value="" disabled>请选择 Eligible Packaging</option>
              <option v-for="material in packagingMaterials" :key="material.id" :value="material.id">
                {{ material.code }} · {{ material.name }}
              </option>
            </select></label
          >
          <label
            >层数<NumericKeypadInput
              v-model="form.layerRule.layerCount"
              :disabled="!editable"
              :min="1"
              :max="100"
              unit="层"
          /></label>
          <label
            >Layer Rule<select
              v-model="form.layerRule.kind"
              aria-label="Layer Rule"
              :disabled="!editable"
              @change="setRuleKind"
            >
              <option value="SinglePatternRepeat">SinglePatternRepeat</option>
              <option value="Alternating">Alternating</option>
            </select></label
          >
          <label
            >标称单重 kg<NumericKeypadInput
              v-model="form.nominalPackedUnitWeightKg"
              :disabled="!editable"
              :min="0.001"
              :max="10000"
              unit="kg"
          /></label>
        </div>
        <dl class="facts">
          <dt>Lifecycle</dt>
          <dd>{{ detail?.lifecycle ?? 'New' }}</dd>
          <dt>Revision / Version</dt>
          <dd>r{{ detail?.revision ?? '—' }} / v{{ detail?.version ?? '—' }}</dd>
          <dt>每层 / 总箱数</dt>
          <dd>{{ activePattern?.placements.length ?? 0 }} / {{ totalBoxes }}</dd>
          <dt>Production Eligibility</dt>
          <dd>
            {{
              dirty
                ? 'PendingServerValidation'
                : (currentEvaluation?.productionEligibility.status ?? 'NotEvaluated')
            }}
          </dd>
          <dt>Content Hash</dt>
          <dd class="mono hash">{{ detail?.publication?.contentHash ?? 'Unpublished' }}</dd>
        </dl>
        <div class="placement-list">
          <div
            v-for="box in activePattern?.placements ?? []"
            :key="box.placementId"
            :class="{ selected: selectedPlacementId === box.placementId }"
            @click="selectedPlacementId = box.placementId"
          >
            <span class="mono">#{{ box.sequence }}</span>
            <label
              >X<input v-model.number="box.xMm" :disabled="!editable" type="number" min="0" step="0.1"
            /></label>
            <label
              >Y<input v-model.number="box.yMm" :disabled="!editable" type="number" min="0" step="0.1"
            /></label>
            <select v-model="box.rotation" :disabled="!editable" aria-label="纸箱旋转">
              <option value="Deg0">0°</option>
              <option value="Deg90">90°</option>
              <option value="Deg180">180°</option>
              <option value="Deg270">270°</option>
            </select>
            <input v-model="box.labelFace" :disabled="!editable" maxlength="32" aria-label="Label Face" />
            <button
              type="button"
              :disabled="!editable || box.sequence === 1"
              @click="moveBox(box.placementId, -1)"
            >
              ↑
            </button>
            <button
              type="button"
              :disabled="!editable || box.sequence === (activePattern?.placements.length ?? 0)"
              @click="moveBox(box.placementId, 1)"
            >
              ↓
            </button>
            <button type="button" :disabled="!editable" @click="removeBox(box.placementId)">删除</button>
          </div>
        </div>
        <div v-if="layoutCandidates.length" class="candidate-list" aria-label="确定性布局候选">
          <button
            v-for="candidate in layoutCandidates"
            :key="candidate.key"
            type="button"
            :disabled="!editable"
            @click="applyCandidate(candidate)"
          >
            <b>{{ candidate.key }}</b
            ><span class="candidate-meta">{{ candidate.boxCount }} 箱/层</span>
          </button>
        </div>
        <p v-if="dirty" class="pending-validation">
          当前编辑内容尚未由 Server Validation；保存后才会更新几何、Capability 与 Production Eligibility。
        </p>
        <div v-if="validationIssues.length" class="validation-list">
          <p
            v-for="issue in validationIssues"
            :key="`${issue.code}-${issue.path}`"
            :class="issue.severity.toLowerCase()"
          >
            <b>{{ issue.code }} · {{ issue.severity }}</b
            ><span class="validation-message">{{ issue.message }}</span>
          </p>
        </div>
        <div class="editor-actions">
          <IndustrialButton
            :busy="submitting"
            :disabled="!editable || !draftGate.allowed"
            :disabled-reason="draftGate.disabledReason"
            @click="saveAs('Draft')"
            >保存 Draft</IndustrialButton
          >
          <IndustrialButton
            v-if="detail?.lifecycle === 'Draft'"
            :disabled="!draftGate.allowed"
            :disabled-reason="draftGate.disabledReason"
            @click="saveAs('ReviewReady')"
            >提交 Review</IndustrialButton
          >
          <IndustrialButton
            v-if="detail?.lifecycle === 'ReviewReady'"
            :disabled="!draftGate.allowed"
            :disabled-reason="draftGate.disabledReason"
            @click="saveAs('Approved')"
            >批准</IndustrialButton
          >
        </div>
        <div
          v-if="detail && ['Published', 'NeedsRevalidation', 'Disabled'].includes(detail.lifecycle)"
          class="revision-box"
        >
          <textarea
            v-model="revisionReason"
            rows="2"
            maxlength="240"
            placeholder="创建 Revision 的工程原因"
          />
          <IndustrialButton
            :disabled="!revisionGate.allowed || !revisionReason.trim()"
            :disabled-reason="revisionGate.disabledReason ?? '必须填写 Revision 原因。'"
            @click="createRevision"
            >创建 Revision</IndustrialButton
          >
        </div>
      </aside>
    </div>

    <HighRiskConfirmDialog
      :open="publishConfirmOpen"
      title="发布 Recipe Version"
      :target="detail ? `${detail.code} · r${detail.revision}` : 'Unknown'"
      :current-state="detail?.lifecycle ?? 'Unknown'"
      impact="冻结 Material Revision、Capability Revision、规则版本、整托箱位与 Content Hash；发布后不可原位编辑。"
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

.panel-title {
  min-height: 43px;
  display: flex;
  align-items: center;
  padding: 0 12px;
  background: var(--dps-surface-3);
  border-bottom: 1px solid var(--dps-border);
  font-weight: 750;
}

.recipe-library,
.recipe-inspector {
  overflow: auto;
}

.recipe-library {
  border-right: 1px solid var(--dps-border);
}

.recipe-library button {
  width: 100%;
  display: grid;
  grid-template-columns: 1fr auto;
  gap: 5px;
  padding: 11px;
  text-align: left;
  background: transparent;
  border: 0;
  border-bottom: 1px solid var(--dps-border);
}

.recipe-library button.active {
  background: #fff7df;
  box-shadow: inset 3px 0 var(--dps-primary);
}

.recipe-library button > span:nth-child(2) {
  grid-column: 1;
  color: var(--dps-muted);
  font-size: 10px;
}

.recipe-library .status-tag {
  grid-column: 2;
}

.recipe-canvas {
  min-width: 0;
  display: grid;
  grid-template-rows: auto 1fr auto;
  background: #dedbd3;
}

.recipe-toolbar {
  display: flex;
  gap: 5px;
  align-items: center;
  padding: 6px;
  background: var(--dps-surface);
  border-bottom: 1px solid var(--dps-border);
}

.recipe-toolbar select {
  min-height: 34px;
  color: var(--dps-text);
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
}

.grow {
  flex: 1;
}

.recipe-canvas svg {
  width: 100%;
  height: 100%;
}

.pallet-board {
  fill: #b99a68;
  stroke: #6f5738;
  stroke-width: 5;
}

.recipe-box {
  fill: #d49b5b;
  stroke: #7f572f;
  stroke-width: 2;
  cursor: grab;
}

g.selected .recipe-box {
  stroke: var(--dps-accent);
  stroke-width: 4;
}

.recipe-canvas text {
  text-anchor: middle;
  dominant-baseline: middle;
  fill: #38281b;
  font: 800 14px var(--dps-font-mono);
}

.canvas-hint {
  padding: 8px;
  background: var(--dps-surface);
  border-top: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font-size: 10px;
  text-align: center;
}

.layer-preview {
  display: flex;
  gap: 5px;
  padding: 7px;
  overflow-x: auto;
  border-top: 1px solid var(--dps-border);
}

.layer-preview button {
  display: grid;
  min-width: 92px;
  padding: 5px 7px;
  color: var(--dps-text);
  text-align: left;
  background: var(--dps-surface-3);
  border: 1px solid var(--dps-border);
}

.layer-preview button.active {
  border-color: var(--dps-accent);
}

.layer-meta {
  color: var(--dps-muted);
  font-size: 9px;
}

.recipe-inspector {
  border-left: 1px solid var(--dps-border);
}

.form-grid {
  display: grid;
  gap: 8px;
  padding: 10px;
}

.form-grid label {
  display: grid;
  gap: 4px;
  color: var(--dps-muted);
  font-size: 11px;
}

.form-grid input,
.form-grid select,
.revision-box textarea {
  width: 100%;
  min-height: 36px;
  padding: 6px 8px;
  color: var(--dps-text);
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
}

.facts {
  display: grid;
  grid-template-columns: 130px 1fr;
  margin: 0;
  padding: 0 10px;
}

.facts dt,
.facts dd {
  min-width: 0;
  margin: 0;
  padding: 7px 0;
  border-bottom: 1px solid var(--dps-border);
}

.facts dt {
  color: var(--dps-muted);
}

.facts dd {
  text-align: right;
  font-weight: 650;
}

.hash {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.placement-list {
  max-height: 150px;
  overflow: auto;
  margin: 10px;
  border: 1px solid var(--dps-border);
}

.placement-list div {
  display: grid;
  grid-template-columns: auto 1fr 1fr 78px 74px auto auto auto;
  align-items: end;
  gap: 8px;
  padding: 6px;
  border-bottom: 1px solid var(--dps-border);
}

.placement-list div.selected {
  background: color-mix(in srgb, var(--dps-accent) 8%, transparent);
}

.placement-list label {
  display: grid;
  gap: 2px;
  color: var(--dps-muted);
  font-size: 9px;
}

.placement-list input,
.placement-list select {
  min-width: 0;
  height: 28px;
  padding: 2px 4px;
  color: var(--dps-text);
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
}

.placement-list button {
  color: var(--dps-danger);
  background: transparent;
  border: 0;
}

.candidate-list {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 6px;
  margin: 10px;
}

.candidate-list button {
  display: grid;
  gap: 2px;
  padding: 7px;
  text-align: left;
  color: var(--dps-text);
  background: var(--dps-surface-3);
  border: 1px solid var(--dps-border);
}

.candidate-meta {
  color: var(--dps-muted);
  font-size: 10px;
}

.pending-validation {
  margin: 10px;
  padding: 8px;
  color: var(--dps-warning);
  border-left: 3px solid var(--dps-warning);
  background: color-mix(in srgb, var(--dps-warning) 8%, var(--dps-surface));
}

.validation-list {
  margin: 10px;
}

.validation-list p {
  display: grid;
  gap: 3px;
  margin: 0 0 6px;
  padding: 7px;
  border-left: 3px solid var(--dps-warning);
  background: color-mix(in srgb, var(--dps-warning) 8%, var(--dps-surface));
}

.validation-list p.blocking {
  border-color: var(--dps-danger);
}

.validation-message {
  color: var(--dps-muted);
  font-size: 11px;
}

.editor-actions,
.revision-box {
  display: flex;
  gap: 7px;
  padding: 10px;
  border-top: 1px solid var(--dps-border);
}

.revision-box {
  flex-direction: column;
}

@media (width <= 1250px) {
  .recipe-workspace {
    grid-template-columns: 210px minmax(480px, 1fr);
    overflow: auto;
  }

  .recipe-inspector {
    grid-column: 1 / -1;
    border-top: 1px solid var(--dps-border);
  }
}
</style>
