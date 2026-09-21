<script setup lang="ts">
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { contractVersion, hmiReleaseId } from '@/build/release'
import { useSafeI18n } from '@/i18n'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'

const props = defineProps<{ page: string }>()
const router = useRouter()
const runtime = useRuntimeStore()
const session = useSessionStore()
const { t } = useSafeI18n()

const title = computed(() => {
  if (props.page === 'system-info') return t('system.systemOverviewTitle')
  if (props.page === 'users') return t('system.usersTitle')
  if (props.page === 'permissions' || props.page === 'roles') return t('system.rolesTitle')
  if (props.page === 'settings') return t('system.settingsTitle')
  if (props.page === 'capabilities') return t('system.capabilitiesTitle')
  if (props.page === 'profile') return t('system.profileTitle')
  if (props.page === 'audit') return t('system.auditTitle')
  return props.page
})

const disabledReason = computed(() => `${title.value} Command/Query Contract 尚未冻结。`)

interface SystemModuleCard {
  id: string
  title: string
  subtitle: string
  icon: string
  description: string
  route: string
  tags: string[]
}

const systemModules = computed<SystemModuleCard[]>(() => [
  {
    id: 'users',
    title: t('system.usersTitle'),
    subtitle: 'User Management',
    icon: '👤',
    description: t('system.usersSubtitle'),
    route: '/system/users',
    tags: ['身份认证', 'RBAC', '安全审计'],
  },
  {
    id: 'permissions',
    title: t('system.rolesTitle'),
    subtitle: 'Roles & Permissions',
    icon: '🛡️',
    description: t('system.rolesSubtitle'),
    route: '/system/permissions',
    tags: ['权限矩阵', '角色维护', '最小权限'],
  },
  {
    id: 'settings',
    title: t('system.settingsTitle'),
    subtitle: 'System & Deployment Settings',
    icon: '⚙️',
    description: t('system.settingsSubtitle'),
    route: '/system/settings',
    tags: ['参数热生效', '单设备互踢', '并发防护'],
  },
  {
    id: 'audit',
    title: t('system.auditTitle'),
    subtitle: 'Command Audit Trail',
    icon: '📜',
    description: t('system.auditSubtitle'),
    route: '/audit',
    tags: ['全量审计', '时序对账', '不可篡改'],
  },
  {
    id: 'capabilities',
    title: t('system.capabilitiesTitle'),
    subtitle: 'Device Capabilities',
    icon: '⚡',
    description: t('system.capabilitiesSubtitle'),
    route: '/system/capabilities',
    tags: ['PLC/硬件', '能力注册', '通信监测'],
  },
  {
    id: 'profile',
    title: t('system.profileTitle'),
    subtitle: 'User Profile & Security',
    icon: '🔑',
    description: t('system.profileSubtitle'),
    route: '/profile',
    tags: ['安全凭据', '自主改密', '会话信息'],
  },
])

function navigateTo(route: string): void {
  void router.push(route)
}
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>{{ title }}</h1>
        <p>{{ t('system.systemOverviewSubtitle') }}</p>
      </div>
      <StatusTag
        :tone="runtime.bootstrap?.serviceReady ? 'success' : 'warning'"
        :label="runtime.bootstrap?.serviceReady ? t('system.runtimeOnline') : t('system.serviceNotReady')"
      />
    </header>

    <!-- 个人中心占位处理 -->
    <article v-if="page === 'profile'" class="card card__body">
      <h2>{{ session.user?.displayName ?? 'Unknown User' }}</h2>
      <p class="mono">
        {{ session.user?.userName ?? 'anonymous' }} · {{ session.user?.roles.join(', ') || 'Unknown' }}
      </p>
    </article>

    <!-- 系统管理概览控制台大屏 -->
    <template v-else-if="page === 'system-info'">
      <!-- 顶部系统运行时指标卡片 -->
      <section class="card overview-banner">
        <div class="banner-stat">
          <span class="stat-label">HMI RELEASE</span>
          <span class="stat-value mono">{{ hmiReleaseId }}</span>
        </div>
        <div class="banner-stat">
          <span class="stat-label">SERVER RELEASE</span>
          <span class="stat-value mono">{{ runtime.bootstrap?.serverReleaseId ?? '连接中…' }}</span>
        </div>
        <div class="banner-stat">
          <span class="stat-label">API CONTRACT</span>
          <span class="stat-value mono">{{ runtime.bootstrap?.apiContractVersion ?? contractVersion }}</span>
        </div>
        <div class="banner-stat">
          <span class="stat-label">OPERATOR SESSION</span>
          <span class="stat-value highlight">{{ session.user?.displayName ?? t('common.unlogged') }}</span>
        </div>
        <div class="banner-stat">
          <span class="stat-label">SECURITY CONTROL</span>
          <span class="stat-value success">Command Gate</span>
        </div>
      </section>

      <!-- 核心系统功能模块卡片矩阵 -->
      <section class="modules-grid">
        <article
          v-for="mod in systemModules"
          :key="mod.id"
          class="card module-card"
          @click="navigateTo(mod.route)"
        >
          <div class="card-top">
            <div class="module-icon">{{ mod.icon }}</div>
            <div class="module-headings">
              <h2 class="module-title">{{ mod.title }}</h2>
              <span class="module-subtitle">{{ mod.subtitle }}</span>
            </div>
          </div>
          <p class="module-desc">{{ mod.description }}</p>
          <div class="tag-row">
            <span v-for="tag in mod.tags" :key="tag" class="chip">{{ tag }}</span>
          </div>
          <div class="card-actions">
            <IndustrialButton size="small" tone="secondary" @click.stop="navigateTo(mod.route)">
              {{ t('common.details') }} →
            </IndustrialButton>
          </div>
        </article>
      </section>

      <!-- 底部工业架构规范说明 -->
      <section class="card info-footer">
        <h3>工业系统架构设计准则 (DPS Architecture Invariants)</h3>
        <p class="arch-note">
          DPS 生产事实由 Server 强持有，写入必须经过 Single Writer 事务保护与 Command 审计；
          配置与会话热生效联动，杜绝界面单点越权与脏写冲突。
        </p>
      </section>
    </template>

    <!-- 其他未受控页面回退 -->
    <article v-else class="card empty-state">
      <div>
        <p>{{ disabledReason }}</p>
        <IndustrialButton disabled :disabled-reason="disabledReason"> 提交受控操作 </IndustrialButton>
      </div>
    </article>
  </div>
</template>

<style scoped>
.overview-banner {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(180px, 1fr));
  gap: 16px;
  padding: 18px 24px;
  margin-bottom: 20px;
  background: var(--color-surface-raised, #1c2128);
  border: 1px solid var(--color-border-subtle, #30363d);
}

.banner-stat {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.stat-label {
  font-size: 12px;
  color: var(--color-text-secondary, #8b949e);
  text-transform: uppercase;
  letter-spacing: 0.5px;
}

.stat-value {
  font-size: 16px;
  font-weight: 600;
  color: var(--color-text-primary, #f0f6fc);
}

.stat-value.highlight {
  color: var(--color-accent, #58a6ff);
}

.stat-value.success {
  color: #3fb950;
}

.modules-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(300px, 1fr));
  gap: 18px;
  margin-bottom: 20px;
}

.module-card {
  display: flex;
  flex-direction: column;
  justify-content: space-between;
  padding: 20px;
  cursor: pointer;
  transition:
    transform 0.15s ease,
    border-color 0.15s ease,
    box-shadow 0.15s ease;
  background: var(--color-surface, #161b22);
  border: 1px solid var(--color-border, #30363d);
  border-radius: 6px;
}

.module-card:hover {
  transform: translateY(-2px);
  border-color: var(--color-accent, #58a6ff);
  box-shadow: 0 4px 12px rgb(0 0 0 / 25%);
}

.card-top {
  display: flex;
  align-items: center;
  gap: 14px;
  margin-bottom: 12px;
}

.module-icon {
  font-size: 28px;
  line-height: 1;
  width: 44px;
  height: 44px;
  display: flex;
  align-items: center;
  justify-content: center;
  background: var(--color-surface-raised, #21262d);
  border-radius: 8px;
  border: 1px solid var(--color-border-subtle, #30363d);
}

.module-headings {
  display: flex;
  flex-direction: column;
}

.module-title {
  margin: 0;
  font-size: 16px;
  font-weight: 600;
  color: var(--color-text-primary, #f0f6fc);
}

.module-subtitle {
  font-size: 11px;
  color: var(--color-text-secondary, #8b949e);
  letter-spacing: 0.2px;
}

.module-desc {
  margin: 0 0 16px;
  font-size: 13px;
  line-height: 1.5;
  color: var(--color-text-secondary, #8b949e);
  flex-grow: 1;
}

.tag-row {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  margin-bottom: 16px;
}

.chip {
  padding: 2px 8px;
  font-size: 11px;
  font-family: var(--dps-font-mono, monospace);
  color: var(--color-text-secondary, #8b949e);
  background: var(--color-surface-raised, #21262d);
  border-radius: 12px;
  border: 1px solid var(--color-border-subtle, #30363d);
}

.card-actions {
  display: flex;
  justify-content: flex-end;
  border-top: 1px solid var(--color-border-subtle, #21262d);
  padding-top: 12px;
}

.info-footer {
  padding: 16px 20px;
  background: var(--color-surface-raised, #1c2128);
  border: 1px solid var(--color-border-subtle, #30363d);
}

.info-footer h3 {
  margin: 0 0 6px;
  font-size: 13px;
  font-weight: 600;
  color: var(--color-text-primary, #f0f6fc);
}

.arch-note {
  margin: 0;
  font-size: 12px;
  line-height: 1.5;
  color: var(--color-text-secondary, #8b949e);
}

.arch-note code {
  color: var(--color-accent, #58a6ff);
  font-family: var(--dps-font-mono, monospace);
}
</style>
