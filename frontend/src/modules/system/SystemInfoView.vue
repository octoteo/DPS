<script setup lang="ts">
/**
 * @file SystemInfoView.vue
 * @description DPS 工业边缘一体机全局运行态势与系统管理驾驶舱 (System Management & Edge Observability Cockpit)。
 * 面向系统管理员、电气工程师与现场运维人员，提供底座运行可观测性、嵌入式双库健康、
 * 设备整图通信率、一体机现场受控运维操作（软键盘唤起、退出全屏Kiosk）与系统二级功能模块编排。
 */

import { computed, inject, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { contractVersion, displayReleaseVersion } from '@/build/release'
import { appServicesKey } from '@/app/service-key'
import { useSafeI18n } from '@/i18n'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { useKioskKeyboard } from '@/app/use-kiosk-keyboard'
import { useKioskExit } from '@/app/use-kiosk-exit'
import type { RuntimeObservability } from '@/contracts/observability'
import type { AppServices } from '@/app/services'

const router = useRouter()
const runtime = useRuntimeStore()
const session = useSessionStore()
const services = inject<AppServices | null>(appServicesKey, null)
const { t } = useSafeI18n()

// 一体机现场原生能力 Hook
const { isOpening: isOpeningKeyboard, keyboardError, openTouchKeyboard } = useKioskKeyboard()
const { isExiting: isExitingKiosk, exitError, performExit } = useKioskExit()

// 状态定义
const observability = ref<RuntimeObservability | null>(null)
const isLoadingObservability = ref(false)
const observabilityError = ref<string | null>(null)

/**
 * 刷新工业边缘运行时可观测性状态 (RuntimeObservability)。
 */
async function refreshObservability(): Promise<void> {
  if (!services?.query) return
  isLoadingObservability.value = true
  observabilityError.value = null
  try {
    const data = await services.query.runtimeObservability()
    observability.value = data
  } catch (err) {
    observabilityError.value = err instanceof Error ? err.message : '获取运行时可观测性数据失败'
  } finally {
    isLoadingObservability.value = false
  }
}

// 格式化辅助函数
function formatBytes(bytes?: number): string {
  if (bytes === undefined || isNaN(bytes)) return '—'
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`
}

function formatUptime(uptimeStr?: string): string {
  if (!uptimeStr) return '—'
  if (uptimeStr.includes('.')) {
    const parts = uptimeStr.split('.')
    if (parts.length >= 2 && !uptimeStr.startsWith('00:')) {
      return uptimeStr.split('.')[0] ?? uptimeStr
    }
  }
  return uptimeStr.substring(0, 8)
}

/**
 * 规范格式化 Schema 版本，避免暴露过长的技术迁移文件名
 */
function formatSchemaVersion(version?: string): string {
  if (!version) return '就绪'
  if (version.length > 10) return '已迁移'
  return `v${version}`
}

// 5 大核心边缘指标计算
const operatingModeText = computed(() => {
  const mode =
    observability.value?.operatingMode ?? runtime.snapshot?.operatingMode
  if (mode === 'Automatic') return '自动生产'
  if (mode === 'Manual') return '手动调试'
  if (runtime.snapshot?.operationalDisabledReasons.length || !runtime.bootstrap?.operationalReady) {
    return '现场维护'
  }
  return '就绪模式'
})

const runtimeStateText = computed(() => {
  const st = observability.value?.runtimeState ?? runtime.snapshot?.runtimeState ?? 'Ready'
  switch (st) {
    case 'Ready':
      return '运行就绪'
    case 'Initializing':
      return '初始化中'
    case 'Paused':
      return '暂停挂起'
    case 'Recovery':
      return '自愈恢复中'
    case 'Maintenance':
      return '现场维护'
    case 'Faulted':
      return '故障停机'
    case 'Stopping':
      return '停止中'
    default:
      return '就绪'
  }
})

// 格式化现场阻断原因（避免超长英文穿透卡片）
const disabledReasonFormatted = computed(() => {
  const reasons = runtime.snapshot?.operationalDisabledReasons ?? observability.value?.disabledReasons ?? []
  if (!reasons.length) return { text: '无现场阻断', isDanger: false, raw: '全线无阻断' }

  const first = reasons[0] ?? ''
  if (first.includes('TODO_SITE_CONFIRMATION')) {
    const count = reasons.filter((r) => r.includes('TODO_SITE_CONFIRMATION')).length
    return {
      text: count > 1 ? `待现场确认 (${String(count)}项)` : '待现场确认 (未签署)',
      isDanger: true,
      raw: reasons.join('\n'),
    }
  }
  return {
    text: first.length > 16 ? `${first.slice(0, 14)}…` : first,
    isDanger: true,
    raw: reasons.join('\n'),
  }
})

// 简短 Epoch 显示
const shortEpoch = computed(() => {
  const epoch = runtime.bootstrap?.serverEpoch ?? '1'
  if (epoch.length > 12) {
    return `${epoch.slice(0, 8)}…`
  }
  return epoch
})

const fullEpoch = computed(() => runtime.bootstrap?.serverEpoch ?? '1')

const deviceStats = computed(() => {
  const devices = runtime.snapshot?.devices ?? []
  const total = devices.length
  if (total === 0) {
    return { total: 0, online: 0, faulty: 0, rate: '100.0' }
  }
  const faulty = devices.filter((d) => d.runtimeState === 'Faulted' || d.quality === 'Bad').length
  const online = total - faulty
  const rate = ((online / total) * 100).toFixed(1)
  return { total, online, faulty, rate }
})

// 系统功能模块分类结构
interface SystemModuleDef {
  id: string
  title: string
  subtitle: string
  icon: string
  description: string
  route: string
  metaTags: string[]
}

interface SystemDomainGroup {
  domainId: string
  domainTitle: string
  domainDesc: string
  accentClass: string
  modules: SystemModuleDef[]
}

const domainGroups = computed<SystemDomainGroup[]>(() => [
  {
    domainId: 'security',
    domainTitle: '安全准入与身份矩阵',
    domainDesc: '操作员认证、RBAC 最小特权、命令审计与安全租约',
    accentClass: 'accent-security',
    modules: [
      {
        id: 'users',
        title: '用户管理',
        subtitle: 'User Management',
        icon: '👤',
        description: '现场操作员、班组长与工程师账号全生命周期维护与密码策略。',
        route: '/system/users',
        metaTags: ['身份认证', 'RBAC 控制', `当前: ${session.user?.displayName || '未登录'}`],
      },
      {
        id: 'permissions',
        title: '角色与权限',
        subtitle: 'Roles & Permissions',
        icon: '🛡️',
        description: '系统内建 Operator、Engineer、Admin 角色权限矩阵与安全边界。',
        route: '/system/permissions',
        metaTags: ['权限矩阵', '最小特权', '越权防范'],
      },
      {
        id: 'audit',
        title: '命令审计流水',
        subtitle: 'Command Audit Trail',
        icon: '📜',
        description: '所有产生物理副作用或参数修改的 Command 审计与时序对账。',
        route: '/audit',
        metaTags: ['全量追溯', '时序对账', '不可篡改'],
      },
      {
        id: 'profile',
        title: '个人凭据与安全',
        subtitle: 'User Profile & Security',
        icon: '🔑',
        description: '当前操作员安全凭据检视、自主修改密码及会话存活周期。',
        route: '/profile',
        metaTags: ['安全凭据', '自主改密', '会话隔离'],
      },
    ],
  },
  {
    domainId: 'devices-and-process',
    domainTitle: '设备通信与工艺配置',
    domainDesc: '南向硬件点位映射、驱动沙箱探活、参数热生效与工艺字典',
    accentClass: 'accent-devices',
    modules: [
      {
        id: 'devices',
        title: '逻辑设备台账与诊断',
        subtitle: 'Logical Devices & Ledger',
        icon: '📟',
        description: '南向 PLC、机械手、相机与称重仪整图激活台账与沙箱探活。',
        route: '/devices',
        metaTags: [`设备: ${String(deviceStats.value.total)}台`, `良好率: ${deviceStats.value.rate}%`],
      },
      {
        id: 'capabilities',
        title: '南向设备能力注册',
        subtitle: 'Device Capabilities',
        icon: '⚡',
        description: '硬件设备底层通信点位、能力注册契约与驱动参数定义。',
        route: '/system/capabilities',
        metaTags: ['驱动注册', '点位映射', '硬件抽象'],
      },
      {
        id: 'settings',
        title: '系统与部署配置',
        subtitle: 'System & Deployment Settings',
        icon: '⚙️',
        description: '单设备互踢保护、会话超时阈值、运行参数热生效配置。',
        route: '/system/settings',
        metaTags: ['参数热生效', '单设备互踢', '并发防护'],
      },
      {
        id: 'dicts',
        title: '工艺数据字典',
        subtitle: 'Process Data Dictionaries',
        icon: '📚',
        description: '物料规格分类、托盘工艺枚举、工序异常代码与业务常量。',
        route: '/system/dicts',
        metaTags: ['工艺枚举', '字典快照', '状态编码'],
      },
      {
        id: 'calibration',
        title: '传感器标定与校准',
        subtitle: 'Calibration & Offsets',
        icon: '🎯',
        description: '动态称重传感器零点校准、扫码相机定位与机械手取放补偿。',
        route: '/system/calibration',
        metaTags: ['称重零点', '坐标补偿', '精度校准'],
      },
    ],
  },
  {
    domainId: 'storage-and-ops',
    domainTitle: '底座运维与数据资产',
    domainDesc: 'SQLite WAL 存储健康、双库增量快照、发布同态核验与自愈',
    accentClass: 'accent-ops',
    modules: [
      {
        id: 'backups',
        title: '双库备份与快照',
        subtitle: 'Database Backups & Snapshot',
        icon: '💾',
        description: '主生产库与身份库 WAL 安全备份，离线归档与快照完整性。',
        route: '/system/backups',
        metaTags: ['WAL 事务', '双库隔离', '离线归档'],
      },
      {
        id: 'recovery',
        title: '系统故障自愈引导',
        subtitle: 'System Recovery Guide',
        icon: '🩺',
        description: '产线断电续扫、未结案在途纸箱自愈接管与异常挂起复位。',
        route: '/system/recovery',
        metaTags: ['断电续扫', '防死锁', '自愈引导'],
      },
      {
        id: 'upgrade',
        title: '固件与系统升级',
        subtitle: 'Firmware & System Upgrade',
        icon: '🚀',
        description: '前后端发布同态核验，增量发布包签名验证与受控热更。',
        route: '/system/upgrade',
        metaTags: ['发布同态', '签名校验', '无感升级'],
      },
    ],
  },
])

function navigateTo(route: string): void {
  void router.push(route)
}

onMounted(() => {
  void refreshObservability()
})
</script>

<template>
  <div class="system-info-view">
    <!-- 1. 顶部控制轨与发布同态标头 -->
    <header class="page-head system-head">
      <div class="head-info">
        <div class="title-row">
          <h1 class="page-title">{{ t('system.systemOverviewTitle') }}</h1>
          <StatusTag
            :tone="runtime.bootstrap?.operationalReady ? 'success' : 'warning'"
            :label="runtime.bootstrap?.operationalReady ? '生产就绪' : '生产受限'"
          />
        </div>
        <p class="page-subtitle">工业工控一体机全局运行态势、嵌入式存储健康与系统管理驾驶舱</p>
      </div>

      <!-- 中部发布同态标识胶囊 -->
      <div class="release-homomorphism-strip" aria-label="发布同态标识">
        <div class="pill-item">
          <span class="pill-label">系统版本</span>
          <span class="pill-val mono">{{ displayReleaseVersion }}</span>
        </div>
        <div class="pill-item">
          <span class="pill-label">接口契约</span>
          <span class="pill-val mono">{{ runtime.bootstrap?.apiContractVersion ?? contractVersion }}</span>
        </div>
        <div class="pill-item">
          <span class="pill-label">实时通道</span>
          <span class="pill-val mono">{{ runtime.bootstrap?.realtimeContractVersion ?? 'v1.0' }}</span>
        </div>
        <div class="pill-item" :title="`完整服务纪元: ${fullEpoch}`">
          <span class="pill-label">服务纪元</span>
          <span class="pill-val mono">Epoch {{ shortEpoch }}</span>
        </div>
      </div>

      <!-- 右侧现场受控运维操作区 -->
      <div class="head-actions">
        <IndustrialButton
          size="small"
          tone="secondary"
          :loading="isOpeningKeyboard"
          @click="openTouchKeyboard"
        >
          <span class="btn-icon">⌨️</span> 屏幕键盘
        </IndustrialButton>

        <IndustrialButton size="small" tone="secondary" :loading="isExitingKiosk" @click="performExit">
          <span class="btn-icon">⎋</span> 退出全屏
        </IndustrialButton>

        <IndustrialButton
          size="small"
          tone="primary"
          :loading="isLoadingObservability"
          @click="refreshObservability"
        >
          <span class="btn-icon">🔄</span> 刷新诊断
        </IndustrialButton>
      </div>
    </header>

    <!-- 异常状态提示横幅 -->
    <div v-if="keyboardError || exitError || observabilityError" class="kiosk-alert-bar">
      <span class="alert-icon">⚠️</span>
      <span class="alert-msg">
        {{ keyboardError || exitError || observabilityError }}
      </span>
    </div>

    <!-- 2. 一体机核心健康与资源指标网格 (Edge Observability KPIs) -->
    <section class="observability-kpi-grid" aria-label="边缘一体机运行指标">
      <!-- KPI 1: 运行模式与门禁 -->
      <article class="card kpi-card kpi-mode">
        <div class="kpi-head">
          <span class="kpi-title">运行模式与安全门禁</span>
          <span
            class="status-indicator"
            :class="runtime.bootstrap?.operationalReady ? 'online' : 'warn'"
          ></span>
        </div>
        <div class="kpi-body">
          <div class="kpi-primary-val">{{ operatingModeText }}</div>
          <div class="kpi-sub-row">
            <span class="sub-label">底座状态</span>
            <span class="sub-val mono">{{ runtimeStateText }}</span>
          </div>
          <div class="kpi-sub-row">
            <span class="sub-label">现场阻断</span>
            <span
              class="sub-val"
              :class="disabledReasonFormatted.isDanger ? 'danger' : 'success'"
              :title="disabledReasonFormatted.raw"
            >
              {{ disabledReasonFormatted.text }}
            </span>
          </div>
        </div>
      </article>

      <!-- KPI 2: 嵌入式双库存储健康 -->
      <article class="card kpi-card kpi-storage">
        <div class="kpi-head">
          <span class="kpi-title">嵌入式双库存储 (SQLite WAL)</span>
          <span
            class="status-indicator"
            :class="observability?.dpsDatabase?.writable ? 'online' : 'warn'"
          ></span>
        </div>
        <div class="kpi-body">
          <div class="kpi-primary-val mono">
            {{ observability?.dpsDatabase?.writable ? '双库正常' : '存储受限' }}
          </div>
          <div class="kpi-sub-row">
            <span class="sub-label">主生产库 (dps.db)</span>
            <span
              class="sub-val mono"
              :title="`Schema 版本: ${observability?.dpsDatabase?.schemaVersion || '正常'}`"
            >
              {{ formatSchemaVersion(observability?.dpsDatabase?.schemaVersion) }} ·
              {{ observability?.dpsDatabase?.writable ? '可写' : '只读' }}
            </span>
          </div>
          <div class="kpi-sub-row">
            <span class="sub-label">身份认证 (identity.db)</span>
            <span
              class="sub-val mono"
              :title="`Schema 版本: ${observability?.identityDatabase?.schemaVersion || '正常'}`"
            >
              {{ formatSchemaVersion(observability?.identityDatabase?.schemaVersion) }} ·
              {{ observability?.identityDatabase?.writable ? '可写' : '只读' }}
            </span>
          </div>
        </div>
      </article>

      <!-- KPI 3: 宿主服务与进程资源负载 -->
      <article class="card kpi-card kpi-resource">
        <div class="kpi-head">
          <span class="kpi-title">宿主进程与资源负载</span>
          <span class="uptime-badge mono"> 运行 {{ formatUptime(observability?.process?.uptime) }} </span>
        </div>
        <div class="kpi-body">
          <div class="kpi-primary-val mono">
            {{ formatBytes(observability?.process?.workingSetBytes) }}
            <span class="val-unit">工作集</span>
          </div>
          <div class="kpi-sub-row">
            <span class="sub-label">托管堆内存</span>
            <span class="sub-val mono">{{ formatBytes(observability?.process?.managedHeapBytes) }}</span>
          </div>
          <div class="kpi-sub-row">
            <span class="sub-label">活动系统线程</span>
            <span class="sub-val mono">{{ observability?.process?.threadCount ?? '—' }} 线程</span>
          </div>
        </div>
      </article>

      <!-- KPI 4: 实时流与通道心跳 -->
      <article class="card kpi-card kpi-realtime">
        <div class="kpi-head">
          <span class="kpi-title">实时通道与投递流 (SignalR)</span>
          <span class="status-indicator" :class="runtime.clientState === 'Live' ? 'online' : 'danger'"></span>
        </div>
        <div class="kpi-body">
          <div class="kpi-primary-val mono">
            {{ runtime.clientState === 'Live' ? '心跳正常' : '通道重连' }}
          </div>
          <div class="kpi-sub-row">
            <span class="sub-label">投递队列状态</span>
            <span class="sub-val mono">{{
              observability?.realtimeDelivery?.ready ? '已就绪' : '监听就绪'
            }}</span>
          </div>
          <div class="kpi-sub-row">
            <span class="sub-label">连续投递失败</span>
            <span
              class="sub-val mono"
              :class="observability?.realtimeDelivery?.consecutiveFailures ? 'danger' : 'success'"
            >
              {{ String(observability?.realtimeDelivery?.consecutiveFailures ?? 0) }} 次
            </span>
          </div>
        </div>
      </article>

      <!-- KPI 5: 南向逻辑设备整图通信 -->
      <article class="card kpi-card kpi-devices">
        <div class="kpi-head">
          <span class="kpi-title">南向设备整图通信</span>
          <span class="status-indicator" :class="deviceStats.faulty === 0 ? 'online' : 'danger'"></span>
        </div>
        <div class="kpi-body">
          <div class="kpi-primary-val mono">{{ deviceStats.rate }}<span class="val-unit">%</span></div>
          <div class="kpi-sub-row">
            <span class="sub-label">已纳管设备</span>
            <span class="sub-val mono">{{ deviceStats.total }} 台 (在线 {{ deviceStats.online }})</span>
          </div>
          <div class="kpi-sub-row">
            <span class="sub-label">通信故障台数</span>
            <span class="sub-val mono" :class="deviceStats.faulty > 0 ? 'danger' : 'success'">
              {{ deviceStats.faulty }} 台
            </span>
          </div>
        </div>
      </article>
    </section>

    <!-- 3. 系统功能模块矩阵中心 (System Management Hub) -->
    <main class="management-hub" aria-label="系统管理功能中心">
      <section
        v-for="domain in domainGroups"
        :key="domain.domainId"
        class="domain-section"
        :class="domain.accentClass"
      >
        <header class="domain-head">
          <div class="domain-title-wrap">
            <span class="domain-bar"></span>
            <h2 class="domain-title">{{ domain.domainTitle }}</h2>
            <span class="domain-desc">{{ domain.domainDesc }}</span>
          </div>
        </header>

        <div class="module-cards-grid">
          <article
            v-for="mod in domain.modules"
            :key="mod.id"
            class="card module-card"
            @click="navigateTo(mod.route)"
          >
            <div class="module-card__top">
              <div class="module-icon-box">{{ mod.icon }}</div>
              <div class="module-heading-box">
                <h3 class="module-title">{{ mod.title }}</h3>
                <span class="module-subtitle">{{ mod.subtitle }}</span>
              </div>
            </div>

            <p class="module-desc-text">{{ mod.description }}</p>

            <div class="module-meta-row">
              <span v-for="tag in mod.metaTags" :key="tag" class="meta-chip">
                {{ tag }}
              </span>
            </div>

            <div class="module-card__footer">
              <span class="direct-link">进入管理 →</span>
            </div>
          </article>
        </div>
      </section>
    </main>

    <!-- 4. 工业架构底座保障声明 -->
    <footer class="card system-guard-footer">
      <div class="guard-title">
        <span class="guard-icon">🛡️</span>
        <span>DPS 工业边缘架构规范不变量 (Industrial Edge Invariants)</span>
      </div>
      <p class="guard-text">
        生产事实由 Server 强持有，所有物理控制副作用必须经过 Single Writer 事务保证与 Command 全量审计；
        主业务库与身份库独立使用双 SQLite WAL 模式，现场优先采用原生离线通道 (WinRM/DPAPI) 进行运维管理；
        参数与会话热生效联动，杜绝界面单点越权与脏写冲突。
      </p>
    </footer>
  </div>
</template>

<style scoped>
.system-info-view {
  display: flex;
  flex-direction: column;
  gap: 12px;
  width: 100%;
}

/* 顶部标头与工具轨 */
.system-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  flex-wrap: wrap;
  padding: 8px 14px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 6px;
}

.head-info {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.title-row {
  display: flex;
  align-items: center;
  gap: 10px;
}

.page-title {
  margin: 0;
  font-size: 16px;
  font-weight: 700;
  color: var(--dps-text);
  font-family: var(--dps-font-display, sans-serif);
}

.page-subtitle {
  margin: 0;
  font-size: 11px;
  color: var(--dps-muted);
}

/* 发布同态胶囊条 */
.release-homomorphism-strip {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 3px 10px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 6px;
}

.pill-item {
  display: flex;
  align-items: center;
  gap: 5px;
  font-size: 11px;
}

.pill-item + .pill-item::before {
  content: '·';
  color: var(--dps-border-strong);
  margin-right: 3px;
}

.pill-label {
  color: var(--dps-muted);
}

.pill-val {
  font-weight: 600;
  color: var(--dps-text);
}

.mono {
  font-family: var(--dps-font-mono, monospace);
  font-variant-numeric: tabular-nums;
}

.head-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.btn-icon {
  margin-right: 4px;
}

/* 一体机异常警报栏 */
.kiosk-alert-bar {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 8px 14px;
  background: #fef2f2;
  border: 1px solid #f87171;
  border-radius: 4px;
  font-size: 12px;
  color: #b91c1c;
}

/* 5 大边缘指标卡片网格 */
.observability-kpi-grid {
  display: grid;
  grid-template-columns: repeat(5, minmax(0, 1fr));
  gap: 10px;
}

.kpi-card {
  padding: 10px 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 6px;
  display: flex;
  flex-direction: column;
  gap: 6px;
  min-width: 0;
  overflow: hidden; /* 绝对防御：杜绝任何文本溢出穿透到相邻卡片 */
  position: relative;
  box-shadow: 0 1px 3px rgb(0 0 0 / 2%);
}

.kpi-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  min-width: 0;
}

.kpi-title {
  font-size: 11px;
  font-weight: 700;
  color: var(--dps-muted);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  flex: 1;
}

.status-indicator {
  width: 7px;
  height: 7px;
  border-radius: 50%;
  flex-shrink: 0;
}

.status-indicator.online {
  background: var(--dps-success);
  box-shadow: 0 0 4px var(--dps-success);
}

.status-indicator.warn {
  background: var(--dps-warn);
}

.status-indicator.danger {
  background: var(--dps-danger);
}

.uptime-badge {
  font-size: 10px;
  color: var(--dps-muted);
  padding: 1px 4px;
  background: var(--dps-surface-3);
  border-radius: 3px;
  flex-shrink: 0;
}

.kpi-body {
  display: flex;
  flex-direction: column;
  gap: 3px;
  min-width: 0;
}

.kpi-primary-val {
  font-size: 18px;
  font-weight: 800;
  color: var(--dps-text);
  line-height: 1.15;
  display: flex;
  align-items: baseline;
  gap: 4px;
  margin-bottom: 2px;
}

.val-unit {
  font-size: 11px;
  font-weight: 600;
  color: var(--dps-muted);
}

.kpi-sub-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  font-size: 11px;
  color: var(--dps-muted);
  min-width: 0;
}

.sub-label {
  flex-shrink: 0;
  color: var(--dps-muted);
  font-size: 10.5px;
}

.sub-val {
  font-weight: 600;
  color: var(--dps-text);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  min-width: 0;
  text-align: right;
  flex: 1;
}

.sub-val.success {
  color: var(--dps-success);
}

.sub-val.danger {
  color: var(--dps-danger);
}

/* 系统管理功能领域划分 */
.management-hub {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.domain-section {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.domain-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  border-bottom: 1px solid var(--dps-border);
  padding-bottom: 4px;
}

.domain-title-wrap {
  display: flex;
  align-items: center;
  gap: 8px;
}

.domain-bar {
  width: 3px;
  height: 12px;
  border-radius: 2px;
  background: var(--dps-primary);
}

.accent-security .domain-bar {
  background: #d97706;
}

.accent-devices .domain-bar {
  background: #0284c7;
}

.accent-ops .domain-bar {
  background: #16a34a;
}

.domain-title {
  margin: 0;
  font-size: 13px;
  font-weight: 700;
  color: var(--dps-text);
}

.domain-desc {
  font-size: 11px;
  color: var(--dps-muted);
}

.module-cards-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(240px, 1fr));
  gap: 10px;
}

.module-card {
  padding: 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 6px;
  cursor: pointer;
  display: flex;
  flex-direction: column;
  min-width: 0;
  transition:
    transform 0.15s ease,
    border-color 0.15s ease,
    box-shadow 0.15s ease;
  box-shadow: 0 1px 3px rgb(0 0 0 / 2%);
}

.module-card:hover {
  transform: translateY(-2px);
  border-color: var(--dps-primary, #b8860b);
  box-shadow: 0 4px 12px rgb(0 0 0 / 6%);
}

.module-card__top {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 6px;
}

.module-icon-box {
  width: 32px;
  height: 32px;
  border-radius: 6px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  display: flex;
  align-items: center;
  justify-content: center;
  font-size: 18px;
  flex-shrink: 0;
}

.module-heading-box {
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.module-title {
  margin: 0;
  font-size: 13px;
  font-weight: 700;
  color: var(--dps-text);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.module-subtitle {
  font-size: 10px;
  color: var(--dps-muted);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.module-desc-text {
  margin: 0 0 8px;
  font-size: 11px;
  line-height: 1.4;
  color: var(--dps-muted);
  flex: 1;
  display: -webkit-box;
  -webkit-line-clamp: 2;
  -webkit-box-orient: vertical;
  overflow: hidden;
}

.module-meta-row {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
  margin-bottom: 6px;
  min-height: 20px;
}

.meta-chip {
  padding: 1px 5px;
  font-size: 10px;
  font-family: var(--dps-font-mono, monospace);
  color: var(--dps-muted);
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  white-space: nowrap;
}

.module-card__footer {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  border-top: 1px dashed var(--dps-border);
  padding-top: 5px;
}

.direct-link {
  font-size: 11px;
  font-weight: 600;
  color: var(--dps-primary-strong, #b8860b);
}

.module-card:hover .direct-link {
  text-decoration: underline;
}

/* 底部底座保障声明 */
.system-guard-footer {
  padding: 10px 14px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 6px;
}

.guard-title {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 11.5px;
  font-weight: 700;
  color: var(--dps-text);
  margin-bottom: 2px;
}

.guard-text {
  margin: 0;
  font-size: 10.5px;
  line-height: 1.45;
  color: var(--dps-muted);
}

/* 响应式断点适配 */
@media (width <= 1280px) {
  .observability-kpi-grid {
    grid-template-columns: repeat(3, minmax(0, 1fr));
  }
}

@media (width <= 1024px) {
  .observability-kpi-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }

  .release-homomorphism-strip {
    display: none;
  }
}
</style>
