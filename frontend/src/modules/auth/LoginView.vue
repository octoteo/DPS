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
import IndustrialVirtualKeyboard from '@/components/IndustrialVirtualKeyboard.vue'

const services = useServices()
const route = useRoute()
const router = useRouter()
const runtime = useRuntimeStore()
const session = useSessionStore()
const { t, locale } = useSafeI18n()
const { isExiting: isKioskExiting, handleLogoClick } = useKioskExit()
const { isOpening: isKeyboardOpening, keyboardError, openTouchKeyboard } = useKioskKeyboard()

const account = ref('')
const password = ref('')
const rememberMe = ref(false)
const busy = ref(false)
const message = ref(
  route.query.logout === 'local-only' ? t('auth.localLogoutTip') : t('auth.promptAccountPassword'),
)

type ActiveField = 'account' | 'password' | null
const activeField = ref<ActiveField>(null)
const virtualKeyboardOpen = ref(false)

function focusField(field: 'account' | 'password'): void {
  activeField.value = field
  virtualKeyboardOpen.value = true
}

const activeFieldValue = computed({
  get(): string {
    if (activeField.value === 'account') return account.value
    if (activeField.value === 'password') return password.value
    return ''
  },
  set(val: string) {
    if (activeField.value === 'account') account.value = val
    if (activeField.value === 'password') password.value = val
  },
})

const activeFieldTitle = computed(() => {
  if (activeField.value === 'account') return t('auth.account')
  if (activeField.value === 'password') return t('auth.password')
  return '屏幕键盘'
})

const isPasswordField = computed(() => activeField.value === 'password')

function handleScreenClick(e: MouseEvent): void {
  const target = e.target as HTMLElement
  if (!target.closest('.industrial-virtual-keyboard') && !target.closest('input')) {
    virtualKeyboardOpen.value = false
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
  <main class="entry-screen" @click="handleScreenClick">
    <section class="entry-window" :class="{ 'keyboard-open': virtualKeyboardOpen }">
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
            @focus="focusField('account')"
            @click="focusField('account')"
        /></label>
        <label
          >{{ t('auth.password') }}<input
            v-model="password"
            type="password"
            autocomplete="current-password"
            :disabled="busy"
            @focus="focusField('password')"
            @click="focusField('password')"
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
  
    <!-- 工控内置触控虚拟全键盘 -->
    <IndustrialVirtualKeyboard
      v-model="activeFieldValue"
      v-model:open="virtualKeyboardOpen"
      :title="activeFieldTitle"
      :is-password="isPasswordField"
      @submit="submit"
    />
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
  transform: translateY(-80px);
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

.clickable-logo {
  cursor: pointer;
}

.kiosk-exit-overlay {
  position: fixed;
  inset: 0;
  z-index: 99999;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgba(0, 0, 0, 0.75);
  backdrop-filter: blur(4px);
}

.kiosk-exit-card {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 16px;
  padding: 24px 32px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 8px;
  box-shadow: 0 12px 32px rgba(0, 0, 0, 0.4);
}

.kiosk-exit-spinner {
  width: 32px;
  height: 32px;
  border: 3px solid var(--dps-border);
  border-top-color: var(--dps-primary);
  border-radius: 50%;
  animation: kiosk-spin 0.8s linear infinite;
}

@keyframes kiosk-spin {
  to {
    transform: rotate(360deg);
  }
}

.kiosk-exit-text {
  font-size: 15px;
  font-weight: 600;
  color: var(--dps-text);
}

.btn-header-keyboard {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  height: 28px;
  padding: 0 10px;
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-text);
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  cursor: pointer;
  transition: all 0.2s ease;
}

.btn-header-keyboard:hover:not(:disabled) {
  border-color: var(--dps-primary);
  color: var(--dps-primary);
}

.btn-header-keyboard:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.login-options-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  min-height: 36px;
}

.btn-form-keyboard {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  height: 36px;
  padding: 0 14px;
  font-size: 13px;
  font-weight: 600;
  color: var(--dps-text);
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  cursor: pointer;
  transition: all 0.2s ease;
}

.btn-form-keyboard:hover:not(:disabled) {
  background: var(--dps-surface-3, rgba(255, 255, 255, 0.08));
  border-color: var(--dps-primary);
  color: var(--dps-primary);
}

.btn-form-keyboard:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.keyboard-error-tip {
  margin: 0;
  color: var(--dps-danger, #ef4444);
  font-size: 12px;
  font-weight: 500;
}
</style>
