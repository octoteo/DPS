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
import { useSafeI18n } from '@/i18n'
import { formatProblemCode, toSupportedLocale } from '@/utils/formatters'
import { useKioskExit } from '@/app/use-kiosk-exit'
import { useKioskKeyboard } from '@/app/use-kiosk-keyboard'
import { useGlobalVirtualKeyboard } from '@/app/use-global-virtual-keyboard'

const services = useServices()
const route = useRoute()
const router = useRouter()
const runtime = useRuntimeStore()
const session = useSessionStore()
const { t, locale } = useSafeI18n()
const { isExiting: isKioskExiting, handleLogoClick } = useKioskExit()
const { isOpening: isKeyboardOpening, keyboardError, openTouchKeyboard } = useKioskKeyboard()
const globalKeyboard = useGlobalVirtualKeyboard()

const account = ref('')
const password = ref('')
const rememberMe = ref(false)
const busy = ref(false)
const message = ref(
  route.query.logout === 'local-only' ? t('auth.localLogoutTip') : t('auth.promptAccountPassword'),
)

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
        <img src="/assets/domec-logo-red.png" alt="DOMEC" class="clickable-logo" @click="handleLogoClick" /><span>{{ t('auth.title') }}</span
        ><span class="grow" />
        <button
          type="button"
          class="btn-header-keyboard"
          :disabled="isKeyboardOpening"
          @click="openTouchKeyboard"
          title="唤起屏幕触控键盘"
        >
          ⌨️ 屏幕键盘
        </button>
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
        <label
          >{{ t('auth.account') }}<input
            v-model="account"
            autocomplete="username"
            :disabled="busy"
        /></label>
        <label
          >{{ t('auth.password') }}<input
            v-model="password"
            type="password"
            autocomplete="current-password"
            :disabled="busy"
        /></label>
        <div class="login-options-row">
          <label class="remember"
            ><input v-model="rememberMe" type="checkbox" :disabled="busy" />{{ t('auth.rememberMe') }}</label
          >
          <button
            type="button"
            class="btn-form-keyboard"
            :disabled="isKeyboardOpening"
            @click="openTouchKeyboard"
            title="唤起 Windows 系统屏幕触摸键盘"
          >
            ⌨️ {{ isKeyboardOpening ? '正在唤起...' : '屏幕键盘' }}
          </button>
        </div>
        <p v-if="keyboardError" class="keyboard-error-tip">{{ keyboardError }}</p>
        <IndustrialButton
          variant="primary"
          type="submit"
          :busy="busy"
          :disabled="!canSubmit"
          :disabled-reason="disabledReason"
          >{{ busy ? t('auth.loggingIn') : t('auth.login') }}</IndustrialButton
        >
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

.btn-header-keyboard {
  padding: 2px 8px;
  font-size: 11px;
  font-weight: 600;
  color: var(--dps-text);
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  cursor: pointer;
  transition: all 0.15s ease;
  white-space: nowrap;
}

.btn-header-keyboard:hover:not(:disabled) {
  background: var(--dps-surface-2);
  border-color: var(--dps-primary);
}

.btn-header-keyboard:disabled {
  opacity: 0.6;
  cursor: not-allowed;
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
  box-shadow: 0 0 0 2px rgba(37, 99, 235, 0.2);
}

.login-options-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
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

.btn-form-keyboard {
  padding: 4px 10px;
  font-size: 12px;
  font-weight: 500;
  color: var(--dps-text);
  background: var(--dps-surface-muted);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  cursor: pointer;
  transition: all 0.15s ease;
}

.btn-form-keyboard:hover:not(:disabled) {
  background: var(--dps-surface-2);
  border-color: var(--dps-primary);
}

.btn-form-keyboard:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.keyboard-error-tip {
  margin: 0;
  font-size: 12px;
  color: var(--dps-danger, #ef4444);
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
  background: rgba(15, 23, 42, 0.88);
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
  box-shadow: 0 20px 40px rgba(0, 0, 0, 0.6);
}

.kiosk-exit-spinner {
  width: 48px;
  height: 48px;
  border: 4px solid rgba(255, 255, 255, 0.15);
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
