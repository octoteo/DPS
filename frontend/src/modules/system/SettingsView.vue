<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { useSafeI18n } from '@/i18n'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type { DeploymentSettings, SystemConfig, SystemConfigs } from '@/contracts/production'
import {
  formatProblemCode,
  formatCommandFailure,
  formatCommandState,
  formatCommandUnknownOutcome,
  toSupportedLocale,
  type SupportedLocale,
} from '@/utils/formatters'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const { t, locale } = useSafeI18n()
const currentLocale = computed<SupportedLocale>(() => toSupportedLocale(locale.value))
const runtime = useRuntimeStore()
const configs = ref<SystemConfigs | null>(null)
const deployment = ref<DeploymentSettings | null>(null)
const loading = ref(false)
const submitting = ref(false)
const commandError = ref<string | null>(null)
const queryError = ref<string | null>(null)
const error = computed(() => commandError.value ?? queryError.value)
const command = ref<CommandStatus | null>(null)
const createOpen = ref(false)
const editTarget = ref<SystemConfig | null>(null)
const deleteTarget = ref<SystemConfig | null>(null)
const createForm = reactive({
  code: '',
  name: '',
  value: '',
  groupCode: '',
  orderNo: 100,
  remark: '',
})
const editForm = reactive({
  name: '',
  value: '',
  remark: '',
})
const saveGate = useCommandGate('SystemConfig.Save', { targetStateEvidence: true })
const deleteGate = useCommandGate('SystemConfig.Delete', { targetStateEvidence: true })
let requestGeneration = 0
let commandGeneration = 0

const groupFilter = ref('')
const searchFilter = ref('')

const deploymentUnavailableReason = computed(() => t('system.deploymentUnavailableReason'))

const deploymentSections = computed(() => {
  const settings = deployment.value
  if (!settings) return []
  return [
    {
      title: t('system.groupSecurity'),
      fields: [
        { label: t('system.transportMode'), value: settings.transportMode },
        { label: t('system.sessionLifetime'), value: String(settings.sessionLifetimeMinutesDefault) },
      ],
    },
    {
      title: t('system.groupQueue'),
      fields: [
        { label: t('system.productionQueue'), value: String(settings.runtimeQueueCapacity) },
        { label: t('system.executionQueue'), value: String(settings.executionQueueCapacity) },
        { label: t('system.outboxBatchSize'), value: String(settings.outboxBatchSize) },
        { label: t('system.outboxPollInterval'), value: String(settings.outboxPollIntervalMilliseconds) },
      ],
    },
    {
      title: t('system.groupComm'),
      fields: [
        { label: t('system.defaultTimeout'), value: String(settings.communicationDefaultTimeoutMs) },
        { label: t('system.reconnectInterval'), value: String(settings.communicationReconnectMinMs) },
        { label: t('system.reconnectMaxInterval'), value: String(settings.communicationReconnectMaxMs) },
      ],
    },
    {
      title: t('system.groupPersistence'),
      fields: [
        { label: t('system.busyTimeout'), value: String(settings.persistenceBusyTimeoutSeconds) },
        { label: 'Server Release', value: settings.serverReleaseId },
        { label: 'HMI Release', value: settings.hmiReleaseId },
        { label: 'API Contract', value: settings.apiContractVersion },
        { label: 'Realtime Contract', value: settings.realtimeContractVersion },
      ],
    },
    {
      title: t('system.siteConstraints'),
      fields: settings.siteConstraints.map((constraint) => ({
        label: constraint.key,
        value: constraint.value,
      })),
    },
  ].filter((section) => section.fields.length > 0)
})

onMounted(() => void initialize())
onBeforeUnmount(() => {
  requestGeneration += 1
  commandGeneration += 1
})

async function initialize(): Promise<void> {
  loading.value = true
  try {
    await Promise.all([loadConfigs(), loadDeployment()])
  } finally {
    loading.value = false
  }
}

async function loadConfigs(): Promise<void> {
  const generation = ++requestGeneration
  try {
    const projection = await services.query.systemConfigs({
      page: 1,
      pageSize: 200,
      ...(groupFilter.value.trim() ? { group: groupFilter.value.trim() } : {}),
      ...(searchFilter.value.trim() ? { search: searchFilter.value.trim() } : {}),
    })
    if (generation !== requestGeneration) return
    configs.value = projection
    queryError.value = null
  } catch {
    if (generation === requestGeneration) queryError.value = t('system.queryFailedConfigs')
  }
}

async function loadDeployment(): Promise<void> {
  try {
    deployment.value = await services.query.deploymentSettings()
  } catch {
    deployment.value = null
  }
}

function createDisabledReason(): string | null {
  if (!saveGate.value.allowed) return saveGate.value.disabledReason
  return null
}

// 表单完整性在对话框内校验（确认按钮阻断），不得阻塞打开对话框的入口按钮。
function createFormBlockedReason(): string | null {
  if (!createForm.code.trim()) return t('system.mustFillCode')
  if (!createForm.name.trim()) return t('system.mustFillName')
  return null
}

function editFormBlockedReason(): string | null {
  if (!editForm.name.trim()) return t('system.mustFillName')
  return null
}

function editDisabledReason(): string | null {
  if (submitting.value) return t('system.configProcessing')
  return saveGate.value.disabledReason ?? null
}

function deleteDisabledReason(config: SystemConfig): string | null {
  if (config.isSystem) return t('system.builtinParamCannotDelete')
  if (submitting.value) return t('system.configProcessing')
  return deleteGate.value.disabledReason ?? null
}

function openEdit(config: SystemConfig): void {
  editForm.name = config.name
  editForm.value = config.value ?? ''
  editForm.remark = config.remark ?? ''
  editTarget.value = config
}

async function submitCreate(reason: string): Promise<void> {
  createOpen.value = false
  const payload = {
    code: createForm.code.trim(),
    name: createForm.name.trim(),
    value: createForm.value,
    groupCode: createForm.groupCode.trim() || null,
    orderNo: createForm.orderNo,
    remark: createForm.remark.trim() || null,
  }
  createForm.code = ''
  createForm.name = ''
  createForm.value = ''
  createForm.groupCode = ''
  createForm.orderNo = 100
  createForm.remark = ''
  if (!payload.code || !payload.name) return
  await runCommand('SystemConfig.Save', payload, { reason })
}

async function submitEdit(reason: string): Promise<void> {
  const target = editTarget.value
  editTarget.value = null
  if (!target) return
  await runCommand(
    'SystemConfig.Save',
    {
      code: target.code,
      name: editForm.name.trim(),
      value: editForm.value,
      groupCode: target.groupCode,
      orderNo: target.orderNo,
      remark: editForm.remark.trim() || null,
    },
    { reason, expectedVersion: target.version },
  )
}

async function submitDelete(reason: string): Promise<void> {
  const target = deleteTarget.value
  deleteTarget.value = null
  if (!target) return
  await runCommand('SystemConfig.Delete', { code: target.code }, { reason })
}

async function runCommand(
  commandType: 'SystemConfig.Save' | 'SystemConfig.Delete',
  payload: unknown,
  options: { reason: string; expectedVersion?: number },
): Promise<void> {
  submitting.value = true
  commandError.value = null
  const generation = ++commandGeneration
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
        reason: options.reason,
        ...(options.expectedVersion === undefined ? {} : { expectedVersion: options.expectedVersion }),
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
    const terminal = await reconcile(receipt.commandId, generation)
    command.value = terminal
    if (terminal.state !== 'Completed') {
      commandError.value = formatCommandFailure(terminal, currentLocale.value)
    }
    // 读写时序彻底解耦：写命令使命已在 terminal 达成；随后的后台列表刷新哪怕失败，也绝不反向污染写状态机
    try {
      await loadConfigs()
    } catch (queryCause) {
      queryError.value =
        queryCause instanceof ApplicationError
          ? formatProblemCode(queryCause.problem, currentLocale.value)
          : `${t('system.queryFailed')}: ${queryCause instanceof Error ? queryCause.message : String(queryCause)}`
    }
  } catch (cause) {
    if (generation === commandGeneration) {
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
    if (generation === commandGeneration) submitting.value = false
  }
}

async function reconcile(commandId: string, generation: number): Promise<CommandStatus> {
  for (let attempt = 0; attempt < 150; attempt += 1) {
    if (generation !== commandGeneration) throw new Error('Command reconciliation cancelled.')
    const current = await services.commands.get(commandId)
    if (['Completed', 'Rejected', 'Failed', 'TimedOut', 'Cancelled', 'Unknown'].includes(current.state))
      return current
    await new Promise((resolve) => window.setTimeout(resolve, 100))
  }
  throw new Error('Command reconciliation timed out; outcome remains Unknown until Server reconciliation.')
}
</script>

<template>
  <div class="page settings-page">
    <header class="page-head">
      <div>
        <h1>{{ t('system.settingsTitle') }}</h1>
        <p class="page-sub">
          {{ t('system.settingsSubtitle') }}
        </p>
      </div>
      <div class="page-actions">
        <IndustrialButton
          :disabled="Boolean(createDisabledReason()) || submitting"
          :disabled-reason="createDisabledReason()"
          @click="createOpen = true"
        >
          {{ t('system.addConfig') }}
        </IndustrialButton>
        <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="runtime.clientState" />
      </div>
    </header>
    <p v-if="error" class="inline-alert" role="alert">
      {{ error }}
      <template v-if="command?.commandId && !error.includes(command.commandId)">
        · <span class="mono">{{ command.commandId }}</span>
      </template>
    </p>
    <p v-else-if="command?.state === 'Completed'" class="inline-success" role="status">
      {{ command.commandType }} {{ formatCommandState('Completed', currentLocale) }} ·
      <span class="mono">{{ command.commandId }}</span>
    </p>

    <section class="card">
      <div class="card__head">
        {{ t('system.runtimeConfigsTitle', { count: configs?.total ?? 0 }) }}
        <div class="filter-row">
          <input
            v-model="groupFilter"
            class="filter-input"
            :placeholder="t('system.filterByGroupPlaceholder')"
            @change="loadConfigs"
          />
          <input
            v-model="searchFilter"
            class="filter-input"
            :placeholder="t('system.searchByCodeOrNamePlaceholder')"
            @change="loadConfigs"
          />
          <IndustrialButton :busy="loading" @click="loadConfigs"> {{ t('system.query') }} </IndustrialButton>
        </div>
      </div>
      <div class="table-responsive">
        <table class="config-table" :aria-busy="loading">
          <thead>
            <tr>
              <th>{{ t('common.code') }}</th>
              <th>{{ t('common.name') }}</th>
              <th>{{ t('system.colValue') }}</th>
              <th>{{ t('system.colGroup') }}</th>
              <th>{{ t('system.colType') }}</th>
              <th>{{ t('common.version') }}</th>
              <th>{{ t('system.colRemark') }}</th>
              <th>{{ t('common.actions') }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="config in configs?.items ?? []" :key="config.code">
              <td class="mono">{{ config.code }}</td>
              <td>{{ config.name }}</td>
              <td class="mono">{{ config.value ?? '—' }}</td>
              <td class="mono">{{ config.groupCode ?? '—' }}</td>
              <td>
                <StatusTag
                  :tone="config.isSystem ? 'info' : 'success'"
                  :label="config.isSystem ? t('system.builtIn') : t('system.customRole')"
                />
              </td>
              <td class="mono">v{{ config.version }}</td>
              <td class="remark-cell">{{ config.remark ?? '—' }}</td>
              <td>
                <div class="action-cell">
                  <IndustrialButton
                    :busy="submitting && editTarget?.code === config.code"
                    :disabled="Boolean(editDisabledReason())"
                    :disabled-reason="editDisabledReason()"
                    @click="openEdit(config)"
                  >
                    {{ t('common.edit') }}
                  </IndustrialButton>
                  <IndustrialButton
                    variant="danger"
                    :disabled="Boolean(deleteDisabledReason(config))"
                    :disabled-reason="deleteDisabledReason(config)"
                    @click="deleteTarget = config"
                  >
                    {{ t('common.delete') }}
                  </IndustrialButton>
                </div>
              </td>
            </tr>
            <tr v-if="!configs || configs.items.length === 0">
              <td colspan="8" class="empty-state">{{ t('system.noMatchingConfigs') }}</td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <section class="card">
      <div class="card__head">{{ t('system.deploymentSettingsTitle') }}</div>
      <p v-if="!deployment" class="empty-state">{{ deploymentUnavailableReason }}</p>
      <div v-else class="settings-grid">
        <section v-for="section in deploymentSections" :key="section.title" class="settings-card">
          <div class="settings-card__title">{{ section.title }}</div>
          <div class="settings-card__body">
            <label v-for="field in section.fields" :key="field.label" class="setting-field">
              <span>{{ field.label }}</span>
              <input type="text" :value="field.value" readonly disabled />
            </label>
          </div>
        </section>
      </div>
      <p class="boundary-note">
        {{ t('system.deploymentBoundaryNote') }}
      </p>
    </section>

    <HighRiskConfirmDialog
      :open="createOpen"
      :title="t('system.addConfigTitle')"
      :target="createForm.code || t('system.newConfigTarget')"
      :current-state="t('system.addConfigCurrentState')"
      :impact="t('system.addConfigImpact')"
      :extra-blocked-reason="createFormBlockedReason()"
      requires-reason
      requires-reauthentication
      @close="createOpen = false"
      @confirm="submitCreate"
    >
      <label class="dialog-field">
        <span>{{ t('system.fieldCode') }}</span>
        <input v-model="createForm.code" maxlength="128" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldName') }}</span>
        <input v-model="createForm.name" maxlength="64" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldValue') }}</span>
        <input v-model="createForm.value" maxlength="512" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldGroup') }}</span>
        <input v-model="createForm.groupCode" maxlength="64" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldOrder') }}</span>
        <input v-model.number="createForm.orderNo" type="number" min="0" max="9999" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldRemark') }}</span>
        <input v-model="createForm.remark" maxlength="256" autocomplete="off" />
      </label>
    </HighRiskConfirmDialog>

    <HighRiskConfirmDialog
      :open="editTarget !== null"
      :title="t('system.editConfigTitle')"
      :target="editTarget ? `${editTarget.code}（v${editTarget.version}）` : 'Unknown'"
      :current-state="
        editTarget
          ? `${editTarget.name} = ${editTarget.value ?? t('system.emptyValue')}${editTarget.isSystem ? ` · ${t('system.systemReserved')}` : ''}`
          : 'Unknown'
      "
      :impact="t('system.editConfigImpact')"
      :extra-blocked-reason="editFormBlockedReason()"
      requires-reason
      requires-reauthentication
      @close="editTarget = null"
      @confirm="submitEdit"
    >
      <label class="dialog-field">
        <span>{{ t('system.fieldName') }}</span>
        <input v-model="editForm.name" maxlength="64" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.editFieldValueHint') }}</span>
        <input v-model="editForm.value" maxlength="512" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldRemark') }}</span>
        <input v-model="editForm.remark" maxlength="256" autocomplete="off" />
      </label>
    </HighRiskConfirmDialog>

    <HighRiskConfirmDialog
      :open="deleteTarget !== null"
      :title="t('system.deleteConfigTitle')"
      :target="deleteTarget ? `${deleteTarget.code}（v${deleteTarget.version}）` : 'Unknown'"
      :current-state="
        deleteTarget
          ? `${deleteTarget.name} = ${deleteTarget.value ?? t('system.emptyValue')} · ${t('system.customConfig')}`
          : 'Unknown'
      "
      :impact="t('system.deleteConfigImpact')"
      requires-reason
      requires-reauthentication
      @close="deleteTarget = null"
      @confirm="submitDelete"
    />
  </div>
</template>

<style scoped>
.page-head {
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: 12px;
}

.page-head h1 {
  margin: 0;
  font: 800 22px var(--dps-font-display);
}

.page-sub {
  margin: 4px 0 0;
  color: var(--dps-muted);
  font-size: 12px;
}

.page-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.inline-alert {
  margin-top: 10px;
  padding: 8px 10px;
  background: rgb(200 77 87 / 12%);
  border-left: 3px solid var(--dps-danger);
}

.inline-success {
  margin-top: 10px;
  padding: 8px 10px;
  color: var(--dps-success);
  background: color-mix(in srgb, var(--dps-success) 8%, transparent);
  border-left: 3px solid var(--dps-success);
}

.card {
  margin-top: 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
}

.card__head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  padding: 10px 12px;
  border-bottom: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font: 700 11px var(--dps-font-mono);
  letter-spacing: 0.05em;
}

.filter-row {
  display: flex;
  gap: 6px;
  align-items: center;
}

.filter-input {
  min-height: 32px;
  padding: 5px 8px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  font-size: 11px;
}

.config-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
}

.config-table th,
.config-table td {
  padding: 8px 10px;
  border-bottom: 1px solid var(--dps-border);
  text-align: left;
  vertical-align: top;
}

.config-table th {
  color: var(--dps-muted);
  font-weight: 600;
}

.remark-cell {
  max-width: 220px;
  color: var(--dps-muted);
  font-size: 11px;
}

.mono {
  font-family: var(--dps-font-mono);
}

.empty-state {
  padding: 16px;
  color: var(--dps-muted);
  text-align: center;
}

.action-cell {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
}

.settings-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(260px, 1fr));
  gap: 10px;
  padding: 12px;
}

.settings-card {
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.settings-card__title {
  padding: 8px 10px;
  border-bottom: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font: 700 11px var(--dps-font-mono);
}

.settings-card__body {
  display: grid;
  gap: 10px;
  padding: 10px;
}

.setting-field {
  display: grid;
  gap: 4px;
  color: var(--dps-muted);
  font-size: 11px;
}

.setting-field input {
  min-height: 32px;
  padding: 5px 8px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 3px;
  font-size: 11px;
}

.boundary-note {
  margin: 0;
  padding: 10px 12px;
  border-top: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font-size: 11px;
}

.dialog-field {
  display: grid;
  gap: 6px;
  margin: 0 14px 12px;
}

.dialog-field span {
  color: var(--dps-muted);
  font-size: 11px;
}

.dialog-field input {
  min-height: 38px;
  padding: 7px 9px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.table-responsive {
  width: 100%;
  overflow-x: auto;
  -webkit-overflow-scrolling: touch;
}
</style>
