<script setup lang="ts">
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { contractVersion, hmiReleaseId } from '@/build/release'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'

const props = defineProps<{ page: string }>()
const router = useRouter()
const runtime = useRuntimeStore()
const session = useSessionStore()

const titles: Record<string, string> = {
  profile: '个人中心',
  users: '用户管理',
  roles: '角色管理',
  permissions: '权限管理',
  settings: '系统设置',
  capabilities: '设备能力',
  calibration: '标定',
  backups: '备份与恢复',
  upgrade: '系统升级',
  recovery: 'Recovery',
  'system-info': '系统管理概览',
}

const title = computed(() => titles[props.page] ?? props.page)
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

const systemModules: SystemModuleCard[] = [
  {
    id: 'users',
    title: '用户管理',
    subtitle: 'User Management',
    icon: '👤',
    description: '企业级操作员与管理员多层级账号生命周期管理，支持角色授权、首登强制改密及账号禁用。',
    route: '/system/users',
    tags: ['身份认证', 'RBAC', '安全审计'],
  },
  {
    id: 'permissions',
    title: '角色与权限',
    subtitle: 'Roles & Permissions',
    icon: '🛡️',
    description: '工业现场操作权限矩阵配置，细粒度隔离生产只读、设备控制、参数写保护及故障处置权限。',
    route: '/system/permissions',
    tags: ['权限矩阵', '角色维护', '最小权限'],
  },
  {
    id: 'settings',
    title: '系统参数配置',
    subtitle: 'System & Deployment Settings',
    icon: '⚙️',
    description: '集中管理静态部署参数只读投影与运行时动态参数，支持乐观并发版本控制与单设备登录联动。',
    route: '/system/settings',
    tags: ['参数热生效', '单设备互踢', '并发防护'],
  },
  {
    id: 'audit',
    title: '操作与审计日志',
    subtitle: 'Command Audit Trail',
    icon: '📜',
    description: '记录所有 Command 合约的调用人、时间戳、执行载荷与执行结果，确保工业操作全局可追溯。',
    route: '/audit',
    tags: ['全量审计', '时序对账', '不可篡改'],
  },
  {
    id: 'capabilities',
    title: '设备能力画像',
    subtitle: 'Device Capabilities',
    icon: '⚡',
    description: '查看与维护现场硬件设备的能力规范定义、I/O 点位配置及运行时通信连接状态。',
    route: '/system/capabilities',
    tags: ['PLC/硬件', '能力注册', '通信监测'],
  },
  {
    id: 'profile',
    title: '个人安全中心',
    subtitle: 'User Profile & Security',
    icon: '🔑',
    description: '查看当前操作员活跃会话与登录安全状态，支持自主修改登录密码与界面个性化首选项。',
    route: '/profile',
    tags: ['安全凭据', '自主改密', '会话信息'],
  },
]

function navigateTo(route: string): void {
  void router.push(route)
}
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>{{ title }}</h1>
        <p>基于企业级管理规范与工业高可靠架构的系统管理中枢</p>
      </div>
      <StatusTag
        :tone="runtime.bootstrap?.serviceReady ? 'success' : 'warning'"
        :label="runtime.bootstrap?.serviceReady ? 'Runtime 在线' : '服务未就绪'"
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
          <span class="stat-label">HMI 版本</span>
          <span class="stat-value mono">{{ hmiReleaseId }}</span>
        </div>
        <div class="banner-stat">
          <span class="stat-label">Server 版本</span>
          <span class="stat-value mono">{{ runtime.bootstrap?.serverReleaseId ?? '连接中…' }}</span>
        </div>
        <div class="banner-stat">
          <span class="stat-label">API 契约版本</span>
          <span class="stat-value mono">{{ runtime.bootstrap?.apiContractVersion ?? contractVersion }}</span>
        </div>
        <div class="banner-stat">
          <span class="stat-label">操作员会话</span>
          <span class="stat-value highlight">{{ session.user?.displayName ?? '未登录' }}</span>
        </div>
        <div class="banner-stat">
          <span class="stat-label">安全控制</span>
          <span class="stat-value success">Command 强契约</span>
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
              进入管理 →
            </IndustrialButton>
          </div>
        </article>
      </section>

      <!-- 底部工业架构规范说明 -->
      <section class="card info-footer">
        <h3>工业系统架构设计准则</h3>
        <p class="arch-note">
          DPS 系统模块借鉴 <code>Admin.NET</code> 通用权限架构理念，结合工业现场严苛的高可靠要求实现：
          生产事实由 Server 强持有，写入必须经过 Single Writer 事务保护与 Command 审计，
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
  grid-template-columns: repeat(auto-fill, minmax(320px, 1fr));
  gap: 18px;
  margin-bottom: 20px;
}

.module-card {
  display: flex;
  flex-direction: column;
  justify-content: space-between;
  padding: 20px;
  cursor: pointer;
  transition: transform 0.15s ease, border-color 0.15s ease, box-shadow 0.15s ease;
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
  font-size: 13px;
  color: var(--color-text-secondary, #8b949e);
  line-height: 1.5;
  margin: 0 0 14px;
  flex-grow: 1;
}

.tag-row {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  margin-bottom: 16px;
}

.chip {
  font-size: 11px;
  padding: 2px 8px;
  background: var(--color-surface-raised, #21262d);
  border: 1px solid var(--color-border-subtle, #30363d);
  border-radius: 12px;
  color: var(--color-text-secondary, #8b949e);
}

.card-actions {
  display: flex;
  justify-content: flex-end;
  border-top: 1px solid var(--color-border-subtle, #21262d);
  padding-top: 12px;
}

.info-footer {
  padding: 16px 20px;
  border-left: 3px solid var(--color-accent, #58a6ff);
}

.info-footer h3 {
  margin: 0 0 6px;
  font-size: 14px;
  font-weight: 600;
}

.arch-note {
  margin: 0;
  font-size: 12px;
  color: var(--color-text-secondary, #8b949e);
  line-height: 1.6;
}

.arch-note code {
  color: var(--color-accent, #58a6ff);
}
</style>
