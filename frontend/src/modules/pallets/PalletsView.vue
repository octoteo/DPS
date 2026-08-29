<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type { RecipeSummary } from '@/contracts/domain'
import type { BatchSummary, PalletStation } from '@/contracts/production'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const runtime = useRuntimeStore()
const stations = ref<PalletStation[]>([])
const batches = ref<BatchSummary[]>([])
const recipes = ref<RecipeSummary[]>([])
const selectedId = ref('P01')
const selectedRecipeVersionId = ref('')
const loading = ref(false)
const submitting = ref(false)
const error = ref<string | null>(null)
const command = ref<CommandStatus | null>(null)
const clearConfirmOpen = ref(false)
const startGate = useCommandGate('Pallet.StartCycle', { targetStateEvidence: true })
const requestClearGate = useCommandGate('Pallet.RequestClear', { targetStateEvidence: true })
let requestGeneration = 0
let commandGeneration = 0

const selected = computed(
  () => stations.value.find((item) => item.palletStationId === selectedId.value) ?? null,
)
const activeBatch = computed(() => batches.value.find((item) => item.status === 'Active') ?? null)
const eligibleRecipes = computed(() =>
  recipes.value.filter(
    (item) => item.lifecycle === 'Published' && item.productionEligibility.status === 'Eligible',
  ),
)
const effectiveRecipeVersionId = computed(
  () => activeBatch.value?.recipe.recipeVersionId ?? selectedRecipeVersionId.value,
)
const startDisabledReason = computed(() => {
  if (!startGate.value.allowed) return startGate.value.disabledReason
  if (selected.value?.state !== 'Empty') return '仅 Empty PalletStation 可启动新周期'
  if (!effectiveRecipeVersionId.value)
    return '必须存在 Active Batch 或选择 Published + Eligible RecipeVersion'
  return null
})

onMounted(() => void initialize())
onBeforeUnmount(() => {
  requestGeneration += 1
  commandGeneration += 1
})
watch(
  () => runtime.palletProjectionRevision,
  () => void loadStations(selectedId.value),
)
watch(
  () => runtime.batchProjectionRevision,
  () => void loadProductionInputs(),
)
watch(
  () => runtime.recipeProjectionRevision,
  () => void loadProductionInputs(),
)

async function initialize(): Promise<void> {
  loading.value = true
  try {
    await Promise.all([loadStations(), loadProductionInputs()])
  } finally {
    loading.value = false
  }
}

async function loadStations(preferredId = selectedId.value): Promise<void> {
  const generation = ++requestGeneration
  try {
    const projection = await services.query.palletStations()
    if (generation !== requestGeneration) return
    stations.value = projection
    selectedId.value = projection.some((item) => item.palletStationId === preferredId)
      ? preferredId
      : (projection[0]?.palletStationId ?? '')
  } catch (cause) {
    if (generation === requestGeneration) error.value = message(cause, 'PalletStation Query 失败')
  }
}

async function loadProductionInputs(): Promise<void> {
  try {
    const [batchPage, recipePage] = await Promise.all([
      services.query.batches({ page: 1, pageSize: 20, status: 'Active' }),
      services.query.recipes({ page: 1, pageSize: 200, lifecycle: 'Published' }),
    ])
    batches.value = batchPage.items
    recipes.value = recipePage.items
    if (!selectedRecipeVersionId.value) selectedRecipeVersionId.value = eligibleRecipes.value[0]?.id ?? ''
  } catch (cause) {
    error.value = message(cause, '生产输入 Query 失败')
  }
}

async function startCycle(): Promise<void> {
  const station = selected.value
  if (!station || startDisabledReason.value) return
  await submit(
    'Pallet.StartCycle',
    {
      palletStationId: station.palletStationId,
      recipeVersionId: effectiveRecipeVersionId.value,
      batchId: activeBatch.value?.batchId ?? null,
    },
    station.stateVersion,
  )
}

async function requestClear(reason: string): Promise<void> {
  clearConfirmOpen.value = false
  const station = selected.value
  if (!station) return
  await submit(
    'Pallet.RequestClear',
    { palletStationId: station.palletStationId },
    station.stateVersion,
    reason,
  )
}

async function submit(
  commandType: 'Pallet.StartCycle' | 'Pallet.RequestClear',
  payload: unknown,
  expectedVersion: number,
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
        commandId: crypto.randomUUID(),
        expectedVersion,
        ...(reason ? { reason } : {}),
        clientTimestamp: new Date().toISOString(),
        payload,
      },
      { targetStateEvidence: true },
    )
    command.value = await reconcile(receipt.commandId, commandType, receipt, generation)
    if (command.value.state !== 'Completed') {
      error.value = `${command.value.failureCode ?? command.value.state}：${command.value.failureDetail ?? '结果需要人工对账。'}`
      return
    }
    await Promise.all([loadStations(selectedId.value), loadProductionInputs()])
  } catch (cause) {
    if (generation === commandGeneration) error.value = message(cause, `${commandType} 失败`)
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

function tone(state: PalletStation['state']): 'success' | 'warning' | 'danger' | 'info' | 'neutral' {
  if (state === 'Active') return 'success'
  if (state === 'Full') return 'info'
  if (state === 'Clearing' || state === 'Reconciling') return 'warning'
  if (state === 'Blocked') return 'danger'
  return 'neutral'
}

function progress(station: PalletStation): number {
  const cycle = station.currentCycle
  if (!cycle) return 0
  return Math.min(100, Math.round((cycle.totalPlacedCount / cycle.recipe.totalBoxes) * 100))
}

function message(cause: unknown, fallback: string): string {
  if (cause instanceof ApplicationError)
    return `${cause.problem.code}：${cause.problem.detail || cause.problem.title}`
  return cause instanceof Error ? cause.message : fallback
}
</script>

<template>
  <div class="page pallet-page">
    <header class="page-head">
      <div>
        <h1>运行托盘 / 托盘工位</h1>
        <p>20 个固定工位仅显示 Server Projection；PalletCycle 冻结精确 RecipeVersion 与 Batch 绑定。</p>
      </div>
      <div class="page-actions">
        <IndustrialButton
          variant="primary"
          :busy="submitting"
          :disabled="Boolean(startDisabledReason)"
          :disabled-reason="startDisabledReason"
          @click="startCycle"
          >启动 PalletCycle</IndustrialButton
        >
        <IndustrialButton
          variant="danger"
          :disabled="!['Active', 'Full'].includes(selected?.state ?? '') || !requestClearGate.allowed"
          :disabled-reason="requestClearGate.disabledReason ?? '仅 Active/Full 工位可请求清托'"
          @click="clearConfirmOpen = true"
          >请求清托</IndustrialButton
        >
      </div>
    </header>

    <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>
    <p v-if="command" class="command-line" role="status">
      {{ command.commandType }} · {{ command.state }} · <span class="mono">{{ command.commandId }}</span>
    </p>

    <section class="pallet-toolbar card">
      <label
        ><span>生产绑定</span
        ><select v-model="selectedRecipeVersionId" :disabled="Boolean(activeBatch)">
          <option value="">请选择 Published + Eligible RecipeVersion</option>
          <option v-for="recipe in eligibleRecipes" :key="recipe.id" :value="recipe.id">
            {{ recipe.code }} · r{{ recipe.revision }}
          </option>
        </select></label
      >
      <div>
        <span>Active Batch</span>
        <b>{{ activeBatch ? `${activeBatch.code} · ${activeBatch.recipe.recipeCode}` : '无（独立周期）' }}</b>
      </div>
      <div>
        <span>Projection</span>
        <b>{{ stations.length }} / 20 Stations</b>
      </div>
    </section>

    <section class="station-grid" aria-label="Pallet Station 2D Projection" :aria-busy="loading">
      <button
        v-for="station in stations"
        :key="station.palletStationId"
        type="button"
        class="station-card card"
        :class="{ selected: station.palletStationId === selectedId }"
        @click="selectedId = station.palletStationId"
      >
        <header>
          <b>{{ station.palletStationId }}</b>
          <StatusTag :tone="tone(station.state)" :label="station.state" />
        </header>
        <div class="pallet-symbol" :data-state="station.state" aria-hidden="true">
          <span v-for="slot in 6" :key="slot" :class="{ filled: progress(station) >= slot * 16 }" />
        </div>
        <strong v-if="station.currentCycle">
          {{ station.currentCycle.totalPlacedCount }} / {{ station.currentCycle.recipe.totalBoxes }}
        </strong>
        <strong v-else>空工位</strong>
        <small v-if="station.currentCycle">
          L{{ station.currentCycle.currentLayer }} · {{ station.currentCycle.recipe.recipeCode }}
        </small>
        <small v-else>StateVersion {{ station.stateVersion }}</small>
      </button>
    </section>

    <article v-if="selected" class="card station-detail">
      <div class="card__head">{{ selected.palletStationId }} 权威投影</div>
      <dl>
        <dt>State / Version</dt>
        <dd>{{ selected.state }} / {{ selected.stateVersion }}</dd>
        <dt>PalletCycle</dt>
        <dd class="mono">{{ selected.currentCycle?.palletCycleId ?? '—' }}</dd>
        <dt>Batch</dt>
        <dd class="mono">{{ selected.currentCycle?.batchId ?? '—' }}</dd>
        <dt>Recipe Snapshot</dt>
        <dd>
          {{
            selected.currentCycle
              ? `${selected.currentCycle.recipe.recipeCode} · r${selected.currentCycle.recipe.recipeRevision}`
              : '—'
          }}
        </dd>
        <dt>Content Hash</dt>
        <dd class="mono">{{ selected.currentCycle?.recipe.contentHash ?? '—' }}</dd>
        <dt>Cycle Version</dt>
        <dd>{{ selected.currentCycle?.version ?? '—' }}</dd>
        <dt>Blocked Reason</dt>
        <dd>{{ selected.blockedReason ?? '—' }}</dd>
      </dl>
      <aside v-if="selected.state === 'Clearing'" class="confirmation-blocked">
        <StatusTag tone="warning" label="Device Evidence Required" />
        <p>
          `Pallet.ConfirmCleared` 必须由后续 Good/Fresh 物理清托证据驱动；当前 HMI 不允许把操作员自报值伪装成
          PLC 结果。
        </p>
        <IndustrialButton disabled disabled-reason="尚未接入 Good/Fresh Pallet-absence Projection"
          >确认已清托</IndustrialButton
        >
      </aside>
    </article>

    <HighRiskConfirmDialog
      :open="clearConfirmOpen"
      title="请求清托"
      :target="selected?.palletStationId ?? 'Unknown'"
      :current-state="selected?.state ?? 'Unknown'"
      impact="停止该托盘继续接收新箱并进入 Clearing；原 PalletCycle 与 Evidence 保留。"
      requires-reason
      requires-reauthentication
      @close="clearConfirmOpen = false"
      @confirm="requestClear"
    />
  </div>
</template>

<style scoped>
.pallet-toolbar {
  display: grid;
  grid-template-columns: minmax(320px, 1.4fr) 1fr 180px;
  gap: 18px;
  align-items: end;
  padding: 12px;
  margin-bottom: 10px;
}

.pallet-toolbar label,
.pallet-toolbar > div {
  display: grid;
  gap: 5px;
}

.pallet-toolbar span {
  color: var(--dps-muted);
  font-size: 11px;
}

.pallet-toolbar select {
  min-height: 38px;
  padding: 7px 9px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.station-grid {
  display: grid;
  grid-template-columns: repeat(5, minmax(150px, 1fr));
  gap: 9px;
}

.station-card {
  display: grid;
  gap: 8px;
  min-height: 164px;
  padding: 11px;
  color: inherit;
  text-align: left;
  cursor: pointer;
}

.station-card.selected {
  border-color: var(--dps-primary);
  box-shadow: inset 0 0 0 1px var(--dps-primary);
}

.station-card header {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.station-card strong,
.station-card small {
  display: block;
}

.station-card small {
  color: var(--dps-muted);
}

.pallet-symbol {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 4px;
  min-height: 62px;
  padding: 7px;
  border: 4px solid var(--dps-border-strong);
  background: repeating-linear-gradient(
    90deg,
    transparent 0 30%,
    color-mix(in srgb, var(--dps-border) 45%, transparent) 31% 34%
  );
}

.pallet-symbol span {
  border: 1px solid var(--dps-border);
  background: var(--dps-surface-3);
}

.pallet-symbol span.filled {
  background: color-mix(in srgb, var(--dps-primary) 60%, var(--dps-surface));
  border-color: var(--dps-primary);
}

.station-detail {
  margin-top: 10px;
}

.station-detail dl {
  display: grid;
  grid-template-columns: 150px 1fr;
  gap: 8px 14px;
  padding: 12px;
  margin: 0;
}

.station-detail dt {
  color: var(--dps-muted);
}

.station-detail dd {
  margin: 0;
  overflow-wrap: anywhere;
}

.confirmation-blocked {
  margin: 0 12px 12px;
  padding: 11px;
  border: 1px solid color-mix(in srgb, var(--dps-warning) 42%, var(--dps-border));
  background: color-mix(in srgb, var(--dps-warning) 8%, transparent);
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

@media (width <= 1200px) {
  .station-grid {
    grid-template-columns: repeat(4, 1fr);
  }
}

@media (width <= 900px) {
  .station-grid {
    grid-template-columns: repeat(2, 1fr);
  }

  .pallet-toolbar {
    grid-template-columns: 1fr;
  }
}
</style>
