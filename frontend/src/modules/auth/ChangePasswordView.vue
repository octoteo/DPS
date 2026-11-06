<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { hmiReleaseId } from '@/build/release'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { resolvePostAuthRedirect } from '@/router/post-auth-redirect'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { validatePasswordChange } from './password-change-validation'
import { useGlobalVirtualKeyboard } from '@/app/use-global-virtual-keyboard'
import { updateSavedPasswordIfAccountMatches } from './remember-credentials'

const services = useServices()
const route = useRoute()
const router = useRouter()
const runtime = useRuntimeStore()
const session = useSessionStore()
const globalKeyboard = useGlobalVirtualKeyboard()
const currentPassword = ref('')
const newPassword = ref('')
const confirmation = ref('')
const busy = ref(false)
const passwordChanged = ref(false)
const message = ref('首次登录必须修改初始密码；完成前不会连接 Runtime Hub 或读取 Snapshot。')
const fieldErrors = ref<Record<string, string[]>>({})

const clientErrors = computed<Record<string, string[]>>(() => {
  if (passwordChanged.value) return {}
  return validatePasswordChange({
    currentPassword: currentPassword.value,
    newPassword: newPassword.value,
    confirmation: confirmation.value,
  })
})

const canSubmit = computed(
  () => !busy.value && (passwordChanged.value || Object.keys(clientErrors.value).length === 0),
)
const disabledReason = computed(() => {
  if (busy.value) return passwordChanged.value ? '正在重新同步 Runtime。' : '正在提交密码修改。'
  if (!passwordChanged.value && Object.keys(clientErrors.value).length > 0) {
    return '请完成当前密码、新密码及确认密码的一致性校验。'
  }
  return null
})

function errorFor(field: string): string | null {
  const normalized = field.toLowerCase()
  const serverEntry = Object.entries(fieldErrors.value).find(([key]) => key.toLowerCase() === normalized)
  return serverEntry?.[1].join('；') ?? clientErrors.value[field]?.join('；') ?? null
}

function clearFieldError(field: string): void {
  const normalized = field.toLowerCase()
  fieldErrors.value = Object.fromEntries(
    Object.entries(fieldErrors.value).filter(([key]) => key.toLowerCase() !== normalized),
  )
}

async function synchronizeAfterChange(): Promise<void> {
  message.value = '密码已修改，正在重新 Bootstrap 并建立 Hub-first Snapshot 投影…'
  await services.coordinator.start()
  if (!session.authenticated) throw new Error('密码修改后 Bootstrap 未返回 CurrentUser。')
  if (session.user?.requiresPasswordChange) {
    passwordChanged.value = false
    message.value = 'Server 仍要求首次修改密码，Runtime Hub 与 Snapshot 保持阻断。'
    return
  }
  if (runtime.clientState === 'VersionMismatch') {
    message.value = '密码已修改，但 Server/HMI ReleaseId 或 ContractVersion 不兼容。'
    return
  }
  if (!runtime.live) {
    message.value = `密码已修改，但 Runtime 尚未进入 Live（${runtime.clientState}）；可重试状态同步。`
    return
  }

  await services.auth.refreshAntiforgery()
  await router.replace(resolvePostAuthRedirect(route.query.redirect))
}

async function submit(): Promise<void> {
  if (!canSubmit.value) {
    fieldErrors.value = structuredClone(clientErrors.value)
    return
  }

  busy.value = true
  fieldErrors.value = {}
  try {
    if (!passwordChanged.value) {
      message.value = '正在获取 Anti-forgery Token 并提交密码修改…'
      await services.auth.changePassword({
        currentPassword: currentPassword.value,
        newPassword: newPassword.value,
      })
      passwordChanged.value = true
      if (session.user?.userName) {
        updateSavedPasswordIfAccountMatches(session.user.userName, newPassword.value)
      }
    }
    await synchronizeAfterChange()
  } catch (cause) {
    if (cause instanceof ApplicationError) {
      fieldErrors.value = cause.problem.fieldErrors ?? {}
      message.value = `${cause.problem.code}：${cause.problem.detail || cause.problem.title}`
    } else {
      message.value = cause instanceof Error ? cause.message : '密码修改失败。'
    }
  } finally {
    currentPassword.value = ''
    newPassword.value = ''
    confirmation.value = ''
    busy.value = false
  }
}
</script>

<template>
  <main class="entry-screen">
    <section
      class="entry-window"
      :class="{ 'keyboard-open': globalKeyboard.visible.value }"
      aria-labelledby="change-password-title"
    >
      <header>
        <img src="/assets/domec-logo-red.png" alt="DOMEC" />
        <span>首次修改密码</span><span class="grow" /><span class="mono">{{ hmiReleaseId }}</span>
      </header>
      <form novalidate @submit.prevent="submit">
        <div class="login-brand">
          <img src="/assets/domec-app-icon.png" alt="" />
          <div>
            <h1 id="change-password-title">建立个人安全密码</h1>
            <p>{{ session.user?.displayName }} · {{ session.user?.userName }}</p>
          </div>
        </div>

        <template v-if="!passwordChanged">
          <label>
            当前密码
            <input
              v-model="currentPassword"
              type="password"
              autocomplete="current-password"
              :disabled="busy"
              :aria-invalid="Boolean(errorFor('currentPassword'))"
              @input="clearFieldError('currentPassword')"
            />
            <small v-if="errorFor('currentPassword')" class="field-error">{{
              errorFor('currentPassword')
            }}</small>
          </label>
          <label>
            新密码
            <input
              v-model="newPassword"
              type="password"
              autocomplete="new-password"
              :disabled="busy"
              :aria-invalid="Boolean(errorFor('newPassword'))"
              @input="clearFieldError('newPassword')"
            />
            <small v-if="errorFor('newPassword')" class="field-error">{{ errorFor('newPassword') }}</small>
          </label>
          <label>
            确认新密码
            <input
              v-model="confirmation"
              type="password"
              autocomplete="new-password"
              :disabled="busy"
              :aria-invalid="Boolean(errorFor('confirmation'))"
              @input="clearFieldError('confirmation')"
            />
            <small v-if="errorFor('confirmation')" class="field-error">{{ errorFor('confirmation') }}</small>
          </label>
        </template>

        <div v-else class="sync-state">
          <StatusTag :tone="runtime.live ? 'success' : 'warning'" :label="runtime.clientState" />
          <span>Server 已接受密码修改；尚未完成的仅为状态同步。</span>
        </div>

        <IndustrialButton
          variant="primary"
          type="submit"
          :busy="busy"
          :disabled="!canSubmit"
          :disabled-reason="disabledReason"
        >
          {{ passwordChanged ? '重试状态同步' : '修改密码并继续' }}
        </IndustrialButton>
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
  width: min(500px, 94vw);
  overflow: hidden;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 8px;
  box-shadow: var(--dps-shadow);
  transition: transform 0.25s cubic-bezier(0.16, 1, 0.3, 1);
}

.entry-window.keyboard-open {
  transform: translateY(-135px);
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
  padding: 28px 38px;
  gap: 14px;
}

header img {
  width: 72px;
}

.login-brand {
  display: flex;
  align-items: center;
  margin-bottom: 4px;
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

input {
  min-height: 44px;
  padding: 0 10px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

input[aria-invalid='true'] {
  border-color: var(--dps-danger);
}

.field-error {
  color: var(--dps-danger);
  font-weight: 500;
}

.sync-state {
  display: flex;
  align-items: center;
  min-height: 48px;
  padding: 8px;
  gap: 10px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}
</style>
