<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { hmiReleaseId } from '@/build/release'
import IndustrialButton from '@/components/IndustrialButton.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { resolvePostAuthRedirect } from '@/router/post-auth-redirect'

const services = useServices()
const route = useRoute()
const router = useRouter()
const runtime = useRuntimeStore()
const session = useSessionStore()
const account = ref('')
const password = ref('')
const rememberMe = ref(false)
const busy = ref(false)
const message = ref(
  route.query.logout === 'local-only'
    ? 'Server 注销未确认；本地 Session 与 Runtime Projection 已安全清除，请确认网络后重新登录。'
    : '请输入由管理员分配的账号和密码。',
)
const canSubmit = computed(() => account.value.trim().length > 0 && password.value.length > 0 && !busy.value)
const disabledReason = computed(() => {
  if (busy.value) return '正在建立安全 Session。'
  if (!account.value.trim() || !password.value) return '必须填写账号和密码。'
  return null
})

async function submit(): Promise<void> {
  if (!canSubmit.value) return
  busy.value = true
  message.value = '正在获取 Anti-forgery Token 并登录…'
  try {
    const login = await services.auth.login({
      userName: account.value.trim(),
      password: password.value,
      rememberMe: rememberMe.value,
    })
    message.value = '登录成功，正在同步 Bootstrap、Snapshot 与 SignalR…'
    await services.coordinator.start()

    if (!session.authenticated) throw new Error('登录后 Bootstrap 未返回 CurrentUser。')
    if (runtime.clientState === 'VersionMismatch') {
      message.value = '登录成功，但 Server/HMI ReleaseId 或 ContractVersion 不兼容。'
      return
    }
    if (login.requiresPasswordChange !== session.user?.requiresPasswordChange) {
      throw new Error('Login 与 Bootstrap 的 RequiresPasswordChange 不一致。')
    }
    if (session.user.requiresPasswordChange) {
      await router.replace({
        path: '/change-password',
        query: { redirect: resolvePostAuthRedirect(route.query.redirect) },
      })
      return
    }

    await services.auth.refreshAntiforgery()
    await router.replace(resolvePostAuthRedirect(route.query.redirect))
  } catch (cause) {
    message.value =
      cause instanceof ApplicationError
        ? `${cause.problem.code}：${cause.problem.detail || cause.problem.title}`
        : cause instanceof Error
          ? cause.message
          : '登录失败。'
  } finally {
    password.value = ''
    busy.value = false
  }
}
</script>

<template>
  <main class="entry-screen">
    <section class="entry-window">
      <header>
        <img src="/assets/domec-logo-red.png" alt="DOMEC" /><span>DPS 安全登录</span
        ><span class="grow" /><span class="mono">{{ hmiReleaseId }}</span>
      </header>
      <form @submit.prevent="submit">
        <div class="login-brand">
          <img src="/assets/domec-app-icon.png" alt="" />
          <div>
            <h1>多麦智能码垛系统</h1>
            <p>工业操作工作站</p>
          </div>
        </div>
        <label>账号<input v-model="account" autocomplete="username" :disabled="busy" /></label>
        <label
          >密码<input v-model="password" type="password" autocomplete="current-password" :disabled="busy"
        /></label>
        <label class="remember"
          ><input v-model="rememberMe" type="checkbox" :disabled="busy" />保持登录</label
        >
        <IndustrialButton
          variant="primary"
          type="submit"
          :busy="busy"
          :disabled="!canSubmit"
          :disabled-reason="disabledReason"
          >安全登录</IndustrialButton
        >
        <p role="status">{{ message }}</p>
      </form>
    </section>
  </main>
</template>

<style scoped>
.entry-screen {
  display: grid;
  width: 100%;
  height: 100%;
  place-items: center;
  background: linear-gradient(135deg, var(--dps-bg), var(--dps-desktop));
}

.entry-window {
  width: min(440px, 92vw);
  overflow: hidden;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 8px;
  box-shadow: var(--dps-shadow);
}

header {
  display: flex;
  align-items: center;
  height: 40px;
  padding: 0 10px;
  gap: 8px;
  background: var(--dps-surface-2);
  border-bottom: 1px solid var(--dps-border);
}

form {
  display: grid;
  padding: 30px 38px;
  gap: 14px;
}

header img {
  width: 72px;
}

.login-brand {
  display: flex;
  align-items: center;
  margin-bottom: 8px;
  gap: 13px;
}

.grow {
  flex: 1;
}

.login-brand h1 {
  margin: 0;
  font: 800 23px var(--dps-font-display);
}

form > p,
.login-brand p {
  margin: 4px 0 0;
  color: var(--dps-muted);
  font-size: 11px;
}

label {
  display: grid;
  gap: 6px;
  font-weight: 650;
}

.login-brand img {
  width: 48px;
}

input:not([type='checkbox']) {
  min-height: 44px;
  padding: 0 10px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.remember {
  grid-template-columns: auto 1fr;
  align-items: center;
}
</style>
