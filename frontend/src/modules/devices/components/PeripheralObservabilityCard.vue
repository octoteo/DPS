<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { PeripheralLiveResponse } from '@/contracts/production'

const props = defineProps<{
  deviceId: string
  deviceType: string
  deviceName: string
  protocol: string
  connected: boolean
}>()

const services = useServices()
const liveData = ref<PeripheralLiveResponse | null>(null)
const triggering = ref(false)
const triggerResult = ref<{ success: boolean; message: string; latencyMs?: number | undefined } | null>(null)
const copied = ref(false)

let pollTimer: ReturnType<typeof setInterval> | null = null

const isScale = computed(() => {
  return (
    props.deviceType.toLowerCase() === 'scale' ||
    props.deviceId.toUpperCase().includes('SCALE')
  )
})

const isCamera = computed(() => {
  return (
    props.deviceType.toLowerCase().includes('camera') ||
    props.deviceType.toLowerCase().includes('barcodescanner') ||
    props.deviceId.toUpperCase().includes('CAM')
  )
})

// 解析条码内的复合载荷（如条码;毛重;净重）
const parsedBarcodePayload = computed(() => {
  const code = liveData.value?.lastBarcode
  if (!code || !code.includes(';')) return null
  const segments = code.split(';').map((s) => s.trim())
  return {
    rawBarcode: segments[0] || code,
    grossWeight: segments[1] || null,
    netWeight: segments[2] || null,
  }
})

async function fetchLiveData(): Promise<void> {
  if (!props.deviceId) return
  try {
    const res = await services.query.peripheralLive(props.deviceId)
    liveData.value = res
  } catch {
    // 轮询异常静默重试
  }
}

async function handleManualTrigger(): Promise<void> {
  if (!props.deviceId || triggering.value) return
  triggering.value = true
  triggerResult.value = null
  try {
    const res = await services.query.peripheralTrigger(props.deviceId)
    triggerResult.value = {
      success: res.success,
      message: res.message,
      latencyMs: res.latencyMs,
    }
    // 立即刷新一次最新采样
    await fetchLiveData()
  } catch (err: unknown) {
    const msg = err instanceof Error ? err.message : '触发测试失败'
    triggerResult.value = { success: false, message: msg }
  } finally {
    triggering.value = false
  }
}

async function copyBarcode(text: string): Promise<void> {
  if (!text) return
  try {
    await navigator.clipboard.writeText(text)
    copied.value = true
    setTimeout(() => {
      copied.value = false
    }, 1500)
  } catch {
    // 忽略剪贴板权限异常
  }
}

function formatTime(iso: string | null | undefined): string {
  if (!iso) return '--:--:--'
  try {
    const d = new Date(iso)
    return d.toLocaleTimeString('zh-CN', {
      hour12: false,
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
    })
  } catch {
    return iso
  }
}

function startPolling(): void {
  stopPolling()
  void fetchLiveData()
  pollTimer = setInterval(() => {
    void fetchLiveData()
  }, 1500)
}

function stopPolling(): void {
  if (pollTimer) {
    clearInterval(pollTimer)
    pollTimer = null
  }
}

watch(
  () => props.deviceId,
  (newId) => {
    liveData.value = null
    triggerResult.value = null
    if (newId) {
      startPolling()
    } else {
      stopPolling()
    }
  },
  { immediate: true },
)

function handleVisibilityChange(): void {
  if (document.visibilityState === 'visible') {
    if (props.deviceId && !pollTimer) {
      startPolling()
    }
  } else {
    stopPolling()
  }
}

onMounted(() => {
  document.addEventListener('visibilitychange', handleVisibilityChange)
})

onBeforeUnmount(() => {
  document.removeEventListener('visibilitychange', handleVisibilityChange)
  stopPolling()
})
</script>

<template>
  <section class="card peripheral-card">
    <header class="peripheral-card__head">
      <div class="peripheral-card__title">
        <span class="icon">{{ isScale ? '⚖️' : '📷' }}</span>
        <div>
          <h3>{{ isScale ? '动态称重仪表可观测性看板' : '智能读码相机可观测性看板' }}</h3>
          <p class="sub-desc">
            实机现场通信实时示值、示值稳定判定、瞬态触发调试与历史流水
          </p>
        </div>
      </div>
      <div class="peripheral-card__actions">
        <StatusTag
          :tone="connected ? 'success' : 'danger'"
          :label="connected ? '链路在线 (Modbus TCP)' : '离线断开'"
        />
        <IndustrialButton
          tone="primary"
          :busy="triggering"
          :disabled="!connected"
          :title="!connected ? '外设离线，无法下发测试' : ''"
          @click="handleManualTrigger"
        >
          {{ isScale ? '⚡ 单次称重采样' : '⚡ 单次读码测试' }}
        </IndustrialButton>
      </div>
    </header>

    <!-- 触发反馈横幅 -->
    <div
      v-if="triggerResult"
      class="trigger-banner"
      :class="{
        'trigger-banner--success': triggerResult.success,
        'trigger-banner--fail': !triggerResult.success,
      }"
    >
      <span>{{ triggerResult.success ? '✓' : '⚠️' }} {{ triggerResult.message }}</span>
      <span v-if="triggerResult.latencyMs !== undefined" class="mono">
        响应耗时 {{ triggerResult.latencyMs }} ms
      </span>
    </div>

    <!-- 核心读数仪表区 -->
    <div class="peripheral-dashboard">
      <!-- 称重仪表显示屏 -->
      <template v-if="isScale">
        <div class="meter-panel">
          <div class="meter-panel__meta">
            <span class="meter-label">实时称重读数</span>
            <span
              class="stability-badge"
              :class="{
                'stability-badge--stable': liveData?.isStable,
                'stability-badge--unstable': !liveData?.isStable,
              }"
            >
              {{ liveData?.isStable ? '● 示值稳定 (STABLE)' : '○ 示值变化中' }}
            </span>
          </div>

          <div class="weight-display">
            <span class="weight-number">
              {{
                liveData?.currentWeight !== null && liveData?.currentWeight !== undefined
                  ? liveData.currentWeight.toFixed(liveData.decimals ?? 3)
                  : '--'
              }}
            </span>
            <span class="weight-unit">{{ liveData?.weightUnit || 'kg' }}</span>
          </div>

          <div class="meter-footer">
            <span>采样时效: {{ formatTime(liveData?.sampledAtUtc) }}</span>
            <span>数据质量: <b class="quality-text">{{ liveData?.quality || 'Good' }}</b></span>
          </div>
        </div>
      </template>

      <!-- 读码器显示屏 -->
      <template v-else-if="isCamera">
        <div class="scanner-panel">
          <div class="scanner-panel__meta">
            <span class="meter-label">最近识别条码 / 二维码</span>
            <span class="meter-time">识别时间: {{ formatTime(liveData?.lastScanTimeUtc) }}</span>
          </div>

          <div class="barcode-display">
            <span class="barcode-text" :class="{ empty: !liveData?.lastBarcode }">
              {{ liveData?.lastBarcode || '等待触发读码…' }}
            </span>
            <button
              v-if="liveData?.lastBarcode"
              type="button"
              class="copy-btn"
              :title="copied ? '已复制' : '复制完整条码'"
              @click="copyBarcode(liveData.lastBarcode)"
            >
              {{ copied ? '已复制 ✓' : '复制' }}
            </button>
          </div>

          <!-- 载荷结构拆解 -->
          <div v-if="parsedBarcodePayload" class="payload-breakdown">
            <div class="payload-item">
              <span class="payload-item__label">主物料条码</span>
              <span class="payload-item__val mono">{{ parsedBarcodePayload.rawBarcode }}</span>
            </div>
            <div v-if="parsedBarcodePayload.grossWeight" class="payload-item">
              <span class="payload-item__label">标称毛重</span>
              <span class="payload-item__val mono">{{ parsedBarcodePayload.grossWeight }} kg</span>
            </div>
            <div v-if="parsedBarcodePayload.netWeight" class="payload-item">
              <span class="payload-item__label">标称净重</span>
              <span class="payload-item__val mono">{{ parsedBarcodePayload.netWeight }} kg</span>
            </div>
          </div>
        </div>
      </template>
    </div>

    <!-- 最近历史流水表格 -->
    <div class="history-section">
      <header class="history-head">
        <h4>最近采样与操作流水 (最近 10 次)</h4>
        <small class="mono">自动刷新中</small>
      </header>

      <div class="history-table-wrapper">
        <table class="history-table">
          <thead>
            <tr>
              <th style="width: 70px">序号</th>
              <th style="width: 100px">时间</th>
              <th v-if="isScale" style="width: 130px">重量示值</th>
              <th v-if="isScale" style="width: 110px">稳定状态</th>
              <th v-if="isCamera">条码内容</th>
              <th style="width: 100px">数据质量</th>
              <th>触发来源 / 描述</th>
            </tr>
          </thead>
          <tbody>
            <tr v-if="!liveData?.history?.length">
              <td :colspan="isScale ? 6 : 5" class="empty-cell">
                暂无采样流水记录，可在右上角点击手动测试
              </td>
            </tr>
            <tr v-for="item in liveData?.history?.slice(0, 10)" :key="item.sequence">
              <td class="mono">#{{ item.sequence }}</td>
              <td class="mono">{{ formatTime(item.timestampUtc) }}</td>
              <td v-if="isScale" class="mono weight-val">
                {{ item.weight !== null && item.weight !== undefined ? item.weight.toFixed(liveData?.decimals ?? 3) : '--' }}
                {{ item.unit || 'kg' }}
              </td>
              <td v-if="isScale">
                <span
                  class="mini-stable-tag"
                  :class="{
                    'mini-stable-tag--stable': item.stable,
                    'mini-stable-tag--unstable': !item.stable,
                  }"
                >
                  {{ item.stable ? '稳定' : '未稳' }}
                </span>
              </td>
              <td v-if="isCamera" class="mono barcode-cell">
                {{ item.barcode || '--' }}
              </td>
              <td>
                <span class="quality-badge" :class="item.quality.toLowerCase()">
                  {{ item.quality }}
                </span>
              </td>
              <td class="desc-cell">{{ item.detail || '生产节拍采集' }}</td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>
  </section>
</template>

<style scoped>
.peripheral-card {
  margin-bottom: 20px;
  background: var(--color-bg-card, #1e222b);
  border: 1px solid var(--color-border-card, #2e3542);
  border-radius: 8px;
  padding: 18px 22px;
  color: var(--color-text, #f0f3f8);
}

.peripheral-card__head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-bottom: 16px;
  padding-bottom: 14px;
  border-bottom: 1px solid var(--color-border-subtle, #2a303c);
}

.peripheral-card__title {
  display: flex;
  align-items: center;
  gap: 12px;
}

.peripheral-card__title .icon {
  font-size: 28px;
  line-height: 1;
}

.peripheral-card__title h3 {
  margin: 0;
  font-size: 17px;
  font-weight: 600;
  color: #fff;
}

.peripheral-card__title .sub-desc {
  margin: 3px 0 0 0;
  font-size: 12px;
  color: #8b949e;
}

.peripheral-card__actions {
  display: flex;
  align-items: center;
  gap: 12px;
}

.trigger-banner {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 8px 14px;
  border-radius: 6px;
  font-size: 13px;
  margin-bottom: 16px;
}

.trigger-banner--success {
  background: rgba(46, 160, 67, 0.15);
  border: 1px solid #2ea043;
  color: #56d364;
}

.trigger-banner--fail {
  background: rgba(248, 81, 73, 0.15);
  border: 1px solid #f85149;
  color: #ff7b72;
}

.peripheral-dashboard {
  margin-bottom: 20px;
}

/* 称重仪表高亮显示面板 */
.meter-panel {
  background: #14171d;
  border: 1px solid #29303d;
  border-radius: 8px;
  padding: 18px 24px;
  box-shadow: inset 0 2px 6px rgba(0, 0, 0, 0.3);
}

.meter-panel__meta {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-bottom: 10px;
}

.meter-label {
  font-size: 13px;
  font-weight: 600;
  color: #8b949e;
  text-transform: uppercase;
  letter-spacing: 0.5px;
}

.stability-badge {
  font-size: 12px;
  font-weight: 600;
  padding: 2px 10px;
  border-radius: 12px;
}

.stability-badge--stable {
  background: rgba(35, 134, 54, 0.2);
  border: 1px solid #3fb950;
  color: #3fb950;
}

.stability-badge--unstable {
  background: rgba(210, 153, 34, 0.2);
  border: 1px solid #d29922;
  color: #e3b341;
}

.weight-display {
  display: flex;
  align-items: baseline;
  gap: 12px;
  margin: 8px 0 14px 0;
}

.weight-number {
  font-family: 'Consolas', 'Menlo', monospace;
  font-size: 46px;
  font-weight: 700;
  color: #58a6ff;
  letter-spacing: 2px;
  line-height: 1;
  text-shadow: 0 0 16px rgba(88, 166, 255, 0.35);
}

.weight-unit {
  font-size: 20px;
  font-weight: 600;
  color: #8b949e;
}

.meter-footer {
  display: flex;
  justify-content: space-between;
  font-size: 12px;
  color: #7d8590;
  border-top: 1px solid #21262d;
  padding-top: 10px;
}

.quality-text {
  color: #3fb950;
}

/* 扫码相机高亮显示面板 */
.scanner-panel {
  background: #14171d;
  border: 1px solid #29303d;
  border-radius: 8px;
  padding: 18px 24px;
}

.scanner-panel__meta {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-bottom: 12px;
}

.meter-time {
  font-size: 12px;
  color: #8b949e;
}

.barcode-display {
  display: flex;
  justify-content: space-between;
  align-items: center;
  background: #0d1117;
  border: 1px solid #30363d;
  border-radius: 6px;
  padding: 12px 18px;
  margin-bottom: 14px;
}

.barcode-text {
  font-family: 'Consolas', 'Menlo', monospace;
  font-size: 20px;
  font-weight: 600;
  color: #7ee787;
  word-break: break-all;
}

.barcode-text.empty {
  color: #6e7681;
  font-size: 16px;
  font-style: italic;
}

.copy-btn {
  background: #21262d;
  border: 1px solid #363b42;
  color: #c9d1d9;
  padding: 5px 12px;
  font-size: 12px;
  border-radius: 4px;
  cursor: pointer;
  margin-left: 14px;
  white-space: nowrap;
}

.copy-btn:hover {
  background: #30363d;
  color: #fff;
}

.payload-breakdown {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(200px, 1fr));
  gap: 12px;
  padding-top: 10px;
  border-top: 1px solid #21262d;
}

.payload-item {
  display: flex;
  flex-direction: column;
  gap: 3px;
  background: #161b22;
  padding: 8px 12px;
  border-radius: 6px;
  border: 1px solid #21262d;
}

.payload-item__label {
  font-size: 11px;
  color: #8b949e;
}

.payload-item__val {
  font-size: 13px;
  font-weight: 600;
  color: #f0f6fc;
}

/* 历史流水表格 */
.history-section {
  border-top: 1px solid #2a303c;
  padding-top: 16px;
}

.history-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-bottom: 12px;
}

.history-head h4 {
  margin: 0;
  font-size: 14px;
  font-weight: 600;
  color: #c9d1d9;
}

.history-head small {
  color: #8b949e;
  font-size: 11px;
}

.history-table-wrapper {
  overflow-x: auto;
}

.history-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 13px;
}

.history-table th {
  text-align: left;
  padding: 8px 10px;
  background: #161b22;
  color: #8b949e;
  font-weight: 600;
  border-bottom: 1px solid #30363d;
}

.history-table td {
  padding: 8px 10px;
  border-bottom: 1px solid #21262d;
  color: #c9d1d9;
}

.history-table tr:hover {
  background: rgba(255, 255, 255, 0.02);
}

.empty-cell {
  text-align: center;
  color: #6e7681;
  padding: 24px 0 !important;
  font-style: italic;
}

.weight-val {
  font-weight: 600;
  color: #58a6ff;
}

.barcode-cell {
  color: #7ee787;
}

.mini-stable-tag {
  display: inline-block;
  padding: 2px 6px;
  font-size: 11px;
  border-radius: 4px;
}

.mini-stable-tag--stable {
  background: rgba(35, 134, 54, 0.2);
  color: #3fb950;
  border: 1px solid #238636;
}

.mini-stable-tag--unstable {
  background: rgba(210, 153, 34, 0.2);
  color: #d29922;
  border: 1px solid #9e6a03;
}

.quality-badge {
  display: inline-block;
  padding: 1px 6px;
  font-size: 11px;
  border-radius: 4px;
  background: rgba(35, 134, 54, 0.15);
  color: #3fb950;
}

.quality-badge.bad {
  background: rgba(248, 81, 73, 0.15);
  color: #f85149;
}

.mono {
  font-family: 'Consolas', 'Menlo', monospace;
}
</style>
