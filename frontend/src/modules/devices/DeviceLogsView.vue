<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type {
  DeviceLogItem,
  DeviceLogStatisticsResponse,
} from '@/contracts/production'

const services = useServices()

// 列表与分页状态
const items = ref<DeviceLogItem[]>([])
const page = ref(1)
const pageSize = ref(20)
const total = ref(0)
const loading = ref(false)
const error = ref<string | null>(null)

// 今日汇总统计状态
const stats = ref<DeviceLogStatisticsResponse>({
  todayTotal: 0,
  avgScanLatencyMs: 0,
  avgScaleLatencyMs: 0,
  watchdogRescueCount: 0,
})

// 筛选条件
const filterDevice = ref<string>('')
const filterStation = ref<string>('')
const filterType = ref<string>('')
const filterStatus = ref<string>('')
const searchCorrelation = ref<string>('')

// 自动刷新控制
const autoRefresh = ref(false)
let refreshTimer: number | null = null
let requestGeneration = 0

// 单箱握手时序模态弹窗状态
const flowModalOpen = ref(false)
const activeCorrelationId = ref<string | null>(null)
const flowItems = ref<DeviceLogItem[]>([])
const flowLoading = ref(false)
const flowError = ref<string | null>(null)

// 报文详情弹窗状态
const payloadModalOpen = ref(false)
const selectedItem = ref<DeviceLogItem | null>(null)
const copyToast = ref(false)

onMounted(() => {
  void loadLogs()
  void loadStats()
})

onBeforeUnmount(() => {
  stopAutoRefresh()
})

watch(autoRefresh, (enabled) => {
  if (enabled) {
    startAutoRefresh()
  } else {
    stopAutoRefresh()
  }
})

function startAutoRefresh(): void {
  stopAutoRefresh()
  refreshTimer = window.setInterval(() => {
    void loadLogs(true)
    void loadStats()
  }, 3000)
}

function stopAutoRefresh(): void {
  if (refreshTimer !== null) {
    window.clearInterval(refreshTimer)
    refreshTimer = null
  }
}

async function loadStats(): Promise<void> {
  try {
    const res = await services.query.deviceLogStatistics()
    stats.value = res
  } catch {
    // 统计加载失败不阻断主列表
  }
}

async function loadLogs(silent = false): Promise<void> {
  const generation = ++requestGeneration
  if (!silent) {
    loading.value = true
  }
  error.value = null
  try {
    const res = await services.query.deviceLogs({
      page: page.value,
      pageSize: pageSize.value,
      deviceId: filterDevice.value || undefined,
      stationId: filterStation.value || undefined,
      status: filterStatus.value || undefined,
      correlationId: searchCorrelation.value.trim() || undefined,
    })
    if (generation !== requestGeneration) return
    items.value = res.items
    total.value = res.totalCount
  } catch (err) {
    if (generation !== requestGeneration) return
    error.value = err instanceof Error ? err.message : '获取设备交互日志失败'
  } finally {
    if (generation === requestGeneration && !silent) {
      loading.value = false
    }
  }
}

function handleFilterChange(): void {
  page.value = 1
  void loadLogs()
}

function handleResetFilter(): void {
  filterDevice.value = ''
  filterStation.value = ''
  filterType.value = ''
  filterStatus.value = ''
  searchCorrelation.value = ''
  page.value = 1
  void loadLogs()
}

function handlePageChange(newPage: number): void {
  page.value = newPage
  void loadLogs()
}

function handlePageSizeChange(newSize: number): void {
  pageSize.value = newSize
  page.value = 1
  void loadLogs()
}

// 打开单箱全时序追踪模态弹窗
async function openFlowModal(item: DeviceLogItem): Promise<void> {
  if (!item.correlationId) return
  activeCorrelationId.value = item.correlationId
  flowModalOpen.value = true
  flowLoading.value = true
  flowError.value = null
  flowItems.value = []
  try {
    const res = await services.query.deviceLogFlow(item.correlationId)
    flowItems.value = res
  } catch (err) {
    flowError.value = err instanceof Error ? err.message : '获取单箱握手流时序失败'
  } finally {
    flowLoading.value = false
  }
}

function closeFlowModal(): void {
  flowModalOpen.value = false
  activeCorrelationId.value = null
  flowItems.value = []
}

// 打开报文详情模态弹窗
function openPayloadModal(item: DeviceLogItem): void {
  selectedItem.value = item
  payloadModalOpen.value = true
}

function closePayloadModal(): void {
  payloadModalOpen.value = false
  selectedItem.value = null
  copyToast.value = false
}

async function copyPayload(): Promise<void> {
  if (!selectedItem.value) return
  const text = selectedItem.value.detail || selectedItem.value.payloadSummary || ''
  try {
    await navigator.clipboard.writeText(text)
    copyToast.value = true
    setTimeout(() => {
      copyToast.value = false
    }, 2000)
  } catch {
    // 复制异常容错
  }
}

// 辅助格式化函数
function formatTime(isoStr: string): string {
  if (!isoStr) return '--'
  const d = new Date(isoStr)
  if (Number.isNaN(d.getTime())) return isoStr
  const pad = (n: number, w = 2) => String(n).padStart(w, '0')
  return `${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}.${pad(d.getMilliseconds(), 3)}`
}

function formatFullTime(isoStr: string): string {
  if (!isoStr) return '--'
  const d = new Date(isoStr)
  if (Number.isNaN(d.getTime())) return isoStr
  return d.toLocaleString('zh-CN', { hour12: false })
}

function formatTypeLabel(type: string): string {
  const map: Record<string, string> = {
    ArrivalRequest: '到位请求',
    TriggerRead: '拍照识别',
    ScaleAcquire: '动态称重',
    ResultWriteback: '结果回写',
    HandshakeClear: '复位清零',
    WatchdogRescue: '超时自愈',
  }
  return map[type] ?? type
}

function formatTypeTone(type: string): 'info' | 'success' | 'warning' | 'danger' | 'neutral' {
  switch (type) {
    case 'ArrivalRequest':
      return 'info'
    case 'TriggerRead':
    case 'ScaleAcquire':
      return 'neutral'
    case 'ResultWriteback':
      return 'success'
    case 'HandshakeClear':
      return 'neutral'
    case 'WatchdogRescue':
      return 'warning'
    default:
      return 'neutral'
  }
}

function formatStatusTone(status: string): 'success' | 'warning' | 'danger' | 'info' | 'neutral' {
  switch (status) {
    case 'Success':
      return 'success'
    case 'Rescued':
      return 'warning'
    case 'Failed':
    case 'Timeout':
      return 'danger'
    case 'Pending':
      return 'info'
    default:
      return 'neutral'
  }
}

function formatStatusLabel(status: string): string {
  const map: Record<string, string> = {
    Success: '成功',
    Rescued: '已自愈',
    Failed: '失败',
    Timeout: '超时',
    Pending: '进行中',
  }
  return map[status] ?? status
}

function formatDirectionLabel(dir: string, device: string): string {
  if (dir === 'Inbound') return 'PLC → 上位机'
  if (dir === 'Outbound') return '上位机 → PLC'
  if (device === 'CAM-01') return '上位机 → 相机'
  if (device === 'SCALE-01') return '上位机 → 称重机'
  return dir
}

function formatJsonPretty(raw: string | null): string {
  if (!raw) return '无详细报文'
  try {
    const obj = JSON.parse(raw)
    return JSON.stringify(obj, null, 2)
  } catch {
    return raw
  }
}

function extractBarcode(item: DeviceLogItem): string | null {
  if (item.correlationId && !item.correlationId.includes('-') && item.correlationId.length > 5) {
    return item.correlationId
  }
  if (!item.payloadSummary) return null
  try {
    const obj = JSON.parse(item.payloadSummary)
    if (obj.barcode) return String(obj.barcode)
    if (obj.Barcode) return String(obj.Barcode)
  } catch {
    const match = /条码[:：]\s*([A-Za-z0-9_-]+)/.exec(item.payloadSummary)
    if (match && match[1]) return match[1]
  }
  return null
}
</script>

<template>
  <div class="device-logs-view">
    <!-- 顶部状态指示与标题 -->
    <header class="module-header">
      <div class="header-main">
        <div class="title-row">
          <h1 class="page-title">设备交互日志</h1>
          <span class="page-badge">时序监控</span>
        </div>
        <p class="page-subtitle">
          实时可视化监控上位机（DPS）与输送线 PLC、读码相机（CAM-01）、称重机（SCALE-01）全链路握手时序
        </p>
      </div>

      <div class="header-actions">
        <label class="auto-refresh-switch">
          <input v-model="autoRefresh" type="checkbox" />
          <span class="switch-indicator" />
          <span class="switch-label">自动刷新 (3s)</span>
        </label>
        <IndustrialButton :busy="loading" @click="() => { void loadLogs(); void loadStats() }">
          刷新
        </IndustrialButton>
      </div>
    </header>

    <!-- 顶部工控 KPI 概览指标卡片 -->
    <section class="kpi-banner">
      <div class="kpi-card">
        <div class="kpi-label">今日交互总量</div>
        <div class="kpi-value">{{ stats.todayTotal.toLocaleString() }}<span class="kpi-unit">次</span></div>
        <div class="kpi-sub">双向总线事件</div>
      </div>
      <div class="kpi-card">
        <div class="kpi-label">相机读码平均耗时</div>
        <div class="kpi-value highlight-cyan">{{ stats.avgScanLatencyMs.toFixed(0) }}<span class="kpi-unit">ms</span></div>
        <div class="kpi-sub">CAM-01 触发至解析</div>
      </div>
      <div class="kpi-card">
        <div class="kpi-label">称重读数平均耗时</div>
        <div class="kpi-value highlight-blue">{{ stats.avgScaleLatencyMs.toFixed(0) }}<span class="kpi-unit">ms</span></div>
        <div class="kpi-sub">SCALE-01 稳定采集</div>
      </div>
      <div class="kpi-card" :class="{ 'kpi-card--warn': stats.watchdogRescueCount > 0 }">
        <div class="kpi-label">看门狗超时自愈</div>
        <div class="kpi-value" :class="stats.watchdogRescueCount > 0 ? 'highlight-warning' : ''">
          {{ stats.watchdogRescueCount }}<span class="kpi-unit">次</span>
        </div>
        <div class="kpi-sub">握手复位防卡死自愈</div>
      </div>
    </section>

    <!-- 筛选工具栏 -->
    <section class="filter-toolbar">
      <div class="filter-group">
        <label class="filter-label">设备</label>
        <select v-model="filterDevice" class="filter-select" @change="handleFilterChange">
          <option value="">全部设备</option>
          <option value="CONVEYOR-01">输送线 (CONVEYOR-01)</option>
          <option value="CAM-01">扫码相机 (CAM-01)</option>
          <option value="SCALE-01">动态称重 (SCALE-01)</option>
        </select>
      </div>

      <div class="filter-group">
        <label class="filter-label">工位</label>
        <select v-model="filterStation" class="filter-select" @change="handleFilterChange">
          <option value="">全部工位</option>
          <option value="3011">3011 (扫码检测)</option>
          <option value="3012">3012 (动态称重)</option>
          <option value="3013">3013 (剔废分流)</option>
        </select>
      </div>

      <div class="filter-group">
        <label class="filter-label">状态</label>
        <select v-model="filterStatus" class="filter-select" @change="handleFilterChange">
          <option value="">全部状态</option>
          <option value="Success">成功 (Success)</option>
          <option value="Rescued">已自愈 (Rescued)</option>
          <option value="Failed">失败 (Failed)</option>
          <option value="Timeout">超时 (Timeout)</option>
          <option value="Pending">进行中 (Pending)</option>
        </select>
      </div>

      <div class="filter-group search-group">
        <label class="filter-label">追踪号 / 条码</label>
        <div class="search-input-wrapper">
          <input
            v-model="searchCorrelation"
            type="text"
            placeholder="输入追踪号/条码回车检索..."
            class="filter-input"
            @keyup.enter="handleFilterChange"
          />
        </div>
      </div>

      <div class="filter-actions">
        <button type="button" class="btn-filter-query" @click="handleFilterChange">查询</button>
        <button type="button" class="btn-filter-reset" @click="handleResetFilter">重置</button>
      </div>
    </section>

    <!-- 主数据表格呈现 -->
    <main class="table-container card">
      <div v-if="error" class="state-message state-error" role="alert">
        <span>{{ error }}</span>
        <button type="button" class="btn-retry" @click="loadLogs()">重试</button>
      </div>

      <div class="table-scroll-wrapper">
        <table class="dps-table">
          <thead>
            <tr>
              <th class="col-time">时间</th>
              <th class="col-device">设备 / 工位</th>
              <th class="col-type">交互动作</th>
              <th class="col-dir">总线流向</th>
              <th class="col-barcode">纸箱条码 / 追踪号</th>
              <th class="col-elapsed">耗时</th>
              <th class="col-status">状态</th>
              <th class="col-summary">载荷概要与诊断信息</th>
              <th class="col-actions">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-if="loading && items.length === 0" class="row-loading">
              <td colspan="9">
                <div class="loading-box">正在加载设备通信交互日志...</div>
              </td>
            </tr>
            <tr v-else-if="items.length === 0" class="row-empty">
              <td colspan="9">
                <div class="empty-box">暂无匹配的设备通信日志记录</div>
              </td>
            </tr>
            <tr
              v-for="row in items"
              :key="row.logId"
              class="table-row"
              :class="{
                'row-rescued': row.status === 'Rescued',
                'row-failed': row.status === 'Failed' || row.status === 'Timeout',
              }"
            >
              <td class="col-time font-mono" :title="formatFullTime(row.occurredAtUtc)">
                {{ formatTime(row.occurredAtUtc) }}
              </td>
              <td class="col-device">
                <span class="device-badge">{{ row.deviceId }}</span>
                <span v-if="row.stationId" class="station-badge">工位 {{ row.stationId }}</span>
              </td>
              <td class="col-type">
                <StatusTag :tone="formatTypeTone(row.interactionType)" :label="formatTypeLabel(row.interactionType)" />
              </td>
              <td class="col-dir">
                <span class="dir-indicator">{{ formatDirectionLabel(row.direction, row.deviceId) }}</span>
              </td>
              <td class="col-barcode">
                <span
                  v-if="extractBarcode(row) || row.correlationId"
                  class="barcode-text font-mono"
                  title="点击将此标识作为筛选条件"
                  @click="searchCorrelation = extractBarcode(row) ?? row.correlationId ?? ''; handleFilterChange()"
                >
                  {{ extractBarcode(row) ?? row.correlationId }}
                </span>
                <span v-else class="text-muted">--</span>
              </td>
              <td class="col-elapsed font-mono">
                <span :class="row.durationMs > 500 ? 'text-warning font-bold' : ''">
                  {{ row.durationMs }} ms
                </span>
              </td>
              <td class="col-status">
                <StatusTag :tone="formatStatusTone(row.status)" :label="formatStatusLabel(row.status)" />
              </td>
              <td class="col-summary">
                <div class="summary-cell" :title="row.payloadSummary ?? ''">
                  <span class="summary-text">{{ row.payloadSummary ?? '--' }}</span>
                </div>
              </td>
              <td class="col-actions">
                <div class="action-buttons">
                  <button
                    v-if="row.correlationId"
                    type="button"
                    class="btn-action btn-flow"
                    title="查看此箱的完整四步握手全时序"
                    @click="openFlowModal(row)"
                  >
                    握手时序
                  </button>
                  <button
                    type="button"
                    class="btn-action btn-detail"
                    title="查看原始通信报文"
                    @click="openPayloadModal(row)"
                  >
                    报文
                  </button>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- 分页区域 -->
      <footer class="table-footer">
        <IndustrialPagination
          :page="page"
          :page-size="pageSize"
          :total="total"
          :loading="loading"
          size="compact"
          layout="full"
          unit-label="条交互"
          @update:page="handlePageChange"
          @update:page-size="handlePageSizeChange"
        />
      </footer>
    </main>

    <!-- 单箱四步握手时序模态弹窗 (Handshake Flow Timeline Modal) -->
    <div v-if="flowModalOpen" class="modal-backdrop" @click.self="closeFlowModal">
      <div class="modal-dialog modal-flow-dialog">
        <header class="modal-header">
          <div class="modal-title-box">
            <h3>单箱握手全时序流程</h3>
            <span class="font-mono text-muted flow-id">追踪号: {{ activeCorrelationId }}</span>
          </div>
          <button type="button" class="btn-close" @click="closeFlowModal">✕</button>
        </header>

        <div class="modal-body flow-modal-body">
          <div v-if="flowLoading" class="loading-box">正在追踪提取该箱全生命周期时序...</div>
          <div v-else-if="flowError" class="state-message state-error">{{ flowError }}</div>
          <div v-else-if="flowItems.length === 0" class="empty-box">未找到该追踪号对应的时序记录</div>
          <div v-else class="timeline-container">
            <div
              v-for="(step, index) in flowItems"
              :key="step.logId"
              class="timeline-item"
              :class="{
                'timeline-item--rescue': step.status === 'Rescued',
                'timeline-item--fail': step.status === 'Failed',
              }"
            >
              <div class="timeline-axis">
                <div class="timeline-dot" :class="`dot--${formatStatusTone(step.status)}`">
                  {{ index + 1 }}
                </div>
                <div v-if="index < flowItems.length - 1" class="timeline-line" />
              </div>
              <div class="timeline-content card">
                <div class="timeline-header">
                  <div class="step-title">
                    <span class="step-type">{{ formatTypeLabel(step.interactionType) }}</span>
                    <span class="step-target">{{ step.deviceId }} · 工位 {{ step.stationId ?? '--' }}</span>
                  </div>
                  <div class="step-meta">
                    <span class="font-mono text-muted">{{ formatTime(step.occurredAtUtc) }}</span>
                    <StatusTag :tone="formatStatusTone(step.status)" :label="formatStatusLabel(step.status)" />
                  </div>
                </div>

                <div class="timeline-desc">
                  <div class="desc-row">
                    <span class="desc-label">总线流向:</span>
                    <span class="desc-val">{{ formatDirectionLabel(step.direction, step.deviceId) }}</span>
                  </div>
                  <div class="desc-row">
                    <span class="desc-label">执行耗时:</span>
                    <span class="desc-val font-mono font-bold">{{ step.durationMs }} ms</span>
                  </div>
                  <div v-if="extractBarcode(step)" class="desc-row">
                    <span class="desc-label">条码数据:</span>
                    <span class="desc-val font-mono highlight-cyan">{{ extractBarcode(step) }}</span>
                  </div>
                  <div class="desc-row">
                    <span class="desc-label">载荷摘要:</span>
                    <span class="desc-val">{{ step.payloadSummary ?? '--' }}</span>
                  </div>
                </div>
              </div>
            </div>
          </div>
        </div>

        <footer class="modal-footer">
          <IndustrialButton variant="default" @click="closeFlowModal">关闭</IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 原始报文详情模态弹窗 (Payload Detail Modal) -->
    <div v-if="payloadModalOpen && selectedItem" class="modal-backdrop" @click.self="closePayloadModal">
      <div class="modal-dialog modal-payload-dialog">
        <header class="modal-header">
          <div class="modal-title-box">
            <h3>交互报文详情</h3>
            <span class="text-muted">
              {{ selectedItem.deviceId }} · {{ formatTypeLabel(selectedItem.interactionType) }} · {{ formatTime(selectedItem.occurredAtUtc) }}
            </span>
          </div>
          <button type="button" class="btn-close" @click="closePayloadModal">✕</button>
        </header>

        <div class="modal-body">
          <div class="payload-meta-grid">
            <div><strong>记录ID:</strong> <span class="font-mono">{{ selectedItem.logId }}</span></div>
            <div><strong>追踪号:</strong> <span class="font-mono">{{ selectedItem.correlationId ?? '--' }}</span></div>
            <div><strong>条码:</strong> <span class="font-mono">{{ extractBarcode(selectedItem) ?? '--' }}</span></div>
            <div><strong>耗时:</strong> <span class="font-mono">{{ selectedItem.durationMs }} ms</span></div>
          </div>

          <div class="code-box-wrapper">
            <div class="code-header">
              <span>原始通信报文</span>
              <button type="button" class="btn-copy" @click="copyPayload">
                {{ copyToast ? '已复制！' : '复制内容' }}
              </button>
            </div>
            <pre class="json-code font-mono">{{ formatJsonPretty(selectedItem.detail ?? selectedItem.payloadSummary) }}</pre>
          </div>
        </div>

        <footer class="modal-footer">
          <IndustrialButton variant="default" @click="closePayloadModal">关闭</IndustrialButton>
        </footer>
      </div>
    </div>
  </div>
</template>

<style scoped>
.device-logs-view {
  display: flex;
  flex-direction: column;
  gap: 16px;
  width: 100%;
  min-width: 0;
  padding: 16px;
  box-sizing: border-box;
}

/* 顶部标题栏 */
.module-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  flex-wrap: wrap;
}

.title-row {
  display: flex;
  align-items: center;
  gap: 12px;
}

.page-title {
  margin: 0;
  font-size: 20px;
  font-weight: 700;
  color: var(--dps-text, #e2e8f0);
}

.page-badge {
  padding: 2px 8px;
  font-size: 11px;
  font-weight: 600;
  color: #38bdf8;
  background: rgba(56, 189, 248, 0.15);
  border: 1px solid rgba(56, 189, 248, 0.3);
  border-radius: 4px;
}

.page-subtitle {
  margin: 4px 0 0;
  font-size: 13px;
  color: var(--dps-muted, #94a3b8);
}

.header-actions {
  display: flex;
  align-items: center;
  gap: 12px;
}

.auto-refresh-switch {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  cursor: pointer;
  user-select: none;
  font-size: 13px;
  color: var(--dps-muted, #94a3b8);
}

.auto-refresh-switch input {
  position: absolute;
  opacity: 0;
  pointer-events: none;
}

.switch-indicator {
  position: relative;
  width: 32px;
  height: 18px;
  background: #334155;
  border-radius: 999px;
  transition: background 0.2s ease;
}

.switch-indicator::after {
  content: '';
  position: absolute;
  top: 2px;
  left: 2px;
  width: 14px;
  height: 14px;
  background: #ffffff;
  border-radius: 50%;
  transition: transform 0.2s ease;
}

.auto-refresh-switch input:checked + .switch-indicator {
  background: #0284c7;
}

.auto-refresh-switch input:checked + .switch-indicator::after {
  transform: translateX(14px);
}

/* 顶部 KPI 概览横幅 */
.kpi-banner {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
  gap: 12px;
}

.kpi-card {
  padding: 14px 16px;
  background: var(--dps-surface, #1e293b);
  border: 1px solid var(--dps-border, #334155);
  border-radius: 6px;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.kpi-card--warn {
  border-color: rgba(245, 158, 11, 0.4);
  background: rgba(245, 158, 11, 0.05);
}

.kpi-label {
  font-size: 12px;
  color: var(--dps-muted, #94a3b8);
}

.kpi-value {
  font-size: 24px;
  font-weight: 700;
  font-family: var(--dps-font-mono, monospace);
  color: var(--dps-text, #f8fafc);
  display: flex;
  align-items: baseline;
  gap: 4px;
}

.kpi-unit {
  font-size: 12px;
  font-weight: 500;
  color: var(--dps-muted, #94a3b8);
}

.kpi-sub {
  font-size: 11px;
  color: var(--dps-muted, #64748b);
}

.highlight-cyan {
  color: #38bdf8 !important;
}

.highlight-blue {
  color: #60a5fa !important;
}

.highlight-warning {
  color: #f59e0b !important;
}

/* 筛选工具栏 */
.filter-toolbar {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
  padding: 12px 16px;
  background: var(--dps-surface, #1e293b);
  border: 1px solid var(--dps-border, #334155);
  border-radius: 6px;
}

.filter-group {
  display: flex;
  align-items: center;
  gap: 6px;
}

.filter-label {
  font-size: 12px;
  color: var(--dps-muted, #94a3b8);
  white-space: nowrap;
}

.filter-select,
.filter-input {
  height: 34px;
  padding: 0 10px;
  font-size: 13px;
  color: var(--dps-text, #f1f5f9);
  background: #0f172a;
  border: 1px solid var(--dps-border, #334155);
  border-radius: 4px;
  outline: none;
  box-sizing: border-box;
}

.filter-select:focus,
.filter-input:focus {
  border-color: #38bdf8;
}

.search-group {
  flex: 1;
  min-width: 220px;
}

.search-input-wrapper {
  flex: 1;
}

.search-input-wrapper .filter-input {
  width: 100%;
}

.filter-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.btn-filter-query {
  height: 34px;
  padding: 0 16px;
  font-size: 13px;
  font-weight: 600;
  color: #ffffff;
  background: #0284c7;
  border: none;
  border-radius: 4px;
  cursor: pointer;
  transition: background 0.15s ease;
}

.btn-filter-query:hover {
  background: #0369a1;
}

.btn-filter-reset {
  height: 34px;
  padding: 0 12px;
  font-size: 13px;
  color: var(--dps-muted, #94a3b8);
  background: transparent;
  border: 1px solid var(--dps-border, #334155);
  border-radius: 4px;
  cursor: pointer;
}

.btn-filter-reset:hover {
  background: rgba(255, 255, 255, 0.05);
}

/* 主数据表格 */
.table-container {
  display: flex;
  flex-direction: column;
  background: var(--dps-surface, #1e293b);
  border: 1px solid var(--dps-border, #334155);
  border-radius: 6px;
  overflow: hidden;
}

.table-scroll-wrapper {
  width: 100%;
  overflow-x: auto;
}

.dps-table {
  width: 100%;
  border-collapse: collapse;
  text-align: left;
  font-size: 13px;
}

.dps-table th {
  padding: 10px 12px;
  font-weight: 600;
  font-size: 12px;
  color: var(--dps-muted, #94a3b8);
  background: #0f172a;
  border-bottom: 1px solid var(--dps-border, #334155);
  white-space: nowrap;
}

.dps-table td {
  padding: 10px 12px;
  color: var(--dps-text, #e2e8f0);
  border-bottom: 1px solid rgba(51, 65, 85, 0.6);
  vertical-align: middle;
}

.table-row:hover {
  background: rgba(255, 255, 255, 0.02);
}

.row-rescued {
  background: rgba(245, 158, 11, 0.04);
}

.row-failed {
  background: rgba(239, 68, 68, 0.06);
}

.device-badge {
  font-size: 11px;
  font-weight: 600;
  padding: 2px 6px;
  border-radius: 4px;
  background: #1e293b;
  border: 1px solid #475569;
  color: #cbd5e1;
}

.station-badge {
  margin-left: 6px;
  font-size: 11px;
  padding: 2px 6px;
  border-radius: 4px;
  background: rgba(56, 189, 248, 0.1);
  color: #38bdf8;
}

.dir-indicator {
  font-size: 11px;
  color: var(--dps-muted, #94a3b8);
}

.barcode-text {
  font-weight: 600;
  color: #38bdf8;
  cursor: pointer;
  text-decoration: underline dotted;
}

.barcode-text:hover {
  color: #7dd3fc;
}

.summary-cell {
  max-width: 320px;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.action-buttons {
  display: flex;
  align-items: center;
  gap: 6px;
}

.btn-action {
  height: 26px;
  padding: 0 8px;
  font-size: 11px;
  font-weight: 600;
  border-radius: 4px;
  cursor: pointer;
}

.btn-flow {
  color: #38bdf8;
  background: rgba(56, 189, 248, 0.1);
  border: 1px solid rgba(56, 189, 248, 0.3);
}

.btn-flow:hover {
  background: rgba(56, 189, 248, 0.2);
}

.btn-detail {
  color: var(--dps-muted, #94a3b8);
  background: transparent;
  border: 1px solid var(--dps-border, #334155);
}

.btn-detail:hover {
  background: rgba(255, 255, 255, 0.05);
  color: #ffffff;
}

.table-footer {
  padding: 10px 16px;
  background: #0f172a;
  border-top: 1px solid var(--dps-border, #334155);
}

/* 通用状态与空态 */
.state-message {
  padding: 10px 16px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  font-size: 13px;
}

.state-error {
  color: #ef4444;
  background: rgba(239, 68, 68, 0.1);
}

.btn-retry {
  padding: 2px 10px;
  font-size: 12px;
  color: #ffffff;
  background: #ef4444;
  border: none;
  border-radius: 4px;
  cursor: pointer;
}

.loading-box,
.empty-box {
  padding: 32px 16px;
  text-align: center;
  color: var(--dps-muted, #94a3b8);
}

.font-mono {
  font-family: var(--dps-font-mono, monospace);
}

.text-muted {
  color: var(--dps-muted, #64748b);
}

.text-warning {
  color: #f59e0b;
}

.font-bold {
  font-weight: 700;
}

/* 模态弹窗样式 */
.modal-backdrop {
  position: fixed;
  inset: 0;
  background: rgba(0, 0, 0, 0.7);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
  padding: 20px;
  box-sizing: border-box;
}

.modal-dialog {
  background: #0f172a;
  border: 1px solid #334155;
  border-radius: 8px;
  display: flex;
  flex-direction: column;
  max-height: 85vh;
  box-shadow: 0 20px 25px -5px rgba(0, 0, 0, 0.5);
}

.modal-flow-dialog {
  width: 760px;
  max-width: 100%;
}

.modal-payload-dialog {
  width: 680px;
  max-width: 100%;
}

.modal-header {
  padding: 14px 18px;
  border-bottom: 1px solid #334155;
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.modal-title-box h3 {
  margin: 0;
  font-size: 16px;
  font-weight: 700;
  color: #f8fafc;
}

.flow-id {
  font-size: 11px;
}

.btn-close {
  background: transparent;
  border: none;
  color: #94a3b8;
  font-size: 16px;
  cursor: pointer;
  padding: 4px;
}

.btn-close:hover {
  color: #ffffff;
}

.modal-body {
  padding: 16px 18px;
  overflow-y: auto;
}

.modal-footer {
  padding: 12px 18px;
  border-top: 1px solid #334155;
  display: flex;
  justify-content: flex-end;
}

/* 握手时序时间轴 */
.timeline-container {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.timeline-item {
  display: flex;
  gap: 16px;
}

.timeline-axis {
  display: flex;
  flex-direction: column;
  align-items: center;
  width: 28px;
}

.timeline-dot {
  width: 24px;
  height: 24px;
  border-radius: 50%;
  display: flex;
  align-items: center;
  justify-content: center;
  font-size: 11px;
  font-weight: 700;
  color: #ffffff;
  background: #475569;
}

.dot--success {
  background: #10b981;
}

.dot--warning {
  background: #f59e0b;
}

.dot--danger {
  background: #ef4444;
}

.dot--info {
  background: #0284c7;
}

.timeline-line {
  flex: 1;
  width: 2px;
  background: #334155;
  margin: 4px 0;
}

.timeline-content {
  flex: 1;
  padding: 12px 14px;
  background: #1e293b;
  border: 1px solid #334155;
  border-radius: 6px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.timeline-item--rescue .timeline-content {
  border-color: rgba(245, 158, 11, 0.5);
  background: rgba(245, 158, 11, 0.05);
}

.timeline-item--fail .timeline-content {
  border-color: rgba(239, 68, 68, 0.5);
  background: rgba(239, 68, 68, 0.05);
}

.timeline-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.step-type {
  font-weight: 700;
  font-size: 14px;
  color: #f1f5f9;
}

.step-target {
  margin-left: 8px;
  font-size: 12px;
  color: #94a3b8;
}

.step-meta {
  display: flex;
  align-items: center;
  gap: 8px;
}

.timeline-desc {
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 12px;
}

.desc-row {
  display: flex;
  gap: 8px;
}

.desc-label {
  color: #94a3b8;
  width: 64px;
  flex-shrink: 0;
}

.desc-val {
  color: #cbd5e1;
  word-break: break-all;
}

/* 报文查看器 */
.payload-meta-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
  padding: 10px 12px;
  background: #1e293b;
  border: 1px solid #334155;
  border-radius: 4px;
  font-size: 12px;
  margin-bottom: 12px;
}

.code-box-wrapper {
  display: flex;
  flex-direction: column;
  background: #090d16;
  border: 1px solid #334155;
  border-radius: 6px;
  overflow: hidden;
}

.code-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 8px 12px;
  background: #1e293b;
  border-bottom: 1px solid #334155;
  font-size: 12px;
  font-weight: 600;
  color: #94a3b8;
}

.btn-copy {
  padding: 2px 8px;
  font-size: 11px;
  color: #38bdf8;
  background: rgba(56, 189, 248, 0.1);
  border: 1px solid rgba(56, 189, 248, 0.3);
  border-radius: 4px;
  cursor: pointer;
}

.btn-copy:hover {
  background: rgba(56, 189, 248, 0.2);
}

.json-code {
  margin: 0;
  padding: 12px;
  max-height: 380px;
  overflow-y: auto;
  font-size: 12px;
  line-height: 1.5;
  color: #a5f3fc;
}
</style>
