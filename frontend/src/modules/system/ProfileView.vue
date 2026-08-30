<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useSessionStore } from '@/stores/session.store'

const services = useServices()
const session = useSessionStore()
const router = useRouter()

const currentPassword = ref('')
const newPassword = ref('')
const confirmPassword = ref('')
const busy = ref(false)
const error = ref<string | null>(null)
const done = ref(false)

const user = computed(() => session.user)
const roles = computed(() => user.value?.roles.join('、') ?? '—')
const permissionsCount = computed(() => session.user?.permissions.length ?? 0)

async function changePassword(): Promise<void> {
  error.value = null
  done.value = false
  if (newPassword.value !== confirmPassword.value) {
    error.value = '两次输入的新密码不一致。'
    return
  }
  busy.value = true
  try {
    await services.auth.changePassword({
      currentPassword: currentPassword.value,
      newPassword: newPassword.value,
    })
    done.value = true
    currentPassword.value = ''
    newPassword.value = ''
    confirmPassword.value = ''
    await router.push('/overview')
  } catch (cause) {
    error.value =
      cause instanceof ApplicationError
        ? `${cause.problem.code}：${cause.problem.detail || cause.problem.title}`
        : '修改密码失败'
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div class="page profile-page">
    <header class="page-head">
      <div>
        <h1>个人中心</h1>
        <p class="page-sub">当前会话身份由 Server 会话签发；密码修改将撤销其他会话。</p>
      </div>
      <StatusTag
        :tone="session.authenticated ? 'success' : 'danger'"
        :label="session.authenticated ? 'Authenticated' : 'Offline'"
      />
    </header>

    <div class="profile-grid">
      <section class="card identity-card">
        <div class="avatar">DPS</div>
        <div class="identity-name">{{ user?.displayName ?? '—' }}</div>
        <div class="identity-account mono">{{ user?.userName ?? '—' }}</div>
        <div class="identity-badges">
          <StatusTag tone="info" :label="roles" />
          <StatusTag
            :tone="user?.requiresPasswordChange ? 'warning' : 'success'"
            :label="user?.requiresPasswordChange ? '首次改密待完成' : '凭据正常'"
          />
        </div>
        <dl class="identity-list">
          <dt>权限声明</dt>
          <dd class="mono">{{ permissionsCount }} 项</dd>
          <dt>工作站锁定</dt>
          <dd>{{ session.locked ? '已锁定' : '未锁定' }}</dd>
          <dt>近期再认证</dt>
          <dd>{{ session.hasRecentReauthentication(Date.now()) ? '有效' : '无' }}</dd>
        </dl>
        <p class="boundary-note">登录历史与个人活动导出为受审计查询 Contract，v2.2 未冻结 → 保持禁用。</p>
        <div class="identity-actions">
          <IndustrialButton disabled disabled-reason="个人活动导出（受审计导出）Contract 尚未冻结。"
            >导出个人活动</IndustrialButton
          >
        </div>
      </section>

      <section class="card password-card">
        <div class="card__head">修改密码 · 原密码验证后撤销其他会话</div>
        <form class="password-form" @submit.prevent="changePassword">
          <label
            >当前密码<input
              v-model="currentPassword"
              type="password"
              autocomplete="current-password"
              required
          /></label>
          <label
            >新密码<input
              v-model="newPassword"
              type="password"
              autocomplete="new-password"
              required
              minlength="12"
          /></label>
          <label
            >确认新密码<input v-model="confirmPassword" type="password" autocomplete="new-password" required
          /></label>
          <p v-if="error" class="inline-alert" role="alert">{{ error }}</p>
          <p v-if="done" class="inline-alert ok" role="status">密码已修改，其他会话已撤销。</p>
          <IndustrialButton variant="primary" type="submit" :busy="busy">保存新密码</IndustrialButton>
        </form>
      </section>
    </div>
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

.profile-grid {
  display: grid;
  grid-template-columns: 320px 1fr;
  gap: 12px;
  margin-top: 12px;
}

.card {
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
}

.identity-card {
  padding: 16px;
}

.avatar {
  width: 64px;
  height: 64px;
  display: grid;
  place-items: center;
  background: var(--dps-primary);
  border-radius: 8px;
  color: #fff;
  font: 800 14px var(--dps-font-display);
}

.identity-name {
  margin-top: 12px;
  font: 800 18px var(--dps-font-display);
}

.identity-account {
  color: var(--dps-muted);
  font-size: 12px;
}

.identity-badges {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  margin-top: 10px;
}

.identity-list {
  display: grid;
  grid-template-columns: 110px 1fr;
  margin: 14px 0 0;
}

.identity-list dt,
.identity-list dd {
  margin: 0;
  padding: 8px 0;
  border-bottom: 1px solid var(--dps-border);
}

.identity-list dt {
  color: var(--dps-muted);
}

.identity-list dd {
  text-align: right;
}

.boundary-note {
  margin-top: 12px;
  padding: 8px;
  background: var(--dps-surface-2);
  border-left: 3px solid var(--dps-muted);
  font-size: 11px;
  line-height: 1.6;
}

.identity-actions {
  margin-top: 10px;
}

.card__head {
  padding: 10px 12px;
  border-bottom: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font: 700 11px var(--dps-font-mono);
  letter-spacing: 0.05em;
}

.password-form {
  display: grid;
  gap: 12px;
  padding: 14px;
  max-width: 420px;
}

.password-form label {
  display: grid;
  gap: 4px;
  color: var(--dps-muted);
  font-size: 11px;
}

.password-form input {
  min-height: 36px;
  padding: 0 10px;
  background: var(--dps-bg);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  color: var(--dps-text);
}

.inline-alert {
  padding: 8px 10px;
  background: rgb(200 77 87 / 12%);
  border-left: 3px solid var(--dps-danger);
}

.inline-alert.ok {
  background: rgb(114 172 137 / 12%);
  border-left-color: var(--dps-success);
}

.mono {
  font-family: var(--dps-font-mono);
}

@media (width <= 1100px) {
  .profile-grid {
    grid-template-columns: 1fr;
  }
}
</style>
