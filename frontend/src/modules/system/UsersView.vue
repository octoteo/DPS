<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { SystemUsers } from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const runtime = useRuntimeStore()
const users = ref<SystemUsers | null>(null)
const loading = ref(false)
const error = ref<string | null>(null)
let requestGeneration = 0

// 用户写操作（新增/编辑/重置密码/禁用）为受控管理面，v2.2 无写 Contract → fail-closed。
const writeDisabledReason = '用户写 Contract（新增/编辑/重置密码/禁用）尚未冻结；账号由受控安装流程管理。'

onMounted(() => void loadUsers())
onBeforeUnmount(() => {
  requestGeneration += 1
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
</script>

<template>
  <div class="page users-page">
    <header class="page-head">
      <div>
        <h1>用户管理</h1>
        <p class="page-sub">用户与角色为 Server 只读投影；账号生命周期由受控安装流程管理。</p>
      </div>
      <div class="page-actions">
        <IndustrialButton disabled :disabled-reason="writeDisabledReason">＋ 新增用户</IndustrialButton>
        <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="runtime.clientState" />
      </div>
    </header>
    <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>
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
                <IndustrialButton disabled :disabled-reason="writeDisabledReason">禁用</IndustrialButton>
              </div>
            </td>
          </tr>
          <tr v-if="!users || users.items.length === 0">
            <td colspan="8" class="empty-state">没有用户投影</td>
          </tr>
        </tbody>
      </table>
    </section>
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
