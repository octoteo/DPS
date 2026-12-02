<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { useToast } from '@/app/use-toast'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type { RecipeSummary } from '@/contracts/domain'
import type { BatchCreatePayload, BatchSummary } from '@/contracts/production'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const runtime = useRuntimeStore()
const toast = useToast()
const batches = ref<BatchSummary[]>([])
const batchPage = ref(1)
const batchPageSize = ref(20)
const pagedBatches = computed(() => {
  const start = (batchPage.value - 1) * batchPageSize.value
  return batches.value.slice(start, start + batchPageSize.value)
})
const recipes = ref<RecipeSummary[]>([])
const selectedId = ref<string | null>(null)
const loading = ref(false)
const submitting = ref(false)
const error = ref<string | null>(null)
const command = ref<CommandStatus | null>(null)
const completeConfirmOpen = ref(false)
const form = reactive<BatchCreatePayload>({
  code: '',
  recipeVersionId: '',
  plannedQuantity: 1,
  source: 'HMI',
})
const createGate = useCommandGate('Batch.Create', { targetStateEvidence: true })
const startGate = useCommandGate('Batch.Start', { targetStateEvidence: true })
const completeGate = useCommandGate('Batch.Complete', { targetStateEvidence: true })
let requestGeneration = 0
let commandGeneration = 0

const selected = computed(() => batches.value.find((item) => item.batchId === selectedId.value) ?? null)
const eligibleRecipes = computed(() =>
  recipes.value.filter(
    (item) => item.lifecycle === 'Published' && item.productionEligibility.status === 'Eligible',
  ),
)
const createDisabledReason = computed(() => {
  if (!createGate.value.allowed) return createGate.value.disabledReason
  if (!form.code.trim()) return '必须填写 Batch Code'
  if (!form.recipeVersionId) return '必须选择 Published + Eligible RecipeVersion'
  if (!Number.isInteger(form.plannedQuantity) || form.plannedQuantity < 1) return '计划数量必须为正整数'
  if (!form.source.trim()) return '必须填写来源'
  return null
})

onMounted(() => void initialize())
onBeforeUnmount(() => {
  requestGeneration += 1
  commandGeneration += 1
})
watch(
  () => runtime.batchProjectionRevision,
  () => void loadBatches(selectedId.value),
)
watch(
  () => runtime.recipeProjectionRevision,
  () => void loadRecipes(),
)

async function initialize(): Promise<void> {
  loading.value = true
  try {
    await Promise.all([loadRecipes(), loadBatches()])
  } finally {
    loading.value = false
  }
}

async function loadRecipes(): Promise<void> {
  try {
    const page = await services.query.recipes({ page: 1, pageSize: 200, lifecycle: 'Published' })
    recipes.value = page.items
    if (!form.recipeVersionId) form.recipeVersionId = eligibleRecipes.value[0]?.id ?? ''
  } catch (cause) {
    error.value = message(cause, 'Recipe Query 失败')
  }
}

async function loadBatches(preferredId: string | null = null): Promise<void> {
  const generation = ++requestGeneration
  try {
    const page = await services.query.batches({ page: 1, pageSize: 200 })
    if (generation !== requestGeneration) return
    batches.value = page.items
    selectedId.value =
      preferredId && page.items.some((item) => item.batchId === preferredId)
        ? preferredId
        : (page.items.find((item) => item.status === 'Active')?.batchId ?? page.items[0]?.batchId ?? null)
  } catch (cause) {
    if (generation === requestGeneration) error.value = message(cause, 'Batch Query 失败')
  }
}

async function createBatch(): Promise<void> {
  if (createDisabledReason.value) return
  await submit('Batch.Create', { ...form, code: form.code.trim(), source: form.source.trim() })
  form.code = ''
}

async function startBatch(): Promise<void> {
  const batch = selected.value
  if (!batch || batch.status !== 'Planned' || !startGate.value.allowed) return
  await submit('Batch.Start', { batchId: batch.batchId }, batch.version)
}

async function completeBatch(reason: string): Promise<void> {
  completeConfirmOpen.value = false
  const batch = selected.value
  if (!batch) return
  await submit('Batch.Complete', { batchId: batch.batchId }, batch.version, reason)
}

async function submit(
  commandType: 'Batch.Create' | 'Batch.Start' | 'Batch.Complete',
  payload: unknown,
  expectedVersion?: number,
  reason?: string,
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
    command.value = await reconcile(receipt.commandId, commandType, receipt, generation)
    if (command.value.state !== 'Completed') {
      const errText = `${command.value.failureCode ?? command.value.state}：${command.value.failureDetail ?? '结果需要人工对账。'}`
      error.value = errText
      toast.danger(errText)
      return
    }
    toast.success(`${commandType} 操作成功完成`)
    await loadBatches(selectedId.value)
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

async function reconcile(
  commandId: string,
  commandType: string,
  receipt: {
    currentState: CommandStatus['state']
    version: number
    acceptedAt: string
    correlationId: string
  },
  generation: number,
): Promise<CommandStatus> {
  command.value = {
    commandId,
    commandType,
    state: receipt.currentState,
    version: receipt.version,
    createdAt: receipt.acceptedAt,
    updatedAt: receipt.acceptedAt,
    correlationId: receipt.correlationId,
    failureCode: null,
    failureDetail: null,
  }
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

function tone(status: BatchSummary['status']): 'success' | 'warning' | 'info' | 'neutral' {
  if (status === 'Active') return 'success'
  if (status === 'Planned') return 'info'
  if (status === 'Cancelled') return 'warning'
  return 'neutral'
}

function message(cause: unknown, fallback: string): string {
  if (cause instanceof ApplicationError)
    return `${cause.problem.code}：${cause.problem.detail || cause.problem.title}`
  return cause instanceof Error ? cause.message : fallback
}
</script>

<template>
  <div class="page batch-page">
    <header class="page-head">
      <div>
        <h1>生产批次</h1>
        <p>Batch 始终绑定精确的 Published RecipeVersion 快照；同一时刻只允许一个 Active Batch。</p>
      </div>
      <div class="page-actions">
        <IndustrialButton
          :disabled="selected?.status !== 'Planned' || !startGate.allowed"
          :disabled-reason="startGate.disabledReason ?? '仅 Planned Batch 可启动'"
          :busy="submitting"
          @click="startBatch"
          >启动批次</IndustrialButton
        >
        <IndustrialButton
          variant="danger"
          :disabled="selected?.status !== 'Active' || !completeGate.allowed"
          :disabled-reason="completeGate.disabledReason ?? '仅 Active Batch 可完成'"
          @click="completeConfirmOpen = true"
          >完成批次</IndustrialButton
        >
      </div>
    </header>

    <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>
    <p v-if="command" class="command-line" role="status">
      {{ command.commandType }} · {{ command.state }} · <span class="mono">{{ command.commandId }}</span>
    </p>

    <section class="grid batch-grid">
      <article class="card">
        <div class="card__head">Batch Projection</div>
        <div class="batch-list" :aria-busy="loading">
          <button
            v-for="batch in pagedBatches"
            :key="batch.batchId"
            type="button"
            :class="{ selected: selectedId === batch.batchId }"
            @click="selectedId = batch.batchId"
          >
            <span
              ><b>{{ batch.code }}</b
              ><small>{{ batch.recipe.recipeCode }} · r{{ batch.recipe.recipeRevision }}</small></span
            >
            <span class="batch-count">{{ batch.actualQuantity }} / {{ batch.plannedQuantity }}</span>
            <StatusTag :tone="tone(batch.status)" :label="batch.status" />
          </button>
          <div v-if="!loading && batches.length === 0" class="empty-state">尚无 Batch</div>
        </div>
        <footer class="pager">
          <IndustrialPagination
            :page="batchPage"
            :page-size="batchPageSize"
            :total="batches.length"
            :loading="loading"
            layout="simple"
            :show-page-size="true"
            @update:page="(p) => (batchPage = p)"
            @update:page-size="
              (s) => {
                batchPageSize = s
                batchPage = 1
              }
            "
          />
        </footer>
      </article>

      <article class="card">
        <div class="card__head">创建 Batch</div>
        <form class="card__body batch-form" @submit.prevent="createBatch">
          <label><span>Batch Code</span><input v-model="form.code" maxlength="64" /></label>
          <label
            ><span>Published RecipeVersion</span
            ><select v-model="form.recipeVersionId">
              <option value="">请选择</option>
              <option v-for="recipe in eligibleRecipes" :key="recipe.id" :value="recipe.id">
                {{ recipe.code }} · r{{ recipe.revision }} · {{ recipe.contentHash }}
              </option>
            </select></label
          >
          <label
            ><span>计划箱数</span><input v-model.number="form.plannedQuantity" type="number" min="1" step="1"
          /></label>
          <label><span>来源</span><input v-model="form.source" maxlength="64" /></label>
          <IndustrialButton
            type="submit"
            variant="primary"
            :busy="submitting"
            :disabled="Boolean(createDisabledReason)"
            :disabled-reason="createDisabledReason"
            >创建</IndustrialButton
          >
          <small v-if="eligibleRecipes.length === 0" class="muted"
            >没有 Published + Eligible RecipeVersion，Batch 创建保持阻断。</small
          >
        </form>
      </article>
    </section>

    <article v-if="selected" class="card batch-detail">
      <div class="card__head">冻结的生产快照</div>
      <dl>
        <dt>Batch</dt>
        <dd>{{ selected.code }} · v{{ selected.version }}</dd>
        <dt>Recipe</dt>
        <dd>
          {{ selected.recipe.recipeCode }} · r{{ selected.recipe.recipeRevision }} / v{{
            selected.recipe.recipeVersion
          }}
        </dd>
        <dt>Material</dt>
        <dd>{{ selected.recipe.finishedMaterialCode }} / {{ selected.recipe.packagingMaterialCode }}</dd>
        <dt>Layout</dt>
        <dd>{{ selected.recipe.layerCount }} 层 · {{ selected.recipe.totalBoxes }} 箱位</dd>
        <dt>Content Hash</dt>
        <dd class="mono">{{ selected.recipe.contentHash }}</dd>
        <dt>Rule Set</dt>
        <dd>{{ selected.recipe.ruleSetVersion }}</dd>
      </dl>
    </article>

    <HighRiskConfirmDialog
      :open="completeConfirmOpen"
      title="完成生产批次"
      :target="selected?.code ?? 'Unknown'"
      :current-state="selected?.status ?? 'Unknown'"
      impact="关闭当前 Active Batch；后续 PalletCycle 不得再绑定该批次。"
      requires-reason
      requires-reauthentication
      @close="completeConfirmOpen = false"
      @confirm="completeBatch"
    />
  </div>
</template>

<style scoped>
.batch-grid {
  grid-template-columns: minmax(0, 1.6fr) minmax(330px, 0.7fr);
}

.batch-list {
  display: grid;
}

.batch-list > button {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 100px auto;
  gap: 12px;
  align-items: center;
  min-height: 58px;
  padding: 9px 12px;
  text-align: left;
  background: transparent;
  border: 0;
  border-bottom: 1px solid var(--dps-border);
  cursor: pointer;
}

.batch-list > button.selected {
  background: color-mix(in srgb, var(--dps-primary) 9%, transparent);
  box-shadow: inset 3px 0 var(--dps-primary);
}

.batch-list b,
.batch-list small {
  display: block;
}

.batch-list small,
.muted {
  color: var(--dps-muted);
}

.batch-count {
  font: 700 13px/1 var(--dps-font-display);
  text-align: right;
}

.batch-form {
  display: grid;
  gap: 11px;
}

.batch-form label {
  display: grid;
  gap: 5px;
}

.batch-form input,
.batch-form select {
  min-height: 38px;
  padding: 7px 9px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.batch-detail {
  margin-top: 10px;
}

.batch-detail dl {
  display: grid;
  grid-template-columns: 130px 1fr;
  gap: 8px 14px;
  padding: 12px;
  margin: 0;
}

.batch-detail dt {
  color: var(--dps-muted);
}

.batch-detail dd {
  margin: 0;
  overflow-wrap: anywhere;
}

.inline-alert {
  padding: 9px 12px;
  color: var(--dps-danger);
  background: color-mix(in srgb, var(--dps-danger) 8%, transparent);
  border: 1px solid color-mix(in srgb, var(--dps-danger) 30%, var(--dps-border));
}

.command-line {
  color: var(--dps-muted);
}

@media (width <= 1050px) {
  .batch-grid {
    grid-template-columns: 1fr;
  }
}

.sidebar-pager {
  padding: 6px 8px;
  border-top: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

.pager {
  padding: 8px 12px;
  border-top: 1px solid var(--dps-border);
}
</style>
