<script setup lang="ts">
import { computed, ref } from 'vue'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { DeviceLedgerItem, DeviceProfileTemplate } from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'
import { resolvePointChineseName } from './point-naming'
import PeripheralObservabilityCard from './components/PeripheralObservabilityCard.vue'

const props = defineProps<{
  open: boolean
  device: DeviceLedgerItem | null
  profiles: DeviceProfileTemplate[]
}>()

const emit = defineEmits<{
  (e: 'close'): void
  (e: 'edit' | 'activate', device: DeviceLedgerItem): void
  (e: 'diagnose', deviceId: string): void
}>()

const runtime = useRuntimeStore()

const liveHealth = computed(() => {
  if (!props.device) return null
  return runtime.snapshot?.devices.find((d) => d.deviceId === props.device?.deviceId) ?? null
})

const isPeripheralDevice = computed(() => {
  if (!props.device) return false
  const t = props.device.deviceType.toLowerCase()
  const id = props.device.deviceId.toUpperCase()
  return (
    t.includes('scale') ||
    t.includes('camera') ||
    t.includes('barcodescanner') ||
    id.includes('SCALE') ||
    id.includes('CAM')
  )
})

const matchedProfile = computed(() => {
  if (!props.device) return null
  return props.profiles.find((p) => p.profileId === props.device?.deviceProfile) ?? null
})

const parsedConnection = computed(() => {
  if (!props.device) return { host: '—', port: '—', endpointUrl: '' }
  try {
    const raw = JSON.parse(props.device.connectionProfile) as Record<string, unknown>
    const host = typeof raw.host === 'string' ? raw.host : '—'
    const port = typeof raw.port === 'number' || typeof raw.port === 'string' ? String(raw.port) : '—'
    let endpointUrl = ''
    if (raw.extraOptions && typeof raw.extraOptions === 'object') {
      const extra = raw.extraOptions as Record<string, unknown>
      if (typeof extra.endpointUrl === 'string') {
        endpointUrl = extra.endpointUrl
      }
    }
    return { host, port, endpointUrl }
  } catch {
    return { host: '—', port: '—', endpointUrl: '' }
  }
})

const parsedBinding = computed(() => {
  if (!props.device?.bindingProfile) return { points: [], operations: [] }
  try {
    const raw = (
      typeof props.device.bindingProfile === 'string'
        ? JSON.parse(props.device.bindingProfile)
        : props.device.bindingProfile
    ) as Record<string, unknown>
    const pointsObj = (raw.points && typeof raw.points === 'object' ? raw.points : {}) as Record<
      string,
      unknown
    >
    const opsObj = (raw.operations && typeof raw.operations === 'object' ? raw.operations : {}) as Record<
      string,
      unknown
    >
    return {
      points: Object.keys(pointsObj),
      operations: Object.keys(opsObj),
    }
  } catch {
    return { points: [], operations: [] }
  }
})

function getPointDisplayName(pointKey: string): string {
  const devProfile = props.device?.deviceProfile
  return resolvePointChineseName(pointKey, devProfile)
}

const parsedTiming = computed(() => {
  if (!props.device?.timingProfile) return null
  try {
    const raw = (
      typeof props.device.timingProfile === 'string'
        ? JSON.parse(props.device.timingProfile)
        : props.device.timingProfile
    ) as Record<string, unknown>
    return {
      publishingIntervalMs:
        raw.publishingIntervalMs ??
        raw.PublishingIntervalMs ??
        raw.publishIntervalMs ??
        raw.PublishIntervalMs ??
        '—',
      samplingIntervalMs: raw.samplingIntervalMs ?? raw.SamplingIntervalMs ?? '—',
      pollIntervalMs: raw.pollIntervalMs ?? raw.PollIntervalMs ?? '—',
      requestTimeoutMs: raw.requestTimeoutMs ?? raw.RequestTimeoutMs ?? '—',
      reconnectMinMs: raw.reconnectMinMs ?? raw.ReconnectMinMs ?? '—',
      reconnectMaxMs: raw.reconnectMaxMs ?? raw.ReconnectMaxMs ?? '—',
      queueSize: raw.queueSize ?? raw.QueueSize ?? '—',
    }
  } catch {
    return null
  }
})

const hasPendingDraft = computed(() => {
  if (!props.device) return false
  return props.device.activeRevision !== null && props.device.activeRevision !== props.device.revision
})

const isNeverActivated = computed(() => {
  return props.device?.activeRevision === null
})

function formatDeviceType(type: string): string {
  const map: Record<string, string> = {
    Robot: '码垛机器人',
    Conveyor: '输送线系统',
    Camera: '工业条码相机',
    BarcodeScanner: '条码扫码器',
    Scale: '在线称重机',
    Plc: 'PLC控制器',
  }
  return map[type] ?? type
}

function formatProtocol(p: string): string {
  const map: Record<string, string> = {
    OpcUa: 'OPC UA 工业协议',
    CustomTcp: '自定义 TCP 协议',
    ModbusTcp: 'Modbus TCP 协议',
    Tcp: 'TCP 协议',
  }
  return map[p] ?? p
}

const services = useServices()
const reconnecting = ref(false)
const reconnectTip = ref<string | null>(null)

async function handleReconnect() {
  if (!props.device || reconnecting.value) return
  reconnecting.value = true
  reconnectTip.value = null
  try {
    const res = await services.query.reconnectDevice(props.device.deviceId)
    reconnectTip.value = res.message || '重连信号已派发'
    setTimeout(() => {
      reconnectTip.value = null
    }, 4000)
  } catch (err: unknown) {
    const msg = err instanceof Error ? err.message : '重连请求失败'
    reconnectTip.value = msg
  } finally {
    reconnecting.value = false
  }
}
</script>

<template>
  <div v-if="open && device" class="drawer-mask" @click.self="emit('close')">
    <aside class="drawer-panel" role="dialog" aria-modal="true" aria-labelledby="drawer-title">
      <header class="drawer-head">
        <div class="head-info">
          <h2 id="drawer-title">设备配置详情</h2>
          <div class="head-meta">
            <span class="device-code">{{ device.deviceId }}</span>
            <span class="device-title">{{ device.name }}</span>
          </div>
        </div>
        <button class="drawer-close" type="button" aria-label="关闭详情抽屉" @click="emit('close')">×</button>
      </header>

      <div class="drawer-body">
        <!-- 运行态与生效状态指示卡 -->
        <section class="card status-overview-card">
          <div class="overview-item">
            <span class="overview-label">生效状态</span>
            <div class="overview-value">
              <StatusTag
                v-if="device.activationPhase && device.activationPhase !== 'None'"
                tone="warning"
                label="激活处理中"
              />
              <StatusTag v-else-if="isNeverActivated" tone="warning" label="草稿未激活" />
              <StatusTag v-else-if="hasPendingDraft" tone="info" label="包含待生效新草稿" />
              <StatusTag v-else tone="success" label="已生效运行" />
            </div>
          </div>

          <div class="overview-item">
            <span class="overview-label">通信启用</span>
            <div class="overview-value">
              <StatusTag
                :tone="device.enabled ? 'success' : 'neutral'"
                :label="device.enabled ? '已启用' : '已停用'"
              />
            </div>
          </div>

          <div class="overview-item">
            <span class="overview-label">关键度</span>
            <div class="overview-value">
              <StatusTag
                :tone="device.criticality === 'Critical' ? 'danger' : 'neutral'"
                :label="device.criticality === 'Critical' ? '核心关键' : '普通设备'"
              />
            </div>
          </div>

          <div class="overview-item">
            <span class="overview-label">实时链路质量</span>
            <div class="overview-value">
              <template v-if="!device.enabled">
                <span class="text-muted">已停用</span>
              </template>
              <template v-else-if="liveHealth">
                <StatusTag
                  :tone="liveHealth.quality === 'Good' ? 'success' : 'danger'"
                  :label="liveHealth.quality === 'Good' ? '通信良好' : '通信异常'"
                />
              </template>
              <template v-else>
                <span class="text-muted">未启动或离线</span>
              </template>
            </div>
          </div>
        </section>

        <!-- 外设专属可观测看板 (称重仪表 / 读码相机) -->
        <section v-if="isPeripheralDevice && device" class="drawer-peripheral-section">
          <PeripheralObservabilityCard
            :device-id="device.deviceId"
            :device-type="device.deviceType"
            :device-name="device.name"
            :protocol="device.protocol"
            :connected="liveHealth?.quality === 'Good' || device.enabled"
          />
        </section>

        <!-- 待生效草稿变更对比提示 -->
        <section v-if="hasPendingDraft" class="card draft-diff-card">
          <header class="card-title">⚠️ 包含新草稿待生效变更复核</header>
          <p class="diff-tip">
            当前台账包含已保存的新草稿，尚未正式激活至生产运行图。激活前请核对以下参数变更：
          </p>
          <div class="diff-grid">
            <div class="diff-column">
              <span class="diff-column-label">生效状态</span>
              <div class="diff-value diff-value--staged">草稿准备就绪，待执行受控激活</div>
            </div>
            <div class="diff-column">
              <span class="diff-column-label">目标主机地址</span>
              <div class="diff-value">{{ parsedConnection.host }} : {{ parsedConnection.port }}</div>
            </div>
          </div>
        </section>

        <!-- 基础台账信息 -->
        <section class="card section-card">
          <header class="section-head">基础台账主数据</header>
          <div class="info-grid">
            <div class="info-item">
              <span class="info-label">设备编号</span>
              <span class="info-val mono">{{ device.deviceId }}</span>
            </div>
            <div class="info-item">
              <span class="info-label">设备名称</span>
              <span class="info-val">{{ device.name }}</span>
            </div>
            <div class="info-item">
              <span class="info-label">设备分类</span>
              <span class="info-val">{{ formatDeviceType(device.deviceType) }}</span>
            </div>
            <div class="info-item">
              <span class="info-label">通信协议</span>
              <span class="info-val">{{ formatProtocol(device.protocol) }}</span>
            </div>
            <div class="info-item">
              <span class="info-label">描述模板</span>
              <span class="info-val">{{ matchedProfile?.displayName ?? device.deviceProfile }}</span>
            </div>
            <div class="info-item">
              <span class="info-label">模板编号</span>
              <span class="info-val mono">{{ device.deviceProfile }}</span>
            </div>
          </div>
        </section>

        <!-- 物理通信连接参数 -->
        <section class="card section-card">
          <header class="section-head">物理通信连接参数</header>
          <div class="info-grid">
            <div class="info-item">
              <span class="info-label">主机 IP / 域名</span>
              <span class="info-val mono">{{ parsedConnection.host }}</span>
            </div>
            <div class="info-item">
              <span class="info-label">端口号</span>
              <span class="info-val mono">{{ parsedConnection.port }}</span>
            </div>
            <div v-if="parsedConnection.endpointUrl" class="info-item info-item--full">
              <span class="info-label">OPC UA 终结点 URI</span>
              <span class="info-val mono">{{ parsedConnection.endpointUrl }}</span>
            </div>
          </div>
        </section>

        <!-- 点位与操作映射概况 -->
        <section class="card section-card">
          <header class="section-head">点位映射与操作概要 (Binding)</header>
          <div class="binding-summary">
            <div class="binding-meta">
              <span
                >已绑定逻辑点位：<strong>{{ parsedBinding.points.length }}</strong> 项</span
              >
              <span
                >已绑定命令操作：<strong>{{ parsedBinding.operations.length }}</strong> 项</span
              >
            </div>
            <div v-if="parsedBinding.points.length > 0" class="tag-list">
              <span
                v-for="pt in parsedBinding.points"
                :key="pt"
                class="chip chip--point"
                :title="`点位标识: ${pt}`"
              >
                {{ getPointDisplayName(pt) }}
                <small v-if="getPointDisplayName(pt) !== pt" class="chip-key">({{ pt }})</small>
              </span>
            </div>
            <div v-if="parsedBinding.operations.length > 0" class="tag-list">
              <span v-for="op in parsedBinding.operations" :key="op" class="chip chip--operation">{{
                op
              }}</span>
            </div>
          </div>
        </section>

        <!-- 采集与时序参数 -->
        <section v-if="parsedTiming" class="card section-card">
          <header class="section-head">采集周期与队列参数 (Timing)</header>
          <div class="info-grid">
            <div class="info-item">
              <span class="info-label">数据发布周期</span>
              <span class="info-val mono">{{ parsedTiming.publishingIntervalMs }} ms</span>
            </div>
            <div class="info-item">
              <span class="info-label">数据采样周期</span>
              <span class="info-val mono">{{ parsedTiming.samplingIntervalMs }} ms</span>
            </div>
            <div v-if="parsedTiming.pollIntervalMs !== '—'" class="info-item">
              <span class="info-label">设备轮询周期</span>
              <span class="info-val mono">{{ parsedTiming.pollIntervalMs }} ms</span>
            </div>
            <div v-if="parsedTiming.requestTimeoutMs !== '—'" class="info-item">
              <span class="info-label">通信请求超时</span>
              <span class="info-val mono">{{ parsedTiming.requestTimeoutMs }} ms</span>
            </div>
            <div v-if="parsedTiming.reconnectMinMs !== '—'" class="info-item">
              <span class="info-label">重连最小退避</span>
              <span class="info-val mono">{{ parsedTiming.reconnectMinMs }} ms</span>
            </div>
            <div v-if="parsedTiming.reconnectMaxMs !== '—'" class="info-item">
              <span class="info-label">重连最大退避</span>
              <span class="info-val mono">{{ parsedTiming.reconnectMaxMs }} ms</span>
            </div>
            <div class="info-item">
              <span class="info-label">通知队列深度</span>
              <span class="info-val mono">{{ parsedTiming.queueSize }}</span>
            </div>
          </div>
        </section>

        <!-- 安全配置指纹 -->
        <section class="card section-card">
          <header class="section-head">配置资产安全指纹</header>
          <div class="info-item info-item--full">
            <span class="info-label">SHA-256 资产校验和</span>
            <span class="info-val mono text-hash">{{
              device.configurationSha256 || '暂无已提交资产指纹'
            }}</span>
          </div>
        </section>
      </div>

      <footer class="drawer-foot">
        <span v-if="reconnectTip" class="reconnect-feedback-tip">
          {{ reconnectTip }}
        </span>
        <IndustrialButton
          v-if="device.enabled && (!liveHealth || liveHealth.quality !== 'Good')"
          tone="warning"
          :disabled="reconnecting"
          @click="handleReconnect"
        >
          {{ reconnecting ? '正在发起重连...' : '立即重连' }}
        </IndustrialButton>
        <IndustrialButton @click="emit('diagnose', device.deviceId)">工程诊断</IndustrialButton>
        <IndustrialButton @click="emit('edit', device)">编辑配置草稿</IndustrialButton>
        <IndustrialButton
          v-if="hasPendingDraft || isNeverActivated"
          tone="primary"
          @click="emit('activate', device)"
        >
          生效激活
        </IndustrialButton>
      </footer>
    </aside>
  </div>
</template>

<style scoped>
.drawer-mask {
  position: fixed;
  inset: 0;
  z-index: 1000;
  display: flex;
  justify-content: flex-end;
  background: rgb(0 0 0 / 60%);
  animation: fade-in 0.2s ease-out;
}

@keyframes fade-in {
  from {
    opacity: 0;
  }

  to {
    opacity: 1;
  }
}

.drawer-panel {
  width: min(580px, 92vw);
  height: 100%;
  display: flex;
  flex-direction: column;
  background: var(--dps-surface);
  border-left: 1px solid var(--dps-border-strong);
  box-shadow: -4px 0 24px rgb(0 0 0 / 40%);
  animation: slide-in 0.25s cubic-bezier(0.16, 1, 0.3, 1);
}

@keyframes slide-in {
  from {
    transform: translateX(100%);
  }

  to {
    transform: translateX(0);
  }
}

.drawer-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 16px 20px;
  border-bottom: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

.head-info h2 {
  margin: 0 0 4px;
  font-size: 18px;
  font-weight: 600;
}

.head-meta {
  display: flex;
  align-items: center;
  gap: 10px;
  font-size: 13px;
  color: var(--dps-muted);
}

.device-code {
  font-family: var(--dps-font-mono, monospace);
  font-weight: 600;
  color: var(--dps-accent);
}

.drawer-close {
  width: 32px;
  height: 32px;
  display: flex;
  align-items: center;
  justify-content: center;
  background: transparent;
  border: none;
  border-radius: 4px;
  color: var(--dps-muted);
  font-size: 22px;
  cursor: pointer;
  transition: all 0.15s ease;
}

.drawer-close:hover {
  background: var(--dps-surface-hover);
  color: var(--dps-text);
}

.drawer-body {
  flex: 1;
  overflow-y: auto;
  padding: 16px 20px;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.drawer-peripheral-section {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
}

.status-overview-card {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 12px;
  padding: 12px 16px;
  background: var(--dps-surface-2);
}

.overview-item {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.overview-label {
  font-size: 12px;
  color: var(--dps-muted);
}

.draft-diff-card {
  padding: 12px 16px;
  border-left: 4px solid var(--dps-warning);
  background: var(--dps-warning-surface, rgb(234 179 8 / 8%));
}

.card-title {
  font-weight: 600;
  font-size: 14px;
  margin-bottom: 6px;
  color: var(--dps-warning);
}

.diff-tip {
  margin: 0 0 10px;
  font-size: 13px;
  color: var(--dps-text-subtle);
}

.diff-grid {
  display: flex;
  gap: 20px;
}

.diff-column-label {
  display: block;
  font-size: 12px;
  color: var(--dps-muted);
  margin-bottom: 2px;
}

.diff-value {
  font-size: 13px;
  font-weight: 500;
}

.diff-value--staged {
  color: var(--dps-info, #38bdf8);
}

.section-card {
  padding: 14px 16px;
}

.section-head {
  font-size: 14px;
  font-weight: 600;
  margin-bottom: 12px;
  padding-bottom: 8px;
  border-bottom: 1px solid var(--dps-border);
}

.info-grid {
  display: grid;
  grid-template-columns: repeat(2, 1fr);
  gap: 12px 16px;
}

.info-item {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.info-item--full {
  grid-column: span 2;
}

.info-label {
  font-size: 12px;
  color: var(--dps-muted);
}

.info-val {
  font-size: 13px;
  color: var(--dps-text);
  word-break: break-all;
}

.binding-summary {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.binding-meta {
  display: flex;
  gap: 20px;
  font-size: 13px;
  color: var(--dps-muted);
}

.binding-meta strong {
  color: var(--dps-text);
}

.tag-list {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.chip {
  padding: 2px 8px;
  border-radius: 4px;
  font-size: 12px;
  font-family: var(--dps-font-mono, monospace);
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
}

.chip--point {
  color: var(--dps-info, #38bdf8);
  border-color: rgb(56 189 248 / 30%);
}

.chip-key {
  margin-left: 4px;
  opacity: 0.75;
  font-size: 11px;
}

.chip--operation {
  color: var(--dps-success, #4ade80);
  border-color: rgb(74 222 128 / 30%);
}

.text-hash {
  font-size: 12px;
  color: var(--dps-muted);
}

.text-muted {
  color: var(--dps-muted);
  font-size: 12px;
}

.mono {
  font-family: var(--dps-font-mono, monospace);
}

.drawer-foot {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: flex-end;
  gap: 10px;
  padding: 14px 20px;
  border-top: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

.reconnect-feedback-tip {
  width: 100%;
  font-size: 12px;
  color: var(--dps-accent);
  text-align: right;
}
</style>
