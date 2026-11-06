<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { ApplicationError } from '@/api/http-client'
import { useServices } from '@/app/use-services'
import { hmiReleaseId } from '@/build/release'
import IndustrialButton from '@/components/IndustrialButton.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { resolvePostAuthRedirect } from '@/router/post-auth-redirect'
import { useSafeI18n } from '@/i18n'
import { formatProblemCode, toSupportedLocale } from '@/utils/formatters'
import { useKioskExit } from '@/app/use-kiosk-exit'
import { useGlobalVirtualKeyboard } from '@/app/use-global-virtual-keyboard'
import { clearSavedCredentials, loadSavedCredentials, saveCredentials } from './remember-credentials'

const services = useServices()
const route = useRoute()
const router = useRouter()
const runtime = useRuntimeStore()
const session = useSessionStore()
const { t, locale } = useSafeI18n()
const { isExiting: isKioskExiting, handleLogoClick } = useKioskExit()
const globalKeyboard = useGlobalVirtualKeyboard()

const account = ref('')
const password = ref('')
const rememberMe = ref(false)
const showPassword = ref(false)
const passwordInputRef = ref<HTMLInputElement | null>(null)
const busy = ref(false)
const message = ref(
  route.query.logout === 'local-only' ? t('auth.localLogoutTip') : t('auth.promptAccountPassword'),
)

onMounted(() => {
  const saved = loadSavedCredentials()
  if (saved && saved.account) {
    account.value = saved.account
    password.value = saved.password
    rememberMe.value = true
  }
})

function togglePasswordVisibility(): void {
  showPassword.value = !showPassword.value
  if (globalKeyboard.activeElement.value === passwordInputRef.value) {
    globalKeyboard.isPassword.value = !showPassword.value
  }
}

const canSubmit = computed(() => account.value.trim().length > 0 && password.value.length > 0 && !busy.value)
const disabledReason = computed(() => {
  if (busy.value) return t('auth.establishing')
  if (!account.value.trim() || !password.value) return t('auth.mustInputBoth')
  return null
})

async function submit(): Promise<void> {
  if (!canSubmit.value) return
  busy.value = true
  message.value = t('auth.connecting')
  try {
    const login = await services.auth.login({
      userName: account.value.trim(),
      password: password.value,
      rememberMe: rememberMe.value,
    })

    // 登录成功：根据当前是否勾选记住密码，持久化或清除凭据
    if (rememberMe.value) {
      saveCredentials(account.value.trim(), password.value)
    } else {
      clearSavedCredentials()
    }

    message.value = t('auth.syncing')
    await services.coordinator.start()

    if (!session.authenticated) throw new Error('登录后 Bootstrap 未返回 CurrentUser。')
    if (runtime.clientState === 'VersionMismatch') {
      message.value = t('auth.versionMismatch')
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
        ? formatProblemCode(cause.problem, toSupportedLocale(locale.value))
        : cause instanceof Error
          ? cause.message
          : t('auth.loginFailed')
  } finally {
    password.value = ''
    busy.value = false
  }
}
</script>

<template>
  <main class="entry-screen">
    <section class="entry-window" :class="{ 'keyboard-open': globalKeyboard.visible.value }">
      <header>
        <img src="/assets/domec-logo-red.png" alt="DOMEC" class="clickable-logo" @click="handleLogoClick" />
        <span>{{ t('auth.title') }}</span>
        <span class="grow" />
        <span class="mono">{{ hmiReleaseId }}</span>
      </header>
      <form @submit.prevent="submit">
        <div class="login-brand">
          <img src="/assets/domec-app-icon.png" alt="" />
          <div>
            <h1>{{ t('auth.brand') }}</h1>
            <p>{{ t('auth.subtitle') }}</p>
          </div>
        </div>
        <label>
          {{ t('auth.account') }}
          <input v-model="account" autocomplete="username" :disabled="busy" />
        </label>
        <label>
          <span>{{ t('auth.password') }}</span>
          <div class="password-field">
            <input
              ref="passwordInputRef"
              v-model="password"
              :type="showPassword ? 'text' : 'password'"
              autocomplete="current-password"
              :disabled="busy"
              class="password-input"
            />
            <button
              type="button"
              class="password-toggle-btn"
              :disabled="busy"
              :aria-label="showPassword ? t('auth.hidePassword') : t('auth.showPassword')"
              :title="showPassword ? t('auth.hidePassword') : t('auth.showPassword')"
              tabindex="-1"
              @pointerdown.prevent
              @click="togglePasswordVisibility"
            >
              <svg
                v-if="!showPassword"
                class="toggle-icon"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                stroke-width="2"
                stroke-linecap="round"
                stroke-linejoin="round"
                aria-hidden="true"
              >
                <path
                  d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19m-6.72-1.07a3 3 0 1 1-4.24-4.24"
                />
                <line x1="1" y1="1" x2="23" y2="23" />
              </svg>
              <svg
                v-else
                class="toggle-icon"
                viewBox="0 0 24 24"
                fill="none"
                stroke="currentColor"
                stroke-width="2"
                stroke-linecap="round"
                stroke-linejoin="round"
                aria-hidden="true"
              >
                <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" />
                <circle cx="12" cy="12" r="3" />
              </svg>
            </button>
          </div>
        </label>
        <div class="login-options-row">
          <label class="remember">
            <input v-model="rememberMe" type="checkbox" :disabled="busy" />
            {{ t('auth.rememberMe') }}
          </label>
        </div>
        <IndustrialButton
          variant="primary"
          type="submit"
          :busy="busy"
          :disabled="!canSubmit"
          :disabled-reason="disabledReason"
        >
          {{ busy ? t('auth.loggingIn') : t('auth.login') }}
        </IndustrialButton>
        <p role="status">{{ message }}</p>
      </form>
    </section>
  </main>
  <Teleport to="body">
    <div v-if="isKioskExiting" class="kiosk-exit-overlay" role="status" aria-live="polite">
      <div class="kiosk-exit-card">
        <div class="kiosk-exit-spinner" />
        <div class="kiosk-exit-text">已识别退出手势，正在安全退出全屏并返回 Windows 桌面...</div>
      </div>
    </div>
  </Teleport>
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
  transition: transform 0.25s cubic-bezier(0.16, 1, 0.3, 1);
}

.entry-window.keyboard-open {
  transform: translateY(-90px);
}

header {
  display: flex;
  gap: 10px;
  align-items: center;
  height: 44px;
  padding: 0 14px;
  font-weight: 700;
  color: var(--dps-text-bright);
  background: var(--dps-surface-muted);
  border-bottom: 1px solid var(--dps-border);
}

header img {
  height: 24px;
  width: auto;
  object-fit: contain;
}

.clickable-logo {
  cursor: pointer;
  user-select: none;
  transition: transform 0.1s ease;
}

.clickable-logo:active {
  transform: scale(0.92);
}

.grow {
  flex-grow: 1;
}

form {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 16px;
}

.login-brand {
  display: flex;
  gap: 12px;
  align-items: center;
  padding-bottom: 6px;
  border-bottom: 1px solid var(--dps-border);
}

.login-brand img {
  width: 44px;
  height: 44px;
  border-radius: 8px;
}

.login-brand h1 {
  margin: 0;
  font-size: 16px;
  color: var(--dps-text-bright);
}

.login-brand p {
  margin: 2px 0 0;
  font-size: 12px;
  color: var(--dps-muted);
}

label {
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 12px;
  color: var(--dps-muted);
}

input {
  box-sizing: border-box;
  width: 100%;
  height: 42px;
  padding: 8px 12px;
  font-size: 15px;
  color: var(--dps-text-bright);
  background: var(--dps-input-bg);
  border: 1px solid var(--dps-border);
  border-radius: 6px;
  outline: none;
  transition: border-color 0.15s ease;
}

input:focus {
  border-color: var(--dps-primary);
  box-shadow: 0 0 0 2px rgb(37 99 235 / 20%);
}

.password-field {
  position: relative;
  display: flex;
  width: 100%;
  min-width: 0;
  align-items: center;
}

.password-input {
  padding-right: 42px;
}

.password-toggle-btn {
  position: absolute;
  right: 6px;
  top: 50%;
  transform: translateY(-50%);
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 32px;
  height: 32px;
  padding: 0;
  color: var(--dps-muted);
  background: transparent;
  border: none;
  border-radius: 4px;
  cursor: pointer;
  transition:
    color 0.15s ease,
    background-color 0.15s ease;
}

.password-toggle-btn:disabled {
  cursor: not-allowed;
  opacity: 0.5;
}

.password-toggle-btn:hover:not(:disabled) {
  color: var(--dps-text-bright);
  background: var(--dps-surface-muted);
}

.toggle-icon {
  width: 18px;
  height: 18px;
}

.login-options-row {
  display: flex;
  align-items: center;
  margin-top: 2px;
}

label.remember {
  display: flex;
  flex-direction: row;
  align-items: center;
  gap: 6px;
  font-size: 13px;
  cursor: pointer;
  user-select: none;
}

label.remember input {
  width: 18px;
  height: 18px;
  cursor: pointer;
}

p[role='status'] {
  min-height: 18px;
  margin: 0;
  font-size: 12px;
  color: var(--dps-muted);
}

.kiosk-exit-overlay {
  position: fixed;
  inset: 0;
  z-index: 999999;
  display: grid;
  place-items: center;
  background: rgb(15 23 42 / 88%);
  backdrop-filter: blur(8px);
}

.kiosk-exit-card {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 16px;
  padding: 32px 48px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-primary);
  border-radius: 12px;
  box-shadow: 0 20px 40px rgb(0 0 0 / 60%);
}

.kiosk-exit-spinner {
  width: 48px;
  height: 48px;
  border: 4px solid rgb(255 255 255 / 15%);
  border-top-color: var(--dps-primary);
  border-radius: 50%;
  animation: spin 0.8s linear infinite;
}

.kiosk-exit-text {
  font-size: 16px;
  font-weight: 600;
  color: var(--dps-text-bright);
}

@keyframes spin {
  to {
    transform: rotate(360deg);
  }
}
</style>
