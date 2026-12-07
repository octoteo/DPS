<script setup lang="ts">
import { computed, defineAsyncComponent, onBeforeUnmount, ref, type Component } from 'vue'
import { useI18n } from 'vue-i18n'

const isDev = import.meta.env.DEV
const DevSimulationDock: Component | null = isDev
  ? (defineAsyncComponent(() => import('@/components/dev/DevSimulationDock.vue')) as Component)
  : null
import type { SupportedLocale } from '@/i18n'
import { useRouter } from 'vue-router'
import AlarmBanner from '@/components/AlarmBanner.vue'
import PlcAlarmModal from '@/components/PlcAlarmModal.vue'
import RecoveryBanner from '@/components/RecoveryBanner.vue'
import RuntimeStatusRail from '@/components/RuntimeStatusRail.vue'
import WorkstationLockOverlay from '@/components/WorkstationLockOverlay.vue'
import { usePreferencesStore, type DensityPreference, type ThemePreference } from '@/stores/preferences.store'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { useServices } from '@/app/use-services'
import { displayReleaseVersion, hmiReleaseId } from '@/build/release'
import { terminateSession } from '@/app/terminate-session'
import { lockWorkstation } from '@/app/workstation-lock'
import { routePermission, type SecuredRoutePath } from '@/security/route-access'
import { useKioskExit } from '@/app/use-kiosk-exit'
import { useBrowserFullscreen } from '@/app/use-browser-fullscreen'
import { useGlobalVirtualKeyboard } from '@/app/use-global-virtual-keyboard'

interface NavigationItem {
  to: SecuredRoutePath
  icon: string
  label: string
  badge?: number | undefined
}

const runtime = useRuntimeStore()
const session = useSessionStore()
const services = useServices()
const preferences = usePreferencesStore()
const router = useRouter()
const { t } = useI18n()
const { isExiting: isKioskExiting, handleLogoClick } = useKioskExit()
const { isFullscreen, isSupported: isFullscreenSupported, toggleFullscreen } = useBrowserFullscreen()
const globalKeyboard = useGlobalVirtualKeyboard()
const isVirtualKeyboardOpen = computed(() => globalKeyboard.visible.value)

function toggleVirtualKeyboard(): void {
  if (globalKeyboard.visible.value) {
    globalKeyboard.close()
  } else {
    globalKeyboard.setAutoActivation('enabled')
    const active = document.activeElement
    if (
      active &&
      (active instanceof HTMLInputElement || active instanceof HTMLTextAreaElement) &&
      !active.readOnly &&
      !active.disabled
    ) {
      globalKeyboard.attach(active)
    } else {
      const candidate = document.querySelector<HTMLInputElement | HTMLTextAreaElement>(
        'form[role="dialog"] input:not([readonly]):not([disabled]), .confirm-dialog input:not([readonly]):not([disabled]), main input:not([readonly]):not([disabled])',
      )
      if (candidate) {
        candidate.focus()
        globalKeyboard.attach(candidate)
      } else {
        globalKeyboard.open()
      }
    }
  }
}
const clock = ref(new Date())
const logoutBusy = ref(false)
const logoutError = ref<string | null>(null)
const lockBusy = ref(false)
const lockError = ref<string | null>(null)
const clockTimer = window.setInterval(() => (clock.value = new Date()), 1_000)
onBeforeUnmount(() => {
  window.clearInterval(clockTimer)
})

const ICON_PATHS: Record<string, string> = {
  overview: 'M3 13h8V3H3v10zm0 8h8v-6H3v6zm10 0h8V11h-8v10zm0-18v6h8V3h-8z',
  materials: 'M12 2L2 7l10 5 10-5-10-5zM2 17l10 5 10-5M2 12l10 5 10-5',
  boms: 'M4 4h6v6H4V4zm10 0h6v6h-6V4zM4 14h6v6H4v-6zm10 3h6m-3-3v6',
  recipes:
    'M19 3H5c-1.1 0-2 .9-2 2v14c0 1.1.9 2 2 2h14c1.1 0 2-.9 2-2V5c0-1.1-.9-2-2-2zm-5 14H7v-2h7v2zm3-4H7v-2h10v2zm0-4H7V7h10v2z',
  pallets: 'M2 17h20v3H2zm2-4h4v2H4zm6 0h4v2h-4zm6 0h4v2h-4zM2 9h20v2H2zm2-4h4v2H4zm6 0h4v2h-4zm6 0h4v2h-4z',
  labels:
    'M17.63 5.84C17.27 5.33 16.67 5 16 5L5 5.01C3.9 5.01 3 5.9 3 7v10c0 1.1.9 1.99 2 1.99L16 19c.67 0 1.27-.33 1.63-.84L22 12l-4.37-6.16zM16 17H5V7h11l3.55 5L16 17z',
  production:
    'M19 3h-1V1h-2v2H8V1H6v2H5c-1.11 0-1.99.9-1.99 2L3 19c0 1.1.89 2 2 2h14c1.1 0 2-.9 2-2V5c0-1.1-.9-2-2-2zm0 16H5V8h14v11zM9 10H7v2h2v-2zm4 0h-2v2h2v-2zm4 0h-2v2h2v-2zm-8 4H7v2h2v-2zm4 0h-2v2h2v-2zm4 0h-2v2h2v-2z',
  devices:
    'M20 18c1.1 0 1.99-.9 1.99-2L22 6c0-1.1-.9-2-2-2H4c-1.1 0-2 .9-2 2v10c0 1.1.9 2 2 2H0v2h24v-2h-4zM4 6h16v10H4V6z',
  alarms: 'M12 2L1 21h22L12 2zm1 14h-2v-2h2v2zm0-4h-2V8h2v4z',
  traceability:
    'M15.5 14h-.79l-.28-.27A6.471 6.471 0 0016 9.5 6.5 6.5 0 109.5 16c1.61 0 3.09-.59 4.23-1.57l.27.28v.79l5 4.99L20.49 19l-4.99-5zm-6 0C7.01 14 5 11.99 5 9.5S7.01 5 9.5 5 14 7.01 14 9.5 11.99 14 9.5 14z',
  reports:
    'M19 3H5c-1.1 0-2 .9-2 2v14c0 1.1.9 2 2 2h14c1.1 0 2-.9 2-2V5c0-1.1-.9-2-2-2zm-7 14H7v-4h5v4zm0-6H7V7h5v4zm6 6h-4v-8h4v8z',
  system:
    'M19.14 12.94c.04-.3.06-.61.06-.94 0-.32-.02-.64-.07-.94l2.03-1.58c.18-.14.23-.41.12-.61l-1.92-3.32c-.12-.22-.37-.29-.59-.22l-2.39.96c-.5-.38-1.03-.7-1.62-.94l-.36-2.54c-.04-.24-.24-.41-.48-.41h-3.84c-.24 0-.43.17-.47.41l-.36 2.54c-.59.24-1.13.57-1.62.94l-2.39-.96c-.22-.08-.47 0-.59.22L2.74 8.87c-.12.21-.08.47.12.61l2.03 1.58c-.05.3-.09.63-.09.94s.02.64.07.94l-2.03 1.58c-.18.14-.23.41-.12.61l1.92 3.32c.12.22.37.29.59.22l2.39-.96c.5.38 1.03.7 1.62.94l.36 2.54c.05.24.24.41.48.41h3.84c.24 0 .44-.17.47-.41l.36-2.54c.59-.24 1.13-.56 1.62-.94l2.39.96c.22.08.47 0 .59-.22l1.92-3.32c.12-.22.07-.47-.12-.61l-2.01-1.58zM12 15.6c-1.98 0-3.6-1.62-3.6-3.6s1.62-3.6 3.6-3.6 3.6 1.62 3.6 3.6-1.62 3.6-3.6 3.6z',
  layout: 'M4 4h7v7H4zm9 0h7v7h-7zm-9 9h7v7H4zm9 0h7v7h-7z',
  authority:
    'M12 1L3 5v6c0 5.55 3.84 10.74 9 12 5.16-1.26 9-6.45 9-12V5l-9-4zm0 10.99h7c-.53 4.12-3.28 7.79-7 8.94V12H5V6.3l7-3.11v8.8z',
  recovery:
    'M12 5V1L7 6l5 5V7c3.31 0 6 2.69 6 6s-2.69 6-6 6-6-2.69-6-6H4c0 4.42 3.58 8 8 8s8-3.58 8-8-3.58-8-8-8z',
  manual:
    'M13 1.07V9h7c.55 0 1 .45 1 1v6c0 2.76-2.24 5-5 5H8c-2.76 0-5-2.24-5-5V7c0-.55.45-1 1-1h5V1.07c0-.59.48-1.07 1.07-1.07h1.86c.59 0 1.07.48 1.07 1.07z',
  calibration:
    'M12 2a10 10 0 1 0 10 10A10 10 0 0 0 12 2zm1 17.93V18a1 1 0 0 0-2 0v1.93A8 8 0 0 1 4.07 13H6a1 1 0 0 0 0-2H4.07A8 8 0 0 1 11 4.07V6a1 1 0 0 0 2 0V4.07A8 8 0 0 1 19.93 11H18a1 1 0 0 0 0 2h1.93A8 8 0 0 1 13 19.93zM12 8a4 4 0 1 0 4 4 4 4 0 0 0-4-4zm0 6a2 2 0 1 1 2-2 2 2 0 0 1-2 2z',
  diagnostics:
    'M12 2C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2zm1 17.93c-3.95-.49-7-3.85-7-7.93 0-.62.08-1.21.21-1.79L9 15v1c0 1.1.9 2 2 2v1.93zm6.9-2.54c-.26-.81-1-1.39-1.9-1.39h-1v-3c0-.55-.45-1-1-1H8v-2h2c.55 0 1-.45 1-1V7h2c1.1 0 2-.9 2-2v-.41c2.93 1.19 5 4.06 5 7.41 0 2.08-.8 3.97-2.1 5.39z',
  observability:
    'M12 4.5C7 4.5 2.73 7.61 1 12c1.73 4.39 6 7.5 11 7.5s9.27-3.11 11-7.5c-1.73-4.39-6-7.5-11-7.5zM12 17c-2.76 0-5-2.24-5-5s2.24-5 5-5 5 2.24 5 5-2.24 5-5 5zm0-8c-1.66 0-3 1.34-3 3s1.34 3 3 3 3-1.34 3-3-1.34-3-3-3z',
  deviceLogs:
    'M19 3H5c-1.1 0-2 .9-2 2v14c0 1.1.9 2 2 2h14c1.1 0 2-.9 2-2V5c0-1.1-.9-2-2-2zm-5 14H7v-2h7v2zm3-4H7v-2h10v2zm0-4H7V7h10v2z',
  audit:
    'M14 2H6c-1.1 0-1.99.9-1.99 2L4 20c0 1.1.89 2 1.99 2H18c1.1 0 2-.9 2-2V8l-6-6zm2 16H8v-2h8v2zm0-4H8v-2h8v2zm-3-5V3.5L18.5 9H13z',
  users:
    'M16 11c1.66 0 2.99-1.34 2.99-3S17.66 5 16 5c-1.66 0-3 1.34-3 3s1.34 3 3 3zm-8 0c1.66 0 2.99-1.34 2.99-3S9.66 5 8 5C6.34 5 5 6.34 5 8s1.34 3 3 3zm0 2c-2.33 0-7 1.17-7 3.5V19h14v-2.5c0-2.33-4.67-3.5-7-3.5zm8 0c-.29 0-.62.02-.97.05 1.16.84 1.97 1.97 1.97 3.45V19h6v-2.5c0-2.33-4.67-3.5-7-3.5z',
  roles: 'M12 1L3 5v6c0 5.55 3.84 10.74 9 12 5.16-1.26 9-6.45 9-12V5l-9-4zm-1 6h2v2h-2V7zm0 4h2v6h-2v-6z',
  settings:
    'M19.14 12.94c.04-.3.06-.61.06-.94 0-.32-.02-.64-.07-.94l2.03-1.58c.18-.14.23-.41.12-.61l-1.92-3.32c-.12-.22-.37-.29-.59-.22l-2.39.96c-.5-.38-1.03-.7-1.62-.94l-.36-2.54c-.04-.24-.24-.41-.48-.41h-3.84c-.24 0-.43.17-.47.41l-.36 2.54c-.59.24-1.13.57-1.62.94l-2.39-.96c-.22-.08-.47 0-.59.22L2.74 8.87c-.12.21-.08.47.12.61l2.03 1.58c-.05.3-.09.63-.09.94s.02.64.07.94l-2.03 1.58c-.18.14-.23.41-.12.61l1.92 3.32c.12.22.37.29.59.22l2.39-.96c.5.38 1.03.7 1.62.94l.36 2.54c.05.24.24.41.48.41h3.84c.24 0 .44-.17.47-.41l.36-2.54c.59-.24 1.13-.56 1.62-.94l2.39.96c.22.08.47 0 .59-.22l1.92-3.32c.12-.22.07-.47-.12-.61l-2.01-1.58zM12 15.6c-1.98 0-3.6-1.62-3.6-3.6s1.62-3.6 3.6-3.6 3.6 1.62 3.6 3.6-1.62 3.6-3.6 3.6z',
  capabilities: 'M13 2L3 14h9l-1 8 10-12h-9l1-8z',
  dicts:
    'M4 6H2v14c0 1.1.9 2 2 2h14v-2H4V6zm16-4H8c-1.1 0-2 .9-2 2v12c0 1.1.9 2 2 2h12c1.1 0 2-.9 2-2V4c0-1.1-.9-2-2-2zm0 14H8V4h12v12z',
}

function navIconPath(icon: string): string {
  return ICON_PATHS[icon] ?? 'M12 6a6 6 0 1 0 0 12a6 6 0 0 0 0-12z'
}

const primaryNav = computed<NavigationItem[]>(() => [
  { to: '/overview', icon: 'overview', label: t('nav.overview') },
  { to: '/production', icon: 'production', label: t('nav.production') },
  { to: '/materials', icon: 'materials', label: t('nav.materials') },
  { to: '/boms', icon: 'boms', label: t('nav.boms') },
  { to: '/recipes', icon: 'recipes', label: t('nav.recipes') },
  { to: '/pallets', icon: 'pallets', label: t('nav.pallets') },
  { to: '/labels', icon: 'labels', label: t('nav.labels') },
  { to: '/devices', icon: 'devices', label: t('nav.devices') },
  {
    to: '/alarms',
    icon: 'alarms',
    label: t('nav.alarms'),
    badge: runtime.snapshot?.activeAlarms.length,
  },
  { to: '/traceability', icon: 'traceability', label: t('nav.traceability') },
  { to: '/reports', icon: 'reports', label: t('nav.reports') },
])

const engineeringNav = computed<NavigationItem[]>(() => [
  { to: '/layout', icon: 'layout', label: t('nav.layout') },
  { to: '/control-authority', icon: 'authority', label: t('nav.authority') },
  { to: '/system/recovery', icon: 'recovery', label: t('nav.recovery') },
  { to: '/manual', icon: 'manual', label: t('nav.manual') },
  { to: '/system/calibration', icon: 'calibration', label: t('nav.calibration') },
  { to: '/diagnostics', icon: 'diagnostics', label: t('nav.diagnostics') },
  { to: '/observability', icon: 'observability', label: t('nav.observability') },
  { to: '/device-logs', icon: 'deviceLogs', label: t('nav.deviceLogs') },
])

const systemNav = computed<NavigationItem[]>(() => [
  { to: '/system/system-info', icon: 'system', label: t('nav.systemInfo') },
  { to: '/system/users', icon: 'users', label: t('nav.users') },
  { to: '/system/permissions', icon: 'roles', label: t('nav.roles') },
  { to: '/system/dicts', icon: 'dicts', label: t('nav.dicts') },
  { to: '/system/settings', icon: 'settings', label: t('nav.settings') },
  { to: '/audit', icon: 'audit', label: t('nav.audit') },
  { to: '/system/capabilities', icon: 'capabilities', label: t('nav.capabilities') },
])

function visible(path: SecuredRoutePath): boolean {
  const permission = routePermission(path)
  return session.authenticated && (permission === null || session.hasPermission(permission))
}
function selectTheme(next: ThemePreference): void {
  preferences.setTheme(next)
}
function selectDensity(next: DensityPreference): void {
  preferences.setDensity(next)
}
function selectLocale(next: SupportedLocale): void {
  preferences.setLocale(next)
}
async function logout(): Promise<void> {
  if (logoutBusy.value) return
  logoutBusy.value = true
  logoutError.value = null
  try {
    const result = await terminateSession(services.auth, services.coordinator, router)
    if (result.error) {
      logoutError.value =
        result.error instanceof Error ? result.error.message : 'Server 注销未确认；本地 Session 已清理'
    }
  } finally {
    logoutBusy.value = false
  }
}

async function lock(): Promise<void> {
  if (lockBusy.value || !session.authenticated) return
  lockBusy.value = true
  lockError.value = null
  try {
    await lockWorkstation(services.auth, services.coordinator)
  } catch (cause) {
    lockError.value = cause instanceof Error ? cause.message : 'Server 未确认工作站锁定'
  } finally {
    lockBusy.value = false
  }
}
</script>

<template>
  <main class="app-window" :inert="session.locked" :aria-hidden="session.locked">
    <header class="titlebar">
      <RouterLink class="titlebar__brand" to="/overview">
        <img
          class="titlebar__logo"
          src="/assets/domec-logo-red.png"
          alt="DOMEC 多麦智能制造"
          @click.stop="handleLogoClick"
        />
        <span class="titlebar__name">DPS · 多麦智能码垛系统</span>
        <span class="titlebar__version">{{ displayReleaseVersion }}</span>
      </RouterLink>
      <div class="titlebar__safety-area">
        <AlarmBanner />
        <RecoveryBanner />
      </div>
      <div class="titlebar__controls">
        <!-- 工业胶囊切片：主题切换 -->
        <div class="seg-pill seg-pill--theme" role="group" :aria-label="t('common.theme')">
          <button
            :class="{ active: preferences.theme === 'light' }"
            type="button"
            :title="t('common.themeLight')"
            @click="selectTheme('light')"
          >
            <span class="full-text">{{ t('common.themeLight') }}</span>
            <span class="short-text" aria-hidden="true">☀</span>
          </button>
          <button
            :class="{ active: preferences.theme === 'dark' }"
            type="button"
            :title="t('common.themeDark')"
            @click="selectTheme('dark')"
          >
            <span class="full-text">{{ t('common.themeDark') }}</span>
            <span class="short-text" aria-hidden="true">🌙</span>
          </button>
          <button
            :class="{ active: preferences.theme === 'system' }"
            type="button"
            :title="t('common.themeSystem')"
            @click="selectTheme('system')"
          >
            <span class="full-text">{{ t('common.themeSystem') }}</span>
            <span class="short-text" aria-hidden="true">💻</span>
          </button>
        </div>

        <!-- 工业胶囊切片：语言切换 -->
        <div class="seg-pill seg-pill--locale" role="group" :aria-label="t('common.locale')">
          <button
            :class="{ active: preferences.locale === 'zh-CN' }"
            type="button"
            @click="selectLocale('zh-CN')"
          >
            中
          </button>
          <button
            :class="{ active: preferences.locale === 'en-US' }"
            type="button"
            @click="selectLocale('en-US')"
          >
            EN
          </button>
        </div>

        <!-- 工业胶囊切片：界面密度 -->
        <div class="seg-pill seg-pill--density" role="group" :aria-label="t('common.density')">
          <button
            :class="{ active: preferences.density === 'compact' }"
            type="button"
            :title="t('common.densityCompact')"
            @click="selectDensity('compact')"
          >
            <span class="full-text">{{ t('common.densityCompact') }}</span>
            <span class="short-text" aria-hidden="true">{{ t('common.densityCompactShort') }}</span>
          </button>
          <button
            :class="{ active: preferences.density === 'standard' }"
            type="button"
            :title="t('common.densityStandard')"
            @click="selectDensity('standard')"
          >
            <span class="full-text">{{ t('common.densityStandard') }}</span>
            <span class="short-text" aria-hidden="true">{{ t('common.densityStandardShort') }}</span>
          </button>
          <button
            :class="{ active: preferences.density === 'comfortable' }"
            type="button"
            :title="t('common.densityComfortable')"
            @click="selectDensity('comfortable')"
          >
            <span class="full-text">{{ t('common.densityComfortable') }}</span>
            <span class="short-text" aria-hidden="true">{{ t('common.densityComfortableShort') }}</span>
          </button>
        </div>

        <!-- 视口控制：手动触发浏览器全屏 (与一体机 Kiosk 退出手势解耦) -->
        <button
          v-if="isFullscreenSupported"
          :class="['tactile-btn', 'tactile-btn--fullscreen', { active: isFullscreen }]"
          type="button"
          :title="isFullscreen ? t('common.exitFullscreenHint') : t('common.fullscreenHint')"
          :aria-label="isFullscreen ? t('common.exitFullscreen') : t('common.fullscreen')"
          @click="toggleFullscreen()"
        >
          <svg class="tactile-btn__icon" viewBox="0 0 24 24" aria-hidden="true">
            <path
              v-if="!isFullscreen"
              d="M7 14H5v5h5v-2H7v-3zm-2-4h2V7h3V5H5v5zm12 7h-3v2h5v-5h-2v3zM14 5v2h3v3h2V5h-5z"
            />
            <path v-else d="M5 16h3v3h2v-5H5v2zm3-8H5v2h5V5H8v3zm6 11h2v-3h3v-2h-5v5zm2-11V5h-2v5h5V8h-3z" />
          </svg>
          <span class="full-text">{{
            isFullscreen ? t('common.exitFullscreen') : t('common.fullscreen')
          }}</span>
        </button>

        <!-- 触控控制：手动呼出或切换屏幕虚拟键盘 -->
        <button
          :class="['tactile-btn', 'tactile-btn--keyboard', { active: isVirtualKeyboardOpen }]"
          type="button"
          :title="isVirtualKeyboardOpen ? t('common.keyboardCloseHint') : t('common.keyboardHint')"
          :aria-label="isVirtualKeyboardOpen ? t('common.keyboardClose') : t('common.virtualKeyboard')"
          @click="toggleVirtualKeyboard()"
        >
          <svg class="tactile-btn__icon" viewBox="0 0 24 24" aria-hidden="true">
            <path
              d="M20 5H4c-1.1 0-1.99.9-1.99 2L2 17c0 1.1.9 2 2 2h16c1.1 0 2-.9 2-2V7c0-1.1-.9-2-2-2zm-9 3h2v2h-2V8zm0 3h2v2h-2v-2zM8 8h2v2H8V8zm0 3h2v2H8v-2zm-1 2H5v-2h2v2zm0-3H5V8h2v2zm8 7H9v-2h6v2zm1-4h-2v-2h2v2zm0-3h-2V8h2v2zm3 3h-2v-2h2v2zm0-3h-2V8h2v2z"
            />
          </svg>
          <span class="full-text">{{
            isVirtualKeyboardOpen ? t('common.keyboardClose') : t('common.virtualKeyboard')
          }}</span>
        </button>
        <!-- 生产服务就绪指示灯 (带呼吸灯) -->
        <span
          :class="['led', runtime.bootstrap?.serviceReady ? 'success live' : 'danger']"
          :title="runtime.bootstrap?.serviceReady ? '生产服务已连接且就绪' : '生产服务离线'"
        >
          <span class="full-text">{{
            runtime.bootstrap?.serviceReady ? t('common.serviceOnline') : t('common.serviceOffline')
          }}</span>
          <span class="short-text">{{
            runtime.bootstrap?.serviceReady ? t('common.serviceOnlineShort') : t('common.serviceOfflineShort')
          }}</span>
        </span>

        <!-- 生产操作就绪指示灯 -->
        <span
          :class="['led', runtime.bootstrap?.operationalReady ? 'success' : 'warning']"
          :title="runtime.bootstrap?.operationalReady ? '操作已就绪' : '操作受限'"
        >
          <span class="full-text">{{
            runtime.bootstrap?.operationalReady ? t('common.operationReady') : t('common.operationRestricted')
          }}</span>
          <span class="short-text">{{
            runtime.bootstrap?.operationalReady
              ? t('common.operationReadyShort')
              : t('common.operationRestrictedShort')
          }}</span>
        </span>

        <!-- 用户卡片按钮 -->
        <button class="user-chip-btn" type="button" @click="router.push('/profile')">
          <span class="user-chip-icon">👤</span>
          <span class="user-chip-name">{{ session.user?.displayName ?? t('common.unlogged') }}</span>
          <span v-if="session.user?.roles.length" class="user-chip-role">{{ session.user.roles[0] }}</span>
        </button>

        <button
          v-if="session.authenticated"
          class="tactile-btn tactile-btn--lock"
          type="button"
          :disabled="lockBusy"
          :title="lockError ?? '由 Server 锁定当前工作站'"
          @click="lock"
        >
          {{ lockBusy ? t('common.locking') : t('common.lock') }}
        </button>
        <button
          class="tactile-btn tactile-btn--logout"
          type="button"
          :disabled="logoutBusy"
          :title="logoutError ?? '注销当前 Session'"
          @click="logout"
        >
          {{ t('common.logout') }}
        </button>
      </div>
    </header>
    <div class="shell">
      <nav class="sidebar" aria-label="主导航">
        <div class="nav-group">{{ t('nav.groupBusiness') }}</div>
        <RouterLink
          v-for="item in primaryNav.filter((entry) => visible(entry.to))"
          :key="item.to"
          class="nav-item"
          :to="item.to"
        >
          <span class="nav-item__icon" aria-hidden="true">
            <svg viewBox="0 0 24 24"><path :d="navIconPath(item.icon)" /></svg> </span
          ><span>{{ item.label }}</span
          ><span v-if="item.badge" class="nav-badge">{{ item.badge }}</span>
        </RouterLink>
        <div class="nav-group">{{ t('nav.groupEngineering') }}</div>
        <RouterLink
          v-for="item in engineeringNav.filter((entry) => visible(entry.to))"
          :key="item.to"
          class="nav-item"
          :to="item.to"
        >
          <span class="nav-item__icon" aria-hidden="true">
            <svg viewBox="0 0 24 24"><path :d="navIconPath(item.icon)" /></svg> </span
          ><span>{{ item.label }}</span>
        </RouterLink>
        <div class="nav-group">{{ t('nav.groupSystem') }}</div>
        <RouterLink
          v-for="item in systemNav.filter((entry) => visible(entry.to))"
          :key="item.to"
          class="nav-item"
          :to="item.to"
        >
          <span class="nav-item__icon" aria-hidden="true">
            <svg viewBox="0 0 24 24"><path :d="navIconPath(item.icon)" /></svg> </span
          ><span>{{ item.label }}</span>
        </RouterLink>
      </nav>
      <section class="workspace">
        <RouterView />
      </section>
    </div>
    <RuntimeStatusRail
      :bootstrap="runtime.bootstrap"
      :snapshot="runtime.snapshot"
      :client-state="runtime.clientState"
      :display-name="session.user?.displayName ?? 'anonymous'"
      :roles="session.user?.roles ?? []"
      :now="clock"
      :locale="preferences.locale"
      :hmi-release-id="hmiReleaseId"
      @toggle-diagnostics="runtime.toggleDiagnosticsDrawer()"
    />
  </main>
  <WorkstationLockOverlay v-if="session.locked" />
  <PlcAlarmModal />
  <DevSimulationDock v-if="isDev" />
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
.titlebar__safety-area {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
  margin-left: 8px;
  flex-shrink: 1;
}

@media (width <= 1365px) {
  .titlebar__safety-area {
    gap: 4px;
    margin-left: 4px;
  }
}

.user-chip-btn {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  height: 28px;
  padding: 0 8px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  cursor: pointer;
  font-size: 11px;
  color: var(--dps-text);
  transition: all 0.15s;
}

.user-chip-btn:hover {
  background: var(--dps-surface-3);
  border-color: var(--dps-border-strong);
}

.user-chip-icon {
  font-size: 11px;
}

.user-chip-name {
  font-weight: 600;
  max-width: 140px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.user-chip-role {
  padding: 1px 4px;
  border-radius: 3px;
  background: color-mix(in srgb, var(--dps-primary) 18%, transparent);
  color: var(--dps-primary-strong);
  font-size: 10px;
  font-family: var(--dps-font-mono);
}

.tactile-btn {
  height: 28px;
  padding: 0 9px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  cursor: pointer;
  font-size: 11px;
  color: var(--dps-text);
  white-space: nowrap;
  transition: all 0.15s;
}

.tactile-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.tactile-btn:hover:not(:disabled) {
  background: var(--dps-surface-2);
  border-color: var(--dps-border-strong);
}

.tactile-btn--fullscreen {
  display: inline-flex;
  align-items: center;
  gap: 5px;
}

.tactile-btn--fullscreen.active {
  background: var(--dps-surface-3);
  border-color: var(--dps-primary);
  color: var(--dps-primary-strong);
}

.tactile-btn__icon {
  width: 13px;
  height: 13px;
  fill: currentcolor;
  flex-shrink: 0;
}

@media (width <= 1365px) {
  .tactile-btn--fullscreen {
    padding: 0 6px;
    justify-content: center;
  }

  .tactile-btn--fullscreen .full-text {
    display: none;
  }
}

.nav-badge {
  min-width: 18px;
  height: 18px;
  margin-left: auto;
  padding: 0 5px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  color: #fff;
  background: var(--dps-danger);
  border-radius: 9px;
  font: 10px var(--dps-font-mono);
}

.kiosk-exit-overlay {
  position: fixed;
  inset: 0;
  z-index: 99999;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgb(0 0 0 / 75%);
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
  box-shadow: 0 12px 32px rgb(0 0 0 / 40%);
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
</style>
