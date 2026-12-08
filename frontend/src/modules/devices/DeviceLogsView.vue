<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { DeviceLogItem, DeviceLogStatisticsResponse } from '@/contracts/production'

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
const searchTraceId = ref<string>('')
const searchBarcode = ref<string>('')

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

const firstItem = computed(() => (total.value === 0 ? 0 : (page.value - 1) * pageSize.value + 1))
const lastItem = computed(() => Math.min(page.value * pageSize.value, total.value))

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
      correlationId: searchTraceId.value.trim() || undefined,
      barcode: searchBarcode.value.trim() || undefined,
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

function handleTraceFilter(row: DeviceLogItem): void {
  searchTraceId.value = row.correlationId ?? ''
  handleFilterChange()
}

function handleBarcodeFilter(row: DeviceLogItem): void {
  searchBarcode.value = row.barcode ?? ''
  handleFilterChange()
}

function handleResetFilter(): void {
  filterDevice.value = ''
  filterStation.value = ''
  filterType.value = ''
  filterStatus.value = ''
  searchTraceId.value = ''
  searchBarcode.value = ''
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
  const { rawData, detail, payloadSummary } = selectedItem.value
  const text = rawData ?? detail ?? payloadSummary ?? ''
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
    DeviceAlert: '设备告警',
    RobotCommand: '机械手指令',
    RobotFeedback: '机械手状态',
    ConveyorDivert: '分流摆臂',
    PalletAction: '托盘机构',
    IoPointWrite: '点位写入',
    IoPointRead: '点位读取',
  }
  return map[type] ?? type
}

function formatTypeTone(type: string): 'info' | 'success' | 'warning' | 'danger' | 'neutral' {
  switch (type) {
    case 'ArrivalRequest':
    case 'RobotCommand':
    case 'ConveyorDivert':
      return 'info'
    case 'TriggerRead':
    case 'ScaleAcquire':
    case 'RobotFeedback':
    case 'IoPointRead':
      return 'neutral'
    case 'ResultWriteback':
    case 'PalletAction':
      return 'success'
    case 'HandshakeClear':
    case 'IoPointWrite':
      return 'neutral'
    case 'WatchdogRescue':
      return 'warning'
    case 'DeviceAlert':
      return 'danger'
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
  if (device === 'CAM-01') return '上位机 → 扫码相机 1'
  if (device === 'CAM-02') return '上位机 → 扫码相机 2'
  if (device === 'SCALE-01') return '上位机 → 称重机'
  if (device.startsWith('ROBOT')) {
    return dir === 'Inbound' ? '机械手 → 上位机' : '上位机 → 机械手'
  }
  if (device.startsWith('PALLET')) {
    return dir === 'Inbound' ? '托盘工位 → 上位机' : '上位机 → 托盘工位'
  }
  if (dir === 'Inbound') return 'PLC → 上位机'
  if (dir === 'Outbound') return '上位机 → PLC'
  return dir
}

function formatStation(stationId?: string | null): string {
  if (!stationId) return ''
  return stationId.startsWith('Zone') || stationId.startsWith('S') ? stationId : `S${stationId}`
}

function formatJsonPretty(raw: string | null): string {
  if (!raw) return '无详细报文'
  try {
    const obj: unknown = JSON.parse(raw)
    return JSON.stringify(obj, null, 2)
  } catch {
    return raw
  }
}

function getTraceId(item: DeviceLogItem): string | null {
  return item.correlationId?.startsWith('TRC-') ? item.correlationId : null
}
</script>

<template>
  <div class="page device-logs-page">
    <!-- 顶部状态指示与标题 (符合 DESIGN.md 4.2 App Shell 与 page-head 标准) -->
    <header class="page-head">
      <div>
        <h1>设备交互日志</h1>
        <p>
          实时监控上位机与输送线 PLC、读码相机（CAM-01 / CAM-02）及称重机（SCALE-01）全链路握手时序与通信状态
        </p>
      </div>

      <div class="page-actions">
        <StatusTag tone="info" label="Device.Telemetry" />
        <label class="auto-refresh-toggle">
          <input v-model="autoRefresh" type="checkbox" />
          <span class="toggle-track" />
          <span class="toggle-text">自动刷新 (3s)</span>
        </label>
        <IndustrialButton
          variant="default"
          :busy="loading"
          @click="
            () => {
              void loadLogs()
              void loadStats()
            }
          "
        >
          刷新
        </IndustrialButton>
      </div>
    </header>

    <!-- 顶部工控 KPI 概览卡片 (严格采用 DESIGN.md 2.1 与 workstation.css 的 .kpi-grid 与 .card.kpi 标尺) -->
    <section class="grid kpi-grid">
      <article class="card kpi">
        <span class="kpi__label">今日交互总量</span>
        <div class="kpi__value mono">
          {{ stats.todayTotal.toLocaleString() }}<span class="kpi__unit">次</span>
        </div>
        <span class="kpi__foot">双向总线事件</span>
      </article>

      <article class="card kpi">
        <span class="kpi__label">相机读码平均耗时</span>
        <div class="kpi__value mono">{{ stats.avgScanLatencyMs }}<span class="kpi__unit">ms</span></div>
        <span class="kpi__foot">CAM-01 拍读至解析</span>
      </article>

      <article class="card kpi">
        <span class="kpi__label">称重读数平均耗时</span>
        <div class="kpi__value mono">{{ stats.avgScaleLatencyMs }}<span class="kpi__unit">ms</span></div>
        <span class="kpi__foot">SCALE-01 动态称重稳定采集</span>
      </article>

      <article class="card kpi" :class="{ alert: stats.watchdogRescueCount > 0 }">
        <span class="kpi__label">看门狗超时自愈</span>
        <div class="kpi__value mono" :class="{ 'text-warn': stats.watchdogRescueCount > 0 }">
          {{ stats.watchdogRescueCount }}<span class="kpi__unit">次</span>
        </div>
        <span class="kpi__foot">四步握手复位防卡死自愈</span>
      </article>
    </section>

    <!-- 筛选工具栏 (严格遵守 DESIGN.md 2.3 紧凑级 36px 标尺与 min-width: 0 盒模型契约) -->
    <section class="card filter-card">
      <div class="filter-row">
        <div class="filter-field">
          <label class="filter-label">设备</label>
          <select v-model="filterDevice" class="filter-select" @change="handleFilterChange">
            <option value="">全部设备</option>
            <option value="CONVEYOR-01">输送线 (CONVEYOR-01)</option>
            <option value="CAM-01">扫码相机 1 (CAM-01)</option>
            <option value="CAM-02">扫码相机 2 (CAM-02)</option>
            <option value="SCALE-01">动态称重 (SCALE-01)</option>
            <option value="ROBOT-01">1号机械手 (ROBOT-01 · 二层A区)</option>
            <option value="ROBOT-02">2号机械手 (ROBOT-02 · 一层B区)</option>
            <option value="PALLET">托盘工位机构 (PALLET-01~20)</option>
          </select>
        </div>

        <div class="filter-field">
          <label class="filter-label">工位</label>
          <select v-model="filterStation" class="filter-select" @change="handleFilterChange">
            <option value="">全部工位</option>
            <option value="3011">3011 (扫码工位)</option>
            <option value="3012">3012 (称重工位)</option>
            <option value="3013">3013 (剔废分流)</option>
            <option value="3022">3022 (S2扫码工位)</option>
            <option value="3026">3026 (S2分流工位)</option>
            <option value="3028">3028 (1#取料工位)</option>
            <option value="3032">3032 (2#取料工位)</option>
            <option value="ZoneA">A区码垛工位 (ZoneA)</option>
            <option value="ZoneB">B区码垛工位 (ZoneB)</option>
          </select>
        </div>

        <div class="filter-field">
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

        <div class="filter-field search-field">
          <label class="filter-label" for="device-log-trace">追踪号</label>
          <input
            id="device-log-trace"
            v-model="searchTraceId"
            type="text"
            class="filter-input"
            @keyup.enter="handleFilterChange"
          />
        </div>

        <div class="filter-field search-field">
          <label class="filter-label" for="device-log-barcode">纸箱条码</label>
          <input
            id="device-log-barcode"
            v-model="searchBarcode"
            type="text"
            class="filter-input"
            @keyup.enter="handleFilterChange"
          />
        </div>

        <div class="filter-actions">
          <IndustrialButton variant="primary" @click="handleFilterChange">查询</IndustrialButton>
          <IndustrialButton variant="default" @click="handleResetFilter">重置</IndustrialButton>
        </div>
      </div>
    </section>

    <!-- 主数据表格卡片 (采用 DESIGN.md 工业表格与等宽扫读规范) -->
    <article class="card logs-card">
      <header class="card__head logs-card__head">
        <div class="head-title">
          <span>交互事件时序流</span>
          <span class="count-badge mono">{{ firstItem }}–{{ lastItem }} / {{ total }}</span>
        </div>
        <div class="grow" />
        <span class="live-tag"><span class="live-dot" />在线流</span>
      </header>

      <div v-if="error" class="empty-state error-banner" role="alert">
        <StatusTag tone="danger" label="查询失败" />
        <p>{{ error }}</p>
        <IndustrialButton variant="primary" @click="loadLogs()">重试</IndustrialButton>
      </div>

      <div class="table-scroll-container">
        <table class="dps-table">
          <thead>
            <tr>
              <th class="col-time">时间</th>
              <th class="col-device">设备 / 工位</th>
              <th class="col-type">交互动作</th>
              <th class="col-dir">总线流向</th>
              <th>追踪号</th>
              <th>纸箱条码</th>
              <th class="col-elapsed">耗时</th>
              <th class="col-status">状态</th>
              <th class="col-summary">载荷概要与诊断信息</th>
              <th class="col-actions">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-if="loading && items.length === 0" class="row-placeholder">
              <td colspan="10" class="empty-cell">正在载入通信交互时序日志...</td>
            </tr>
            <tr v-else-if="items.length === 0" class="row-placeholder">
              <td colspan="10" class="empty-cell">暂无匹配的设备交互时序记录</td>
            </tr>
            <tr
              v-for="row in items"
              :key="row.logId"
              class="table-row"
              :class="{
                'row--rescued': row.status === 'Rescued',
                'row--failed': row.status === 'Failed' || row.status === 'Timeout',
              }"
            >
              <td class="col-time mono" :title="formatFullTime(row.occurredAtUtc)">
                {{ formatTime(row.occurredAtUtc) }}
              </td>
              <td class="col-device">
                <span class="device-pill mono">{{ row.deviceId }}</span>
                <span v-if="row.stationId" class="station-pill mono">{{ formatStation(row.stationId) }}</span>
              </td>
              <td class="col-type">
                <StatusTag
                  :tone="formatTypeTone(row.interactionType)"
                  :label="formatTypeLabel(row.interactionType)"
                />
              </td>
              <td class="col-dir">
                <span class="dir-text">{{ formatDirectionLabel(row.direction, row.deviceId) }}</span>
              </td>
              <td>
                <button
                  v-if="getTraceId(row)"
                  type="button"
                  class="barcode-link mono"
                  :title="getTraceId(row) ?? undefined"
                  @click="handleTraceFilter(row)"
                >
                  {{ getTraceId(row) }}
                </button>
                <span v-else class="text-muted">—</span>
              </td>
              <td>
                <button
                  v-if="row.barcode"
                  type="button"
                  class="barcode-link mono"
                  :title="row.barcode"
                  @click="handleBarcodeFilter(row)"
                >
                  {{ row.barcode }}
                </button>
                <span v-else class="text-muted">—</span>
              </td>
              <td class="col-elapsed mono">
                <span :class="{ 'duration-warn': row.durationMs > 500 }"> {{ row.durationMs }} ms </span>
              </td>
              <td class="col-status">
                <StatusTag :tone="formatStatusTone(row.status)" :label="formatStatusLabel(row.status)" />
              </td>
              <td class="col-summary">
                <div class="summary-truncate" :title="row.payloadSummary ?? ''">
                  {{ row.payloadSummary ?? '--' }}
                </div>
              </td>
              <td class="col-actions">
                <div class="row-actions">
                  <button
                    v-if="getTraceId(row)"
                    type="button"
                    class="action-btn action-btn--flow"
                    title="查看此箱全流程四步握手时序"
                    @click="openFlowModal(row)"
                  >
                    时序流
                  </button>
                  <button
                    type="button"
                    class="action-btn action-btn--code"
                    title="查看原始报文内容"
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

      <footer class="logs-card__footer">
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
    </article>

    <!-- 单箱四步握手全时序模态弹窗 (遵循 DESIGN.md 工业弹窗体系) -->
    <div v-if="flowModalOpen" class="modal-backdrop" @click.self="closeFlowModal">
      <div class="modal-window modal-flow">
        <header class="modal-window__head">
          <div class="modal-title-group">
            <h3 class="modal-title">单箱握手全流程时序</h3>
            <span class="mono text-muted id-tag">追踪号: {{ activeCorrelationId }}</span>
          </div>
          <button type="button" class="modal-close-btn" @click="closeFlowModal">✕</button>
        </header>

        <div class="modal-window__body">
          <div v-if="flowLoading" class="modal-empty-state">正在追踪单箱全生命周期握手时序...</div>
          <div v-else-if="flowError" class="modal-empty-state text-danger">{{ flowError }}</div>
          <div v-else-if="flowItems.length === 0" class="modal-empty-state">未找到匹配的时序记录</div>
          <div v-else class="flow-timeline">
            <div
              v-for="(step, index) in flowItems"
              :key="step.logId"
              class="timeline-step"
              :class="{
                'step--rescue': step.status === 'Rescued',
                'step--failed': step.status === 'Failed',
              }"
            >
              <div class="step-axis">
                <div class="step-number" :class="`step-number--${formatStatusTone(step.status)}`">
                  {{ index + 1 }}
                </div>
                <div v-if="index < flowItems.length - 1" class="step-connector" />
              </div>

              <div class="step-card">
                <div class="step-card__head">
                  <div class="step-title">
                    <span class="step-name">{{ formatTypeLabel(step.interactionType) }}</span>
                    <span class="step-device mono"
                      >{{ step.deviceId }} · {{ formatStation(step.stationId) || '--' }}</span
                    >
                  </div>
                  <div class="step-right">
                    <span class="mono text-muted">{{ formatTime(step.occurredAtUtc) }}</span>
                    <StatusTag
                      :tone="formatStatusTone(step.status)"
                      :label="formatStatusLabel(step.status)"
                    />
                  </div>
                </div>

                <div class="step-card__details">
                  <div class="detail-row">
                    <span class="detail-k">总线流向:</span>
                    <span class="detail-v">{{ formatDirectionLabel(step.direction, step.deviceId) }}</span>
                  </div>
                  <div class="detail-row">
                    <span class="detail-k">执行耗时:</span>
                    <span class="detail-v mono font-bold">{{ step.durationMs }} ms</span>
                  </div>
                  <div v-if="step.barcode" class="detail-row">
                    <span class="detail-k">条码数据:</span>
                    <span class="detail-v mono highlight-code">{{ step.barcode }}</span>
                  </div>
                  <div class="detail-row">
                    <span class="detail-k">载荷概要:</span>
                    <span class="detail-v">{{ step.payloadSummary ?? '--' }}</span>
                  </div>
                </div>
              </div>
            </div>
          </div>
        </div>

        <footer class="modal-window__foot">
          <IndustrialButton variant="default" @click="closeFlowModal">关闭</IndustrialButton>
        </footer>
      </div>
    </div>

    <!-- 原始报文详情模态弹窗 -->
    <div v-if="payloadModalOpen && selectedItem" class="modal-backdrop" @click.self="closePayloadModal">
      <div class="modal-window modal-code">
        <header class="modal-window__head">
          <div class="modal-title-group">
            <h3 class="modal-title">通信报文详情</h3>
            <span class="text-muted">
              {{ selectedItem.deviceId }} · {{ formatTypeLabel(selectedItem.interactionType) }} ·
              {{ formatTime(selectedItem.occurredAtUtc) }}
            </span>
          </div>
          <button type="button" class="modal-close-btn" @click="closePayloadModal">✕</button>
        </header>

        <div class="modal-window__body">
          <div class="meta-banner mono">
            <div>
              <span>ID:</span> <b>{{ selectedItem.logId }}</b>
            </div>
            <div>
              <span>追踪号:</span> <b>{{ getTraceId(selectedItem) ?? '--' }}</b>
            </div>
            <div>
              <span>条码:</span> <b>{{ selectedItem.barcode ?? '--' }}</b>
            </div>
            <div>
              <span>耗时:</span> <b>{{ selectedItem.durationMs }} ms</b>
            </div>
          </div>

          <div class="code-viewer">
            <div class="code-viewer__bar">
              <span class="code-title">{{ selectedItem.rawData ? 'PLC 原始读取数据' : '交互详情' }}</span>
              <IndustrialButton variant="ghost" @click="copyPayload">
                {{ copyToast ? '已复制！' : '复制内容' }}
              </IndustrialButton>
            </div>
            <pre class="code-content mono">{{
              formatJsonPretty(selectedItem.rawData ?? selectedItem.detail ?? selectedItem.payloadSummary)
            }}</pre>
          </div>
        </div>

        <footer class="modal-window__foot">
          <IndustrialButton variant="default" @click="closePayloadModal">关闭</IndustrialButton>
        </footer>
      </div>
    </div>
  </div>
</template>

<style scoped>
.device-logs-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  width: 100%;
  height: 100%;
  min-width: 0;
  min-height: 0;
  box-sizing: border-box;
}

/* 顶部自动刷新控件 */
.auto-refresh-toggle {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  cursor: pointer;
  user-select: none;
  font-size: 12px;
  color: var(--dps-muted);
}

.auto-refresh-toggle input {
  position: absolute;
  opacity: 0;
  pointer-events: none;
}

.toggle-track {
  position: relative;
  width: 30px;
  height: 16px;
  background: var(--dps-border-strong);
  border-radius: 999px;
  transition: background 0.2s ease;
}

.toggle-track::after {
  content: '';
  position: absolute;
  top: 2px;
  left: 2px;
  width: 12px;
  height: 12px;
  background: var(--dps-surface);
  border-radius: 50%;
  transition: transform 0.2s ease;
}

.auto-refresh-toggle input:checked + .toggle-track {
  background: var(--dps-primary);
}

.auto-refresh-toggle input:checked + .toggle-track::after {
  transform: translateX(14px);
}

/* KPI 网格自适应 (4 等分网格) */
.kpi-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 8px;
}

.text-warn {
  color: var(--dps-warning) !important;
}

/* 筛选工具栏卡片 (严格 36px 标尺与纯净盒模型) */
.filter-card {
  padding: 10px 14px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius);
}

.filter-row {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.filter-field {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}

.filter-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-muted);
  white-space: nowrap;
}

.filter-select,
.filter-input {
  min-height: var(--dps-input-height, 36px);
  height: var(--dps-input-height, 36px);
  padding: 0 10px;
  font-size: 13px;
  color: var(--dps-text);
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius);
  outline: none;
  box-sizing: border-box;
  transition: border-color 0.15s ease;
}

.filter-select:focus,
.filter-input:focus {
  border-color: var(--dps-primary);
}

.search-field {
  flex: 1 1 180px;
}

.search-field .filter-input {
  width: 100%;
  min-width: 0;
}

.filter-actions {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  margin-left: auto;
}

/* 主数据表格卡片 */
.logs-card {
  flex: 1;
  min-height: 280px;
  display: flex;
  flex-direction: column;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius);
  overflow: hidden;
}

.logs-card__head {
  padding: 8px 14px;
  display: flex;
  align-items: center;
  background: var(--dps-surface-2);
  border-bottom: 1px solid var(--dps-border);
}

.table-title {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 13px;
  font-weight: 700;
  color: var(--dps-text);
}

.count-badge {
  font-size: 11px;
  color: var(--dps-muted);
  font-weight: 500;
}

.live-tag {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  font-size: 11px;
  font-weight: 600;
  color: var(--dps-success);
}

.live-dot {
  width: 6px;
  height: 6px;
  border-radius: 50%;
  background: var(--dps-success);
}

.grow {
  flex: 1;
}

.table-scroll-container {
  flex: 1;
  min-height: 0;
  width: 100%;
  overflow: auto;
}

/* 严格对齐 DPS 表格标准 */
.dps-table {
  width: 100%;
  border-collapse: collapse;
  text-align: left;
  font-size: 12px;
}

.dps-table th {
  position: sticky;
  top: 0;
  z-index: 2;
  padding: 8px 12px;
  font-size: 11px;
  font-weight: 600;
  color: var(--dps-muted);
  background: var(--dps-surface-2);
  border-bottom: 1px solid var(--dps-border);
  white-space: nowrap;
}

.dps-table td {
  padding: 8px 12px;
  color: var(--dps-text);
  border-bottom: 1px solid var(--dps-border);
  vertical-align: middle;
}

.table-row:hover {
  background: color-mix(in srgb, var(--dps-primary) 3%, var(--dps-surface));
}

.row--rescued {
  background: color-mix(in srgb, var(--dps-warning) 5%, transparent);
}

.row--failed {
  background: color-mix(in srgb, var(--dps-danger) 6%, transparent);
}

.col-device {
  white-space: nowrap;
}

.device-pill {
  display: inline-block;
  padding: 1px 5px;
  font-size: 11px;
  font-weight: 600;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border-strong);
  border-radius: 3px;
}

.station-pill {
  display: inline-block;
  margin-left: 6px;
  padding: 1px 5px;
  font-size: 11px;
  font-weight: 600;
  color: var(--dps-primary);
  background: color-mix(in srgb, var(--dps-primary) 8%, var(--dps-surface));
  border: 1px solid color-mix(in srgb, var(--dps-primary) 25%, transparent);
  border-radius: 3px;
}

.dir-text {
  font-size: 11px;
  color: var(--dps-muted);
}

.barcode-link {
  max-width: 12rem;
  overflow: hidden;
  padding: 0;
  border: 0;
  background: none;
  white-space: nowrap;
  text-overflow: ellipsis;
  color: var(--dps-primary);
  font-weight: 600;
  cursor: pointer;
  text-decoration: underline dotted;
}

.barcode-link:hover {
  color: var(--dps-primary-strong);
}

.duration-warn {
  color: var(--dps-warning);
  font-weight: 700;
}

.summary-truncate {
  max-width: 300px;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.row-actions {
  display: flex;
  align-items: center;
  gap: 5px;
}

.action-btn {
  height: 24px;
  padding: 0 7px;
  font-size: 11px;
  font-weight: 600;
  border-radius: 3px;
  cursor: pointer;
  border: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
  color: var(--dps-text);
  transition: all 0.15s ease;
}

.action-btn--flow {
  color: var(--dps-primary);
  border-color: color-mix(in srgb, var(--dps-primary) 35%, transparent);
  background: color-mix(in srgb, var(--dps-primary) 6%, var(--dps-surface));
}

.action-btn--flow:hover {
  background: color-mix(in srgb, var(--dps-primary) 14%, var(--dps-surface));
}

.action-btn--code:hover {
  background: var(--dps-surface-3);
}

.logs-card__footer {
  padding: 8px 14px;
  border-top: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

.mono {
  font-family: var(--dps-font-mono, monospace);
}

.font-bold {
  font-weight: 700;
}

.text-muted {
  color: var(--dps-muted);
}

.text-danger {
  color: var(--dps-danger);
}

.empty-cell {
  text-align: center;
  padding: 32px 14px;
  color: var(--dps-muted);
}

.error-banner {
  padding: 16px;
  text-align: center;
}

/* 模态弹窗系统 (严格符合 DESIGN.md) */
.modal-backdrop {
  position: fixed;
  inset: 0;
  background: rgb(0 0 0 / 45%);
  backdrop-filter: blur(2px);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
  padding: 16px;
  box-sizing: border-box;
}

.modal-window {
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: var(--dps-radius);
  box-shadow: var(--dps-shadow);
  display: flex;
  flex-direction: column;
  max-height: 85vh;
}

.modal-flow {
  width: 720px;
  max-width: 100%;
}

.modal-code {
  width: 660px;
  max-width: 100%;
}

.modal-window__head {
  padding: 10px 14px;
  background: var(--dps-surface-2);
  border-bottom: 1px solid var(--dps-border);
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.modal-title-group {
  display: flex;
  align-items: baseline;
  gap: 10px;
}

.modal-title {
  margin: 0;
  font-size: 15px;
  font-weight: 700;
  font-family: var(--dps-font-display);
  color: var(--dps-text);
}

.id-tag {
  font-size: 11px;
}

.modal-close-btn {
  background: transparent;
  border: none;
  font-size: 16px;
  color: var(--dps-muted);
  cursor: pointer;
  padding: 2px 6px;
}

.modal-close-btn:hover {
  color: var(--dps-text);
}

.modal-window__body {
  padding: 14px;
  overflow-y: auto;
}

.modal-window__foot {
  padding: 10px 14px;
  border-top: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
  display: flex;
  justify-content: flex-end;
}

.modal-empty-state {
  padding: 24px;
  text-align: center;
  color: var(--dps-muted);
  font-size: 13px;
}

/* 时间轴 */
.flow-timeline {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.timeline-step {
  display: flex;
  gap: 12px;
}

.step-axis {
  display: flex;
  flex-direction: column;
  align-items: center;
  width: 24px;
}

.step-number {
  width: 22px;
  height: 22px;
  border-radius: 50%;
  display: flex;
  align-items: center;
  justify-content: center;
  font-size: 10px;
  font-weight: 700;
  color: #fff;
  background: var(--dps-border-strong);
}

.step-number--success {
  background: var(--dps-success);
}

.step-number--warning {
  background: var(--dps-warning);
}

.step-number--danger {
  background: var(--dps-danger);
}

.step-number--info {
  background: var(--dps-info);
}

.step-connector {
  flex: 1;
  width: 2px;
  background: var(--dps-border);
  margin: 3px 0;
}

.step-card {
  flex: 1;
  padding: 10px 12px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius);
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.step--rescue .step-card {
  border-color: color-mix(in srgb, var(--dps-warning) 40%, transparent);
  background: color-mix(in srgb, var(--dps-warning) 5%, var(--dps-surface));
}

.step--failed .step-card {
  border-color: color-mix(in srgb, var(--dps-danger) 40%, transparent);
  background: color-mix(in srgb, var(--dps-danger) 5%, var(--dps-surface));
}

.step-card__head {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.step-title {
  display: flex;
  align-items: baseline;
  gap: 6px;
}

.step-name {
  font-size: 13px;
  font-weight: 700;
  color: var(--dps-text);
}

.step-device {
  font-size: 11px;
  color: var(--dps-muted);
}

.step-right {
  display: flex;
  align-items: center;
  gap: 6px;
}

.step-card__details {
  display: flex;
  flex-direction: column;
  gap: 3px;
  font-size: 12px;
}

.detail-row {
  display: flex;
  gap: 6px;
}

.detail-k {
  color: var(--dps-muted);
  width: 60px;
  flex-shrink: 0;
}

.detail-v {
  color: var(--dps-text);
  word-break: break-all;
}

.highlight-code {
  color: var(--dps-primary);
  font-weight: 700;
}

/* 报文查看器 */
.meta-banner {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 6px;
  padding: 8px 10px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius);
  font-size: 11px;
  margin-bottom: 10px;
}

.meta-banner > div {
  min-width: 0;
  overflow-wrap: anywhere;
}

.meta-banner span {
  color: var(--dps-muted);
}

.meta-banner b {
  color: var(--dps-text);
  margin-left: 4px;
}

.code-viewer {
  display: flex;
  flex-direction: column;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius);
  overflow: hidden;
}

.code-viewer__bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 6px 10px;
  background: var(--dps-surface-3);
  border-bottom: 1px solid var(--dps-border);
}

.code-title {
  font-size: 11px;
  font-weight: 600;
  color: var(--dps-muted);
}

.code-content {
  margin: 0;
  padding: 10px;
  max-height: 360px;
  overflow-y: auto;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  font-size: 11px;
  line-height: 1.5;
  color: var(--dps-text);
}
</style>
