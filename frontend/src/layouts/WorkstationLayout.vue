<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'
import AlarmBanner from '@/components/AlarmBanner.vue'
import RecoveryBanner from '@/components/RecoveryBanner.vue'
import RuntimeStatusRail from '@/components/RuntimeStatusRail.vue'
import StatusTag from '@/components/StatusTag.vue'
import WorkstationLockOverlay from '@/components/WorkstationLockOverlay.vue'
import {
  usePreferencesStore,
  type DensityPreference,
  type LocalePreference,
  type ThemePreference,
} from '@/stores/preferences.store'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { useServices } from '@/app/use-services'
import { hmiReleaseId } from '@/build/release'
import { terminateSession } from '@/app/terminate-session'
import { lockWorkstation } from '@/app/workstation-lock'

const runtime = useRuntimeStore()
const session = useSessionStore()
const services = useServices()
const preferences = usePreferencesStore()
const router = useRouter()
const { t, locale } = useI18n()
const clock = ref(new Date())
const logoutBusy = ref(false)
const logoutError = ref<string | null>(null)
const lockBusy = ref(false)
const lockError = ref<string | null>(null)
const clockTimer = window.setInterval(() => (clock.value = new Date()), 1_000)
onBeforeUnmount(() => {
  window.clearInterval(clockTimer)
})

const primaryNav = computed(() => [
  { to: '/overview', icon: '◉', label: t('nav.overview'), permission: 'Production.Read' },
  { to: '/materials', icon: '▤', label: t('nav.materials'), permission: 'Material.Read' },
  { to: '/recipes', icon: '▧', label: t('nav.recipes'), permission: 'Recipe.Read' },
  { to: '/pallets', icon: '▦', label: t('nav.pallets'), permission: 'Pallet.Read' },
  { to: '/batches', icon: '▣', label: t('nav.batches'), permission: 'Production.Read' },
  { to: '/devices', icon: '◎', label: t('nav.devices'), permission: 'Device.Read' },
  {
    to: '/alarms',
    icon: '△',
    label: t('nav.alarms'),
    permission: 'Alarm.Read',
    badge: runtime.snapshot?.activeAlarms.length,
  },
  { to: '/traceability', icon: '⌕', label: t('nav.traceability'), permission: 'Trace.Read' },
  { to: '/reports', icon: '▨', label: t('nav.reports'), permission: 'Production.Read' },
  { to: '/system/system-info', icon: '≡', label: t('nav.system'), permission: 'Device.Read' },
])

const engineeringNav = [
  { to: '/layout', icon: '▦', label: '全线布局', permission: 'Production.Read' },
  { to: '/manual', icon: '✋', label: '手动控制', permission: 'Device.Control' },
  { to: '/diagnostics', icon: '⊙', label: '设备诊断', permission: 'Device.Debug' },
  { to: '/observability', icon: '▥', label: '通信观测', permission: 'Device.Read' },
  { to: '/audit', icon: '≡', label: '审计日志', permission: 'Audit.Read' },
]

function visible(permission: string): boolean {
  return session.authenticated && session.hasPermission(permission)
}
function setTheme(value: Event): void {
  preferences.setTheme((value.target as HTMLSelectElement).value as ThemePreference)
}
function setDensity(value: Event): void {
  preferences.setDensity((value.target as HTMLSelectElement).value as DensityPreference)
}
function setLocale(value: Event): void {
  const next = (value.target as HTMLSelectElement).value as LocalePreference
  preferences.setLocale(next)
  locale.value = next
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
        <img class="titlebar__logo" src="/assets/domec-logo-red.png" alt="DOMEC 多麦智能制造" />
        <span class="titlebar__name">DPS · 多麦智能码垛系统</span>
        <span class="titlebar__version">{{ hmiReleaseId }}</span>
      </RouterLink>
      <div class="titlebar__controls">
        <select :value="preferences.theme" aria-label="主题" @change="setTheme">
          <option value="light">浅色</option>
          <option value="dark">深色</option>
          <option value="system">系统</option>
        </select>
        <select :value="preferences.locale" aria-label="语言" @change="setLocale">
          <option value="zh-CN">简体中文</option>
          <option value="en-US">English</option>
        </select>
        <select :value="preferences.density" aria-label="密度" @change="setDensity">
          <option value="compact">紧凑</option>
          <option value="standard">标准</option>
          <option value="comfortable">舒适</option>
        </select>
        <StatusTag
          :tone="runtime.bootstrap?.serviceReady ? 'success' : 'danger'"
          :label="runtime.bootstrap?.serviceReady ? 'ServiceReady' : 'Service Not Ready'"
        />
        <button class="user-button" type="button" @click="router.push('/profile')">
          {{ session.user?.displayName ?? '未登录' }} · {{ session.user?.roles.join(', ') || '—' }}
        </button>
        <button
          v-if="session.authenticated"
          class="user-button"
          type="button"
          :disabled="lockBusy"
          :title="lockError ?? '由 Server 锁定当前工作站'"
          @click="lock"
        >
          {{ lockBusy ? '锁定中…' : '锁屏' }}
        </button>
        <button
          class="user-button"
          type="button"
          :disabled="logoutBusy"
          :title="logoutError ?? '注销当前 Session'"
          @click="logout"
        >
          注销
        </button>
      </div>
    </header>
    <div class="banner-stack"><RecoveryBanner /><AlarmBanner /></div>
    <div class="shell">
      <nav class="sidebar" aria-label="主导航">
        <div class="nav-group">生产与业务</div>
        <RouterLink
          v-for="item in primaryNav.filter((entry) => visible(entry.permission))"
          :key="item.to"
          class="nav-item"
          :to="item.to"
        >
          <span class="nav-item__icon" aria-hidden="true">{{ item.icon }}</span
          ><span>{{ item.label }}</span
          ><span v-if="item.badge" class="nav-badge">{{ item.badge }}</span>
        </RouterLink>
        <div class="nav-group">工程与维护</div>
        <RouterLink
          v-for="item in engineeringNav.filter((entry) => visible(entry.permission))"
          :key="item.to"
          class="nav-item"
          :to="item.to"
        >
          <span class="nav-item__icon" aria-hidden="true">{{ item.icon }}</span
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
    />
  </main>
  <WorkstationLockOverlay v-if="session.locked" />
</template>

<style scoped>
.banner-stack {
  position: relative;
  z-index: 10;
  display: grid;
}

.user-button {
  min-height: 30px;
  padding: 0 8px;
  background: transparent;
  border: 0;
  cursor: pointer;
  white-space: nowrap;
}

.nav-badge {
  min-width: 20px;
  margin-left: auto;
  padding: 2px 5px;
  color: #fff;
  background: var(--dps-danger);
  border-radius: 10px;
  text-align: center;
  font: 10px var(--dps-font-mono);
}
</style>
