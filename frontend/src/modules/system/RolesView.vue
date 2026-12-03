<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { computed, onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { useToast } from '@/app/use-toast'
import { useSafeI18n, type SupportedLocale } from '@/i18n'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type { SystemRole, SystemRoles } from '@/contracts/production'
import {
  formatCommandErrorInfo,
  formatQueryErrorInfo,
  formatCommandState,
  toSupportedLocale,
  type CommandErrorInfo,
  type QueryErrorInfo,
} from '@/utils/formatters'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const toast = useToast()
const { t, locale } = useSafeI18n()
const currentLocale = computed<SupportedLocale>(() => toSupportedLocale(locale.value))
const runtime = useRuntimeStore()
const roles = ref<SystemRoles | null>(null)
const rolePage = ref(1)
const rolePageSize = ref(20)
const pagedRoles = computed(() => {
  const items = roles.value?.items ?? []
  const start = (rolePage.value - 1) * rolePageSize.value
  return items.slice(start, start + rolePageSize.value)
})
const loading = ref(false)
const submitting = ref(false)
const rawCommandError = ref<CommandErrorInfo | null>(null)
const rawQueryError = ref<QueryErrorInfo | null>(null)
const commandError = computed(() => formatCommandErrorInfo(rawCommandError.value, currentLocale.value))
const queryError = computed(() => formatQueryErrorInfo(rawQueryError.value, currentLocale.value, t))
const error = computed(() => commandError.value ?? queryError.value)
const command = ref<CommandStatus | null>(null)
const createOpen = ref(false)
const editTarget = ref<SystemRole | null>(null)
const createForm = reactive({ roleName: '', displayName: '' })
const editSelection = ref<string[]>([])
const createGate = useCommandGate('Role.Create', { targetStateEvidence: true })
const saveGate = useCommandGate('Role.SavePermissions', { targetStateEvidence: true })
let requestGeneration = 0
let commandGeneration = 0

// 权限目录按 Domain.Action 前缀分组（目录来自 Server Permissions.All，前端不维护副本）。
const permissionGroups = computed(() => {
  const catalog = roles.value?.permissionCatalog ?? []
  const groups = new Map<string, string[]>()
  for (const permission of catalog) {
    const domain = permission.split('.')[0] ?? permission
    const bucket = groups.get(domain) ?? []
    bucket.push(permission)
    groups.set(domain, bucket)
  }
  return [...groups.entries()].map(([domain, permissions]) => ({ domain, permissions }))
})

onMounted(() => void loadRoles())
onBeforeUnmount(() => {
  requestGeneration += 1
  commandGeneration += 1
})

async function loadRoles(): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  try {
    const projection = await services.query.systemRoles()
    if (generation !== requestGeneration) return
    roles.value = projection
    rawQueryError.value = null
  } catch {
    if (generation === requestGeneration) rawQueryError.value = { key: 'system.queryFailedRoles' }
  } finally {
    if (generation === requestGeneration) loading.value = false
  }
}

function createDisabledReason(): string | null {
  if (!createGate.value.allowed) return createGate.value.disabledReason
  return null
}

// 表单完整性在对话框内校验（确认按钮阻断），不得阻塞打开对话框的入口按钮。
function createFormBlockedReason(): string | null {
  if (!createForm.roleName.trim()) return t('system.mustFillRoleName')
  if (!createForm.displayName.trim()) return t('system.mustFillDisplayName')
  return null
}

function editDisabledReason(role: SystemRole): string | null {
  if (role.isSystemRole) return t('system.systemRoleFrozen')
  if (submitting.value) return t('system.roleProcessing')
  return saveGate.value.disabledReason ?? null
}

function openEdit(role: SystemRole): void {
  if (editDisabledReason(role)) return
  editSelection.value = [...role.permissions]
  editTarget.value = role
}

async function submitCreate(reason: string): Promise<void> {
  createOpen.value = false
  const payload = {
    roleName: createForm.roleName.trim(),
    displayName: createForm.displayName.trim(),
  }
  createForm.roleName = ''
  createForm.displayName = ''
  if (!payload.roleName || !payload.displayName) return
  await runCommand('Role.Create', payload, { reason })
}

async function submitSave(reason: string): Promise<void> {
  const target = editTarget.value
  const permissions = [...editSelection.value]
  editTarget.value = null
  if (!target) return
  await runCommand(
    'Role.SavePermissions',
    { roleName: target.name, permissions },
    { reason, expectedVersion: target.rowVersion },
  )
}

async function runCommand(
  commandType: 'Role.Create' | 'Role.SavePermissions',
  payload: unknown,
  options: { reason: string; expectedVersion?: number },
): Promise<void> {
  submitting.value = true
  rawCommandError.value = null
  const generation = ++commandGeneration
  const initialCommandId = createUuid()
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
      rawCommandError.value = { kind: 'terminal', command: terminal }
      toast.danger(
        `${terminal.failureCode ?? terminal.state}：${terminal.failureDetail ?? '命令未完成，需要人工对账'}`,
      )
    } else {
      toast.success(`${commandType} 操作成功完成`)
    }
    // 读写时序彻底解耦：写命令使命已在 terminal 达成；随后的后台列表刷新哪怕失败，也绝不反向污染写状态机
    try {
      await loadRoles()
    } catch (queryCause) {
      rawQueryError.value = { cause: queryCause, fallbackKey: 'system.queryFailed' }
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
        rawCommandError.value = { kind: 'exception', commandType, cause }
        const errInfo = formatCommandErrorInfo(rawCommandError.value, currentLocale.value)
        if (errInfo) toast.danger(errInfo)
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
        rawCommandError.value = {
          kind: 'unknownOutcome',
          commandType,
          commandId: trackingCommandId,
          reason: unknownReason,
        }
        const errInfo = formatCommandErrorInfo(rawCommandError.value, currentLocale.value)
        if (errInfo) toast.danger(errInfo)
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
  <div class="page roles-page">
    <header class="page-head">
      <div>
        <h1>{{ t('system.rolesTitle') }}</h1>
        <p class="page-sub">{{ t('system.rolesSubtitle') }}</p>
      </div>
      <div class="page-actions">
        <IndustrialButton
          :disabled="Boolean(createDisabledReason()) || submitting"
          :disabled-reason="createDisabledReason()"
          @click="createOpen = true"
        >
          {{ t('system.addRole') }}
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
    <section class="card table-card">
      <div class="card__head">{{ t('system.rolesTitle') }}</div>
      <div class="table-responsive">
        <table class="role-table" :aria-busy="loading">
          <thead>
            <tr>
              <th>{{ t('system.colRoleCode') }}</th>
              <th>{{ t('system.colDisplayName') }}</th>
              <th>
                {{ t('system.colClaims') }}（{{
                  roles?.items.reduce((sum, role) => sum + role.permissions.length, 0) ?? 0
                }}）
              </th>
              <th>{{ t('system.userCount') }}</th>
              <th>{{ t('system.colStatus') }}</th>
              <th>{{ t('common.actions') }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="role in pagedRoles" :key="role.roleId">
              <td class="mono">{{ role.name }}</td>
              <td>{{ role.displayName }}</td>
              <td>
                <div class="claim-badges">
                  <span v-for="permission in role.permissions" :key="permission" class="claim mono">{{
                    permission
                  }}</span>
                  <span v-if="role.permissions.length === 0" class="muted">{{ t('system.noClaims') }}</span>
                </div>
              </td>
              <td class="mono">{{ role.userCount }}</td>
              <td>
                <StatusTag
                  :tone="role.isSystemRole ? 'info' : 'success'"
                  :label="role.isSystemRole ? t('system.systemRole') : t('system.customRole')"
                />
              </td>
              <td>
                <div class="action-cell">
                  <IndustrialButton
                    variant="primary"
                    :busy="submitting && editTarget?.roleId === role.roleId"
                    :disabled="Boolean(editDisabledReason(role))"
                    :disabled-reason="editDisabledReason(role)"
                    @click="openEdit(role)"
                  >
                    {{ t('system.grantPermissions', { version: role.rowVersion }) }}
                  </IndustrialButton>
                </div>
              </td>
            </tr>
            <tr v-if="!roles || roles.items.length === 0">
              <td colspan="6" class="empty-state">{{ t('system.noRolesFound') }}</td>
            </tr>
          </tbody>
        </table>
      </div>
      <footer class="pager">
        <IndustrialPagination
          :page="rolePage"
          :page-size="rolePageSize"
          :total="roles?.items.length ?? 0"
          :loading="loading"
          layout="simple"
          :show-page-size="true"
          @update:page="(p) => (rolePage = p)"
          @update:page-size="
            (s) => {
              rolePageSize = s
              rolePage = 1
            }
          "
        />
      </footer>
    </section>

    <section class="card">
      <div class="card__head">
        {{ t('system.permissionCatalogTitle') }}（{{ roles?.permissionCatalog?.length ?? 0 }}）
      </div>
      <div class="catalog">
        <div v-for="group in permissionGroups" :key="group.domain" class="catalog-group">
          <b class="mono">{{ group.domain }}</b>
          <div class="claim-badges">
            <span v-for="permission in group.permissions" :key="permission" class="claim mono">{{
              permission
            }}</span>
          </div>
        </div>
      </div>
    </section>

    <HighRiskConfirmDialog
      :open="createOpen"
      :title="t('system.addRoleTitle')"
      :target="createForm.roleName || t('system.newRoleTarget')"
      :current-state="t('system.addRoleCurrentState')"
      :impact="t('system.addRoleImpact')"
      :extra-blocked-reason="createFormBlockedReason()"
      requires-reason
      requires-reauthentication
      @close="createOpen = false"
      @confirm="submitCreate"
    >
      <label class="dialog-field">
        <span>{{ t('system.fieldRoleCode') }}</span>
        <input v-model="createForm.roleName" maxlength="64" autocomplete="off" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldDisplayName') }}</span>
        <input v-model="createForm.displayName" maxlength="64" autocomplete="off" />
      </label>
    </HighRiskConfirmDialog>

    <HighRiskConfirmDialog
      :open="editTarget !== null"
      :title="t('system.editRolePermissionsTitle')"
      :target="editTarget ? `${editTarget.name} / ${editTarget.displayName}` : 'Unknown'"
      :current-state="
        editTarget
          ? `${t('system.declaredPermissions', { count: editTarget.permissions.length, version: editTarget.rowVersion })}`
          : 'Unknown'
      "
      :impact="t('system.editRolePermissionsImpact')"
      requires-reason
      requires-reauthentication
      @close="editTarget = null"
      @confirm="submitSave"
    >
      <fieldset class="dialog-field permission-matrix">
        <legend>{{ t('system.permissionClaimsSet') }}</legend>
        <div v-for="group in permissionGroups" :key="group.domain" class="permission-domain">
          <b class="mono">{{ group.domain }}</b>
          <label v-for="permission in group.permissions" :key="permission" class="permission-option">
            <input v-model="editSelection" type="checkbox" :value="permission" />
            <span class="mono">{{ permission }}</span>
          </label>
        </div>
      </fieldset>
    </HighRiskConfirmDialog>
  </div>
</template>

<style scoped>
.roles-page {
  box-sizing: border-box;
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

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
  padding: 10px 12px;
  border-bottom: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font: 700 11px var(--dps-font-mono);
  letter-spacing: 0.05em;
}

.role-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
}

.role-table th,
.role-table td {
  padding: 8px 10px;
  border-bottom: 1px solid var(--dps-border);
  text-align: left;
  vertical-align: top;
}

.table-card {
  flex: 1;
  min-height: 280px;
  display: flex;
  flex-direction: column;
  overflow: hidden;
  margin-top: 0;
}

.role-table th {
  position: sticky;
  top: 0;
  z-index: 2;
  background: var(--dps-surface-2, #f7f4ed);
  color: var(--dps-muted);
  font-weight: 600;
  white-space: nowrap;
}

.claim-badges {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
  max-width: 520px;
}

.claim {
  padding: 2px 6px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 3px;
  font-size: 10px;
}

.mono {
  font-family: var(--dps-font-mono);
}

.muted {
  color: var(--dps-muted);
}

.action-cell {
  display: flex;
  gap: 6px;
}

.empty-state {
  color: var(--dps-muted);
  text-align: center;
}

.catalog {
  display: grid;
  gap: 10px;
  padding: 12px;
}

.catalog-group {
  display: grid;
  gap: 6px;
}

.dialog-field {
  display: grid;
  gap: 6px;
  margin: 0 14px 12px;
}

.dialog-field span,
.dialog-field legend {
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

.permission-matrix {
  max-height: 300px;
  overflow-y: auto;
  padding: 8px 10px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.permission-domain {
  display: grid;
  gap: 4px;
  padding-bottom: 8px;
  margin-bottom: 8px;
  border-bottom: 1px dashed var(--dps-border);
}

.permission-domain:last-child {
  padding-bottom: 0;
  margin-bottom: 0;
  border-bottom: 0;
}

.permission-option {
  display: flex;
  align-items: center;
  gap: 8px;
  min-height: 28px;
  font-size: 11px;
}

.table-responsive {
  flex: 1;
  min-height: 0;
  width: 100%;
  overflow: auto;
  -webkit-overflow-scrolling: touch;
}

.pager {
  flex-shrink: 0;
  padding: 8px 12px;
  border-top: 1px solid var(--dps-border);
}
</style>
