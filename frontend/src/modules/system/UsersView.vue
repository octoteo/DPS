<script setup lang="ts">
import { createUuid } from '@/utils/uuid'
import { computed, onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { useToast } from '@/app/use-toast'
import { useSafeI18n, type SupportedLocale, type MessageKey } from '@/i18n'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type { SystemRoles, SystemUser, SystemUsers } from '@/contracts/production'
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
import { useSessionStore } from '@/stores/session.store'

const services = useServices()
const toast = useToast()
const { t, locale } = useSafeI18n()
const currentLocale = computed<SupportedLocale>(() => toSupportedLocale(locale.value))
const runtime = useRuntimeStore()
const session = useSessionStore()
const users = ref<SystemUsers | null>(null)
const userPage = ref(1)
const userPageSize = ref(20)
const pagedUsers = computed(() => {
  const items = users.value?.items ?? []
  const start = (userPage.value - 1) * userPageSize.value
  return items.slice(start, start + userPageSize.value)
})
const roles = ref<SystemRoles | null>(null)
const rolesUnavailableKey = ref<MessageKey | null>(null)
const rolesUnavailable = computed(() => (rolesUnavailableKey.value ? t(rolesUnavailableKey.value) : null))
const loading = ref(false)
const submitting = ref(false)
const rawCommandError = ref<CommandErrorInfo | null>(null)
const rawQueryError = ref<QueryErrorInfo | null>(null)
const commandError = computed(() => formatCommandErrorInfo(rawCommandError.value, currentLocale.value))
const queryError = computed(() => formatQueryErrorInfo(rawQueryError.value, currentLocale.value, t))
const error = computed(() => commandError.value ?? queryError.value)
const command = ref<CommandStatus | null>(null)
const disableTarget = ref<SystemUser | null>(null)
const resetTarget = ref<SystemUser | null>(null)
const assignTarget = ref<SystemUser | null>(null)
const createOpen = ref(false)
const createForm = reactive({
  userName: '',
  displayName: '',
  temporaryPassword: '',
  roleNames: [] as string[],
})
const assignSelection = ref<string[]>([])
const resetPassword = ref('')
const disableGate = useCommandGate('User.Disable', { targetStateEvidence: true })
const createGate = useCommandGate('User.Create', { targetStateEvidence: true })
const assignGate = useCommandGate('User.AssignRoles', { targetStateEvidence: true })
const resetGate = useCommandGate('User.ResetPassword', { targetStateEvidence: true })
let requestGeneration = 0
let commandGeneration = 0

const roleCatalog = computed(() => roles.value?.items.map((role) => role.name) ?? [])

onMounted(() => void initialize())
onBeforeUnmount(() => {
  requestGeneration += 1
  commandGeneration += 1
})

async function initialize(): Promise<void> {
  loading.value = true
  try {
    await Promise.all([loadUsers(), loadRoles()])
  } finally {
    loading.value = false
  }
}

async function loadUsers(): Promise<void> {
  const generation = ++requestGeneration
  try {
    const projection = await services.query.systemUsers()
    if (generation !== requestGeneration) return
    users.value = projection
    rawQueryError.value = null
  } catch {
    if (generation === requestGeneration) rawQueryError.value = { key: 'system.queryFailedUsers' }
  }
}

async function loadRoles(): Promise<void> {
  try {
    roles.value = await services.query.systemRoles()
    rolesUnavailableKey.value = null
  } catch {
    // User.Manage 与 Role.Manage 是独立权限原子；缺 Role.Manage 时角色选择不可用。
    rolesUnavailableKey.value = 'system.rolesUnavailableReason'
  }
}

function disableReason(user: SystemUser): string | null {
  if (user.isDisabled) return t('system.disableUser')
  if (user.userId === session.user?.userId) return t('system.currentAccount')
  if (submitting.value) return t('system.userProcessing')
  return disableGate.value.disabledReason ?? null
}

function createDisabledReason(): string | null {
  if (!createGate.value.allowed) return createGate.value.disabledReason
  if (rolesUnavailable.value) return rolesUnavailable.value
  return null
}

// 表单完整性在对话框内校验（确认按钮阻断），不得阻塞打开对话框的入口按钮。
function createFormBlockedReason(): string | null {
  if (!createForm.userName.trim()) return t('system.mustFillUserName')
  if (!createForm.displayName.trim()) return t('system.mustFillDisplayName')
  if (!createForm.temporaryPassword) return t('system.mustFillTempPassword')
  if (createForm.temporaryPassword.length < 12) return t('system.passwordHint')
  return null
}

function resetFormBlockedReason(): string | null {
  if (resetTarget.value && !resetPassword.value) return t('system.mustFillTempPassword')
  if (resetPassword.value && resetPassword.value.length < 12) return t('system.passwordHint')
  return null
}

function openAssign(user: SystemUser): void {
  assignSelection.value = [...user.roles]
  assignTarget.value = user
}

async function submitDisable(reason: string): Promise<void> {
  const target = disableTarget.value
  disableTarget.value = null
  if (!target) return
  await runCommand('User.Disable', { userId: target.userId }, { reason })
}

async function submitReset(reason: string): Promise<void> {
  const target = resetTarget.value
  const temporaryPassword = resetPassword.value
  resetTarget.value = null
  resetPassword.value = ''
  if (!target || !temporaryPassword) return
  await runCommand(
    'User.ResetPassword',
    { userId: target.userId, temporaryPassword },
    { reason, expectedVersion: target.version },
  )
}

async function submitAssign(reason: string): Promise<void> {
  const target = assignTarget.value
  const roleNames = [...assignSelection.value]
  assignTarget.value = null
  if (!target) return
  await runCommand(
    'User.AssignRoles',
    { userId: target.userId, roleNames },
    { reason, expectedVersion: target.version },
  )
}

async function submitCreate(reason: string): Promise<void> {
  createOpen.value = false
  const payload = {
    userName: createForm.userName.trim(),
    displayName: createForm.displayName.trim(),
    temporaryPassword: createForm.temporaryPassword,
    roleNames: [...createForm.roleNames],
  }
  createForm.userName = ''
  createForm.displayName = ''
  createForm.temporaryPassword = ''
  createForm.roleNames = []
  if (!payload.userName || !payload.displayName || !payload.temporaryPassword) return
  await runCommand('User.Create', payload, { reason })
}

async function runCommand(
  commandType: 'User.Disable' | 'User.ResetPassword' | 'User.AssignRoles' | 'User.Create',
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
      await loadUsers()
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
  <div class="page users-page">
    <header class="page-head">
      <div>
        <h1>{{ t('system.usersTitle') }}</h1>
        <p class="page-sub">{{ t('system.usersSubtitle') }}</p>
      </div>
      <div class="page-actions">
        <IndustrialButton
          :disabled="Boolean(createDisabledReason()) || submitting"
          :disabled-reason="createDisabledReason()"
          @click="createOpen = true"
        >
          {{ t('system.addUser') }}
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
    <p v-if="rolesUnavailable" class="inline-alert" role="status">{{ rolesUnavailable }}</p>
    <section class="card table-card">
      <div class="card__head">{{ t('system.usersTitle') }}</div>
      <div class="table-responsive">
        <table class="user-table" :aria-busy="loading">
          <thead>
            <tr>
              <th>{{ t('system.colAccount') }}</th>
              <th>{{ t('system.colDisplayName') }}</th>
              <th>{{ t('system.colRoles') }}</th>
              <th>{{ t('system.colStatus') }}</th>
              <th>{{ t('system.firstLoginChange') }}</th>
              <th>{{ t('system.colCreatedAt') }}</th>
              <th>{{ t('system.lastLogin') }}</th>
              <th>{{ t('common.actions') }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="user in pagedUsers" :key="user.userId">
              <td class="mono">{{ user.userName }}</td>
              <td>{{ user.displayName }}</td>
              <td>
                <div class="role-badges">
                  <span v-for="role in user.roles" :key="role" class="role mono">{{ role }}</span>
                  <span v-if="user.roles.length === 0" class="muted">{{ t('system.noRoles') }}</span>
                </div>
              </td>
              <td>
                <StatusTag
                  :tone="user.isDisabled ? 'danger' : 'success'"
                  :label="user.isDisabled ? t('system.disableUser') : t('system.enableUser')"
                />
              </td>
              <td>{{ user.requiresPasswordChange ? t('system.pending') : t('system.completed') }}</td>
              <td class="mono">{{ user.createdAt }}</td>
              <td class="mono">{{ user.lastLoginAt ?? '—' }}</td>
              <td>
                <div class="action-cell">
                  <IndustrialButton
                    :busy="submitting"
                    :disabled="
                      user.isDisabled || Boolean(assignGate.disabledReason) || Boolean(rolesUnavailable)
                    "
                    :disabled-reason="
                      assignGate.disabledReason ??
                      rolesUnavailable ??
                      (user.isDisabled ? '已禁用账号不可指派角色' : null)
                    "
                    @click="openAssign(user)"
                  >
                    {{ t('system.roles') }}
                  </IndustrialButton>
                  <IndustrialButton
                    :busy="submitting"
                    :disabled="user.isDisabled || Boolean(resetGate.disabledReason)"
                    :disabled-reason="
                      resetGate.disabledReason ?? (user.isDisabled ? '已禁用账号不可重置密码' : null)
                    "
                    @click="((resetTarget = user), (resetPassword = ''))"
                  >
                    {{ t('system.resetPassword') }}
                  </IndustrialButton>
                  <IndustrialButton
                    variant="danger"
                    :busy="submitting && disableTarget?.userId === user.userId"
                    :disabled="Boolean(disableReason(user))"
                    :disabled-reason="disableReason(user)"
                    @click="disableTarget = user"
                  >
                    {{ t('system.disableUser') }}
                  </IndustrialButton>
                </div>
              </td>
            </tr>
            <tr v-if="!users || users.items.length === 0">
              <td colspan="8" class="empty-state">{{ t('system.noUsers') }}</td>
            </tr>
          </tbody>
        </table>
      </div>
      <footer class="pager">
        <IndustrialPagination
          :page="userPage"
          :page-size="userPageSize"
          :total="users?.items?.length ?? 0"
          :loading="loading"
          size="compact"
          layout="simple"
          :show-page-size="true"
          @update:page="(p) => (userPage = p)"
          @update:page-size="
            (s) => {
              userPageSize = s
              userPage = 1
            }
          "
        />
      </footer>
    </section>

    <HighRiskConfirmDialog
      :open="disableTarget !== null"
      :title="t('system.disableUserTitle')"
      :target="disableTarget ? `${disableTarget.userName} / ${disableTarget.displayName}` : 'Unknown'"
      :current-state="disableTarget?.isDisabled ? t('system.disabledState') : t('system.enabledState')"
      :impact="t('system.disableUserImpact')"
      :default-reason="t('system.defaultReasonDisableUser')"
      requires-reason
      requires-reauthentication
      @close="disableTarget = null"
      @confirm="submitDisable"
    />

    <HighRiskConfirmDialog
      :open="resetTarget !== null"
      :title="t('system.resetPasswordTitle')"
      :target="resetTarget ? `${resetTarget.userName} / ${resetTarget.displayName}` : 'Unknown'"
      :current-state="resetTarget ? `${t('system.enableUser')} · v${resetTarget.version}` : 'Unknown'"
      :impact="t('system.resetPasswordImpact')"
      :default-reason="t('system.defaultReasonResetPassword')"
      :extra-blocked-reason="resetFormBlockedReason()"
      requires-reason
      requires-reauthentication
      @close="resetTarget = null"
      @confirm="submitReset"
    >
      <label class="dialog-field">
        <span>{{ t('system.fieldTempPassword') }} <span class="required-star">*</span></span>
        <input
          v-model="resetPassword"
          type="password"
          autocomplete="new-password"
          :placeholder="t('system.passwordPlaceholder')"
        />
        <small class="dialog-hint">{{ t('system.passwordHint') }}</small>
      </label>
      <p v-if="resetTarget && !resetPassword" class="dialog-hint">{{ t('system.mustFillTempPassword') }}</p>
    </HighRiskConfirmDialog>

    <HighRiskConfirmDialog
      :open="assignTarget !== null"
      :title="t('system.assignRolesTitle')"
      :target="assignTarget ? `${assignTarget.userName} / ${assignTarget.displayName}` : 'Unknown'"
      :current-state="
        assignTarget
          ? `${t('system.currentRolesPrefix')}${assignTarget.roles.join('、') || t('system.noRoles')} · v${assignTarget.version}`
          : 'Unknown'
      "
      :impact="t('system.assignRolesImpact')"
      :default-reason="t('system.defaultReasonAssignRoles')"
      requires-reason
      requires-reauthentication
      @close="assignTarget = null"
      @confirm="submitAssign"
    >
      <fieldset class="dialog-field role-picker">
        <legend>{{ t('system.targetRoleSet') }}</legend>
        <label v-for="roleName in roleCatalog" :key="roleName" class="role-option">
          <input v-model="assignSelection" type="checkbox" :value="roleName" />
          <span class="mono">{{ roleName }}</span>
        </label>
      </fieldset>
    </HighRiskConfirmDialog>

    <HighRiskConfirmDialog
      :open="createOpen"
      :title="t('system.addUserTitle')"
      :target="createForm.userName || t('system.newUserTarget')"
      :current-state="
        createForm.roleNames.length > 0
          ? `${t('system.roles')}：${createForm.roleNames.join('、')}`
          : t('system.noInitialRole')
      "
      :impact="t('system.addUserImpact')"
      :default-reason="t('system.defaultReasonAddUser')"
      :extra-blocked-reason="createFormBlockedReason()"
      requires-reason
      requires-reauthentication
      @close="createOpen = false"
      @confirm="submitCreate"
    >
      <label class="dialog-field">
        <span>{{ t('system.fieldUserName') }} <span class="required-star">*</span></span>
        <input v-model="createForm.userName" maxlength="64" autocomplete="off" placeholder="operator_01" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldDisplayName') }} <span class="required-star">*</span></span>
        <input v-model="createForm.displayName" maxlength="64" autocomplete="off" placeholder="Operator" />
      </label>
      <label class="dialog-field">
        <span>{{ t('system.fieldTempPassword') }} <span class="required-star">*</span></span>
        <input
          v-model="createForm.temporaryPassword"
          type="password"
          autocomplete="new-password"
          :placeholder="t('system.passwordPlaceholder')"
        />
        <small class="dialog-hint">{{ t('system.passwordHint') }}</small>
      </label>
      <fieldset class="dialog-field role-picker">
        <legend>{{ t('system.initialRoles') }}</legend>
        <label v-for="roleName in roleCatalog" :key="roleName" class="role-option">
          <input v-model="createForm.roleNames" type="checkbox" :value="roleName" />
          <span class="mono">{{ roleName }}</span>
        </label>
      </fieldset>
    </HighRiskConfirmDialog>
  </div>
</template>

<style scoped>
.users-page {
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

.user-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
}

.user-table th,
.user-table td {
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

.user-table th {
  position: sticky;
  top: 0;
  z-index: 2;
  background: var(--dps-surface-2, #f7f4ed);
  color: var(--dps-muted);
  font-weight: 600;
  white-space: nowrap;
}

.role-badges {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.role {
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
  flex-wrap: wrap;
}

.empty-state {
  color: var(--dps-muted);
  text-align: center;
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

.dialog-hint {
  margin: 0 14px 12px;
  color: var(--dps-warning, #8a5a00);
  font-size: 11px;
}

.role-picker {
  max-height: 180px;
  overflow-y: auto;
  padding: 8px 10px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.role-option {
  display: flex;
  align-items: center;
  gap: 8px;
  min-height: 32px;
}

.required-star {
  color: var(--dps-danger);
  font-weight: bold;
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
