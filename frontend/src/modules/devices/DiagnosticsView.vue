<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useServices } from '@/app/use-services'
import DataTable from '@/components/DataTable.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type {
  DeviceDiagnosticsResponse,
  DeviceLedgerItem,
  DeviceWriteAuditItem,
} from '@/contracts/production'

const services = useServices()

const devices = ref<DeviceLedgerItem[]>([])
const selectedDeviceId = ref<string>('')
const diagnostics = ref<DeviceDiagnosticsResponse | null>(null)
const loadingDevices = ref(false)
const polling = ref(false)
const pollError = ref<string | null>(null)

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

onMounted(async () => {
  await loadDeviceList()
  if (devices.value.length > 0 && !selectedDeviceId.value) {
    selectedDeviceId.value = devices.value[0]?.deviceId ?? ''
  }
})

onBeforeUnmount(() => {
  stopPolling()
})

watch(selectedDeviceId, (newId) => {
  stopPolling()
  diagnostics.value = null
  pollError.value = null
  if (newId) {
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
      // 如果是被我们主动 abort，不报错误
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
        <p>提供设备通信通道底层运行指标、故障诊断信息与写操作安全审计日志。</p>
      </div>
      <div class="page-actions">
        <RouterLink class="page-link" to="/devices">设备台账</RouterLink>
        <RouterLink class="page-link" to="/observability">通信观测</RouterLink>
      </div>
    </header>

    <div class="diagnostics-layout">
      <!-- 左侧设备选择树/列表 -->
      <aside class="card device-nav">
        <header class="device-nav__head">
          <span>设备列表</span>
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
              <div class="overview-indicator">
                <span v-if="polling" class="polling-indicator">更新中…</span>
              </div>
            </header>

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

          <!-- 写操作审计历史 -->
          <section class="card audit-card">
            <header class="card__head">
              <h3>最近写操作与控制审计记录</h3>
              <small>显示最近 50 条操作记录</small>
            </header>

            <div v-if="diagnostics.latestWriteAudits.length === 0" class="empty-state-mini">
              暂无针对该设备的历史写操作审计日志。
            </div>

            <DataTable
              v-else
              :columns="auditColumns"
              :rows="diagnostics.latestWriteAudits as AuditRow[]"
              row-key="auditId"
            >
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

.polling-indicator {
  font-size: 12px;
  color: var(--dps-muted);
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

.audit-card {
  padding: 0;
  overflow: hidden;
}

.audit-card .card__head {
  padding: 12px 16px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  border-bottom: 1px solid var(--dps-border);
}

.audit-card .card__head h3 {
  margin: 0;
  font-size: 15px;
}

.empty-state-mini {
  padding: 24px;
  text-align: center;
  color: var(--dps-muted);
  font-size: 13px;
}

.text-danger {
  color: var(--dps-danger);
}
</style>
