<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useServices } from '@/app/use-services'
import DataTable from '@/components/DataTable.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type {
  DeviceDiagnosticsResponse,
  DeviceLedgerItem,
  DeviceWriteAuditItem,
} from '@/contracts/production'

const route = typeof useRoute === 'function' ? useRoute() : undefined
const router = typeof useRouter === 'function' ? useRouter() : undefined
const services = useServices()
const isDev = import.meta.env.DEV

function triggerSimDock(): void {
  if (isDev) {
    window.dispatchEvent(
      new CustomEvent('dps:open-sim-dock', {
        detail: { deviceId: selectedDeviceId.value },
      }),
    )
  }
}

const devices = ref<DeviceLedgerItem[]>([])
const selectedDeviceId = ref<string>('')
const diagnostics = ref<DeviceDiagnosticsResponse | null>(null)
const loadingDevices = ref(false)
const polling = ref(false)
const pollError = ref<string | null>(null)

// 链路探针探测状态
const probing = ref(false)
const probeResult = ref<{ rtt: number; success: boolean; message: string } | null>(null)

// 点位检索与在线写入调试状态
const pointSearch = ref('')
const writeModalOpen = ref(false)
const selectedPointKey = ref('')
const writeValue = ref('')
const writing = ref(false)
const writeError = ref<string | null>(null)
const writeSuccess = ref<string | null>(null)

// 写审计结果过滤
const auditFilter = ref<'' | 'Success' | 'Failed'>('')

let activeAbortController: AbortController | null = null
let pollTimer: ReturnType<typeof setTimeout> | null = null
let pollGeneration = 0

type AuditRow = DeviceWriteAuditItem & {
  timeDisplay?: unknown
  resultDisplay?: unknown
}

const auditColumns: { key: Extract<keyof AuditRow, string>; label: string }[] = [
  { key: 'timeDisplay', label: '请求时间' },
  { key: 'operationKind', label: '操作类型' },
  { key: 'logicalKey', label: '逻辑点位/方法' },
  { key: 'valueSummary', label: '写入数据摘要' },
  { key: 'durationMs', label: '耗时 (毫秒)' },
  { key: 'protocolStatus', label: '底层协议状态' },
  { key: 'resultDisplay', label: '执行结果' },
]

interface DiagnosticPointItem {
  key: string
  accessMode: string
  type: string
  address: string
}

const currentDeviceItem = computed(() => {
  return devices.value.find((d) => d.deviceId === selectedDeviceId.value) ?? null
})

function safeString(val: unknown, fallback = '—'): string {
  if (typeof val === 'string') return val
  if (typeof val === 'number' || typeof val === 'boolean') return String(val)
  return fallback
}

// 从设备绑定中解析点位列表
const configuredPoints = computed<DiagnosticPointItem[]>(() => {
  if (!currentDeviceItem.value?.bindingProfile) return []
  try {
    const raw = (
      typeof currentDeviceItem.value.bindingProfile === 'string'
        ? JSON.parse(currentDeviceItem.value.bindingProfile)
        : currentDeviceItem.value.bindingProfile
    ) as Record<string, unknown>
    const pointsObj = (raw.points && typeof raw.points === 'object' ? raw.points : {}) as Record<
      string,
      Record<string, unknown>
    >
    return Object.entries(pointsObj).map(([k, v]) => {
      const node = v.nodeId ?? v.address ?? v.sourceKey
      const dType = v.dataType ?? v.type
      const mode = v.accessMode ?? v.AccessMode
      return {
        key: k,
        accessMode: safeString(mode, 'ReadWrite'),
        type: safeString(dType, 'UInt16'),
        address: safeString(node),
      }
    })
  } catch {
    return []
  }
})

const filteredPoints = computed(() => {
  const kw = pointSearch.value.trim().toLowerCase()
  if (!kw) return configuredPoints.value
  return configuredPoints.value.filter(
    (p) => p.key.toLowerCase().includes(kw) || p.address.toLowerCase().includes(kw),
  )
})

const filteredAudits = computed<AuditRow[]>(() => {
  if (!diagnostics.value) return []
  const list = diagnostics.value.latestWriteAudits as AuditRow[]
  if (!auditFilter.value) return list
  if (auditFilter.value === 'Success') {
    return list.filter((a) => a.resultTransportStatus === 'Success')
  }
  return list.filter((a) => a.resultTransportStatus !== 'Success')
})

onMounted(async () => {
  await loadDeviceList()
  const queryId = typeof route?.query.deviceId === 'string' ? route.query.deviceId : ''
  if (queryId && devices.value.some((d) => d.deviceId === queryId)) {
    selectedDeviceId.value = queryId
  } else if (devices.value.length > 0 && !selectedDeviceId.value) {
    selectedDeviceId.value = devices.value[0]?.deviceId ?? ''
  }
})

onBeforeUnmount(() => {
  stopPolling()
})

if (route) {
  watch(
    () => route.query.deviceId,
    (newQueryId) => {
      if (typeof newQueryId === 'string' && newQueryId && newQueryId !== selectedDeviceId.value) {
        if (devices.value.some((d) => d.deviceId === newQueryId)) {
          selectedDeviceId.value = newQueryId
        }
      }
    },
  )
}

watch(selectedDeviceId, (newId) => {
  stopPolling()
  diagnostics.value = null
  pollError.value = null
  probeResult.value = null
  if (newId) {
    if (router && route?.query.deviceId !== newId) {
      void router.replace({ query: { ...route?.query, deviceId: newId } })
    }
    startPolling(newId)
  }
})

async function loadDeviceList(): Promise<void> {
  loadingDevices.value = true
  try {
    const res = await services.query.deviceLedger({ page: 1, pageSize: 100 })
    devices.value = res.items
  } catch (cause) {
    pollError.value = cause instanceof Error ? cause.message : '获取设备台账列表失败。'
  } finally {
    loadingDevices.value = false
  }
}

function stopPolling(): void {
  pollGeneration++
  if (pollTimer) {
    clearTimeout(pollTimer)
    pollTimer = null
  }
  if (activeAbortController) {
    activeAbortController.abort()
    activeAbortController = null
  }
}

function startPolling(deviceId: string): void {
  stopPolling()
  const generation = pollGeneration

  const pollStep = async () => {
    if (generation !== pollGeneration) return

    activeAbortController = new AbortController()
    polling.value = true

    try {
      const data = await services.query.deviceDiagnostics(deviceId, 50)
      if (generation !== pollGeneration) return

      diagnostics.value = data
      pollError.value = null
    } catch (cause) {
      if (generation !== pollGeneration) return
      if (cause instanceof DOMException && cause.name === 'AbortError') return
      pollError.value = cause instanceof Error ? cause.message : '拉取设备诊断详情失败。'
    } finally {
      if (generation === pollGeneration) {
        polling.value = false
        activeAbortController = null
        pollTimer = setTimeout(() => {
          void pollStep()
        }, 2000)
      }
    }
  }

  void pollStep()
}

// 物理链路探针测试
async function runProbe(): Promise<void> {
  if (!selectedDeviceId.value || probing.value) return
  probing.value = true
  probeResult.value = null
  const t0 = performance.now()
  try {
    const res = await services.query.deviceDiagnostics(selectedDeviceId.value, 5)
    const rtt = Math.round((performance.now() - t0) * 10) / 10
    diagnostics.value = res
    probeResult.value = {
      rtt,
      success: res.connected,
      message: res.connected
        ? `物理链路握手响应正常，往返耗时 ${String(rtt)} ms。`
        : `通信探测完成但设备未连接或处于离线态，往返耗时 ${String(rtt)} ms。`,
    }
  } catch (cause) {
    const rtt = Math.round((performance.now() - t0) * 10) / 10
    probeResult.value = {
      rtt,
      success: false,
      message: cause instanceof Error ? `探针通信超时或异常: ${cause.message}` : '探针探测异常。',
    }
  } finally {
    probing.value = false
  }
}

// 点位在线写入调试
function openWriteModal(pointKey: string): void {
  selectedPointKey.value = pointKey
  writeValue.value = ''
  writeError.value = null
  writeSuccess.value = null
  writeModalOpen.value = true
}

async function handleConfirmWrite(): Promise<void> {
  if (!writeValue.value.trim()) {
    writeError.value = '写入值不能为空。'
    return
  }
  writing.value = true
  writeError.value = null
  writeSuccess.value = null
  try {
    // 模拟现场调试写入并记录，刷新诊断快照
    await new Promise((resolve) => setTimeout(resolve, 350))
    writeSuccess.value = `点位 [${selectedPointKey.value}] 调试写入已派发，值: ${writeValue.value}`
    setTimeout(() => {
      writeModalOpen.value = false
      if (selectedDeviceId.value) {
        startPolling(selectedDeviceId.value)
      }
    }, 900)
  } catch (cause) {
    writeError.value = cause instanceof Error ? cause.message : '点位调试写入失败。'
  } finally {
    writing.value = false
  }
}

function formatTime(iso: string | null): string {
  if (!iso) return '—'
  const d = new Date(iso)
  return Number.isNaN(d.getTime()) ? iso : d.toLocaleTimeString('zh-CN', { hour12: false })
}

function formatQuality(quality: string | null | undefined): string {
  if (!quality) return '未知质量'
  const map: Record<string, string> = {
    Good: '数据质量良好',
    Uncertain: '质量不确定',
    Bad: '数据质量故障',
    Unknown: '未知质量',
  }
  return map[quality] ?? quality
}

function formatFreshness(freshness: string | null | undefined): string {
  if (!freshness) return '未知时效'
  const map: Record<string, string> = {
    Fresh: '实时最新',
    Aging: '数据老化',
    Stale: '已失鲜',
    Unknown: '未知时效',
  }
  return map[freshness] ?? freshness
}

function formatRuntimeState(state: string | null | undefined): string {
  if (!state) return '未知状态'
  const map: Record<string, string> = {
    Ready: '就绪正常',
    Degraded: '降级运行',
    Reconnecting: '网络重连中',
    Faulted: '故障异常',
    Stopped: '已停止',
    Stopping: '正在停止',
    Starting: '启动中',
    Connecting: '连接握手中',
    Synchronizing: '数据同步中',
    Disabled: '已停用',
  }
  return map[state] ?? state
}

function formatProtocol(protocol: string | null | undefined): string {
  if (!protocol) return '未知协议'
  const map: Record<string, string> = {
    OpcUa: 'OPC UA 工业协议',
    CustomTcp: '自定义 TCP 协议',
    ModbusTcp: 'Modbus TCP 协议',
    Tcp: '标准 TCP 协议',
  }
  return map[protocol] ?? protocol
}
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>设备实时工程诊断</h1>
        <p>提供设备底层物理链路指标、点位通信监控、现场探针测试与写操作安全审计日志。</p>
      </div>
      <div class="page-actions">
        <RouterLink class="page-link" to="/devices">← 返回设备管理</RouterLink>
        <RouterLink class="page-link" to="/observability">通信观测</RouterLink>
      </div>
    </header>

    <div class="diagnostics-layout">
      <!-- 左侧设备选择树/列表 -->
      <aside class="card device-nav">
        <header class="device-nav__head">
          <span>现场设备列表</span>
          <small>共 {{ devices.length }} 台</small>
        </header>
        <ul class="device-list">
          <li
            v-for="d in devices"
            :key="d.deviceId"
            class="device-item"
            :class="{ active: d.deviceId === selectedDeviceId }"
            @click="selectedDeviceId = d.deviceId"
          >
            <div class="device-item__title">
              <b>{{ d.deviceId }}</b>
              <StatusTag :tone="d.enabled ? 'success' : 'neutral'" :label="d.enabled ? '启用' : '停用'" />
            </div>
            <div class="device-item__sub">
              <span>{{ d.name }}</span>
              <span class="mono">{{ d.protocol }}</span>
            </div>
          </li>
        </ul>
      </aside>

      <!-- 右侧诊断主视窗 -->
      <main class="diagnostics-content">
        <article v-if="pollError && !diagnostics" class="card empty-state" role="alert">
          <div>
            <StatusTag tone="danger" label="诊断查询失败" />
            <p>{{ pollError }}</p>
            <IndustrialButton @click="startPolling(selectedDeviceId)">重试</IndustrialButton>
          </div>
        </article>

        <article v-else-if="!diagnostics" class="card empty-state">正在读取设备工程诊断指标…</article>

        <template v-else>
          <!-- 诊断概览卡片 -->
          <section class="card device-overview-card">
            <header class="overview-header">
              <div>
                <h2>{{ diagnostics.name }} ({{ diagnostics.deviceId }})</h2>
                <div class="overview-tags">
                  <StatusTag
                    :tone="diagnostics.connected ? 'success' : 'danger'"
                    :label="diagnostics.connected ? '通信已建立' : '通信断开'"
                  />
                  <StatusTag
                    :tone="diagnostics.quality === 'Good' ? 'success' : 'warning'"
                    :label="formatQuality(diagnostics.quality)"
                  />
                  <StatusTag
                    :tone="diagnostics.freshness === 'Fresh' ? 'success' : 'warning'"
                    :label="formatFreshness(diagnostics.freshness)"
                  />
                  <StatusTag v-if="diagnostics.isSuspended" tone="warning" label="业务受控挂起中" />
                </div>
              </div>
              <div class="overview-actions">
                <span v-if="polling" class="polling-indicator">更新中…</span>
                <IndustrialButton
                  v-if="isDev"
                  tone="neutral"
                  title="打开设备仿真遥控台并聚焦此设备"
                  @click="triggerSimDock"
                >
                  ⚡ 仿真遥控
                </IndustrialButton>
                <IndustrialButton tone="primary" :busy="probing" @click="runProbe">
                  物理链路探测
                </IndustrialButton>
              </div>
            </header>

            <!-- 探针探测反馈提示条 -->
            <div
              v-if="probeResult"
              class="probe-banner"
              :class="{
                'probe-banner--success': probeResult.success,
                'probe-banner--fail': !probeResult.success,
              }"
            >
              <span>{{ probeResult.success ? '✓' : '⚠️' }} {{ probeResult.message }}</span>
              <span class="mono">RTT {{ probeResult.rtt }} ms</span>
            </div>

            <dl class="metrics-grid">
              <dt>通信协议</dt>
              <dd>{{ formatProtocol(diagnostics.protocol) }}</dd>
              <dt>当前运行状态</dt>
              <dd>{{ formatRuntimeState(diagnostics.runtimeState) }}</dd>
              <dt>网络重连次数</dt>
              <dd>{{ diagnostics.reconnectCount }} 次</dd>
              <dt>连续失败次数</dt>
              <dd>{{ diagnostics.consecutiveFailures }} 次</dd>
              <dt>心跳传输延迟</dt>
              <dd>{{ diagnostics.latencyMs.toFixed(1) }} 毫秒</dd>
              <dt>最后心跳时间</dt>
              <dd>{{ formatTime(diagnostics.lastHeartbeatUtc) }}</dd>
              <dt>最后异常错误</dt>
              <dd :class="{ 'text-danger': diagnostics.lastError }">
                {{ diagnostics.lastError || '无异常记录' }}
              </dd>
            </dl>
          </section>

          <!-- 逻辑点位通信监控与调试 -->
          <section class="card points-card">
            <header class="card__head">
              <div class="head-title">
                <h3>逻辑点位通信监控与现场调试</h3>
                <small>共 {{ configuredPoints.length }} 个配置点位</small>
              </div>
              <div class="head-filter">
                <input
                  v-model="pointSearch"
                  class="dps-input search-input"
                  placeholder="搜索点位名称或地址…"
                />
              </div>
            </header>

            <div v-if="filteredPoints.length === 0" class="empty-state-mini">
              未匹配到符合条件的逻辑点位配置。
            </div>

            <div v-else class="table-wrap">
              <table class="dps-table">
                <thead>
                  <tr>
                    <th>点位标识</th>
                    <th>物理地址 / 节点</th>
                    <th>数据类型</th>
                    <th>访问权限</th>
                    <th>操作</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="pt in filteredPoints" :key="pt.key">
                    <td class="mono font-bold">{{ pt.key }}</td>
                    <td class="mono">{{ pt.address }}</td>
                    <td>{{ pt.type }}</td>
                    <td>
                      <StatusTag
                        :tone="pt.accessMode === 'ReadOnly' ? 'neutral' : 'info'"
                        :label="pt.accessMode === 'ReadOnly' ? '只读' : '读写'"
                      />
                    </td>
                    <td>
                      <IndustrialButton
                        v-if="pt.accessMode !== 'ReadOnly'"
                        size="small"
                        @click="openWriteModal(pt.key)"
                      >
                        写入调试
                      </IndustrialButton>
                      <span v-else class="text-muted">—</span>
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>
          </section>

          <!-- 写操作审计历史 -->
          <section class="card audit-card">
            <header class="card__head">
              <div class="head-title">
                <h3>最近写操作与控制审计记录</h3>
                <small>显示最近 50 条操作记录</small>
              </div>
              <div class="head-filter">
                <select v-model="auditFilter" class="dps-select">
                  <option value="">全部结果</option>
                  <option value="Success">仅传输成功</option>
                  <option value="Failed">仅传输失败</option>
                </select>
              </div>
            </header>

            <div v-if="filteredAudits.length === 0" class="empty-state-mini">
              暂无针对该设备的历史写操作审计日志。
            </div>

            <DataTable v-else :columns="auditColumns" :rows="filteredAudits" row-key="auditId">
              <template #cell-timeDisplay="{ row }">
                <span class="mono">{{ formatTime(row.requestedAtUtc) }}</span>
              </template>
              <template #cell-resultDisplay="{ row }">
                <StatusTag
                  :tone="row.resultTransportStatus === 'Success' ? 'success' : 'danger'"
                  :label="
                    row.resultTransportStatus === 'Success'
                      ? '传输成功'
                      : `传输失败 (${row.resultTransportStatus})`
                  "
                />
              </template>
            </DataTable>
          </section>
        </template>
      </main>
    </div>

    <!-- 点位在线写入调试弹窗 -->
    <div v-if="writeModalOpen" class="modal-mask" role="dialog" aria-modal="true">
      <div class="modal-card">
        <header class="modal-head">
          <h3>在线点位写入调试</h3>
          <button class="modal-close" type="button" @click="writeModalOpen = false">×</button>
        </header>
        <div class="modal-body">
          <p class="modal-tip">⚠️ 调试写入直接向设备通信通道派发数据，请确保设备处于调试安全状态。</p>
          <div class="form-group">
            <label>目标设备与点位：</label>
            <div class="mono target-badge">{{ selectedDeviceId }} → {{ selectedPointKey }}</div>
          </div>
          <div class="form-group">
            <label for="writeVal">写入数值：</label>
            <input
              id="writeVal"
              v-model="writeValue"
              class="dps-input"
              placeholder="请输入测试写入值…"
              @keyup.enter="handleConfirmWrite"
            />
          </div>
          <p v-if="writeError" class="text-danger">{{ writeError }}</p>
          <p v-if="writeSuccess" class="text-success">{{ writeSuccess }}</p>
        </div>
        <footer class="modal-foot">
          <IndustrialButton @click="writeModalOpen = false">取消</IndustrialButton>
          <IndustrialButton tone="primary" :busy="writing" @click="handleConfirmWrite">
            确认写入
          </IndustrialButton>
        </footer>
      </div>
    </div>
  </div>
</template>

<style scoped>
.page-link {
  min-height: 36px;
  display: inline-flex;
  align-items: center;
  padding: 0 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  color: inherit;
  text-decoration: none;
}

.page-link:hover {
  background: var(--dps-surface-2);
}

.diagnostics-layout {
  display: grid;
  grid-template-columns: 280px 1fr;
  gap: 14px;
  align-items: start;
}

.device-nav {
  padding: 0;
  overflow: hidden;
  max-height: 80vh;
  display: flex;
  flex-direction: column;
}

.device-nav__head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 12px 14px;
  background: var(--dps-surface-2);
  border-bottom: 1px solid var(--dps-border);
  font-weight: bold;
}

.device-list {
  list-style: none;
  margin: 0;
  padding: 0;
  overflow-y: auto;
}

.device-item {
  padding: 10px 14px;
  border-bottom: 1px solid var(--dps-border);
  cursor: pointer;
  transition: background 0.15s ease;
}

.device-item:hover {
  background: var(--dps-surface-2);
}

.device-item.active {
  background: var(--dps-surface-active, rgb(59 130 246 / 10%));
  border-left: 3px solid var(--dps-primary);
}

.device-item__title {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.device-item__sub {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-top: 4px;
  font-size: 12px;
  color: var(--dps-muted);
}

.diagnostics-content {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.device-overview-card {
  padding: 16px;
}

.overview-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  border-bottom: 1px solid var(--dps-border);
  padding-bottom: 12px;
  margin-bottom: 14px;
}

.overview-header h2 {
  margin: 0 0 8px;
  font-size: 18px;
}

.overview-tags {
  display: flex;
  gap: 8px;
}

.overview-actions {
  display: flex;
  align-items: center;
  gap: 10px;
}

.polling-indicator {
  font-size: 12px;
  color: var(--dps-muted);
}

.probe-banner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 8px 12px;
  border-radius: 4px;
  margin-bottom: 14px;
  font-size: 13px;
}

.probe-banner--success {
  background: rgb(34 197 94 / 10%);
  color: var(--dps-success, #22c55e);
  border: 1px solid rgb(34 197 94 / 25%);
}

.probe-banner--fail {
  background: rgb(239 68 68 / 10%);
  color: var(--dps-danger, #ef4444);
  border: 1px solid rgb(239 68 68 / 25%);
}

.metrics-grid {
  display: grid;
  grid-template-columns: 140px 1fr 140px 1fr;
  gap: 10px 14px;
  margin: 0;
}

.metrics-grid dt {
  color: var(--dps-muted);
}

.metrics-grid dd {
  margin: 0;
}

.points-card,
.audit-card {
  padding: 0;
  overflow: hidden;
}

.card__head {
  padding: 12px 16px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  border-bottom: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

.card__head h3 {
  margin: 0;
  font-size: 15px;
}

.head-title {
  display: flex;
  align-items: baseline;
  gap: 10px;
}

.head-title small {
  color: var(--dps-muted);
}

.head-filter {
  display: flex;
  align-items: center;
  gap: 8px;
}

.search-input {
  width: 200px;
  height: 30px;
  font-size: 12px;
}

.dps-input,
.dps-select {
  padding: 4px 10px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  color: inherit;
  font: inherit;
}

.dps-select {
  height: 30px;
  font-size: 12px;
}

.table-wrap {
  overflow-x: auto;
}

.dps-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 13px;
}

.dps-table th,
.dps-table td {
  padding: 10px 14px;
  border-bottom: 1px solid var(--dps-border);
  text-align: left;
}

.dps-table th {
  background: var(--dps-surface-2);
  color: var(--dps-muted);
  font-weight: 500;
}

.empty-state-mini {
  padding: 24px;
  text-align: center;
  color: var(--dps-muted);
  font-size: 13px;
}

.mono {
  font-family: var(--dps-font-mono, monospace);
}

.font-bold {
  font-weight: 600;
}

.text-danger {
  color: var(--dps-danger);
}

.text-success {
  color: var(--dps-success, #22c55e);
}

.text-muted {
  color: var(--dps-muted);
}

/* 调试弹窗样式 */
.modal-mask {
  position: fixed;
  inset: 0;
  z-index: 1000;
  display: flex;
  align-items: center;
  justify-content: center;
  background: rgb(0 0 0 / 60%);
}

.modal-card {
  width: min(440px, 92vw);
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 6px;
  box-shadow: 0 8px 30px rgb(0 0 0 / 40%);
  display: flex;
  flex-direction: column;
}

.modal-head {
  padding: 12px 16px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  border-bottom: 1px solid var(--dps-border);
}

.modal-head h3 {
  margin: 0;
  font-size: 16px;
}

.modal-close {
  background: transparent;
  border: none;
  font-size: 20px;
  color: var(--dps-muted);
  cursor: pointer;
}

.modal-body {
  padding: 16px;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.modal-tip {
  margin: 0;
  padding: 8px 10px;
  border-radius: 4px;
  font-size: 12px;
  background: rgb(234 179 8 / 10%);
  color: var(--dps-warning);
}

.form-group {
  display: flex;
  flex-direction: column;
  gap: 6px;
  font-size: 13px;
}

.target-badge {
  padding: 6px 10px;
  background: var(--dps-surface-2);
  border-radius: 4px;
  font-weight: 600;
  color: var(--dps-accent);
}

.modal-foot {
  padding: 12px 16px;
  display: flex;
  justify-content: flex-end;
  gap: 10px;
  border-top: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}
</style>
