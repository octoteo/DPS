<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { useServices } from '@/app/use-services'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { CommandStatus } from '@/contracts/commands'
import type { SystemUsers } from '@/contracts/production'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'

const services = useServices()
const runtime = useRuntimeStore()
const session = useSessionStore()
const users = ref<SystemUsers | null>(null)
const loading = ref(false)
const submitting = ref(false)
const error = ref<string | null>(null)
const command = ref<CommandStatus | null>(null)
const disableTarget = ref<SystemUsers['items'][number] | null>(null)
const disableGate = useCommandGate('User.Disable', { targetStateEvidence: true })
let requestGeneration = 0
let commandGeneration = 0

const writeDisabledReason = '新增、编辑与重置密码 Contract 尚未冻结；当前仅禁用操作已接入受审计 Command。'

onMounted(() => void loadUsers())
onBeforeUnmount(() => {
  requestGeneration += 1
  commandGeneration += 1
})

async function loadUsers(): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  try {
    const projection = await services.query.systemUsers()
    if (generation !== requestGeneration) return
    users.value = projection
    error.value = null
  } catch {
    if (generation === requestGeneration) error.value = '用户投影查询失败，列表以最后投影为准'
  } finally {
    if (generation === requestGeneration) loading.value = false
  }
}

function disableReason(user: SystemUsers['items'][number]): string | null {
  if (user.isDisabled) return '该账号已禁用'
  if (user.userId === session.user?.userId) return '当前管理员不能禁用自己'
  if (submitting.value) return '禁用命令正在处理'
  return disableGate.value.disabledReason ?? null
}

function openDisable(user: SystemUsers['items'][number]): void {
  if (disableReason(user)) return
  disableTarget.value = user
}

function closeDisable(): void {
  disableTarget.value = null
}

async function submitDisable(reason: string): Promise<void> {
  const target = disableTarget.value
  if (!target) return
  submitting.value = true
  error.value = null
  const generation = ++commandGeneration
  try {
    await services.auth.refreshAntiforgery()
    const receipt = await services.commands.submit(
      'User.Disable',
      {
        commandId: crypto.randomUUID(),
        reason,
        clientTimestamp: new Date().toISOString(),
        payload: { userId: target.userId },
      },
      { targetStateEvidence: true },
    )
    command.value = await reconcile(receipt.commandId, generation)
    if (command.value.state !== 'Completed') {
      error.value = `${command.value.failureCode ?? command.value.state}：${command.value.failureDetail ?? '结果需要人工对账。'}`
    }
    closeDisable()
    await loadUsers()
  } catch {
    if (generation === commandGeneration) error.value = 'User.Disable 失败'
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
        <h1>用户管理</h1>
        <p class="page-sub">用户列表为 Server 投影；禁用经高风险 Command 执行并立即撤销目标账号 Session。</p>
      </div>
      <div class="page-actions">
        <IndustrialButton disabled :disabled-reason="writeDisabledReason">＋ 新增用户</IndustrialButton>
        <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="runtime.clientState" />
      </div>
    </header>
    <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>
    <p v-else-if="command?.state === 'Completed'" class="inline-success" role="status">
      User.Disable 已完成 · <span class="mono">{{ command.commandId }}</span>
    </p>
    <section class="card">
      <div class="card__head">User Projection</div>
      <table class="user-table" :aria-busy="loading">
        <thead>
          <tr>
            <th>账号</th>
            <th>姓名</th>
            <th>角色</th>
            <th>状态</th>
            <th>首次改密</th>
            <th>创建时间</th>
            <th>最近登录</th>
            <th>操作</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="user in users?.items ?? []" :key="user.userId">
            <td class="mono">{{ user.userName }}</td>
            <td>{{ user.displayName }}</td>
            <td>
              <div class="role-badges">
                <span v-for="role in user.roles" :key="role" class="role mono">{{ role }}</span>
                <span v-if="user.roles.length === 0" class="muted">无角色</span>
              </div>
            </td>
            <td>
              <StatusTag
                :tone="user.isDisabled ? 'danger' : 'success'"
                :label="user.isDisabled ? '禁用' : '启用'"
              />
            </td>
            <td>{{ user.requiresPasswordChange ? '待完成' : '已完成' }}</td>
            <td class="mono">{{ user.createdAt }}</td>
            <td class="mono">{{ user.lastLoginAt ?? '—' }}</td>
            <td>
              <div class="action-cell">
                <IndustrialButton disabled :disabled-reason="writeDisabledReason">编辑</IndustrialButton>
                <IndustrialButton disabled :disabled-reason="writeDisabledReason">重置密码</IndustrialButton>
                <IndustrialButton
                  variant="danger"
                  :busy="submitting && disableTarget?.userId === user.userId"
                  :disabled="Boolean(disableReason(user))"
                  :disabled-reason="disableReason(user)"
                  @click="openDisable(user)"
                >
                  禁用
                </IndustrialButton>
              </div>
            </td>
          </tr>
          <tr v-if="!users || users.items.length === 0">
            <td colspan="8" class="empty-state">没有用户投影</td>
          </tr>
        </tbody>
      </table>
    </section>
    <HighRiskConfirmDialog
      :open="disableTarget !== null"
      title="禁用用户账号"
      :target="disableTarget ? `${disableTarget.userName} / ${disableTarget.displayName}` : 'Unknown'"
      :current-state="disableTarget?.isDisabled ? '已禁用' : '启用'"
      impact="账号将被单向禁用，所有持久化 Session 被撤销，已连接 SignalR 会话被中断；重新启用需要独立受控流程。"
      requires-reason
      requires-reauthentication
      @close="closeDisable"
      @confirm="submitDisable"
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
</style>
