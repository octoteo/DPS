<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'

interface SimDeviceInfo {
  id: string
  type: string
  port: number
  running: boolean
  injectedFaults: string[]
}

interface SimStatusResponse {
  isReady: boolean
  serverEpoch: string
  devices: SimDeviceInfo[]
}

const SIM_API_BASE = 'http://127.0.0.1:15000'

const isExpanded = ref(false)
const isConnected = ref(false)
const isBusy = ref(false)
const statusData = ref<SimStatusResponse | null>(null)
const lastCheckedAt = ref<Date | null>(null)
const focusedDeviceId = ref<string>('')
const messageBanner = ref<{ type: 'success' | 'danger' | 'info'; text: string } | null>(null)

// 点位动态注入模态框状态
const setModal = ref({
  open: false,
  deviceId: '',
  path: '',
  value: '',
  dataType: 'auto',
  busy: false,
  error: '',
  success: '',
})

function formatFaultTag(fault: string): string {
  const [kindRaw, param] = fault.split('=')
  const kind = (kindRaw || '').toLowerCase()
  switch (kind) {
    case 'bad':
      return '坏质量'
    case 'uncertain':
      return '不确定质量'
    case 'stop':
      return '已停机'
    case 'delay':
    case 'latency':
      return param ? `延迟 ${param}ms` : '响应延迟'
    case 'exception':
      return param ? `异常码 0x${param}` : '异常响应'
    case 'silent':
    case 'timeout':
      return '请求超时'
    case 'noreply':
      return param ? `丢弃 ${param} 次应答` : '丢弃应答'
    case 'garbage':
      return '非法报文'
    case 'duplicate':
      return '重复应答'
    case 'split':
      return param ? `分包延迟 ${param}ms` : '分包粘连'
    case 'sticky':
      return '粘包'
    case 'disconnect':
      return '瞬时断开'
    default:
      return fault
  }
}

let pollTimer: ReturnType<typeof setInterval> | null = null

function showMessage(type: 'success' | 'danger' | 'info', text: string): void {
  messageBanner.value = { type, text }
  setTimeout(() => {
    if (messageBanner.value?.text === text) {
      messageBanner.value = null
    }
  }, 4000)
}

async function fetchStatus(): Promise<void> {
  try {
    const res = await fetch(`${SIM_API_BASE}/api/sim/status`, {
      method: 'GET',
      headers: { Accept: 'application/json' },
    })
    if (!res.ok) {
      throw new Error(`HTTP ${String(res.status)}`)
    }
    const data = (await res.json()) as SimStatusResponse
    statusData.value = data
    isConnected.value = true
    lastCheckedAt.value = new Date()
  } catch {
    isConnected.value = false
    statusData.value = null
  }
}

async function handleInjectFault(deviceId: string, kind: string, delayMs?: number): Promise<void> {
  isBusy.value = true
  try {
    const res = await fetch(`${SIM_API_BASE}/api/sim/fault`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ deviceId, kind, delayMs }),
    })
    if (!res.ok) throw new Error(`HTTP ${String(res.status)}`)
    showMessage('success', `设备 ${deviceId} 已注入故障：${kind}`)
    await fetchStatus()
  } catch (err) {
    showMessage('danger', `注入故障失败：${err instanceof Error ? err.message : '网络异常'}`)
  } finally {
    isBusy.value = false
  }
}

async function handleResume(deviceId: string): Promise<void> {
  isBusy.value = true
  try {
    const res = await fetch(`${SIM_API_BASE}/api/sim/resume`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ deviceId }),
    })
    if (!res.ok) throw new Error(`HTTP ${String(res.status)}`)
    showMessage('success', `设备 ${deviceId} 故障已恢复`)
    await fetchStatus()
  } catch (err) {
    showMessage('danger', `恢复失败：${err instanceof Error ? err.message : '网络异常'}`)
  } finally {
    isBusy.value = false
  }
}

async function handleResumeAll(): Promise<void> {
  if (!statusData.value) return
  isBusy.value = true
  try {
    const faultyDevices = statusData.value.devices.filter((d) => d.injectedFaults.length > 0 || !d.running)
    if (faultyDevices.length === 0) {
      showMessage('info', '当前没有处于故障或停机状态的虚拟设备')
      return
    }

    const failures: { id: string; msg: string }[] = []
    let successCount = 0

    for (const d of faultyDevices) {
      try {
        const res = await fetch(`${SIM_API_BASE}/api/sim/resume`, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ deviceId: d.id }),
        })
        const body = (await res.json().catch(() => ({}))) as {
          success?: boolean
          ok?: boolean
          message?: string
          error?: string
        }
        if (!res.ok || body.success === false || body.ok === false) {
          failures.push({ id: d.id, msg: body.message || body.error || `HTTP ${String(res.status)}` })
        } else {
          successCount++
        }
      } catch (err) {
        failures.push({ id: d.id, msg: err instanceof Error ? err.message : '网络异常' })
      }
    }

    if (failures.length === 0) {
      showMessage('success', `已成功恢复全部 ${String(successCount)} 台虚拟设备`)
    } else if (successCount > 0) {
      const errDetails = failures.map((f) => `${f.id}: ${f.msg}`).join('；')
      showMessage(
        'danger',
        `部分设备恢复失败（${String(successCount)} 成功，${String(failures.length)} 失败：${errDetails}）`,
      )
    } else {
      const errDetails = failures.map((f) => `${f.id}: ${f.msg}`).join('；')
      showMessage('danger', `一键恢复全部失败（${String(failures.length)} 台失败：${errDetails}）`)
    }

    await fetchStatus()
  } catch (err) {
    showMessage('danger', `一键恢复执行异常：${err instanceof Error ? err.message : '网络异常'}`)
  } finally {
    isBusy.value = false
  }
}

async function handleRestart(deviceId: string): Promise<void> {
  isBusy.value = true
  try {
    const res = await fetch(`${SIM_API_BASE}/api/sim/restart`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ deviceId }),
    })
    if (!res.ok) throw new Error(`HTTP ${String(res.status)}`)
    showMessage('success', `设备 ${deviceId} 模拟重启成功`)
    await fetchStatus()
  } catch (err) {
    showMessage('danger', `模拟重启失败：${err instanceof Error ? err.message : '网络异常'}`)
  } finally {
    isBusy.value = false
  }
}

function openSetModal(deviceId: string, defaultPath = ''): void {
  setModal.value = {
    open: true,
    deviceId,
    path: defaultPath,
    value: '',
    dataType: 'auto',
    busy: false,
    error: '',
    success: '',
  }
}

async function submitSetModal(): Promise<void> {
  if (!setModal.value.path.trim()) {
    setModal.value.error = '点位路径不能为空'
    return
  }
  setModal.value.busy = true
  setModal.value.error = ''
  setModal.value.success = ''
  try {
    const payload: { deviceId: string; path: string; value: string; dataType?: string } = {
      deviceId: setModal.value.deviceId,
      path: setModal.value.path.trim(),
      value: setModal.value.value,
    }
    if (setModal.value.dataType && setModal.value.dataType !== 'auto') {
      payload.dataType = setModal.value.dataType
    }

    const res = await fetch(`${SIM_API_BASE}/api/sim/set`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload),
    })
    const body = (await res.json().catch(() => ({}))) as {
      success?: boolean
      message?: string
      error?: string
    }
    if (!res.ok || body.success === false) {
      throw new Error(body.message || body.error || `HTTP ${String(res.status)}`)
    }

    setModal.value.success = `点位 [${setModal.value.path}] 设值成功（若为新点位已自动挂载）`
    setTimeout(() => {
      setModal.value.open = false
    }, 1200)
    await fetchStatus()
  } catch (err) {
    setModal.value.error = `设值失败：${err instanceof Error ? err.message : '网络异常'}`
  } finally {
    setModal.value.busy = false
  }
}

function handleCustomEvent(e: Event): void {
  const custom = e as CustomEvent<{ deviceId?: string }>
  isExpanded.value = true
  if (custom.detail.deviceId) {
    focusedDeviceId.value = custom.detail.deviceId
  }
  void fetchStatus()
}

onMounted(() => {
  void fetchStatus()
  pollTimer = setInterval(() => {
    void fetchStatus()
  }, 3500)
  window.addEventListener('dps:open-sim-dock', handleCustomEvent)
})

onBeforeUnmount(() => {
  if (pollTimer) clearInterval(pollTimer)
  window.removeEventListener('dps:open-sim-dock', handleCustomEvent)
})

const sortedDevices = computed(() => {
  if (!statusData.value) return []
  return [...statusData.value.devices].sort((a, b) => {
    if (a.id === focusedDeviceId.value) return -1
    if (b.id === focusedDeviceId.value) return 1
    return a.id.localeCompare(b.id)
  })
})
</script>

<template>
  <aside class="sim-dock-wrapper" aria-label="设备模拟器开发控制台">
    <!-- 悬浮胶囊触发按钮 -->
    <button
      v-if="!isExpanded"
      class="sim-dock-trigger"
      type="button"
      title="打开设备模拟器开发控制面板"
      @click="isExpanded = true"
    >
      <span class="sim-dock-trigger__icon">⚡</span>
      <span class="sim-dock-trigger__text">仿真遥控</span>
      <span
        :class="['sim-dock-trigger__dot', isConnected ? 'is-online' : 'is-offline']"
        :title="isConnected ? '模拟器 HTTP 通道正常 (15000)' : '模拟器未运行或离线'"
      />
    </button>

    <!-- 展开后的工业侧栏抽屉 -->
    <section v-if="isExpanded" class="sim-dock-panel">
      <!-- 头部 -->
      <header class="sim-dock-panel__head">
        <div class="head-title">
          <span class="head-icon">⚡</span>
          <div>
            <h3>设备仿真遥控台</h3>
            <span class="head-sub">开发与联调专用 · 本地通道 15000</span>
          </div>
        </div>
        <div class="head-actions">
          <button
            class="action-btn"
            type="button"
            title="刷新模拟器状态"
            :disabled="isBusy"
            @click="fetchStatus"
          >
            🔄
          </button>
          <button class="action-btn" type="button" title="关闭面板" @click="isExpanded = false">✕</button>
        </div>
      </header>

      <!-- 反馈通知横幅条 -->
      <div v-if="messageBanner" :class="['sim-banner', `sim-banner--${messageBanner.type}`]">
        {{ messageBanner.text }}
      </div>

      <!-- 连接状态条 -->
      <div class="sim-status-bar">
        <div class="status-left">
          <span :class="['status-light', isConnected ? 'status-light--on' : 'status-light--off']" />
          <span class="status-label">
            {{ isConnected ? '模拟器控制通道已就绪' : '模拟器通道离线 (15000)' }}
          </span>
        </div>
        <span v-if="lastCheckedAt" class="status-time">
          {{ lastCheckedAt.toLocaleTimeString() }}
        </span>
      </div>

      <!-- 离线提示视图 -->
      <div v-if="!isConnected" class="sim-offline-box">
        <p class="offline-title">未检测到本地设备模拟器进程</p>
        <p class="offline-desc">
          如需启用本地 OPC UA / Modbus / Custom TCP 设备仿真与自适应挂载，请在终端执行：
        </p>
        <code class="offline-cmd"> dotnet run --project backend/src/Domec.DPS.Simulation </code>
        <button class="retry-btn" type="button" @click="fetchStatus">🔄 重新检测连接</button>
      </div>

      <!-- 在线操作主体 -->
      <div v-else class="sim-content">
        <!-- 快速预设场景 -->
        <div class="preset-section">
          <span class="section-title">故障预设快速注入</span>
          <div class="preset-buttons">
            <button
              class="preset-btn"
              type="button"
              :disabled="isBusy"
              @click="handleInjectFault('CAM-01', 'stop')"
            >
              📷 相机 CAM-01 离线
            </button>
            <button
              class="preset-btn"
              type="button"
              :disabled="isBusy"
              @click="handleInjectFault('CONVEYOR-01', 'delay', 2000)"
            >
              📦 输送线延迟 2s
            </button>
            <button
              class="preset-btn"
              type="button"
              :disabled="isBusy"
              @click="handleInjectFault('ROBOT-01', 'bad')"
            >
              🤖 机器人坏质量
            </button>
            <button
              class="preset-btn preset-btn--resume"
              type="button"
              :disabled="isBusy"
              @click="handleResumeAll"
            >
              ✅ 一键恢复全部
            </button>
          </div>
        </div>

        <!-- 设备列表 -->
        <div class="device-section">
          <div class="section-head">
            <span class="section-title">虚拟设备实例 ({{ sortedDevices.length }})</span>
            <span class="section-hint">支持即时自适应挂载点位</span>
          </div>

          <div class="device-cards">
            <article
              v-for="d in sortedDevices"
              :key="d.id"
              :class="['dev-card', { 'dev-card--focused': d.id === focusedDeviceId }]"
            >
              <div class="dev-card__header">
                <div class="dev-card__title">
                  <strong>{{ d.id }}</strong>
                  <span class="dev-card__proto">{{ d.type }} :{{ d.port }}</span>
                </div>
                <div class="dev-card__state">
                  <span v-if="d.injectedFaults.length > 0" class="badge badge--danger">
                    故障中 ({{ d.injectedFaults.map(formatFaultTag).join('，') }})
                  </span>
                  <span v-else-if="!d.running" class="badge badge--warning">已停止</span>
                  <span v-else class="badge badge--success">正常运行</span>
                </div>
              </div>

              <!-- 设备快捷控制行 -->
              <div class="dev-card__actions">
                <button
                  class="card-act-btn"
                  type="button"
                  :disabled="isBusy"
                  title="注入坏质量/离线故障"
                  @click="handleInjectFault(d.id, 'bad')"
                >
                  ⚡ 坏质量
                </button>
                <button
                  class="card-act-btn"
                  type="button"
                  :disabled="isBusy"
                  title="注入延迟响应"
                  @click="handleInjectFault(d.id, 'delay', 2000)"
                >
                  ⏱ 延迟
                </button>
                <button
                  class="card-act-btn"
                  type="button"
                  :disabled="isBusy"
                  title="停止设备端口"
                  @click="handleInjectFault(d.id, 'stop')"
                >
                  🛑 停止
                </button>
                <button
                  class="card-act-btn card-act-btn--resume"
                  type="button"
                  :disabled="isBusy"
                  title="恢复正常"
                  @click="handleResume(d.id)"
                >
                  ✔ 恢复
                </button>
                <button
                  v-if="d.type.toLowerCase().includes('opc')"
                  class="card-act-btn"
                  type="button"
                  :disabled="isBusy"
                  title="重启模拟器端口"
                  @click="handleRestart(d.id)"
                >
                  🔄 重启
                </button>
                <button
                  class="card-act-btn card-act-btn--write"
                  type="button"
                  title="动态修改点位或自适应挂载新点位"
                  @click="openSetModal(d.id)"
                >
                  ✏ 写入点位
                </button>
              </div>
            </article>
          </div>
        </div>
      </div>
    </section>

    <!-- 动态写入点位模态弹窗 -->
    <div v-if="setModal.open" class="modal-overlay" role="dialog" aria-modal="true">
      <div class="modal-card">
        <header class="modal-head">
          <h4>动态注入 / 自适应挂载点位</h4>
          <button class="modal-close" type="button" @click="setModal.open = false">✕</button>
        </header>

        <div class="modal-body">
          <p class="modal-tip">
            为
            <b>{{ setModal.deviceId }}</b>
            设置变量值。若该点位在配置中不存在，模拟器将<b>即时自适应挂载</b>，无需重启。
          </p>

          <label class="form-field">
            <span>点位路径 (例如 LaserSensor.Distance / Status.Ready)</span>
            <input
              v-model="setModal.path"
              type="text"
              class="form-input"
              placeholder="输入点位路径，支持多层级命名"
            />
          </label>

          <label class="form-field">
            <span>点位数据类型</span>
            <select v-model="setModal.dataType" class="form-input">
              <option value="auto">自动推断 / 保持原类型</option>
              <option value="Boolean">Boolean (布尔)</option>
              <option value="Int32">Int32 (32位整型)</option>
              <option value="Int64">Int64 (64位整型)</option>
              <option value="UInt32">UInt32 (32位无符号)</option>
              <option value="Double">Double (双精度浮点)</option>
              <option value="String">String (字符串/条码保真)</option>
            </select>
          </label>

          <label class="form-field">
            <span>写入数值 (例如 125.8 / true / Ready)</span>
            <input
              v-model="setModal.value"
              type="text"
              class="form-input"
              placeholder="输入标量值（自动解析 bool/数字/字符串）"
            />
          </label>

          <div v-if="setModal.error" class="form-msg form-msg--error">
            {{ setModal.error }}
          </div>
          <div v-if="setModal.success" class="form-msg form-msg--success">
            {{ setModal.success }}
          </div>
        </div>

        <footer class="modal-foot">
          <button
            class="modal-btn modal-btn--secondary"
            type="button"
            :disabled="setModal.busy"
            @click="setModal.open = false"
          >
            取消
          </button>
          <button
            class="modal-btn modal-btn--primary"
            type="button"
            :disabled="setModal.busy"
            @click="submitSetModal"
          >
            {{ setModal.busy ? '注入中…' : '即时写入' }}
          </button>
        </footer>
      </div>
    </div>
  </aside>
</template>

<style scoped>
.sim-dock-wrapper {
  position: fixed;
  right: 20px;
  bottom: 24px;
  z-index: 10000;
  font-family: var(--dps-font-body);
}

/* 悬浮胶囊按钮 */
.sim-dock-trigger {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 8px 14px;
  background: var(--dps-surface-inverse);
  color: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 9999px;
  box-shadow: 0 8px 24px rgb(0 0 0 / 28%);
  cursor: pointer;
  font-size: 13px;
  font-weight: 600;
  transition: all 0.2s ease;
}

.sim-dock-trigger:hover {
  transform: translateY(-2px);
  box-shadow: 0 12px 30px rgb(0 0 0 / 38%);
  border-color: var(--dps-primary);
}

.sim-dock-trigger__icon {
  font-size: 14px;
  color: #fbbf24;
}

.sim-dock-trigger__dot {
  width: 8px;
  height: 8px;
  border-radius: 50%;
}

.sim-dock-trigger__dot.is-online {
  background: #10b981;
  box-shadow: 0 0 8px #10b981;
}

.sim-dock-trigger__dot.is-offline {
  background: #9ca3af;
}

/* 抽屉面板 */
.sim-dock-panel {
  position: fixed;
  right: 16px;
  bottom: 16px;
  width: 440px;
  max-width: calc(100vw - 32px);
  max-height: calc(100vh - 32px);
  background: var(--dps-surface);
  color: var(--dps-text);
  border: 1px solid var(--dps-border-strong);
  border-radius: 8px;
  box-shadow: 0 20px 60px rgb(0 0 0 / 32%);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.sim-dock-panel__head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 12px 16px;
  background: var(--dps-surface-2);
  border-bottom: 1px solid var(--dps-border);
}

.head-title {
  display: flex;
  align-items: center;
  gap: 10px;
}

.head-title h3 {
  margin: 0;
  font-size: 15px;
  font-weight: 700;
}

.head-icon {
  font-size: 18px;
  color: #fbbf24;
}

.head-sub {
  font-size: 11px;
  color: var(--dps-muted);
}

.head-actions {
  display: flex;
  gap: 6px;
}

.action-btn {
  background: transparent;
  border: none;
  color: var(--dps-muted);
  cursor: pointer;
  padding: 4px 6px;
  font-size: 14px;
  border-radius: 4px;
}

.action-btn:hover {
  background: var(--dps-surface-3);
  color: var(--dps-text);
}

/* 状态条 */
.sim-status-bar {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 8px 16px;
  background: var(--dps-surface-3);
  border-bottom: 1px solid var(--dps-border);
  font-size: 12px;
}

.status-left {
  display: flex;
  align-items: center;
  gap: 8px;
}

.status-light {
  width: 8px;
  height: 8px;
  border-radius: 50%;
}

.status-light--on {
  background: #10b981;
}

.status-light--off {
  background: #ef4444;
}

.status-time {
  color: var(--dps-muted);
  font-family: var(--dps-font-mono);
  font-size: 11px;
}

/* 反馈横幅 */
.sim-banner {
  padding: 8px 14px;
  font-size: 12px;
  font-weight: 600;
}

.sim-banner--success {
  background: #ecfdf5;
  color: #065f46;
}

.sim-banner--danger {
  background: #fef2f2;
  color: #991b1b;
}

/* 离线框 */
.sim-offline-box {
  padding: 24px 16px;
  text-align: center;
}

.offline-title {
  margin: 0 0 8px;
  font-weight: 700;
  font-size: 14px;
  color: var(--dps-danger);
}

.offline-desc {
  margin: 0 0 12px;
  font-size: 12px;
  color: var(--dps-muted);
}

.offline-cmd {
  display: block;
  padding: 8px 12px;
  background: var(--dps-surface-3);
  font-family: var(--dps-font-mono);
  font-size: 12px;
  border-radius: 4px;
  margin-bottom: 16px;
}

.retry-btn {
  padding: 8px 16px;
  background: var(--dps-primary);
  color: #fff;
  border: none;
  border-radius: 4px;
  cursor: pointer;
  font-size: 12px;
}

/* 内容区域 */
.sim-content {
  padding: 14px 16px;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 16px;
  max-height: 520px;
}

.section-title {
  font-size: 12px;
  font-weight: 700;
  color: var(--dps-muted);
  text-transform: uppercase;
  letter-spacing: 0.5px;
}

.preset-buttons {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
  margin-top: 8px;
}

.preset-btn {
  padding: 8px 10px;
  font-size: 12px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  color: var(--dps-text);
  cursor: pointer;
  text-align: left;
  transition: all 0.15s ease;
}

.preset-btn:hover {
  background: var(--dps-surface-3);
  border-color: var(--dps-border-strong);
}

.preset-btn--resume {
  grid-column: span 2;
  text-align: center;
  font-weight: 700;
  background: #ecfdf5;
  border-color: #a7f3d0;
  color: #065f46;
}

.preset-btn--resume:hover {
  background: #d1fae5;
}

.section-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-bottom: 8px;
}

.section-hint {
  font-size: 11px;
  color: var(--dps-muted);
}

.device-cards {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.dev-card {
  padding: 10px 12px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 6px;
  transition: border-color 0.2s ease;
}

.dev-card--focused {
  border-color: var(--dps-primary);
  background: var(--dps-surface-3);
}

.dev-card__header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-bottom: 8px;
}

.dev-card__title strong {
  font-size: 13px;
  margin-right: 6px;
}

.dev-card__proto {
  font-size: 11px;
  font-family: var(--dps-font-mono);
  color: var(--dps-muted);
}

.badge {
  font-size: 11px;
  padding: 2px 6px;
  border-radius: 4px;
  font-weight: 600;
}

.badge--success {
  background: #d1fae5;
  color: #065f46;
}

.badge--warning {
  background: #fef3c7;
  color: #92400e;
}

.badge--danger {
  background: #fee2e2;
  color: #991b1b;
}

.dev-card__actions {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.card-act-btn {
  padding: 4px 8px;
  font-size: 11px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  color: var(--dps-text);
  cursor: pointer;
  transition: all 0.1s ease;
}

.card-act-btn:hover {
  background: var(--dps-surface-3);
  border-color: var(--dps-border-strong);
}

.card-act-btn--resume {
  color: #047857;
  font-weight: 600;
}

.card-act-btn--write {
  background: #eff6ff;
  border-color: #bfdbfe;
  color: #1d4ed8;
  font-weight: 600;
}

/* 模态框 */
.modal-overlay {
  position: fixed;
  top: 0;
  left: 0;
  right: 0;
  bottom: 0;
  background: rgb(0 0 0 / 40%);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 10001;
}

.modal-card {
  width: 400px;
  max-width: 90vw;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 8px;
  box-shadow: 0 20px 50px rgb(0 0 0 / 35%);
  overflow: hidden;
}

.modal-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 12px 16px;
  border-bottom: 1px solid var(--dps-border);
}

.modal-head h4 {
  margin: 0;
  font-size: 14px;
  font-weight: 700;
}

.modal-close {
  background: transparent;
  border: none;
  font-size: 14px;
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
  font-size: 12px;
  color: var(--dps-muted);
  line-height: 1.5;
}

.form-field {
  display: flex;
  flex-direction: column;
  gap: 6px;
  font-size: 12px;
  font-weight: 600;
}

.form-input {
  padding: 8px 10px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface-2);
  color: var(--dps-text);
  font-size: 13px;
  font-family: var(--dps-font-mono);
}

.form-input:focus {
  outline: none;
  border-color: var(--dps-primary);
}

.form-msg {
  padding: 8px 10px;
  border-radius: 4px;
  font-size: 12px;
}

.form-msg--error {
  background: #fef2f2;
  color: #991b1b;
}

.form-msg--success {
  background: #ecfdf5;
  color: #065f46;
}

.modal-foot {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
  padding: 12px 16px;
  border-top: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

.modal-btn {
  padding: 6px 14px;
  font-size: 12px;
  border-radius: 4px;
  cursor: pointer;
  border: none;
}

.modal-btn--secondary {
  background: transparent;
  color: var(--dps-text);
  border: 1px solid var(--dps-border);
}

.modal-btn--primary {
  background: var(--dps-primary);
  color: #fff;
  font-weight: 600;
}
</style>
