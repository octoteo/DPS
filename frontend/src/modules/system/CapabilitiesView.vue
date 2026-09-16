<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { useSafeI18n } from '@/i18n'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import NumericKeypadInput from '@/components/NumericKeypadInput.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type {
  CapabilityOverview,
  CapabilityProfile,
  CapabilitySaveDraftPayload,
  CapabilityScope,
  DimensionPolicy,
} from '@/contracts/domain'
import {
  formatDimensionPolicy,
  formatCapabilityScope,
  formatCommandState,
  formatProblemCode,
  formatCommandFailure,
  formatCommandUnknownOutcome,
  toSupportedLocale,
  type SupportedLocale,
} from '@/utils/formatters'
import { useCommandGate } from '@/security/use-command-gate'

const services = useServices()
const { t, locale } = useSafeI18n()
const currentLocale = computed<SupportedLocale>(() => toSupportedLocale(locale.value))
const overview = ref<CapabilityOverview | null>(null)
const selected = ref<CapabilityProfile | null>(null)
const loading = ref(false)
const submitting = ref(false)
const commandError = ref<string | null>(null)
const queryError = ref<string | null>(null)
const error = computed(() => commandError.value ?? queryError.value)
const reason = ref('')
const command = ref<CommandStatus | null>(null)
const confirmOpen = ref(false)
let generation = 0
let commandGeneration = 0

const form = reactive<{
  scope: CapabilityScope
  dimensionPolicy: DimensionPolicy
  minLengthMm: number | null
  maxLengthMm: number | null
  minWidthMm: number | null
  maxWidthMm: number | null
  minHeightMm: number | null
  maxHeightMm: number | null
}>({
  scope: 'Mechanical',
  dimensionPolicy: 'NormalizedHorizontalSides',
  minLengthMm: null,
  maxLengthMm: null,
  minWidthMm: null,
  maxWidthMm: null,
  minHeightMm: null,
  maxHeightMm: null,
})

const saveGate = useCommandGate('Capability.SaveDraft', { targetStateEvidence: true })
const activateGate = useCommandGate('Capability.Activate', { targetStateEvidence: true })
const drafts = computed(
  () => overview.value?.profiles.filter((profile) => profile.lifecycle === 'Draft') ?? [],
)
const activeProfiles = computed(() => [
  { scope: 'Mechanical' as const, profile: overview.value?.activeMechanical ?? null },
  { scope: 'Operational' as const, profile: overview.value?.activeOperational ?? null },
])
const formComplete = computed(() =>
  [
    form.minLengthMm,
    form.maxLengthMm,
    form.minWidthMm,
    form.maxWidthMm,
    form.minHeightMm,
    form.maxHeightMm,
  ].every((value) => value !== null && value > 0),
)
const formValid = computed(() => isCompleteForm(form) && rangesAreOrdered(form))
const saveDisabledReason = computed(() => {
  if (!saveGate.value.allowed) return saveGate.value.disabledReason
  if (!formComplete.value) return t('capabilities.dimensionsUnconfigured')
  if (!formValid.value) return t('capabilities.rangesInvalid')
  if (!reason.value.trim()) return t('capabilities.reasonRequired')
  return null
})
const activationImpact = computed(() => {
  const impact = overview.value?.impact
  if (!impact) return t('capabilities.impactNotCalculated')
  return t('capabilities.impactSummary', {
    count: impact.affectedPackagingMaterialCount,
    integration: impact.recipeEligibilityIntegrationAvailable
      ? t('capabilities.available')
      : t('capabilities.pending'),
  })
})

onMounted(() => void load())
onBeforeUnmount(() => {
  generation += 1
  commandGeneration += 1
})

async function load(): Promise<void> {
  const current = ++generation
  loading.value = true
  queryError.value = null
  try {
    const result = await services.query.capabilityOverview()
    if (current !== generation) return
    overview.value = result
    const currentSelection = selected.value
      ? result.profiles.find((profile) => profile.id === selected.value?.id)
      : null
    if (currentSelection) edit(currentSelection)
  } catch (cause) {
    if (current === generation) queryError.value = message(cause, t('capabilities.queryFailed'))
  } finally {
    if (current === generation) loading.value = false
  }
}

function newDraft(scope: CapabilityScope): void {
  selected.value = null
  form.scope = scope
  form.dimensionPolicy = 'NormalizedHorizontalSides'
  form.minLengthMm = null
  form.maxLengthMm = null
  form.minWidthMm = null
  form.maxWidthMm = null
  form.minHeightMm = null
  form.maxHeightMm = null
  reason.value = ''
  command.value = null
  commandError.value = null
}

function deriveFromActive(scope: CapabilityScope): void {
  const active = scope === 'Mechanical' ? overview.value?.activeMechanical : overview.value?.activeOperational
  if (!active) {
    newDraft(scope)
    queryError.value = t('capabilities.noActiveProfile', {
      scope: formatCapabilityScope(scope, currentLocale.value),
    })
    return
  }
  selected.value = null
  assign(active)
  reason.value = ''
  command.value = null
  commandError.value = null
}

function edit(profile: CapabilityProfile): void {
  selected.value = profile
  assign(profile)
  reason.value = profile.reason
  command.value = null
  commandError.value = null
}

function assign(profile: CapabilityProfile): void {
  form.scope = profile.scope
  form.dimensionPolicy = profile.dimensionPolicy
  form.minLengthMm = profile.lengthMm.minimum
  form.maxLengthMm = profile.lengthMm.maximum
  form.minWidthMm = profile.widthMm.minimum
  form.maxWidthMm = profile.widthMm.maximum
  form.minHeightMm = profile.heightMm.minimum
  form.maxHeightMm = profile.heightMm.maximum
}

async function saveDraft(): Promise<void> {
  if (saveDisabledReason.value) return
  if (!isCompleteForm(form)) return
  const payload: CapabilitySaveDraftPayload = {
    profileId: selected.value?.id ?? null,
    scope: form.scope,
    dimensionPolicy: form.dimensionPolicy,
    minLengthMm: form.minLengthMm,
    maxLengthMm: form.maxLengthMm,
    minWidthMm: form.minWidthMm,
    maxWidthMm: form.maxWidthMm,
    minHeightMm: form.minHeightMm,
    maxHeightMm: form.maxHeightMm,
  }
  await submitAndReconcile('Capability.SaveDraft', payload, reason.value.trim(), selected.value?.version)
}

function requestActivation(profile: CapabilityProfile): void {
  selected.value = profile
  confirmOpen.value = true
}

async function activate(activationReason: string): Promise<void> {
  confirmOpen.value = false
  if (!selected.value) return
  await submitAndReconcile(
    'Capability.Activate',
    { profileId: selected.value.id },
    activationReason,
    selected.value.version,
  )
}

async function submitAndReconcile(
  commandType: 'Capability.SaveDraft' | 'Capability.Activate',
  payload: CapabilitySaveDraftPayload | { profileId: string },
  commandReason: string,
  expectedVersion?: number,
): Promise<void> {
  submitting.value = true
  commandError.value = null
  const current = ++commandGeneration
  const initialCommandId = crypto.randomUUID()
  let trackingCommandId: string = initialCommandId
  let sendAttempted = false
  let accepted = false
  try {
    await services.auth.refreshAntiforgery()
    sendAttempted = true
    const receipt = await services.commands.submit(
      commandType,
      {
        commandId: initialCommandId,
        ...(expectedVersion === undefined ? {} : { expectedVersion }),
        reason: commandReason,
        clientTimestamp: new Date().toISOString(),
        payload,
      },
      { targetStateEvidence: true },
    )
    accepted = true
    trackingCommandId = receipt.commandId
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
    const terminal = await reconcile(receipt.commandId, current)
    command.value = terminal
    if (terminal.state !== 'Completed') {
      commandError.value = formatCommandFailure(terminal, currentLocale.value)
      return
    }
    selected.value = null
    reason.value = ''
    // 读写时序彻底解耦：写命令使命已在 terminal 达成；随后的后台列表刷新哪怕失败，也绝不反向污染写状态机
    try {
      await load()
    } catch (queryCause) {
      queryError.value =
        queryCause instanceof ApplicationError
          ? formatProblemCode(queryCause.problem, currentLocale.value)
          : `${t('system.queryFailed')}: ${queryCause instanceof Error ? queryCause.message : String(queryCause)}`
    }
  } catch (cause) {
    if (current === commandGeneration) {
      // 区分：确定未发送 / 服务端明确拒绝 VS 请求已尝试发送、结果无法确认 (Unknown)
      // 只有在尚未受理（!accepted）的前提下：
      // - 确定未发送：本地校验未过、refreshAntiforgery 失败（sendAttempted 为 false）；
      // - 明确拒绝：服务端返回确定性 4xx 错误（排除 408 请求超时）或前端门禁拦截；
      // 一旦 accepted 为 true，任何后续查询异常（无论 4xx、5xx 还是断网）绝不能推翻写命令已受理的事实，必须判定为 Unknown！
      const isDefinitiveRejection =
        !accepted &&
        (!sendAttempted ||
          (cause instanceof ApplicationError &&
            cause.problem.status >= 400 &&
            cause.problem.status < 500 &&
            cause.problem.status !== 408))

      if (isDefinitiveRejection) {
        // 确定未发送或服务端明确返回 4xx 拒绝受理
        commandError.value =
          cause instanceof ApplicationError
            ? formatProblemCode(cause.problem, currentLocale.value)
            : `${commandType} ${formatCommandState('Failed', currentLocale.value)}: ${cause instanceof Error ? cause.message : String(cause)}`
      } else {
        // 请求已尝试发送，但因网络中断、服务无响应/5xx、超时或响应回执无法确认；
        // 或命令已获得受理但在后续对账查询中超时或网络中断。
        // 遵循主 PRD 第 40 行与 SAD 架构不变量：此时不能判定为 Failed 或未受理，必须显式保持 Unknown 终态并保留 commandId，警告不可重复提交并指引人工对账。
        command.value = {
          commandId: trackingCommandId,
          commandType,
          version: command.value?.commandId === trackingCommandId ? command.value.version : 1,
          createdAt:
            command.value?.commandId === trackingCommandId
              ? command.value.createdAt
              : new Date().toISOString(),
          updatedAt: new Date().toISOString(),
          correlationId:
            command.value?.commandId === trackingCommandId ? command.value.correlationId : trackingCommandId,
          failureCode: null,
          failureDetail: null,
          state: 'Unknown',
        }
        const unknownReason = accepted ? 'reconcile-timeout' : 'receipt-unconfirmed'
        commandError.value = formatCommandUnknownOutcome(
          commandType,
          trackingCommandId,
          currentLocale.value,
          unknownReason,
        )
      }
    }
  } finally {
    if (current === commandGeneration) submitting.value = false
  }
}

async function reconcile(commandId: string, current: number): Promise<CommandStatus> {
  for (let attempt = 0; attempt < 150; attempt += 1) {
    if (current !== commandGeneration) throw new Error('Command reconciliation cancelled.')
    const status = await services.commands.get(commandId)
    command.value = status
    if (['Completed', 'Rejected', 'Failed', 'TimedOut', 'Cancelled', 'Unknown'].includes(status.state))
      return status
    await new Promise((resolve) => window.setTimeout(resolve, 100))
  }
  throw new Error(
    'Command reconciliation timed out; outcome is Unknown until Server reconciliation completes.',
  )
}

function profileLabel(profile: CapabilityProfile | null): string {
  return profile
    ? `${profile.scope} r${String(profile.revision)} · v${String(profile.version)}`
    : 'Unconfigured'
}

function range(profile: CapabilityProfile | null, axis: 'lengthMm' | 'widthMm' | 'heightMm'): string {
  if (!profile) return 'Unconfigured'
  return `${String(profile[axis].minimum)} - ${String(profile[axis].maximum)} mm`
}

type CapabilityForm = typeof form
type CompleteCapabilityForm = Omit<
  CapabilityForm,
  'minLengthMm' | 'maxLengthMm' | 'minWidthMm' | 'maxWidthMm' | 'minHeightMm' | 'maxHeightMm'
> & {
  minLengthMm: number
  maxLengthMm: number
  minWidthMm: number
  maxWidthMm: number
  minHeightMm: number
  maxHeightMm: number
}

function isCompleteForm(value: CapabilityForm): value is CompleteCapabilityForm {
  return [
    value.minLengthMm,
    value.maxLengthMm,
    value.minWidthMm,
    value.maxWidthMm,
    value.minHeightMm,
    value.maxHeightMm,
  ].every((entry) => entry !== null && entry > 0)
}

function rangesAreOrdered(value: CompleteCapabilityForm): boolean {
  return (
    value.minLengthMm <= value.maxLengthMm &&
    value.minWidthMm <= value.maxWidthMm &&
    value.minHeightMm <= value.maxHeightMm
  )
}

function message(cause: unknown, fallback: string): string {
  if (cause instanceof ApplicationError) return formatProblemCode(cause.problem, currentLocale.value)
  return cause instanceof Error ? cause.message : fallback
}
</script>

<template>
  <div class="page capability-page">
    <header class="page-head">
      <div>
        <h1>{{ t('system.capabilitiesTitle') }}</h1>
        <p>{{ t('system.capabilitiesSubtitle') }}</p>
      </div>
      <div class="page-actions">
        <IndustrialButton :busy="loading" @click="load">{{ t('common.refresh') }}</IndustrialButton>
        <StatusTag tone="warning" label="SITE-007 Pending" />
      </div>
    </header>

    <p v-if="error" class="capability-alert" role="alert">{{ error }}</p>
    <article v-if="command" class="card command-strip">
      <div>
        <strong>{{ command.commandType }}</strong
        ><small class="mono">{{ command.commandId }}</small>
      </div>
      <StatusTag
        :tone="
          command.state === 'Completed'
            ? 'success'
            : ['Failed', 'Rejected', 'TimedOut', 'Unknown'].includes(command.state)
              ? 'danger'
              : 'warning'
        "
        :label="formatCommandState(command.state, currentLocale)"
      />
    </article>

    <section class="active-grid" aria-label="Active Capability Profiles">
      <article v-for="item in activeProfiles" :key="item.scope" class="card capability-summary">
        <header>
          <div>
            <small>{{ formatCapabilityScope(item.scope, currentLocale) }}</small>
            <h2>{{ profileLabel(item.profile) }}</h2>
          </div>
          <StatusTag
            :tone="item.profile ? 'success' : 'danger'"
            :label="item.profile ? 'Active' : 'Unconfigured'"
          />
        </header>
        <dl>
          <dt>DimensionPolicy</dt>
          <dd>
            {{
              item.profile
                ? formatDimensionPolicy(item.profile.dimensionPolicy, currentLocale)
                : 'Unconfigured'
            }}
          </dd>
          <dt>Length / LongSide</dt>
          <dd>{{ range(item.profile, 'lengthMm') }}</dd>
          <dt>Width / ShortSide</dt>
          <dd>{{ range(item.profile, 'widthMm') }}</dd>
          <dt>Height</dt>
          <dd>{{ range(item.profile, 'heightMm') }}</dd>
        </dl>
      </article>
    </section>

    <section class="workspace">
      <article class="editor-panel">
        <header class="panel-head">
          <div>
            <h2>
              {{
                selected
                  ? t('capabilities.editTitle', {
                      scope: formatCapabilityScope(selected.scope, currentLocale),
                      revision: selected.revision,
                    })
                  : t('capabilities.newDraftTitle', {
                      scope: formatCapabilityScope(form.scope, currentLocale),
                    })
              }}
            </h2>
            <p>{{ t('capabilities.unconfiguredTip') }}</p>
          </div>
          <div class="panel-actions">
            <IndustrialButton @click="newDraft('Mechanical')">{{
              t('capabilities.createMechanical')
            }}</IndustrialButton>
            <IndustrialButton @click="newDraft('Operational')">{{
              t('capabilities.createOperational')
            }}</IndustrialButton>
          </div>
        </header>
        <div class="derive-actions">
          <IndustrialButton variant="ghost" @click="deriveFromActive(form.scope)">{{
            t('capabilities.deriveFromActive')
          }}</IndustrialButton>
        </div>
        <div class="form-grid">
          <label
            ><span>{{ t('capabilities.scope') }}</span
            ><select v-model="form.scope" :disabled="Boolean(selected)">
              <option value="Mechanical">{{ formatCapabilityScope('Mechanical', currentLocale) }}</option>
              <option value="Operational">{{ formatCapabilityScope('Operational', currentLocale) }}</option>
            </select></label
          >
          <label
            ><span>{{ t('capabilities.dimensionPolicy') }}</span
            ><select v-model="form.dimensionPolicy">
              <option value="NormalizedHorizontalSides">
                {{ formatDimensionPolicy('NormalizedHorizontalSides', currentLocale) }}
              </option>
              <option value="AxisLocked">{{ formatDimensionPolicy('AxisLocked', currentLocale) }}</option>
            </select></label
          >
          <label
            ><span>{{ t('capabilities.minLengthLongSide') }}</span
            ><NumericKeypadInput v-model="form.minLengthMm" :min="0.001" :max="100000" unit="mm"
          /></label>
          <label
            ><span>{{ t('capabilities.maxLengthLongSide') }}</span
            ><NumericKeypadInput v-model="form.maxLengthMm" :min="0.001" :max="100000" unit="mm"
          /></label>
          <label
            ><span>{{ t('capabilities.minWidthShortSide') }}</span
            ><NumericKeypadInput v-model="form.minWidthMm" :min="0.001" :max="100000" unit="mm"
          /></label>
          <label
            ><span>{{ t('capabilities.maxWidthShortSide') }}</span
            ><NumericKeypadInput v-model="form.maxWidthMm" :min="0.001" :max="100000" unit="mm"
          /></label>
          <label
            ><span>{{ t('capabilities.minHeight') }}</span
            ><NumericKeypadInput v-model="form.minHeightMm" :min="0.001" :max="100000" unit="mm"
          /></label>
          <label
            ><span>{{ t('capabilities.maxHeight') }}</span
            ><NumericKeypadInput v-model="form.maxHeightMm" :min="0.001" :max="100000" unit="mm"
          /></label>
        </div>
        <label class="reason-field"
          ><span>{{ t('capabilities.reason') }}</span
          ><textarea v-model="reason" maxlength="512" rows="3" />
        </label>
        <footer class="editor-footer">
          <span class="disabled-copy">{{ saveDisabledReason }}</span>
          <IndustrialButton
            variant="primary"
            :busy="submitting"
            :disabled="Boolean(saveDisabledReason)"
            :disabled-reason="saveDisabledReason"
            @click="saveDraft"
            >{{ t('capabilities.saveDraft') }}</IndustrialButton
          >
        </footer>
      </article>

      <aside class="impact-panel">
        <header>
          <h2>{{ t('capabilities.diffImpact') }}</h2>
          <StatusTag tone="info" :label="t('capabilities.serverProjection')" />
        </header>
        <dl>
          <dt>{{ t('capabilities.packagingMaterial') }}</dt>
          <dd>{{ overview?.impact.affectedPackagingMaterialCount ?? 0 }}</dd>
          <dt>{{ t('capabilities.publishedRecipe') }}</dt>
          <dd>{{ overview?.impact.affectedPublishedRecipeCount ?? 0 }}</dd>
          <dt>{{ t('capabilities.recipeIntegration') }}</dt>
          <dd>
            {{
              overview?.impact.recipeEligibilityIntegrationAvailable
                ? t('capabilities.available')
                : t('capabilities.pending')
            }}
          </dd>
        </dl>
        <ul>
          <li v-for="reasonCode in overview?.impact.disabledReasons ?? []" :key="reasonCode" class="mono">
            {{ reasonCode }}
          </li>
        </ul>
      </aside>
    </section>

    <article class="card draft-list">
      <header class="card__head">
        {{ t('capabilities.draftProfiles') }}<span class="grow" /><StatusTag
          tone="neutral"
          :label="String(drafts.length)"
        />
      </header>
      <div v-if="drafts.length === 0" class="empty-state">{{ t('capabilities.noDrafts') }}</div>
      <div v-else class="draft-rows">
        <div v-for="profile in drafts" :key="profile.id" class="draft-row">
          <button type="button" @click="edit(profile)">
            <strong>{{ profile.scope }} r{{ profile.revision }}</strong
            ><small>{{ profile.dimensionPolicy }} · v{{ profile.version }}</small>
          </button>
          <span class="mono">{{ profile.reason }}</span>
          <IndustrialButton
            variant="danger"
            :disabled="!activateGate.allowed"
            :disabled-reason="activateGate.disabledReason"
            @click="requestActivation(profile)"
            >{{ t('capabilities.activate') }}</IndustrialButton
          >
        </div>
      </div>
    </article>

    <HighRiskConfirmDialog
      :open="confirmOpen"
      :title="t('capabilities.activateDialogTitle')"
      :target="selected ? `${selected.scope} r${selected.revision}` : 'Unknown'"
      :current-state="selected?.lifecycle ?? 'Unknown'"
      :impact="activationImpact"
      requires-reason
      requires-reauthentication
      @close="confirmOpen = false"
      @confirm="activate"
    />
  </div>
</template>

<style scoped>
.capability-page {
  max-width: 1600px;
}

.active-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px;
  margin-bottom: 10px;
}

.capability-summary {
  padding: 12px;
}

.capability-summary header,
.impact-panel header,
.panel-head,
.editor-footer,
.command-strip,
.draft-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.capability-summary h2,
.capability-summary small {
  margin: 0;
}

.capability-summary dl,
.impact-panel dl {
  display: grid;
  grid-template-columns: 150px 1fr;
  gap: 7px;
  margin: 12px 0 0;
}

dd {
  margin: 0;
  font-family: var(--dps-font-mono);
}

.workspace {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 330px;
  gap: 10px;
  margin-bottom: 10px;
}

.editor-panel,
.impact-panel {
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
}

.panel-head,
.impact-panel header {
  padding: 12px;
  border-bottom: 1px solid var(--dps-border);
}

.panel-head h2,
.impact-panel h2,
.panel-head p {
  margin: 0;
}

.panel-head p {
  margin-top: 4px;
  color: var(--dps-muted);
}

.panel-actions,
.derive-actions {
  display: flex;
  gap: 8px;
}

.derive-actions {
  padding: 8px 12px 0;
}

.form-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px;
  padding: 12px;
}

label {
  display: grid;
  gap: 5px;
  color: var(--dps-muted);
  font-size: 11px;
}

select,
textarea {
  width: 100%;
  min-height: var(--dps-touch);
  padding: 8px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.reason-field {
  padding: 0 12px 12px;
}

.editor-footer {
  padding: 10px 12px;
  background: var(--dps-surface-2);
  border-top: 1px solid var(--dps-border);
}

.disabled-copy {
  color: var(--dps-muted);
  font-size: 11px;
}

.impact-panel dl,
.impact-panel ul {
  margin: 12px;
}

.impact-panel li {
  margin-bottom: 7px;
  color: var(--dps-warning);
  overflow-wrap: anywhere;
}

.capability-alert {
  padding: 9px 11px;
  color: var(--dps-danger);
  border: 1px solid currentcolor;
  background: color-mix(in srgb, var(--dps-danger) 7%, transparent);
}

.command-strip {
  margin-bottom: 10px;
  padding: 10px 12px;
  border-left: 3px solid var(--dps-warning);
}

.command-strip strong,
.command-strip small {
  display: block;
}

.draft-rows {
  display: grid;
}

.draft-row {
  min-height: 58px;
  padding: 8px 10px;
  border-top: 1px solid var(--dps-border);
}

.draft-row > button {
  min-width: 210px;
  padding: 0;
  text-align: left;
  color: inherit;
  background: transparent;
  border: 0;
  cursor: pointer;
}

.draft-row strong,
.draft-row small {
  display: block;
}

.draft-row small {
  margin-top: 3px;
  color: var(--dps-muted);
}

.grow {
  flex: 1;
}

@media (width <= 1100px) {
  .workspace {
    grid-template-columns: 1fr;
  }
}

@media (width <= 800px) {
  .active-grid,
  .form-grid {
    grid-template-columns: 1fr;
  }

  .draft-row {
    align-items: flex-start;
    flex-direction: column;
  }
}
</style>
