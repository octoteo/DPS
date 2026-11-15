<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import { useServices } from '@/app/use-services'
import { useSubscriptionStore, setSubscriptionQueryClient } from '@/stores/subscription.store'
import type { SubscriptionPointItem, SubscriptionAuditItem } from '@/contracts/subscriptions'

import SubscriptionConfigDialog from './SubscriptionConfigDialog.vue'
import SubscriptionDiffDrawer from './SubscriptionDiffDrawer.vue'
import SubscriptionPointDrawer from './SubscriptionPointDrawer.vue'
import SubscriptionAuditDrawer from './SubscriptionAuditDrawer.vue'
import DiagnosticsExportDialog from './DiagnosticsExportDialog.vue'

const props = defineProps<{
  subscriptionId: string
}>()

const emit = defineEmits<{
  back: []
  'activate-device': [deviceId: string]
  'execute-resync': [subscriptionId: string]
  'execute-rebuild': [payload: { subscriptionId: string; reason?: string | undefined }]
  'execute-discard': [deviceId: string]
  'execute-save-draft': [payload: { deviceId: string; publishIntervalMs: number; samplingIntervalMs: number }]
}>()

const services = useServices()
setSubscriptionQueryClient(services.query)
const store = useSubscriptionStore()

// 页签状态
type DetailTab = 'points' | 'parameters' | 'audits'
const currentTab = ref<DetailTab>('points')

// 点位筛选参数
const pointSearch = ref('')
const pointQuality = ref('')
const pointAbnormalOnly = ref(false)
const pointDeviceFilter = ref('')
const pointPage = ref(1)
const pointPageSize = ref(50)

// 审计分页
const auditPage = ref(1)
const auditPageSize = ref(20)

// 弹窗与抽屉控制
const configDialogOpen = ref(false)
const diffDrawerOpen = ref(false)
const pointDrawerOpen = ref(false)
const selectedPoint = ref<SubscriptionPointItem | null>(null)
const auditDrawerOpen = ref(false)
const selectedAudit = ref<SubscriptionAuditItem | null>(null)
const exportDialogOpen = ref(false)
const rebuildConfirmOpen = ref(false)
const discardConfirmOpen = ref(false)
const selectedDiscardDeviceId = ref('')

const detail = computed(() => store.detail)
const parameters = computed(() => store.parameters)
const pointsPage = computed(() => store.points)
const auditsPage = computed(() => store.audits)

// 状态映射样式
const statusTone = computed(() => {
  const s = detail.value?.status
  switch (s) {
    case 'NormalCollecting':
      return 'success'
    case 'PartialAbnormal':
    case 'Connecting':
    case 'Creating':
      return 'warning'
    case 'Faulted':
      return 'danger'
    case 'Stale':
      return 'warning'
    case 'Unestablished':
    case 'Closed':
    default:
      return 'neutral'
  }
})

onMounted(async () => {
  await loadDetail()
})

watch(
  () => props.subscriptionId,
  async () => {
    await loadDetail()
  },
)

async function loadDetail() {
  if (!props.subscriptionId) return
  await store.loadDetail(props.subscriptionId)
  await loadPoints()
  if (currentTab.value === 'audits') {
    await loadAudits()
  }
}

async function loadPoints() {
  await store.loadPoints(props.subscriptionId, {
    page: pointPage.value,
    pageSize: pointPageSize.value,
    keyword: pointSearch.value,
    quality: pointQuality.value,
    abnormalOnly: pointAbnormalOnly.value,
    deviceId: pointDeviceFilter.value,
  })
}

async function loadAudits() {
  await store.loadAudits(props.subscriptionId, auditPage.value, auditPageSize.value)
}

function handleTabChange(tab: DetailTab) {
  currentTab.value = tab
  if (tab === 'points') void loadPoints()
  if (tab === 'audits') void loadAudits()
}

function openPointDrawer(point: SubscriptionPointItem) {
  selectedPoint.value = point
  pointDrawerOpen.value = true
}

function openAuditDrawer(audit: SubscriptionAuditItem) {
  selectedAudit.value = audit
  auditDrawerOpen.value = true
}

// 按钮操作
async function handleResync() {
  emit('execute-resync', props.subscriptionId)
  await loadDetail()
}

async function handleRebuild(reason?: string) {
  rebuildConfirmOpen.value = false
  emit('execute-rebuild', { subscriptionId: props.subscriptionId, reason })
  await loadDetail()
}

function confirmDiscardDraft(deviceId?: string) {
  const targetId = deviceId || detail.value?.associatedDevices[0]?.deviceId || ''
  selectedDiscardDeviceId.value = targetId
  discardConfirmOpen.value = true
}

async function handleDiscardDraft() {
  discardConfirmOpen.value = false
  if (selectedDiscardDeviceId.value) {
    emit('execute-discard', selectedDiscardDeviceId.value)
    diffDrawerOpen.value = false
    await loadDetail()
  }
}

async function handleSaveConfig(payload: {
  deviceId: string
  publishIntervalMs: number
  samplingIntervalMs: number
}) {
  emit('execute-save-draft', payload)
  configDialogOpen.value = false
  await loadDetail()
}

function handleEditFromDiff() {
  diffDrawerOpen.value = false
  configDialogOpen.value = true
}

function handleForwardActivate() {
  diffDrawerOpen.value = false
  const targetDev = detail.value?.associatedDevices[0]?.deviceId
  if (targetDev) {
    emit('activate-device', targetDev)
  }
}
</script>

<template>
  <div class="subscription-detail-view">
    <!-- 面包屑与顶部导航 -->
    <nav class="breadcrumb-bar">
      <button type="button" class="back-link" @click="emit('back')">← 返回订阅列表</button>
      <span class="sep">/</span>
      <span class="current-label">{{ detail?.subscriptionName || '订阅详情' }}</span>
    </nav>

    <!-- 头部核心概览卡片 -->
    <header class="card summary-header-card">
      <div class="header-left">
        <div class="title-row">
          <h2>{{ detail?.subscriptionName || subscriptionId }}</h2>
          <StatusTag :tone="statusTone" :label="detail?.statusText || '加载中'" />
        </div>
        <div class="endpoint-line">
          <span class="label">终结点地址：</span>
          <code>{{ detail?.endpointUrl }}</code>
        </div>
        <div class="devices-line">
          <span class="label">关联逻辑设备：</span>
          <div class="tags-row">
            <span
              v-for="d in detail?.associatedDevices"
              :key="d.deviceId"
              class="device-badge"
              :class="{ 'device-badge--has-draft': d.hasDraft }"
              :title="d.hasDraft ? '此设备存在未生效草稿' : '运行中'"
            >
              {{ d.deviceName }} ({{ d.deviceId }})
              <small v-if="d.hasDraft" class="draft-indicator">草稿</small>
            </span>
          </div>
        </div>
      </div>

      <div class="header-right-actions">
        <IndustrialButton @click="configDialogOpen = true">配置订阅</IndustrialButton>
        <IndustrialButton
          :disabled="detail?.status === 'Unestablished'"
          :title="
            detail?.status === 'Unestablished' ? '订阅尚未建立，无法重新同步' : '校对现有订阅与点位数据基线'
          "
          @click="handleResync"
        >
          重新同步
        </IndustrialButton>
        <IndustrialButton tone="danger" @click="rebuildConfirmOpen = true"> 重建订阅 </IndustrialButton>
        <IndustrialButton @click="exportDialogOpen = true">导出诊断</IndustrialButton>
      </div>
    </header>

    <!-- 存在待生效草稿时悬挂横幅 -->
    <div v-if="detail?.hasPendingDraft" class="draft-banner">
      <div class="draft-banner-left">
        <StatusTag tone="warning" label="待生效草稿" />
        <span class="banner-text">
          关联设备存在已保存但尚未生效的采集参数或点位配置（{{ detail.pendingDraftSummary }}）。
        </span>
      </div>
      <div class="draft-banner-right">
        <IndustrialButton @click="diffDrawerOpen = true">查看变更</IndustrialButton>
        <IndustrialButton tone="danger" @click="confirmDiscardDraft()">放弃草稿</IndustrialButton>
        <IndustrialButton tone="primary" @click="handleForwardActivate">验证并生效</IndustrialButton>
      </div>
    </div>

    <!-- 工作区三大页签 Tabs -->
    <section class="card detail-workspace-card">
      <nav class="workspace-tabs">
        <button
          type="button"
          class="workspace-tab-btn"
          :class="{ 'workspace-tab-btn--active': currentTab === 'points' }"
          @click="handleTabChange('points')"
        >
          监控点位 ({{ detail?.activePointsCount || 0 }}/{{ detail?.totalPointsCount || 0 }})
        </button>
        <button
          type="button"
          class="workspace-tab-btn"
          :class="{ 'workspace-tab-btn--active': currentTab === 'parameters' }"
          @click="handleTabChange('parameters')"
        >
          采集参数 ({{ parameters.length }})
        </button>
        <button
          type="button"
          class="workspace-tab-btn"
          :class="{ 'workspace-tab-btn--active': currentTab === 'audits' }"
          @click="handleTabChange('audits')"
        >
          操作记录
        </button>
      </nav>

      <!-- 页签 1: 监控点位清单 -->
      <div v-if="currentTab === 'points'" class="tab-pane">
        <!-- 筛选栏 -->
        <div class="filter-bar">
          <input
            v-model="pointSearch"
            type="search"
            class="dps-input search-input"
            placeholder="搜索点位标识或名称…"
            @keyup.enter="loadPoints"
          />
          <select v-model="pointQuality" class="dps-select" @change="loadPoints">
            <option value="">全部数据质量</option>
            <option value="Good">良好 (Good)</option>
            <option value="Bad">异常 (Bad)</option>
            <option value="Uncertain">不确定 (Uncertain)</option>
            <option value="Unknown">未取得 (Unknown)</option>
          </select>
          <select v-model="pointDeviceFilter" class="dps-select" @change="loadPoints">
            <option value="">全部关联设备</option>
            <option v-for="d in detail?.associatedDevices" :key="d.deviceId" :value="d.deviceId">
              {{ d.deviceName }} ({{ d.deviceId }})
            </option>
          </select>
          <label class="checkbox-label">
            <input v-model="pointAbnormalOnly" type="checkbox" class="dps-checkbox" @change="loadPoints" />
            <span>仅异常点位</span>
          </label>
          <IndustrialButton :busy="store.pointsLoading" @click="loadPoints">筛选</IndustrialButton>
        </div>

        <!-- 点位表格 -->
        <div class="table-container">
          <table class="dps-table">
            <thead>
              <tr>
                <th style="width: 100px">数据质量</th>
                <th>点位名称</th>
                <th>OPC UA NodeId</th>
                <th style="width: 80px">类型</th>
                <th>当前数值</th>
                <th style="width: 90px">采样周期</th>
                <th>关联设备</th>
                <th style="width: 80px">必需项</th>
                <th>异常诊断说明</th>
                <th style="width: 90px">操作</th>
              </tr>
            </thead>
            <tbody>
              <tr v-if="pointsPage?.items.length === 0">
                <td colspan="10" class="empty-cell">未匹配到符合条件的监控点位。</td>
              </tr>
              <tr v-for="pt in pointsPage?.items" :key="pt.pointId">
                <td>
                  <StatusTag
                    :tone="pt.quality === 'Good' ? 'success' : pt.quality === 'Bad' ? 'danger' : 'warning'"
                    :label="pt.qualityText"
                  />
                </td>
                <td>
                  <strong>{{ pt.pointName }}</strong>
                </td>
                <td>
                  <code>{{ pt.nodeId }}</code>
                </td>
                <td>{{ pt.dataType }}</td>
                <td>
                  <code>{{ pt.value !== undefined && pt.value !== null ? pt.value : '-' }}</code>
                </td>
                <td>{{ pt.samplingIntervalMs }}ms</td>
                <td>{{ pt.assignedDevices?.join(', ') || '-' }}</td>
                <td>
                  <StatusTag v-if="pt.isRequired" tone="danger" label="必需" />
                  <span v-else class="text-muted">可选</span>
                </td>
                <td>
                  <span v-if="pt.failureReason" class="text-danger">{{ pt.failureReason }}</span>
                  <span v-else class="text-muted">-</span>
                </td>
                <td>
                  <button type="button" class="link-btn" @click="openPointDrawer(pt)">点位详情</button>
                </td>
              </tr>
            </tbody>
          </table>
        </div>

        <footer class="tab-footer">
          <IndustrialPagination
            :page="pointPage"
            :page-size="pointPageSize"
            :total="pointsPage?.total || 0"
            size="compact"
            :show-page-size="true"
            @update:page="
              (p) => {
                pointPage = p
                void loadPoints()
              }
            "
            @update:page-size="
              (s) => {
                pointPageSize = s
                pointPage = 1
                void loadPoints()
              }
            "
          />
        </footer>
      </div>

      <!-- 页签 2: 采集参数三态对比 -->
      <div v-else-if="currentTab === 'parameters'" class="tab-pane">
        <div class="params-notice">
          <StatusTag tone="info" label="三态参数核对" />
          <span
            >对比当前生效请求配置与 OPC UA
            服务器协商后实际生效（Revised）参数。未生效的草稿参数在待生效抽屉中管理。</span
          >
        </div>
        <div class="table-container">
          <table class="dps-table">
            <thead>
              <tr>
                <th>参数名称</th>
                <th>当前生效请求值</th>
                <th>OPC UA 实际协商值 (Revised)</th>
                <th>单位</th>
                <th>说明</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="pm in parameters" :key="pm.name">
                <td>
                  <strong>{{ pm.displayName }}</strong> (<code>{{ pm.name }}</code
                  >)
                </td>
                <td>
                  <span class="active-badge">{{ pm.activeValue ?? '-' }}</span>
                </td>
                <td>
                  <span class="revised-badge">{{ pm.revisedValue ?? '-' }}</span>
                </td>
                <td>{{ pm.unit }}</td>
                <td class="text-muted">{{ pm.description }}</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>

      <!-- 页签 3: 操作审计历史记录 -->
      <div v-else-if="currentTab === 'audits'" class="tab-pane">
        <div class="table-container">
          <table class="dps-table">
            <thead>
              <tr>
                <th style="width: 170px">操作时间</th>
                <th>操作人员</th>
                <th>操作类型</th>
                <th>影响范围</th>
                <th>原因</th>
                <th style="width: 90px">执行结果</th>
                <th style="width: 90px">操作</th>
              </tr>
            </thead>
            <tbody>
              <tr v-if="auditsPage?.items.length === 0">
                <td colspan="7" class="empty-cell">暂无针对此订阅的操作审计记录。</td>
              </tr>
              <tr v-for="ad in auditsPage?.items" :key="ad.auditId">
                <td>{{ ad.timestampUtc }}</td>
                <td>
                  <strong>{{ ad.operator }}</strong>
                </td>
                <td><StatusTag tone="info" :label="ad.actionType" /></td>
                <td>
                  <code>{{ ad.scope }}</code>
                </td>
                <td>{{ ad.reason }}</td>
                <td>
                  <StatusTag :tone="ad.result === '成功' ? 'success' : 'danger'" :label="ad.result" />
                </td>
                <td>
                  <button type="button" class="link-btn" @click="openAuditDrawer(ad)">查看详情</button>
                </td>
              </tr>
            </tbody>
          </table>
        </div>

        <footer class="tab-footer">
          <IndustrialPagination
            :page="auditPage"
            :page-size="auditPageSize"
            :total="auditsPage?.total || 0"
            size="compact"
            :show-page-size="true"
            @update:page="
              (p) => {
                auditPage = p
                void loadAudits()
              }
            "
            @update:page-size="
              (s) => {
                auditPageSize = s
                auditPage = 1
                void loadAudits()
              }
            "
          />
        </footer>
      </div>
    </section>

    <!-- 配置订阅弹窗 -->
    <SubscriptionConfigDialog
      :open="configDialogOpen"
      :subscription="detail"
      @close="configDialogOpen = false"
      @save="handleSaveConfig"
    />

    <!-- 待生效变更抽屉 -->
    <SubscriptionDiffDrawer
      :open="diffDrawerOpen"
      :subscription="detail"
      :parameters="parameters"
      @close="diffDrawerOpen = false"
      @discard="confirmDiscardDraft"
      @edit="handleEditFromDiff"
      @activate="handleForwardActivate"
    />

    <!-- 点位详情抽屉 -->
    <SubscriptionPointDrawer
      :open="pointDrawerOpen"
      :point="selectedPoint"
      @close="pointDrawerOpen = false"
    />

    <!-- 操作详情抽屉 -->
    <SubscriptionAuditDrawer
      :open="auditDrawerOpen"
      :audit="selectedAudit"
      @close="auditDrawerOpen = false"
    />

    <!-- 诊断导出弹窗 -->
    <DiagnosticsExportDialog
      :open="exportDialogOpen"
      :subscription="detail"
      @close="exportDialogOpen = false"
    />

    <!-- 重建订阅高风险二次确认 -->
    <HighRiskConfirmDialog
      :open="rebuildConfirmOpen"
      title="确认重建底层 OPC UA 采集资源？"
      :target="subscriptionId"
      :current-state="detail?.statusText || '运行中'"
      impact="底层原生 Subscription 与全部 MonitoredItems 将被安全拆除并重新创建，点位采样将在数秒内瞬时重置。"
      :requires-reason="true"
      :requires-reauthentication="true"
      default-reason="处理点位采集失鲜或通信通道故障"
      @close="rebuildConfirmOpen = false"
      @confirm="handleRebuild"
    >
      <p class="text-danger">建议仅在点位失鲜或物理通信异常时执行重建操作。</p>
    </HighRiskConfirmDialog>

    <!-- 放弃草稿确认弹窗 -->
    <div
      v-if="discardConfirmOpen"
      class="dialog-backdrop"
      role="dialog"
      aria-modal="true"
      @click.self="discardConfirmOpen = false"
    >
      <div class="confirm-dialog-card card">
        <h3>确认放弃草稿配置？</h3>
        <p>放弃草稿将丢弃已保存的所有未生效采集参数与点位修改，原子恢复为当前正在运行的已激活配置。</p>
        <div
          v-if="detail && detail.associatedDevices.filter((d) => d.hasDraft).length > 1"
          class="device-select-row"
        >
          <label for="select-discard-dev">选择要放弃草稿的设备：</label>
          <select id="select-discard-dev" v-model="selectedDiscardDeviceId" class="dps-select">
            <option
              v-for="d in detail.associatedDevices.filter((dev) => dev.hasDraft)"
              :key="d.deviceId"
              :value="d.deviceId"
            >
              {{ d.deviceName }} ({{ d.deviceId }})
            </option>
          </select>
        </div>
        <p class="text-danger">此操作不可撤销，确定要放弃选定设备的草稿配置吗？</p>
        <div class="confirm-actions">
          <IndustrialButton @click="discardConfirmOpen = false">保留草稿</IndustrialButton>
          <IndustrialButton tone="danger" @click="handleDiscardDraft">确认放弃</IndustrialButton>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.subscription-detail-view {
  display: flex;
  flex-direction: column;
  gap: 1.25rem;
}

.breadcrumb-bar {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  font-size: 0.875rem;
  color: #64748b;
}

.back-link {
  background: none;
  border: none;
  padding: 0;
  color: #0284c7;
  font-weight: 500;
  cursor: pointer;
}

.back-link:hover {
  text-decoration: underline;
}

.sep {
  color: #cbd5e1;
}

.current-label {
  color: #1e293b;
  font-weight: 600;
}

.summary-header-card {
  padding: 1.25rem 1.5rem;
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  gap: 1.5rem;
}

.header-left {
  display: flex;
  flex-direction: column;
  gap: 0.625rem;
}

.title-row {
  display: flex;
  align-items: center;
  gap: 0.875rem;
}

.title-row h2 {
  margin: 0;
  font-size: 1.25rem;
  font-weight: 600;
  color: #0f172a;
}

.endpoint-line,
.devices-line {
  display: flex;
  align-items: center;
  gap: 0.5rem;
  font-size: 0.8125rem;
}

.endpoint-line .label,
.devices-line .label {
  color: #64748b;
}

.endpoint-line code {
  background: #f1f5f9;
  padding: 0.125rem 0.375rem;
  border-radius: 4px;
  color: #1e293b;
}

.tags-row {
  display: flex;
  gap: 0.5rem;
  flex-wrap: wrap;
}

.device-badge {
  background: #f1f5f9;
  padding: 0.25rem 0.625rem;
  border-radius: 4px;
  font-size: 0.75rem;
  color: #334155;
  border: 1px solid #e2e8f0;
  display: flex;
  align-items: center;
  gap: 0.375rem;
}

.device-badge--has-draft {
  border-color: #f59e0b;
  background: #fffbeb;
  color: #b45309;
}

.draft-indicator {
  background: #f59e0b;
  color: #fff;
  padding: 0.0625rem 0.25rem;
  border-radius: 3px;
  font-size: 0.625rem;
  font-weight: 600;
}

.header-right-actions {
  display: flex;
  gap: 0.625rem;
  flex-wrap: wrap;
}

.draft-banner {
  background: #fffbeb;
  border: 1px solid #fde68a;
  border-radius: 6px;
  padding: 0.875rem 1.25rem;
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 1rem;
}

.draft-banner-left {
  display: flex;
  align-items: center;
  gap: 0.75rem;
}

.banner-text {
  font-size: 0.8125rem;
  color: #92400e;
}

.draft-banner-right {
  display: flex;
  gap: 0.625rem;
}

.detail-workspace-card {
  padding: 0;
  overflow: hidden;
}

.workspace-tabs {
  display: flex;
  background: #f8fafc;
  border-bottom: 1px solid #e2e8f0;
}

.workspace-tab-btn {
  padding: 0.875rem 1.5rem;
  border: none;
  background: transparent;
  font-size: 0.875rem;
  font-weight: 500;
  color: #64748b;
  cursor: pointer;
  border-bottom: 2px solid transparent;
  transition: all 0.2s;
}

.workspace-tab-btn:hover {
  color: #0284c7;
}

.workspace-tab-btn--active {
  color: #0284c7;
  background: #fff;
  font-weight: 600;
  border-bottom-color: #0284c7;
}

.tab-pane {
  padding: 1.25rem 1.5rem;
  display: flex;
  flex-direction: column;
  gap: 1rem;
}

.filter-bar {
  display: flex;
  align-items: center;
  gap: 0.75rem;
  flex-wrap: wrap;
}

.search-input {
  min-width: 220px;
}

.checkbox-label {
  display: flex;
  align-items: center;
  gap: 0.375rem;
  font-size: 0.8125rem;
  color: #334155;
  cursor: pointer;
}

.table-container {
  border: 1px solid #e2e8f0;
  border-radius: 6px;
  overflow: auto;
}

.dps-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 0.8125rem;
  text-align: left;
}

.dps-table th {
  background: #f8fafc;
  color: #475569;
  font-weight: 600;
  padding: 0.625rem 0.875rem;
  border-bottom: 1px solid #e2e8f0;
}

.dps-table td {
  padding: 0.625rem 0.875rem;
  border-bottom: 1px solid #f1f5f9;
  color: #1e293b;
}

.empty-cell {
  text-align: center;
  color: #94a3b8;
  padding: 2.5rem !important;
}

.link-btn {
  background: none;
  border: none;
  padding: 0;
  color: #0284c7;
  font-size: 0.8125rem;
  cursor: pointer;
}

.link-btn:hover {
  text-decoration: underline;
}

.tab-footer {
  display: flex;
  justify-content: flex-end;
}

.params-notice {
  display: flex;
  align-items: center;
  gap: 0.75rem;
  padding: 0.75rem 1rem;
  background: #eff6ff;
  border: 1px solid #bfdbfe;
  border-radius: 6px;
  font-size: 0.8125rem;
  color: #1e40af;
}

.active-badge {
  background: #f1f5f9;
  padding: 0.125rem 0.375rem;
  border-radius: 4px;
}

.revised-badge {
  background: #ecfdf5;
  color: #047857;
  font-weight: 600;
  padding: 0.125rem 0.375rem;
  border-radius: 4px;
}

.text-danger {
  color: #dc2626;
}

.dialog-backdrop {
  position: fixed;
  inset: 0;
  background: rgb(15 23 42 / 65%);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1100;
  padding: 1.5rem;
}

.confirm-dialog-card {
  width: 100%;
  max-width: 460px;
  padding: 1.5rem;
  background: #fff;
  border-radius: 8px;
  box-shadow: 0 20px 25px -5px rgb(0 0 0 / 20%);
  display: flex;
  flex-direction: column;
  gap: 1rem;
}

.confirm-dialog-card h3 {
  margin: 0;
  font-size: 1.125rem;
  color: #0f172a;
}

.confirm-dialog-card p {
  margin: 0;
  font-size: 0.875rem;
  color: #475569;
  line-height: 1.5;
}

.confirm-actions {
  display: flex;
  justify-content: flex-end;
  gap: 0.75rem;
  margin-top: 0.5rem;
}
</style>
