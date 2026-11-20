<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { PeripheralLiveResponse, PeripheralRecordItem } from '@/contracts/production'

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

// 历史流水真分页状态（方案 B 动静分离，后端保留最近 100 条）
const historyPage = ref(1)
const historyPageSize = ref(10)
const historyTotal = ref(0)
const historyLoading = ref(false)
const historyItems = ref<PeripheralRecordItem[]>([])

let pollTimer: ReturnType<typeof setInterval> | null = null

const isScale = computed(() => {
  return props.deviceType.toLowerCase() === 'scale' || props.deviceId.toUpperCase().includes('SCALE')
})

const isCamera = computed(() => {
  return (
    props.deviceType.toLowerCase().includes('camera') ||
    props.deviceType.toLowerCase().includes('barcodescanner') ||
    props.deviceId.toUpperCase().includes('CAM')
  )
})

interface ParsedBarcodePayload {
  orderNo: string | null
  barcode: string
  grossWeight: string | null
  netWeight: string | null
}

// 解析条码内的复合载荷（现场规范：1100879010 为生产单号，RF2665800682922 为物料条码，并附带毛重/净重）
const parsedBarcodePayload = computed<ParsedBarcodePayload | null>(() => {
  const code = liveData.value?.lastBarcode
  if (!code) return null

  // 1. 优先提取毛重与净重键值对
  const grossMatch = code.match(/毛重\s*[:：]\s*([0-9.]+)/)
  const netMatch = code.match(/净重\s*[:：]\s*([0-9.]+)/)
  const grossWeight = grossMatch?.[1] ?? null
  const netWeight = netMatch?.[1] ?? null

  // 2. 匹配显式条码标签（条码:RFxxx）
  const explicitBarcodeMatch = code.match(/条码\s*[:：]\s*([a-zA-Z0-9_-]+)/)
  const explicitBarcode = explicitBarcodeMatch?.[1] ?? null

  // 3. 按分号拆解首行段落
  const lines = code.split(/[\r\n]+/)
  const firstLine = lines[0] ?? code

  if (firstLine.includes(';')) {
    const segments = firstLine
      .split(';')
      .map((s) => s.trim())
      .filter(Boolean)
    if (segments.length >= 2) {
      // 现场标准复合格式：segments[0] 为生产单号 (如 1100879010)，segments[1] 为物料条码 (如 RF2665800682922)
      return {
        orderNo: segments[0] ?? null,
        barcode: explicitBarcode ?? segments[1] ?? code,
        grossWeight,
        netWeight,
      }
    }
  }

  // 4. 若无分号但匹配到显式条码或重量
  if (explicitBarcode || grossWeight || netWeight) {
    return {
      orderNo: null,
      barcode: explicitBarcode ?? code,
      grossWeight,
      netWeight,
    }
  }

  return null
})

async function fetchLiveData(): Promise<void> {
  if (!props.deviceId) return
  try {
    const res = await services.query.peripheralLive(props.deviceId)
    const prevLatestSeq = liveData.value?.history[0]?.sequence
    liveData.value = res
    const newLatestSeq = res.history[0]?.sequence

    // 若操作员正处于第 1 页且有新流水产生，自动联动刷新第一页保持同步
    if (historyPage.value === 1 && newLatestSeq !== prevLatestSeq) {
      void fetchHistory(1, historyPageSize.value)
    }
  } catch {
    // 轮询异常静默重试
  }
}

async function fetchHistory(
  page: number = historyPage.value,
  pageSize: number = historyPageSize.value,
): Promise<void> {
  if (!props.deviceId) return
  historyLoading.value = true
  try {
    const res = await services.query.peripheralHistory(props.deviceId, page, pageSize)
    historyItems.value = res.items
    historyTotal.value = res.totalCount
    historyPage.value = res.page
    historyPageSize.value = res.pageSize
  } catch {
    // 静默保留当前流水
  } finally {
    historyLoading.value = false
  }
}

function handlePageChange(newPage: number): void {
  historyPage.value = newPage
  void fetchHistory(newPage, historyPageSize.value)
}

function handlePageSizeChange(newPageSize: number): void {
  historyPageSize.value = newPageSize
  historyPage.value = 1
  void fetchHistory(1, newPageSize)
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
    // 立即刷新最新仪表与历史流水
    await fetchLiveData()
    await fetchHistory(historyPage.value, historyPageSize.value)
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
    historyItems.value = []
    historyTotal.value = 0
    historyPage.value = 1
    if (newId) {
      startPolling()
      void fetchHistory(1, historyPageSize.value)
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
        <div class="title-wrap">
          <h3 class="card-headline">{{ isScale ? '动态称重仪表可观测看板' : '智能读码相机可观测看板' }}</h3>
          <p class="sub-desc">实机现场通信实时示值、示值稳定判定、瞬态触发调试与历史流水</p>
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
      <span class="banner-msg">{{ triggerResult.success ? '✓' : '⚠️' }} {{ triggerResult.message }}</span>
      <span v-if="triggerResult.latencyMs !== undefined" class="banner-latency mono">
        响应耗时 {{ triggerResult.latencyMs }} ms
      </span>
    </div>

    <!-- 核心读数仪表区 -->
    <div class="peripheral-dashboard">
      <!-- 称重仪表显示屏 -->
      <template v-if="isScale">
        <div class="meter-panel">
          <div class="meter-panel__meta">
            <span class="meter-label">实时称重示值</span>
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
            <span class="weight-number mono">
              {{
                liveData?.currentWeight !== null && liveData?.currentWeight !== undefined
                  ? liveData.currentWeight.toFixed(liveData.decimals ?? 3)
                  : '--'
              }}
            </span>
            <span class="weight-unit">{{ liveData?.weightUnit || 'kg' }}</span>
          </div>

          <div class="meter-footer">
            <span class="meta-item"
              >采样时效: <b class="mono">{{ formatTime(liveData?.sampledAtUtc) }}</b></span
            >
            <span class="meta-item"
              >数据质量: <b class="quality-text mono">{{ liveData?.quality || 'Good' }}</b></span
            >
          </div>
        </div>
      </template>

      <!-- 读码器显示屏 -->
      <template v-else-if="isCamera">
        <div class="scanner-panel">
          <div class="scanner-panel__meta">
            <span class="meter-label">最近识别条码 / 二维码</span>
            <span class="meter-time"
              >识别时间: <b class="mono">{{ formatTime(liveData?.lastScanTimeUtc) }}</b></span
            >
          </div>

          <div class="barcode-display">
            <span class="barcode-text mono" :class="{ empty: !liveData?.lastBarcode }">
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
            <div v-if="parsedBarcodePayload.orderNo" class="payload-item">
              <span class="payload-item__label">生产单号</span>
              <span class="payload-item__val mono">{{ parsedBarcodePayload.orderNo }}</span>
            </div>
            <div class="payload-item">
              <span class="payload-item__label">条码</span>
              <span class="payload-item__val mono">{{ parsedBarcodePayload.barcode }}</span>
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

    <!-- 最近历史流水表格（方案 B 动静分离，支持 100 条真分页） -->
    <div class="history-section">
      <header class="history-head">
        <h4>最近采样与操作流水 (保留最近 100 条)</h4>
        <small class="mono">现场实时流水</small>
      </header>

      <div class="history-table-wrapper">
        <table class="history-table">
          <thead>
            <tr>
              <th class="col-seq">序号</th>
              <th class="col-time">时间</th>
              <th v-if="isScale" class="col-weight">重量示值</th>
              <th v-if="isScale" class="col-status">稳定状态</th>
              <th v-if="isCamera" class="col-barcode">内容</th>
              <th class="col-quality">质量</th>
              <th class="col-desc">触发来源 / 描述</th>
            </tr>
          </thead>
          <tbody>
            <tr v-if="!historyItems.length">
              <td :colspan="isScale ? 6 : 5" class="empty-cell">暂无采样流水记录，可在右上角点击手动测试</td>
            </tr>
            <tr v-for="(item, idx) in historyItems" :key="item.sequence">
              <td class="mono seq-cell">
                #{{ String((historyPage - 1) * historyPageSize + idx + 1).padStart(2, '0') }}
              </td>
              <td class="mono time-cell">{{ formatTime(item.timestampUtc) }}</td>
              <td v-if="isScale" class="mono weight-val">
                {{
                  item.weight !== null && item.weight !== undefined
                    ? item.weight.toFixed(liveData?.decimals ?? 3)
                    : '--'
                }}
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
              <td v-if="isCamera" class="mono barcode-cell" :title="item.barcode || '--'">
                {{ item.barcode || '--' }}
              </td>
              <td>
                <span class="quality-badge" :class="item.quality.toLowerCase()">
                  {{ item.quality }}
                </span>
              </td>
              <td class="desc-cell" :title="item.detail || '生产节拍采集'">
                {{ item.detail || '生产节拍采集' }}
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- 工业级标准分页器 -->
      <div v-if="historyTotal > 0" class="history-pagination">
        <IndustrialPagination
          :page="historyPage"
          :page-size="historyPageSize"
          :total="historyTotal"
          :page-size-options="[10, 20, 50]"
          size="dense"
          layout="standard"
          :loading="historyLoading"
          @update:page="handlePageChange"
          @update:page-size="handlePageSizeChange"
        />
      </div>
    </div>
  </section>
</template>

<style scoped>
/* 严格遵循 DESIGN.MD 工控暖灰基线与盒模型规范，禁止根节点外部 margin */
.peripheral-card {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: var(--dps-radius-md, 6px);
  padding: 18px 20px;
  box-shadow: var(--dps-shadow-sm, 0 1px 3px rgb(0 0 0 / 5%));
  color: var(--dps-text, #1c1917);
}

.peripheral-card__head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  gap: 16px;
  margin-bottom: 16px;
  padding-bottom: 14px;
  border-bottom: 1px solid var(--dps-border, #dfd7c8);
}

.peripheral-card__title {
  display: flex;
  align-items: center;
  gap: 12px;
  min-width: 0;
}

.peripheral-card__title .icon {
  font-size: 26px;
  line-height: 1;
  flex-shrink: 0;
}

.title-wrap {
  min-width: 0;
}

.card-headline {
  margin: 0;
  font-size: 16px;
  font-weight: 700;
  color: var(--dps-text, #1c1917);
  line-height: 1.3;
}

.sub-desc {
  margin: 3px 0 0;
  font-size: 12px;
  color: var(--dps-text-subtle, #78716c);
}

.peripheral-card__actions {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-shrink: 0;
}

/* 触发测试反馈横幅 */
.trigger-banner {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 8px 14px;
  border-radius: var(--dps-radius-sm, 4px);
  font-size: 13px;
  margin-bottom: 14px;
}

.trigger-banner--success {
  background: rgb(22 163 74 / 8%);
  border: 1px solid var(--dps-success, #16a34a);
  color: #15803d;
}

.trigger-banner--fail {
  background: rgb(220 38 38 / 8%);
  border: 1px solid var(--dps-danger, #dc2626);
  color: var(--dps-danger, #dc2626);
}

.banner-msg {
  font-weight: 600;
}

.banner-latency {
  font-size: 12px;
}

.peripheral-dashboard {
  margin-bottom: 18px;
}

/* 称重仪表显示面板：温润工业高对比仪器视窗 */
.meter-panel {
  background: var(--dps-surface-2, #f3efe6);
  border: 1px solid var(--dps-border-strong, #cfc4b0);
  border-radius: var(--dps-radius-md, 6px);
  padding: 16px 20px;
  box-shadow: inset 0 1px 3px rgb(0 0 0 / 4%);
}

.meter-panel__meta {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-bottom: 8px;
}

.meter-label {
  font-size: 13px;
  font-weight: 700;
  color: var(--dps-text-subtle, #78716c);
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
  background: rgb(22 163 74 / 12%);
  border: 1px solid var(--dps-success, #16a34a);
  color: #15803d;
}

.stability-badge--unstable {
  background: rgb(217 119 6 / 12%);
  border: 1px solid var(--dps-warn, #d97706);
  color: #b45309;
}

.weight-display {
  display: flex;
  align-items: baseline;
  gap: 12px;
  margin: 6px 0 12px;
}

.weight-number {
  font-size: 44px;
  font-weight: 700;
  color: var(--dps-text, #1c1917);
  letter-spacing: 1px;
  line-height: 1;
}

.weight-unit {
  font-size: 18px;
  font-weight: 600;
  color: var(--dps-text-subtle, #78716c);
}

.meter-footer {
  display: flex;
  justify-content: space-between;
  font-size: 12px;
  color: var(--dps-text-subtle, #78716c);
  border-top: 1px solid var(--dps-border, #dfd7c8);
  padding-top: 8px;
}

.quality-text {
  color: #15803d;
}

/* 读码相机高亮显示面板 */
.scanner-panel {
  background: var(--dps-surface-2, #f3efe6);
  border: 1px solid var(--dps-border-strong, #cfc4b0);
  border-radius: var(--dps-radius-md, 6px);
  padding: 16px 20px;
  box-shadow: inset 0 1px 3px rgb(0 0 0 / 4%);
}

.scanner-panel__meta {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-bottom: 10px;
}

.meter-time {
  font-size: 12px;
  color: var(--dps-text-subtle, #78716c);
}

.barcode-display {
  display: flex;
  justify-content: space-between;
  align-items: center;
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: var(--dps-radius-sm, 4px);
  padding: 10px 14px;
  margin-bottom: 12px;
  min-width: 0;
}

.barcode-text {
  font-size: 18px;
  font-weight: 700;
  color: #0f766e;
  word-break: break-all;
}

.barcode-text.empty {
  color: var(--dps-text-subtle, #78716c);
  font-size: 15px;
  font-style: italic;
}

.copy-btn {
  background: var(--dps-surface-2, #f3efe6);
  border: 1px solid var(--dps-border-strong, #cfc4b0);
  color: var(--dps-text, #1c1917);
  padding: 4px 10px;
  font-size: 12px;
  font-weight: 500;
  border-radius: var(--dps-radius-sm, 4px);
  cursor: pointer;
  margin-left: 12px;
  white-space: nowrap;
  flex-shrink: 0;
  transition: all 0.15s ease;
}

.copy-btn:hover {
  background: var(--dps-border, #dfd7c8);
}

.payload-breakdown {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(180px, 1fr));
  gap: 10px;
  padding-top: 10px;
  border-top: 1px solid var(--dps-border, #dfd7c8);
}

.payload-item {
  display: flex;
  flex-direction: column;
  gap: 3px;
  background: var(--dps-surface, #fcfbf9);
  padding: 8px 12px;
  border-radius: var(--dps-radius-sm, 4px);
  border: 1px solid var(--dps-border, #dfd7c8);
  min-width: 0;
}

.payload-item__label {
  font-size: 11px;
  color: var(--dps-text-subtle, #78716c);
}

.payload-item__val {
  font-size: 13px;
  font-weight: 600;
  color: var(--dps-text, #1c1917);
  word-break: break-all;
}

/* 历史流水表格 */
.history-section {
  border-top: 1px solid var(--dps-border, #dfd7c8);
  padding-top: 14px;
}

.history-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  margin-bottom: 10px;
}

.history-head h4 {
  margin: 0;
  font-size: 13px;
  font-weight: 700;
  color: var(--dps-text, #1c1917);
}

.history-head small {
  color: var(--dps-text-subtle, #78716c);
  font-size: 11px;
}

.history-table-wrapper {
  overflow-x: auto;
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: var(--dps-radius-sm, 4px);
}

.history-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
  background: var(--dps-surface, #fcfbf9);
}

.history-table th {
  text-align: left;
  padding: 8px 10px;
  background: var(--dps-surface-2, #f3efe6);
  color: var(--dps-text-muted, #57534e);
  font-weight: 700;
  border-bottom: 1px solid var(--dps-border-strong, #cfc4b0);
}

.history-table td {
  padding: 8px 10px;
  border-bottom: 1px solid var(--dps-border, #dfd7c8);
  color: var(--dps-text, #1c1917);
}

.history-table tr:hover {
  background: var(--dps-surface-2, #f3efe6);
}

.empty-cell {
  text-align: center;
  color: var(--dps-text-subtle, #78716c);
  padding: 20px 0 !important;
  font-style: italic;
}

.weight-val {
  font-weight: 700;
  color: #0369a1;
}

.barcode-cell {
  color: #0f766e;
  font-weight: 600;
  word-break: break-all;
  white-space: pre-wrap;
  line-height: 1.4;
  font-size: 11px;
}

.mini-stable-tag {
  display: inline-block;
  padding: 2px 6px;
  font-size: 11px;
  border-radius: 4px;
}

.mini-stable-tag--stable {
  background: rgb(22 163 74 / 12%);
  color: #15803d;
  border: 1px solid var(--dps-success, #16a34a);
}

.mini-stable-tag--unstable {
  background: rgb(217 119 6 / 12%);
  color: #b45309;
  border: 1px solid var(--dps-warn, #d97706);
}

.quality-badge {
  display: inline-block;
  padding: 1px 6px;
  font-size: 11px;
  border-radius: 4px;
  background: rgb(22 163 74 / 12%);
  color: #15803d;
}

.quality-badge.bad {
  background: rgb(220 38 38 / 12%);
  color: var(--dps-danger, #dc2626);
}

.desc-cell {
  color: var(--dps-text-subtle, #78716c);
  white-space: nowrap;
  text-overflow: ellipsis;
  overflow: hidden;
  max-width: 140px;
}

.col-seq {
  width: 44px;
  white-space: nowrap;
}

.seq-cell {
  color: var(--dps-text-subtle, #78716c);
}

.col-time {
  width: 76px;
  white-space: nowrap;
}

.time-cell {
  white-space: nowrap;
}

.col-weight {
  width: 86px;
  white-space: nowrap;
}

.col-status {
  width: 68px;
  white-space: nowrap;
}

.col-barcode {
  min-width: 140px;
  max-width: 320px;
}

.col-quality {
  width: 58px;
  white-space: nowrap;
}

.col-desc {
  min-width: 110px;
  white-space: nowrap;
}

.mono {
  font-family: var(--dps-font-mono, 'JetBrains Mono', 'SFMono-Regular', monospace);
}

.history-pagination {
  display: flex;
  justify-content: flex-end;
  align-items: center;
  margin-top: 10px;
  padding-top: 8px;
  border-top: 1px dashed var(--dps-border, #dfd7c8);
}
</style>
