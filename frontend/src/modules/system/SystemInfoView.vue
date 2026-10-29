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
  // 若包含标准 TimeSpan 格式类似 "03:14:22.1234567" 或 "2.04:12:30"
  if (uptimeStr.includes('.')) {
    const parts = uptimeStr.split('.')
    if (parts.length >= 2 && !uptimeStr.startsWith('00:')) {
      return uptimeStr.split('.')[0] ?? uptimeStr
    }
  }
  return uptimeStr.substring(0, 8)
}

// 5 大核心边缘指标计算
const operatingModeText = computed(() => {
  const mode = observability.value?.operatingMode ?? runtime.snapshot?.operatingMode ?? 'Automatic'
  switch (mode) {
    case 'Automatic':
      return '自动生产模式'
    case 'Manual':
      return '手动调试模式'
    default:
      return '未知模式'
  }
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
      return '未知状态'
  }
})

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
  modules: SystemModuleDef[]
}

const domainGroups = computed<SystemDomainGroup[]>(() => [
  {
    domainId: 'security',
    domainTitle: '安全准入与身份矩阵',
    domainDesc: '操作员认证、RBAC 最小权限、不可篡改审计与排他性安全租约',
    modules: [
      {
        id: 'users',
        title: '用户管理',
        subtitle: 'User Management',
        icon: '👤',
        description: '现场操作员、班组长与工程师账号生命周期，密码锁定策略与状态维护。',
        route: '/system/users',
        metaTags: ['身份认证', 'RBAC 控制', `当前: ${session.user?.displayName || '未登录'}`],
      },
      {
        id: 'permissions',
        title: '角色与权限',
        subtitle: 'Roles & Permissions',
        icon: '🛡️',
        description: '系统内建 Operator、Engineer、Admin 角色权限矩阵与安全边界策略。',
        route: '/system/permissions',
        metaTags: ['权限矩阵', '最小特权', '越权防范'],
      },
      {
        id: 'audit',
        title: '命令审计流水',
        subtitle: 'Command Audit Trail',
        icon: '📜',
        description: '所有产生物理副作用或参数修改的 Command 全生命周期审计与防篡改日志。',
        route: '/audit',
        metaTags: ['全量追溯', '时序对账', '不可篡改'],
      },
      {
        id: 'profile',
        title: '个人凭据与安全',
        subtitle: 'User Profile & Security',
        icon: '🔑',
        description: '当前登录操作员凭据检视、自主修改密码及当前会话存活周期。',
        route: '/profile',
        metaTags: ['安全凭据', '自主改密', '会话隔离'],
      },
    ],
  },
  {
    domainId: 'devices-and-process',
    domainTitle: '设备通信与工艺配置',
    domainDesc: '南向硬件点位映射、通信驱动沙箱探活、系统参数热生效与工艺字典维护',
    modules: [
      {
        id: 'devices',
        title: '逻辑设备台账与诊断',
        subtitle: 'Logical Devices & Ledger',
        icon: '📟',
        description: '南向 PLC、机械手、扫码相机与称重仪整图激活台账，通信连接沙箱探活。',
        route: '/devices',
        metaTags: [`纳管设备: ${String(deviceStats.value.total)} 台`, `良好率: ${deviceStats.value.rate}%`],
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
        description: '单设备互踢保护、会话超时阈值、系统全局运行参数热生效配置。',
        route: '/system/settings',
        metaTags: ['参数热生效', '单设备互踢', '并发防护'],
      },
      {
        id: 'dicts',
        title: '工艺数据字典',
        subtitle: 'Process Data Dictionaries',
        icon: '📚',
        description: '物料规格分类、托盘工艺枚举、工序异常代码与业务常量统一维护。',
        route: '/system/dicts',
        metaTags: ['工艺枚举', '字典快照', '状态编码'],
      },
      {
        id: 'calibration',
        title: '传感器标定与校准',
        subtitle: 'Calibration & Offsets',
        icon: '🎯',
        description: '动态称重传感器零点校准、扫码相机定位偏置与机械手取放点位补偿。',
        route: '/system/calibration',
        metaTags: ['称重零点', '坐标补偿', '精度校准'],
      },
    ],
  },
  {
    domainId: 'storage-and-ops',
    domainTitle: '底座运维与数据资产',
    domainDesc: 'SQLite WAL 存储健康、双库增量快照、版本同态核验与故障自愈流程',
    modules: [
      {
        id: 'backups',
        title: '双库备份与快照',
        subtitle: 'Database Backups & Snapshot',
        icon: '💾',
        description: '主生产库与身份库 WAL 安全备份，离线归档与快照完整性核验。',
        route: '/system/backups',
        metaTags: ['WAL 事务', '双库隔离', '离线归档'],
      },
      {
        id: 'recovery',
        title: '系统故障自愈引导',
        subtitle: 'System Recovery Guide',
        icon: '🩺',
        description: '产线断电续扫、未结案在途纸箱自愈接管与异常挂起流程人工复位。',
        route: '/system/recovery',
        metaTags: ['断电续扫', '防死锁', '自愈引导'],
      },
      {
        id: 'upgrade',
        title: '固件与系统升级',
        subtitle: 'Firmware & System Upgrade',
        icon: '🚀',
        description: '前后端发布同态核验，增量发布包签名验证与受控热更流程。',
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
        <h1 class="page-title">{{ t('system.systemOverviewTitle') }}</h1>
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
        <div class="pill-item">
          <span class="pill-label">服务纪元</span>
          <span class="pill-val mono">Epoch {{ runtime.bootstrap?.serverEpoch ?? '1' }}</span>
        </div>
      </div>

      <!-- 右侧现场受控运维操作区 -->
      <div class="head-actions">
        <!-- 唤起触控键盘按键 -->
        <IndustrialButton
          size="small"
          tone="secondary"
          :loading="isOpeningKeyboard"
          @click="openTouchKeyboard"
        >
          <span class="btn-icon">⌨️</span> 屏幕键盘
        </IndustrialButton>

        <!-- 安全退出全屏 Kiosk 按键 -->
        <IndustrialButton size="small" tone="secondary" :loading="isExitingKiosk" @click="performExit">
          <span class="btn-icon">⎋</span> 退出全屏
        </IndustrialButton>

        <!-- 刷新诊断状态按键 -->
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
      <article class="card kpi-card">
        <div class="kpi-head">
          <span class="kpi-title">运行模式与安全门禁</span>
          <StatusTag
            :tone="runtime.bootstrap?.operationalReady ? 'success' : 'warning'"
            :label="runtime.bootstrap?.operationalReady ? '生产就绪' : '生产受限'"
          />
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
              :class="runtime.snapshot?.operationalDisabledReasons?.length ? 'danger' : 'success'"
            >
              {{
                runtime.snapshot?.operationalDisabledReasons?.length
                  ? runtime.snapshot.operationalDisabledReasons[0]
                  : '无现场待确认阻断'
              }}
            </span>
          </div>
        </div>
      </article>

      <!-- KPI 2: 嵌入式双库存储健康 -->
      <article class="card kpi-card">
        <div class="kpi-head">
          <span class="kpi-title">嵌入式双库存储 (SQLite WAL)</span>
          <StatusTag
            :tone="observability?.dpsDatabase?.writable ? 'success' : 'warning'"
            :label="observability?.dpsDatabase?.writable ? 'WAL 读写就绪' : '检查中'"
          />
        </div>
        <div class="kpi-body">
          <div class="kpi-primary-val mono">
            {{ observability?.dpsDatabase?.writable ? '双库正常' : '存储受限' }}
          </div>
          <div class="kpi-sub-row">
            <span class="sub-label">主生产库 (dps.db)</span>
            <span class="sub-val mono">
              {{
                observability?.dpsDatabase?.schemaVersion
                  ? `v${observability.dpsDatabase.schemaVersion}`
                  : 'Schema 正常'
              }}
              ·
              {{ observability?.dpsDatabase?.writable ? '可写' : '只读' }}
            </span>
          </div>
          <div class="kpi-sub-row">
            <span class="sub-label">身份认证 (identity.db)</span>
            <span class="sub-val mono">
              {{
                observability?.identityDatabase?.schemaVersion
                  ? `v${observability.identityDatabase.schemaVersion}`
                  : 'Schema 正常'
              }}
              ·
              {{ observability?.identityDatabase?.writable ? '可写' : '只读' }}
            </span>
          </div>
        </div>
      </article>

      <!-- KPI 3: 宿主服务与进程资源负载 -->
      <article class="card kpi-card">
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
      <article class="card kpi-card">
        <div class="kpi-head">
          <span class="kpi-title">实时通道与投递流 (SignalR)</span>
          <StatusTag
            :tone="runtime.clientState === 'Live' ? 'success' : 'danger'"
            :label="runtime.clientState === 'Live' ? '实时在线' : '重连中'"
          />
        </div>
        <div class="kpi-body">
          <div class="kpi-primary-val mono">
            {{ runtime.clientState === 'Live' ? '心跳正常' : '通道异常' }}
          </div>
          <div class="kpi-sub-row">
            <span class="sub-label">投递准备状态</span>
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
      <article class="card kpi-card">
        <div class="kpi-head">
          <span class="kpi-title">南向设备整图通信</span>
          <StatusTag
            :tone="deviceStats.faulty === 0 ? 'success' : 'danger'"
            :label="deviceStats.faulty === 0 ? '整图正常' : `${deviceStats.faulty} 台故障`"
          />
        </div>
        <div class="kpi-body">
          <div class="kpi-primary-val mono">{{ deviceStats.rate }}<span class="val-unit">%</span></div>
          <div class="kpi-sub-row">
            <span class="sub-label">已纳管设备台数</span>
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
      <section v-for="domain in domainGroups" :key="domain.domainId" class="domain-section">
        <header class="domain-head">
          <div class="domain-title-wrap">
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
}

.head-info {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.page-title {
  margin: 0;
  font-size: 18px;
  font-weight: 700;
  color: var(--dps-text);
  font-family: var(--dps-font-display, sans-serif);
}

.page-subtitle {
  margin: 0;
  font-size: 12px;
  color: var(--dps-muted);
}

/* 发布同态胶囊条 */
.release-homomorphism-strip {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 4px 10px;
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
  padding: 12px 14px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 6px;
  display: flex;
  flex-direction: column;
  gap: 8px;
  min-width: 0;
}

.kpi-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
}

.kpi-title {
  font-size: 11px;
  font-weight: 700;
  color: var(--dps-muted);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.uptime-badge {
  font-size: 10px;
  color: var(--dps-muted);
  padding: 1px 4px;
  background: var(--dps-surface-3);
  border-radius: 3px;
}

.kpi-body {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.kpi-primary-val {
  font-size: 20px;
  font-weight: 800;
  color: var(--dps-text);
  line-height: 1.1;
  display: flex;
  align-items: baseline;
  gap: 4px;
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
  font-size: 11px;
  color: var(--dps-muted);
  white-space: nowrap;
}

.sub-val {
  font-weight: 600;
  color: var(--dps-text);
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
  gap: 16px;
}

.domain-section {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.domain-head {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  border-bottom: 1px solid var(--dps-border);
  padding-bottom: 4px;
}

.domain-title-wrap {
  display: flex;
  align-items: baseline;
  gap: 10px;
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
  grid-template-columns: repeat(auto-fill, minmax(280px, 1fr));
  gap: 10px;
}

.module-card {
  padding: 14px;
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
}

.module-card:hover {
  transform: translateY(-2px);
  border-color: var(--dps-primary, #b8860b);
  box-shadow: 0 4px 10px rgb(0 0 0 / 6%);
}

.module-card__top {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-bottom: 8px;
}

.module-icon-box {
  width: 36px;
  height: 36px;
  border-radius: 6px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  display: flex;
  align-items: center;
  justify-content: center;
  font-size: 20px;
  flex-shrink: 0;
}

.module-heading-box {
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.module-title {
  margin: 0;
  font-size: 14px;
  font-weight: 700;
  color: var(--dps-text);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.module-subtitle {
  font-size: 10px;
  color: var(--dps-muted);
}

.module-desc-text {
  margin: 0 0 10px;
  font-size: 11px;
  line-height: 1.45;
  color: var(--dps-muted);
  flex: 1;
}

.module-meta-row {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
  margin-bottom: 8px;
}

.meta-chip {
  padding: 1px 6px;
  font-size: 10px;
  font-family: var(--dps-font-mono, monospace);
  color: var(--dps-muted);
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.module-card__footer {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  border-top: 1px dashed var(--dps-border);
  padding-top: 6px;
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
  padding: 12px 16px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 6px;
}

.guard-title {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  font-weight: 700;
  color: var(--dps-text);
  margin-bottom: 4px;
}

.guard-text {
  margin: 0;
  font-size: 11px;
  line-height: 1.5;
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
