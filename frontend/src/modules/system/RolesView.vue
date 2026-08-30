<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { SystemRoles } from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const runtime = useRuntimeStore()
const roles = ref<SystemRoles | null>(null)
const loading = ref(false)
const error = ref<string | null>(null)
let requestGeneration = 0

// 角色与授权变更为受控管理面（User/Role 写 Contract 在 v2.2 不存在）→ fail-closed。
const editDisabledReason = '角色写 Contract（新增/编辑/授权保存）尚未冻结；授权以受控安装流程管理。'

onMounted(() => void loadRoles())
onBeforeUnmount(() => {
  requestGeneration += 1
})

async function loadRoles(): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  try {
    const projection = await services.query.systemRoles()
    if (generation !== requestGeneration) return
    roles.value = projection
    error.value = null
  } catch {
    if (generation === requestGeneration) error.value = '角色投影查询失败，列表以最后投影为准'
  } finally {
    if (generation === requestGeneration) loading.value = false
  }
}
</script>

<template>
  <div class="page roles-page">
    <header class="page-head">
      <div>
        <h1>权限管理</h1>
        <p class="page-sub">角色与权限声明为 Server 只读投影；授权变更走受控安装流程。</p>
      </div>
      <div class="page-actions">
        <IndustrialButton disabled :disabled-reason="editDisabledReason">＋ 新增角色</IndustrialButton>
        <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="runtime.clientState" />
      </div>
    </header>
    <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>
    <section class="card">
      <div class="card__head">Role Projection</div>
      <table class="role-table" :aria-busy="loading">
        <thead>
          <tr>
            <th>角色编码</th>
            <th>显示名</th>
            <th>
              权限声明（{{ roles?.items.reduce((sum, role) => sum + role.permissions.length, 0) ?? 0 }}）
            </th>
            <th>用户数</th>
            <th>状态</th>
            <th>操作</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="role in roles?.items ?? []" :key="role.roleId">
            <td class="mono">{{ role.name }}</td>
            <td>{{ role.displayName }}</td>
            <td>
              <div class="claim-badges">
                <span v-for="permission in role.permissions" :key="permission" class="claim mono">{{
                  permission
                }}</span>
                <span v-if="role.permissions.length === 0" class="muted">无权限声明</span>
              </div>
            </td>
            <td class="mono">{{ role.userCount }}</td>
            <td><StatusTag tone="success" label="启用" /></td>
            <td>
              <div class="action-cell">
                <IndustrialButton disabled :disabled-reason="editDisabledReason">编辑</IndustrialButton>
                <IndustrialButton disabled :disabled-reason="editDisabledReason">授权</IndustrialButton>
              </div>
            </td>
          </tr>
          <tr v-if="!roles || roles.items.length === 0">
            <td colspan="6" class="empty-state">没有角色投影</td>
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

.role-table th {
  color: var(--dps-muted);
  font-weight: 600;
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
</style>
