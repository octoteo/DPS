<script setup lang="ts">
import { computed, getCurrentInstance, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { PERMISSIONS } from '@/security/permissions'

type BannerTone = 'compatibility' | 'offline' | 'transition' | 'recovery' | 'blocked'

interface BannerModel {
  priority: number
  tone: BannerTone
  icon: string
  signal: string
  title: string
  detail: string
  evidence: string
  evidenceList: string[]
  actionLabel: string | null
  actionTo: string | null
  assertive: boolean
}

function sanitizeEvidence(evidence: string): string {
  if (!evidence) return ''
  return evidence
    .replace(
      /TODO_SITE_CONFIRMATION:\s*PLC\/device ICD and safety interlocks are not frozen\./g,
      '现场待确认：PLC/设备接口协议与安全联锁尚未冻结',
    )
    .replace(
      /TODO_SITE_CONFIRMATION:\s*Production geometry and routing values are unconfigured\./g,
      '现场待确认：生产物理几何与路由参数尚未配置',
    )
    .replace(/TODO_SITE_CONFIRMATION:\s*/g, '现场待确认：')
}

const runtime = useRuntimeStore()
const session = useSessionStore()
const instance = getCurrentInstance()

const drawerOpen = ref(false)

function toggleDrawer(): void {
  drawerOpen.value = !drawerOpen.value
}

function closeDrawer(): void {
  drawerOpen.value = false
}

function handleKeydown(event: KeyboardEvent): void {
  if (event.key === 'Escape' && drawerOpen.value) {
    closeDrawer()
  }
}

onMounted(() => {
  window.addEventListener('keydown', handleKeydown)
})

onBeforeUnmount(() => {
  window.removeEventListener('keydown', handleKeydown)
})

const model = computed<BannerModel | null>(() => {
  const disabledReasons =
    runtime.snapshot?.operationalDisabledReasons ?? runtime.bootstrap?.operationalDisabledReasons ?? []
  const evidenceList = disabledReasons.map((item) => sanitizeEvidence(item))
  const evidence = evidenceList.join('；')
  const runtimeState = runtime.snapshot?.runtimeState ?? runtime.bootstrap?.runtimeState

  if (runtime.clientState === 'VersionMismatch') {
    return {
      priority: 100,
      tone: 'compatibility',
      icon: '⛔',
      signal: 'COMPATIBILITY BLOCK · VM-001',
      title: 'Server / HMI 版本或 Contract 不兼容',
      detail: runtime.resyncReason ?? '当前 HMI 不得提交高风险操作；请核对 ReleaseId 与 ContractVersion。',
      evidence: runtime.resyncReason ?? '',
      evidenceList: runtime.resyncReason ? [runtime.resyncReason] : [],
      actionLabel: session.hasPermission(PERMISSIONS.systemRead) ? '查看系统信息' : null,
      actionTo: session.hasPermission(PERMISSIONS.systemRead) ? '/system/system-info' : null,
      assertive: true,
    }
  }

  if (runtime.clientState === 'Offline') {
    return {
      priority: 90,
      tone: 'offline',
      icon: '■',
      signal: 'SERVER / SIGNALR OFFLINE · RT-001',
      title: 'HMI 无法确认最新生产事实',
      detail: runtime.lastError ?? '浏览器投影已停止更新；设备与机械状态仍以 Server / PLC 为准。',
      evidence: runtime.lastError ?? '',
      evidenceList: runtime.lastError ? [runtime.lastError] : [],
      actionLabel: session.hasPermission(PERMISSIONS.deviceDebug) ? '打开诊断' : null,
      actionTo: session.hasPermission(PERMISSIONS.deviceDebug) ? '/diagnostics' : null,
      assertive: true,
    }
  }

  if (runtime.clientState !== 'Live') {
    return {
      priority: 80,
      tone: 'transition',
      icon: '↻',
      signal: `RUNTIME PROJECTION · ${runtime.clientState.toUpperCase()}`,
      title: '实时投影尚未连续，危险操作保持阻断',
      detail: runtime.resyncReason ?? (evidence || '正在等待 Bootstrap、Snapshot 与连续 SignalR 证据。'),
      evidence,
      evidenceList,
      actionLabel: session.hasPermission(PERMISSIONS.systemRead) ? '查看系统信息' : null,
      actionTo: session.hasPermission(PERMISSIONS.systemRead) ? '/system/system-info' : null,
      assertive: false,
    }
  }

  if (runtimeState === 'Recovery') {
    return {
      priority: 70,
      tone: 'recovery',
      icon: '◆',
      signal: 'RECOVERY REQUIRED · RC-001',
      title: '生产状态需要人工证据对账',
      detail: evidence || '请核对本地事实、PLC 序列、CommandId 与 CorrelationId 后再处置。',
      evidence,
      evidenceList,
      actionLabel: session.hasPermission(PERMISSIONS.recoveryResolve) ? '打开恢复证据' : null,
      actionTo: session.hasPermission(PERMISSIONS.recoveryResolve) ? '/system/recovery' : null,
      assertive: true,
    }
  }

  if (runtime.bootstrap?.serviceReady === false || runtime.snapshot?.serviceReady === false) {
    return {
      priority: 60,
      tone: 'blocked',
      icon: '▲',
      signal: 'SERVICE NOT READY · SR-001',
      title: '服务依赖未满足，生产命令已阻断',
      detail: evidence || '等待数据库、Realtime Delivery 与 Runtime 服务恢复。',
      evidence,
      evidenceList,
      actionLabel: session.hasPermission(PERMISSIONS.deviceDebug) ? '打开诊断' : null,
      actionTo: session.hasPermission(PERMISSIONS.deviceDebug) ? '/diagnostics' : null,
      assertive: true,
    }
  }

  if (runtime.bootstrap?.operationalReady === false || runtime.snapshot?.operationalReady === false) {
    const proxy = instance?.proxy as { $route?: { path: string } } | null
    const currentPath = proxy?.$route?.path ?? ''
    const isMaintenanceOrConfigRoute =
      currentPath.startsWith('/devices') ||
      currentPath.startsWith('/materials') ||
      currentPath.startsWith('/recipes') ||
      currentPath.startsWith('/system') ||
      currentPath.startsWith('/dicts') ||
      currentPath.startsWith('/audit') ||
      currentPath.startsWith('/profile')

    if (isMaintenanceOrConfigRoute) {
      return null
    }

    return {
      priority: 50,
      tone: 'blocked',
      icon: '▲',
      signal: 'OPERATIONAL BLOCK · OR-001',
      title: '生产条件未就绪，仅允许诊断与恢复',
      detail: evidence || '服务端尚未提供可恢复生产运行的完整证据。',
      evidence,
      evidenceList,
      actionLabel: session.hasPermission(PERMISSIONS.recoveryResolve) ? '打开恢复证据' : null,
      actionTo: session.hasPermission(PERMISSIONS.recoveryResolve) ? '/system/recovery' : null,
      assertive: true,
    }
  }

  return null
})
</script>

<template>
  <section
    v-if="model"
    class="titlebar-safety-pill"
    :class="[`titlebar-safety-pill--${model.tone}`, { 'is-active': drawerOpen }]"
    :data-priority="model.priority"
    :role="model.assertive ? 'alert' : 'status'"
    :aria-live="model.assertive ? 'assertive' : 'polite'"
    aria-atomic="true"
    tabindex="0"
    :title="`${model.title} · 点击查看详情与恢复对账`"
    @click="toggleDrawer"
    @keydown.enter="toggleDrawer"
    @keydown.space.prevent="toggleDrawer"
  >
    <span class="pill-icon" aria-hidden="true">{{ model.icon }}</span>
    <span class="pill-signal mono">{{ model.signal }}</span>
    <strong class="pill-title">{{ model.title }}</strong>
    <span v-if="model.evidence" class="pill-evidence mono">{{ model.evidence }}</span>
    <span class="pill-chevron" :class="{ 'is-open': drawerOpen }" aria-hidden="true">▼</span>
    <RouterLink v-if="model.actionTo" class="pill-action-link" :to="model.actionTo" @click.stop>
      {{ model.actionLabel }}
    </RouterLink>

    <!-- 侧边安全诊断抽屉 (Safety Diagnosis Drawer) -->
    <Teleport to="body">
      <div
        v-if="drawerOpen"
        class="safety-drawer-backdrop"
        @click.stop="closeDrawer"
      />
      <aside
        v-if="drawerOpen"
        class="safety-drawer-panel"
        role="dialog"
        aria-modal="true"
        :aria-label="model.title"
        @click.stop
      >
        <header class="drawer-header">
          <div class="drawer-title">
            <span class="drawer-icon" aria-hidden="true">{{ model.icon }}</span>
            <div class="drawer-title-copy">
              <span class="drawer-signal mono">{{ model.signal }}</span>
              <h3>{{ model.title }}</h3>
            </div>
          </div>
          <button
            class="drawer-close-btn"
            type="button"
            aria-label="关闭安全抽屉"
            @click.stop="closeDrawer"
          >
            ✕
          </button>
        </header>

        <div class="drawer-body">
          <section class="drawer-card">
            <div class="drawer-card-title">系统当前状态</div>
            <p class="drawer-detail-text">{{ model.detail }}</p>
          </section>

          <section v-if="model.evidenceList.length" class="drawer-card">
            <div class="drawer-card-title">未消除事实原因清单 (Reason Codes)</div>
            <ul class="reason-list">
              <li v-for="item in model.evidenceList" :key="item" class="reason-item mono">
                {{ item }}
              </li>
            </ul>
          </section>

          <section class="drawer-card">
            <div class="drawer-card-title">现场受控运行边界说明</div>
            <p class="boundary-tip">
              ⚠️ 当前自动生产放行命令已被核心 Runtime 阻断。但设备诊断（/devices）与单点手动调试（/manual）仍处于放行状态，请根据上方原因清单完成现场对账与参数签署。
            </p>
          </section>
        </div>

        <footer class="drawer-foot">
          <RouterLink
            v-if="model.actionTo"
            class="btn-drawer-action"
            :to="model.actionTo"
            @click="closeDrawer"
          >
            {{ model.actionLabel }} <span aria-hidden="true">→</span>
          </RouterLink>
          <button class="btn-drawer-dismiss" type="button" @click.stop="closeDrawer">
            关闭
          </button>
        </footer>
      </aside>
    </Teleport>
  </section>
</template>

<style scoped>
.safety-status-root {
  display: inline-flex;
  align-items: center;
  flex-shrink: 1;
  min-width: 0;
  max-width: 100%;
}

/* 顶栏微型安全胶囊 */
.titlebar-safety-pill {
  min-width: 0;
  max-width: 100%;
  overflow: hidden;
  --pill-bg: var(--dps-warn-bg, #fef3c7);
  --pill-border: var(--dps-warn, #d97706);
  --pill-color: #92400e;

  display: inline-flex;
  align-items: center;
  gap: 8px;
  height: 28px;
  padding: 0 10px;
  background: var(--pill-bg);
  border: 1px solid var(--pill-border);
  border-radius: 4px;
  color: var(--pill-color);
  font-size: 11px;
  cursor: pointer;
  white-space: nowrap;
  user-select: none;
  transition: all 0.15s ease;
  animation: pill-pulse 2s infinite ease-in-out;
  outline: none;
}

.titlebar-safety-pill:hover,
.titlebar-safety-pill:focus-visible,
.titlebar-safety-pill.is-active {
  filter: brightness(1.05);
}

html[data-theme='dark'] .titlebar-safety-pill {
  --pill-color: #fde68a;
  --pill-bg: #452b12;
}

@keyframes pill-pulse {
  0%, 100% {
    box-shadow: 0 0 0 1px var(--pill-border);
  }

  50% {
    box-shadow: 0 0 0 3px color-mix(in srgb, var(--pill-border) 35%, transparent);
  }
}

.titlebar-safety-pill--compatibility,
.titlebar-safety-pill--offline {
  --pill-bg: #fee2e2;
  --pill-border: #dc2626;
  --pill-color: #991b1b;
}

html[data-theme='dark'] .titlebar-safety-pill--compatibility,
html[data-theme='dark'] .titlebar-safety-pill--offline {
  --pill-bg: #451a1a;
  --pill-color: #fca5a5;
}

.titlebar-safety-pill--transition {
  --pill-bg: #e0f2fe;
  --pill-border: #0284c7;
  --pill-color: #075985;
}

html[data-theme='dark'] .titlebar-safety-pill--transition {
  --pill-bg: #11283b;
  --pill-color: #bae6fd;
}

.titlebar-safety-pill--recovery {
  --pill-bg: #fef3c7;
  --pill-border: #d97706;
  --pill-color: #92400e;
}

.titlebar-safety-pill--blocked {
  --pill-bg: #ffedd5;
  --pill-border: #ea580c;
  --pill-color: #9a3412;
}

html[data-theme='dark'] .titlebar-safety-pill--blocked {
  --pill-bg: #431f12;
  --pill-color: #fed7aa;
}

.pill-icon {
  font-size: 13px;
  font-weight: 700;
}

.pill-signal {
  font-family: var(--dps-font-mono);
  font-size: 10px;
  font-weight: 700;
  background: color-mix(in srgb, currentcolor 14%, transparent);
  padding: 1px 5px;
  border-radius: 3px;
}

.pill-title {
  font-weight: 600;
  max-width: 200px;
  overflow: hidden;
  text-overflow: ellipsis;
}

.pill-evidence {
  max-width: 180px;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 10px;
  opacity: 0.85;
  background: color-mix(in srgb, currentcolor 8%, transparent);
  padding: 1px 4px;
  border-radius: 2px;
}

.pill-chevron {
  font-size: 9px;
  opacity: 0.7;
  transition: transform 0.2s ease;
}

.pill-chevron.is-open {
  transform: rotate(180deg);
}

.pill-action-link {
  display: inline-flex;
  align-items: center;
  height: 20px;
  padding: 0 6px;
  border-radius: 3px;
  background: color-mix(in srgb, currentcolor 12%, transparent);
  border: 1px solid color-mix(in srgb, currentcolor 30%, transparent);
  color: inherit;
  font-size: 10px;
  font-weight: 700;
  text-decoration: none;
  margin-left: 2px;
}

.pill-action-link:hover {
  background: currentcolor;
  color: var(--pill-bg);
}

/* 侧边安全诊断抽屉 */
.safety-drawer-backdrop {
  position: fixed;
  inset: 0;
  background: rgb(0 0 0 / 40%);
  backdrop-filter: blur(2px);
  z-index: 9998;
  animation: drawer-fade-in 0.2s ease-out;
}

@keyframes drawer-fade-in {
  from { opacity: 0; }
  to { opacity: 1; }
}

.safety-drawer-panel {
  position: fixed;
  top: 44px;
  right: 0;
  bottom: 32px;
  width: 440px;
  background: var(--dps-surface);
  border-left: 1px solid var(--dps-border-strong);
  box-shadow: -6px 0 24px rgb(0 0 0 / 25%);
  z-index: 9999;
  display: flex;
  flex-direction: column;
  animation: drawer-slide-in 0.22s cubic-bezier(0.16, 1, 0.3, 1);
}

@keyframes drawer-slide-in {
  from { transform: translateX(100%); }
  to { transform: translateX(0); }
}

.drawer-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 12px 16px;
  background: var(--dps-surface-2);
  border-bottom: 1px solid var(--dps-border);
}

.drawer-title {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.drawer-icon {
  font-size: 20px;
}

.drawer-title-copy {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.drawer-signal {
  font-size: 10px;
  font-weight: 700;
  color: var(--dps-muted);
}

.drawer-title-copy h3 {
  font-size: 13px;
  font-weight: 700;
  margin: 0;
  color: var(--dps-text);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.drawer-close-btn {
  background: transparent;
  border: 1px solid transparent;
  border-radius: 4px;
  width: 28px;
  height: 28px;
  display: flex;
  align-items: center;
  justify-content: center;
  color: var(--dps-muted);
  cursor: pointer;
  font-size: 14px;
  transition: all 0.15s ease;
}

.drawer-close-btn:hover {
  background: var(--dps-surface-3);
  color: var(--dps-text);
}

.drawer-body {
  flex: 1;
  overflow-y: auto;
  padding: 16px;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.drawer-card {
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 6px;
  padding: 12px;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.drawer-card-title {
  font-size: 11px;
  font-weight: 700;
  color: var(--dps-muted);
  text-transform: uppercase;
  letter-spacing: 0.05em;
}

.drawer-detail-text {
  font-size: 12px;
  color: var(--dps-text);
  line-height: 1.5;
  margin: 0;
}

.reason-list {
  list-style: none;
  padding: 0;
  margin: 0;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.reason-item {
  font-size: 11px;
  padding: 6px 8px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  color: var(--dps-text);
  word-break: break-all;
}

.boundary-tip {
  font-size: 11px;
  color: var(--dps-text-sub, #524c42);
  line-height: 1.5;
  margin: 0;
}

.drawer-foot {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 12px 16px;
  background: var(--dps-surface-2);
  border-top: 1px solid var(--dps-border);
}

.btn-drawer-action {
  flex: 1;
  height: 36px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  background: var(--dps-primary);
  color: #fff;
  border-radius: 4px;
  font-size: 12px;
  font-weight: 600;
  text-decoration: none;
  transition: all 0.15s ease;
}

.btn-drawer-action:hover {
  filter: brightness(1.1);
}

.btn-drawer-dismiss {
  height: 36px;
  padding: 0 16px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  color: var(--dps-text);
  font-size: 12px;
  cursor: pointer;
  transition: all 0.15s ease;
}

.btn-drawer-dismiss:hover {
  background: var(--dps-surface-3);
}

@media (width <= 1365px) {
  .pill-title {
    display: none;
  }

  .titlebar-safety-pill {
    padding: 0 6px;
    gap: 5px;
  }

  .pill-evidence {
    max-width: 140px;
  }
}

@media (width <= 1100px) {
  .pill-action-link {
    display: none;
  }

  .pill-evidence {
    max-width: 120px;
  }

  .safety-drawer-panel {
    width: 360px;
  }
}
</style>
