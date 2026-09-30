<script setup lang="ts">
import { computed, getCurrentInstance } from 'vue'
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

const model = computed<BannerModel | null>(() => {
  const disabledReasons =
    runtime.snapshot?.operationalDisabledReasons ?? runtime.bootstrap?.operationalDisabledReasons ?? []
  const evidence = sanitizeEvidence(disabledReasons.join('；'))
  const runtimeState = runtime.snapshot?.runtimeState ?? runtime.bootstrap?.runtimeState

  if (runtime.clientState === 'VersionMismatch') {
    return {
      priority: 100,
      tone: 'compatibility',
      icon: '⛔',
      signal: 'COMPATIBILITY BLOCK · VM-001',
      title: 'Server / HMI 版本或 Contract 不兼容',
      detail: runtime.resyncReason ?? '当前 HMI 不得提交高风险操作；请核对 ReleaseId 与 ContractVersion。',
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
    class="system-banner"
    :class="`system-banner--${model.tone}`"
    :data-priority="model.priority"
    :role="model.assertive ? 'alert' : 'status'"
    :aria-live="model.assertive ? 'assertive' : 'polite'"
    aria-atomic="true"
  >
    <span class="system-banner__icon" aria-hidden="true">{{ model.icon }}</span>
    <span class="system-banner__copy">
      <span class="system-banner__signal mono">{{ model.signal }}</span>
      <strong>{{ model.title }}</strong>
      <span class="system-banner__detail">{{ model.detail }}</span>
    </span>
    <RouterLink v-if="model.actionTo" class="system-banner__action" :to="model.actionTo">
      {{ model.actionLabel }}
      <span aria-hidden="true">→</span>
    </RouterLink>
  </section>
</template>

<style scoped>
.system-banner {
  --signal: #b46a13;
  --signal-dark: #4a2d09;
  --signal-soft: #fff0c7;

  position: relative;
  display: grid;
  grid-template-columns: 34px minmax(0, 1fr) auto;
  align-items: center;
  min-height: 56px;
  padding: 7px 12px 7px 10px;
  overflow: hidden;
  color: var(--signal-dark);
  background:
    linear-gradient(90deg, color-mix(in srgb, var(--signal) 18%, transparent), transparent 34%),
    var(--signal-soft);
  border-bottom: 1px solid color-mix(in srgb, var(--signal) 42%, transparent);
  box-shadow: inset 6px 0 var(--signal);
}

.system-banner::after {
  position: absolute;
  inset: 0;
  background: repeating-linear-gradient(
    -55deg,
    transparent 0 14px,
    color-mix(in srgb, var(--signal) 4%, transparent) 14px 16px
  );
  content: '';
  pointer-events: none;
}

.system-banner--compatibility,
.system-banner--offline {
  --signal: #c80012;
  --signal-dark: #fff;
  --signal-soft: #6f0710;
}

.system-banner--transition {
  --signal: #3178b8;
  --signal-dark: #143e60;
  --signal-soft: #deeffc;
}

.system-banner--recovery {
  --signal: #b7770c;
  --signal-dark: #412b07;
  --signal-soft: #ffe19a;
}

.system-banner--blocked {
  --signal: #c15414;
  --signal-dark: #492007;
  --signal-soft: #ffe0c6;
}

.system-banner__icon,
.system-banner__copy,
.system-banner__action {
  position: relative;
  z-index: 1;
}

.system-banner__icon {
  font: 700 22px/1 var(--dps-font-display);
  text-align: center;
}

.system-banner__copy {
  display: grid;
  min-width: 0;
  gap: 1px;
  padding-inline: 6px 12px;
}

.system-banner__signal {
  overflow: hidden;
  font-size: 9px;
  font-weight: 700;
  letter-spacing: 0.12em;
  opacity: 0.76;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.system-banner__copy strong,
.system-banner__detail {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.system-banner__copy strong {
  font: 760 14px/1.25 var(--dps-font-display);
}

.system-banner__detail {
  font-size: 11px;
  opacity: 0.86;
}

.system-banner__action {
  display: inline-flex;
  min-height: 42px;
  align-items: center;
  justify-content: center;
  gap: 9px;
  padding: 0 13px;
  color: inherit;
  background: color-mix(in srgb, currentcolor 7%, transparent);
  border: 1px solid color-mix(in srgb, currentcolor 55%, transparent);
  border-radius: 3px;
  font-weight: 760;
  white-space: nowrap;
}

@media (width <= 1100px) {
  .system-banner {
    grid-template-columns: 30px minmax(0, 1fr);
  }

  .system-banner__action {
    display: none;
  }
}
</style>
