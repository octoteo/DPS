<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { useSafeI18n } from '@/i18n'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type { SystemRoles, SystemUser, SystemUsers } from '@/contracts/production'
import {
  formatProblemCode,
  formatCommandFailure,
  formatCommandState,
  toSupportedLocale,
  type SupportedLocale,
} from '@/utils/formatters'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'

const services = useServices()
const { t, locale } = useSafeI18n()
const currentLocale = computed<SupportedLocale>(() => toSupportedLocale(locale.value))
const runtime = useRuntimeStore()
const session = useSessionStore()
const users = ref<SystemUsers | null>(null)
const roles = ref<SystemRoles | null>(null)
const rolesUnavailable = ref<string | null>(null)
const loading = ref(false)
const submitting = ref(false)
const error = ref<string | null>(null)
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
    error.value = null
  } catch {
    if (generation === requestGeneration) error.value = '用户投影查询失败，列表以最后投影为准'
  }
}

async function loadRoles(): Promise<void> {
  try {
    roles.value = await services.query.systemRoles()
    rolesUnavailable.value = null
  } catch {
    // User.Manage 与 Role.Manage 是独立权限原子；缺 Role.Manage 时角色选择不可用。
    rolesUnavailable.value = '角色目录查询需要 Role.Manage 权限；新增/指派中的角色选择不可用。'
  }
}

function disableReason(user: SystemUser): string | null {
  if (user.isDisabled) return '该账号已禁用'
  if (user.userId === session.user?.userId) return '当前管理员不能禁用自己'
  if (submitting.value) return '禁用命令正在处理'
  return disableGate.value.disabledReason ?? null
}

function createDisabledReason(): string | null {
  if (!createGate.value.allowed) return createGate.value.disabledReason
  if (rolesUnavailable.value) return rolesUnavailable.value
  return null
}

// 表单完整性在对话框内校验（确认按钮阻断），不得阻塞打开对话框的入口按钮。
function createFormBlockedReason(): string | null {
  if (!createForm.userName.trim()) return '必须填写登录账号'
  if (!createForm.displayName.trim()) return '必须填写显示名'
  if (!createForm.temporaryPassword) return '必须设置临时密码'
  if (createForm.temporaryPassword.length < 12)
    return '临时密码长度至少为 12 位，且须包含大写、小写、数字及符号'
  return null
}

function resetFormBlockedReason(): string | null {
  if (resetTarget.value && !resetPassword.value) return '必须设置临时密码'
  if (resetPassword.value && resetPassword.value.length < 12)
    return '临时密码长度至少为 12 位，且须包含大写、小写、数字及符号'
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
  error.value = null
  const generation = ++commandGeneration
  try {
    await services.auth.refreshAntiforgery()
    const receipt = await services.commands.submit(
      commandType,
      {
        commandId: crypto.randomUUID(),
        reason: options.reason,
        ...(options.expectedVersion === undefined ? {} : { expectedVersion: options.expectedVersion }),
        clientTimestamp: new Date().toISOString(),
        payload,
      },
      { targetStateEvidence: true },
    )
    command.value = await reconcile(receipt.commandId, generation)
    if (command.value.state !== 'Completed') {
      error.value = formatCommandFailure(command.value, currentLocale.value)
    }
    await loadUsers()
  } catch (cause) {
    if (generation === commandGeneration) {
      error.value =
        cause instanceof ApplicationError
          ? formatProblemCode(cause.problem, currentLocale.value)
          : `${commandType} ${formatCommandState('Failed', currentLocale.value)}`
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
    <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>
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
            <tr v-for="user in users?.items ?? []" :key="user.userId">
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
    </section>

    <HighRiskConfirmDialog
      :open="disableTarget !== null"
      title="禁用用户账号"
      :target="disableTarget ? `${disableTarget.userName} / ${disableTarget.displayName}` : 'Unknown'"
      :current-state="disableTarget?.isDisabled ? '已禁用' : '启用'"
      impact="账号将被单向禁用，所有持久化 Session 被撤销，已连接 SignalR 会话被中断；重新启用需要独立受控流程。"
      default-reason="产线岗位变动或账号停用"
      requires-reason
      requires-reauthentication
      @close="disableTarget = null"
      @confirm="submitDisable"
    />

    <HighRiskConfirmDialog
      :open="resetTarget !== null"
      title="重置用户密码"
      :target="resetTarget ? `${resetTarget.userName} / ${resetTarget.displayName}` : 'Unknown'"
      :current-state="resetTarget ? `启用 · v${resetTarget.version}` : 'Unknown'"
      impact="密码替换为临时密码并强制首登改密；目标账号全部活动会话立即撤销。"
      default-reason="用户忘记密码重置临时凭证"
      :extra-blocked-reason="resetFormBlockedReason()"
      requires-reason
      requires-reauthentication
      @close="resetTarget = null"
      @confirm="submitReset"
    >
      <label class="dialog-field">
        <span>临时密码（用户首登后强制修改） <span class="required-star">*</span></span>
        <input
          v-model="resetPassword"
          type="password"
          autocomplete="new-password"
          placeholder="至少12位，含大小写、数字及符号，如 Demo@2026!Pass"
        />
        <small class="dialog-hint"
          >⚠️ 密码要求：至少 12 位，且须包含大写、小写、数字及特殊符号（如 !@#$）。</small
        >
      </label>
      <p v-if="resetTarget && !resetPassword" class="dialog-hint">必须设置临时密码才能提交。</p>
    </HighRiskConfirmDialog>

    <HighRiskConfirmDialog
      :open="assignTarget !== null"
      title="指派用户角色"
      :target="assignTarget ? `${assignTarget.userName} / ${assignTarget.displayName}` : 'Unknown'"
      :current-state="
        assignTarget
          ? `当前角色：${assignTarget.roles.join('、') || '无角色'} · v${assignTarget.version}`
          : 'Unknown'
      "
      impact="整体替换该用户的角色集；权限随下一次安全戳校验收敛，可能影响在线会话。"
      default-reason="岗位职责变动调整角色权限"
      requires-reason
      requires-reauthentication
      @close="assignTarget = null"
      @confirm="submitAssign"
    >
      <fieldset class="dialog-field role-picker">
        <legend>目标角色集（整体替换）</legend>
        <label v-for="roleName in roleCatalog" :key="roleName" class="role-option">
          <input v-model="assignSelection" type="checkbox" :value="roleName" />
          <span class="mono">{{ roleName }}</span>
        </label>
      </fieldset>
    </HighRiskConfirmDialog>

    <HighRiskConfirmDialog
      :open="createOpen"
      title="新增用户"
      :target="createForm.userName || '新用户'"
      :current-state="
        createForm.roleNames.length > 0 ? `角色：${createForm.roleNames.join('、')}` : '无初始角色'
      "
      impact="创建账号并设置临时密码；用户首次登录必须修改密码。用户名创建后不可改名。"
      default-reason="新增系统操作账号"
      :extra-blocked-reason="createFormBlockedReason()"
      requires-reason
      requires-reauthentication
      @close="createOpen = false"
      @confirm="submitCreate"
    >
      <label class="dialog-field">
        <span>登录账号（不可改名） <span class="required-star">*</span></span>
        <input
          v-model="createForm.userName"
          maxlength="64"
          autocomplete="off"
          placeholder="例如 operator_01"
        />
      </label>
      <label class="dialog-field">
        <span>显示名 <span class="required-star">*</span></span>
        <input
          v-model="createForm.displayName"
          maxlength="64"
          autocomplete="off"
          placeholder="例如 产线操作员"
        />
      </label>
      <label class="dialog-field">
        <span>临时密码（首登强制修改） <span class="required-star">*</span></span>
        <input
          v-model="createForm.temporaryPassword"
          type="password"
          autocomplete="new-password"
          placeholder="至少12位，含大小写、数字及符号，如 Demo@2026!Pass"
        />
        <small class="dialog-hint"
          >⚠️ 密码要求：至少 12 位，且须包含大写、小写、数字及特殊符号（如 !@#$）。</small
        >
      </label>
      <fieldset class="dialog-field role-picker">
        <legend>初始角色（可选）</legend>
        <label v-for="roleName in roleCatalog" :key="roleName" class="role-option">
          <input v-model="createForm.roleNames" type="checkbox" :value="roleName" />
          <span class="mono">{{ roleName }}</span>
        </label>
      </fieldset>
    </HighRiskConfirmDialog>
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

.user-table th {
  color: var(--dps-muted);
  font-weight: 600;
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
  width: 100%;
  overflow-x: auto;
  -webkit-overflow-scrolling: touch;
}
</style>
