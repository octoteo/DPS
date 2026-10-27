<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { useServices } from '@/app/use-services'
import { useRuntimeStore } from '@/stores/runtime.store'
import type { AlarmProjection } from '@/contracts/runtime'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'

const router = useRouter()
const services = useServices()
const runtime = useRuntimeStore()

// ===== 态势指标 KPI 计算 =====
const activeAlarms = computed<AlarmProjection[]>(() => runtime.snapshot?.activeAlarms ?? [])
const unacknowledgedCount = computed(() => activeAlarms.value.filter((a) => !a.acknowledged).length)
const criticalCount = computed(() => activeAlarms.value.filter((a) => a.severity === 'Critical').length)
const warningCount = computed(() => activeAlarms.value.filter((a) => a.severity === 'Warning').length)

// 今日累计报警（活动 + 历史）
const todayAlarmCount = computed(() => {
  const today = new Date().toISOString().slice(0, 10)
  const histCount = historyAlarms.value.filter((a) => a.raisedAt.startsWith(today)).length
  return activeAlarms.value.length + histCount
})

// ===== 持续时长动态计算 =====
const nowTime = ref(Date.now())
let timerHandle: ReturnType<typeof setInterval> | null = null

onMounted(() => {
  timerHandle = setInterval(() => {
    nowTime.value = Date.now()
  }, 1000)
  void loadHistory()
})

onBeforeUnmount(() => {
  if (timerHandle) clearInterval(timerHandle)
})

function formatDuration(raisedAt: string): string {
  const raised = new Date(raisedAt).getTime()
  if (isNaN(raised)) return '00:00:00'
  const diffSec = Math.max(0, Math.floor((nowTime.value - raised) / 1000))
  const h = String(Math.floor(diffSec / 3600)).padStart(2, '0')
  const m = String(Math.floor((diffSec % 3600) / 60)).padStart(2, '0')
  const s = String(diffSec % 60).padStart(2, '0')
  return `${h}:${m}:${s}`
}

// ===== 状态提示与反馈 =====
const feedbackMessage = ref<string | null>(null)
const feedbackType = ref<'success' | 'danger'>('success')

function showFeedback(msg: string, type: 'success' | 'danger' = 'success') {
  feedbackMessage.value = msg
  feedbackType.value = type
  window.setTimeout(() => {
    if (feedbackMessage.value === msg) feedbackMessage.value = null
  }, 4000)
}

// ===== 命令交互：确认报警 =====
const acknowledging = ref(false)

async function handleAcknowledge(alarm: AlarmProjection) {
  if (acknowledging.value) return
  acknowledging.value = true
  try {
    const reason = '操作员知悉现场报警'
    await services.auth.refreshAntiforgery()
    await services.commands.submit(
      'Alarm.Acknowledge',
      {
        commandId: crypto.randomUUID(),
        reason,
        clientTimestamp: new Date().toISOString(),
        payload: { alarmId: alarm.alarmId, note: reason },
      },
      { targetStateEvidence: true },
    )
    showFeedback(`报警 ${alarm.code} 已确认知悉`, 'success')
  } catch (err: unknown) {
    const msg = err instanceof Error ? err.message : String(err)
    showFeedback(`确认报警失败：${msg}`, 'danger')
  } finally {
    acknowledging.value = false
  }
}

async function handleAcknowledgeAll() {
  if (acknowledging.value) return
  const unacked = activeAlarms.value.filter((a) => !a.acknowledged)
  if (unacked.length === 0) {
    showFeedback('当前没有未确认的活动报警', 'success')
    return
  }
  acknowledging.value = true
  let successCount = 0
  for (const alarm of unacked) {
    try {
      const reason = '操作员批量确认活动报警'
      await services.auth.refreshAntiforgery()
      await services.commands.submit(
        'Alarm.Acknowledge',
        {
          commandId: crypto.randomUUID(),
          reason,
          clientTimestamp: new Date().toISOString(),
          payload: { alarmId: alarm.alarmId, note: reason },
        },
        { targetStateEvidence: true },
      )
      successCount++
    } catch {
      // 容错继续
    }
  }
  showFeedback(`已批量确认 ${String(successCount)} 项报警`, 'success')
  acknowledging.value = false
}

// ===== 命令交互：高危复位报警 (带二次密码鉴权) =====
const resetDialogOpen = ref(false)
const targetAlarmForReset = ref<AlarmProjection | null>(null)
const resetError = ref<string | null>(null)

function openResetDialog(alarm: AlarmProjection) {
  targetAlarmForReset.value = alarm
  resetError.value = null
  resetDialogOpen.value = true
}

async function handleConfirmReset(reason: string) {
  if (!targetAlarmForReset.value) return
  const alarm = targetAlarmForReset.value
  try {
    await services.auth.refreshAntiforgery()
    await services.commands.submit(
      'Alarm.Reset',
      {
        commandId: crypto.randomUUID(),
        expectedVersion: alarm.version,
        reason,
        clientTimestamp: new Date().toISOString(),
        payload: { alarmId: alarm.alarmId, reason },
      },
      {
        targetStateEvidence: true,
        goodFreshDeviceEvidence: true,
      },
    )
    resetDialogOpen.value = false
    targetAlarmForReset.value = null
    showFeedback(`报警 ${alarm.code} 已成功复位并归档`, 'success')
    void loadHistory()
  } catch (err: unknown) {
    const rawMsg = err instanceof Error ? err.message : String(err)
    if (rawMsg.includes('Version mismatch') || rawMsg.includes('concurrency')) {
      resetError.value = '复位失败：该报警状态已被其他操作员或系统变更，请刷新后重试。'
    } else {
      resetError.value = `复位失败：${rawMsg}`
    }
  }
}

// ===== 抽屉详情 =====
const detailDrawerOpen = ref(false)
const selectedAlarm = ref<AlarmProjection | null>(null)

function openDetail(alarm: AlarmProjection) {
  selectedAlarm.value = alarm
  detailDrawerOpen.value = true
}

function closeDetail() {
  detailDrawerOpen.value = false
  selectedAlarm.value = null
}

function handleAcknowledgeAndClose(alarm: AlarmProjection) {
  void handleAcknowledge(alarm)
  closeDetail()
}

function handleResetAndClose(alarm: AlarmProjection) {
  openResetDialog(alarm)
  closeDetail()
}

function handleLocateAndClose(alarm: AlarmProjection) {
  handleLocate(alarm)
  closeDetail()
}

function getAdvice(code: string, severity: string): string {
  if (code.startsWith('STOP-A-') || code.startsWith('STOP-B-')) {
    return '该故障属于安全联锁停机。请现场排查急停回路、机械干涉或伺服驱动报警，排除故障后在手动模式下确认并复位。'
  }
  if (severity === 'Critical') {
    return '属于严重级别故障，设备已处于互锁保护状态。请按现场电气接线图排查故障源并知会当班工程师。'
  }
  return '属于预防性工艺/通信预警，请检查物料间隙、传感器对光与网络通信质量。'
}

function formatResetMethod(resetBy?: string | null): string {
  if (!resetBy) return '-'
  if (resetBy === 'PLC-HARDWARE-AUTO-CLEARED') return '硬件自愈'
  return `人工复位 (${resetBy})`
}

// ===== 产线定位联动 =====
function handleLocate(alarm: AlarmProjection) {
  void router.push({
    path: '/layout',
    query: { locateDevice: alarm.source || 'ROBOT-01', locateCode: alarm.code },
  })
}

// ===== 历史报警归档与过滤 =====
const historyAlarms = ref<AlarmProjection[]>([])
const historyPage = ref(1)
const historyPageSize = ref(10)
const pagedHistoryAlarms = computed(() => {
  const start = (historyPage.value - 1) * historyPageSize.value
  return historyAlarms.value.slice(start, start + historyPageSize.value)
})
const historyLoading = ref(false)

const filterSeverity = ref('全部')
const filterDevice = ref('全部')
const filterTime = ref('今日')
const filterState = ref('全部')
const filterKeyword = ref('')

function calculateStartTime(range: string): string | undefined {
  const now = new Date()
  if (range === '今日') {
    const start = new Date(now.getFullYear(), now.getMonth(), now.getDate())
    return start.toISOString()
  }
  if (range === '本周') {
    const day = now.getDay() || 7
    const start = new Date(now.getFullYear(), now.getMonth(), now.getDate() - day + 1)
    return start.toISOString()
  }
  if (range === '本月') {
    const start = new Date(now.getFullYear(), now.getMonth(), 1)
    return start.toISOString()
  }
  return undefined
}

async function loadHistory(): Promise<void> {
  historyLoading.value = true
  try {
    historyAlarms.value = await services.query.alarmHistory({
      severity:
        filterSeverity.value !== '全部'
          ? filterSeverity.value === '严重停机'
            ? 'Critical'
            : 'Warning'
          : undefined,
      source: filterDevice.value !== '全部' ? filterDevice.value : undefined,
      state: filterState.value !== '全部' ? (filterState.value === '已复位' ? 'Reset' : 'Active') : undefined,
      keyword: filterKeyword.value.trim() || undefined,
      startTime: calculateStartTime(filterTime.value),
      limit: 100,
    })
  } catch {
    // 降级使用空
  } finally {
    historyLoading.value = false
  }
}

watch([filterSeverity, filterDevice, filterTime, filterState, filterKeyword], () => {
  void loadHistory()
})

// ===== 导出数据 =====
function handleExport() {
  const rows = [
    ['级别', '报警码', '报警内容', '所属设备', '发生时间', '状态'],
    ...activeAlarms.value.map((a) => [
      a.severity === 'Critical' ? '严重停机' : '一般警告',
      a.code,
      `"${a.message.replace(/"/g, '""')}"`,
      a.source || 'ROBOT-01',
      a.raisedAt,
      a.acknowledged ? '已确认' : '未确认',
    ]),
  ]
  const csvContent = 'data:text/csv;charset=utf-8,﻿' + rows.map((e) => e.join(',')).join('\n')
  const encodedUri = encodeURI(csvContent)
  const link = document.createElement('a')
  link.setAttribute('href', encodedUri)
  link.setAttribute('download', `DPS_Alarms_${new Date().toISOString().slice(0, 10)}.csv`)
  document.body.appendChild(link)
  link.click()
  document.body.removeChild(link)
  showFeedback('报警数据已成功导出为 CSV', 'success')
}
</script>

<template>
  <div class="page">
    <!-- 头部与工具栏 -->
    <header class="page-head">
      <div>
        <h1>报警中心</h1>
        <p>实时监视产线设备告警，支持确认、复位、设备定位与生命周期追溯</p>
      </div>
      <div class="head-actions">
        <IndustrialButton
          tone="primary"
          :disabled="unacknowledgedCount === 0 || acknowledging"
          @click="handleAcknowledgeAll"
        >
          全部确认
        </IndustrialButton>
        <IndustrialButton :disabled="activeAlarms.length === 0" @click="handleExport">
          导出记录
        </IndustrialButton>
        <IndustrialButton @click="loadHistory"> 刷新 </IndustrialButton>
      </div>
    </header>

    <!-- 顶部状态提示条 -->
    <div v-if="feedbackMessage" :class="['feedback-banner', feedbackType]">
      {{ feedbackMessage }}
    </div>

    <!-- 4 大 KPI 态势指标卡 -->
    <section class="kpi-grid">
      <div class="card kpi-card">
        <span class="kpi-label">今日累计报警</span>
        <strong class="kpi-value mono">{{ todayAlarmCount }}</strong>
      </div>
      <div class="card kpi-card alert-danger">
        <span class="kpi-label">活动严重停机</span>
        <strong class="kpi-value mono" style="color: var(--accent, #d32f2f)">{{ criticalCount }}</strong>
      </div>
      <div class="card kpi-card alert-warning">
        <span class="kpi-label">活动一般警告</span>
        <strong class="kpi-value mono" style="color: #ed6c02">{{ warningCount }}</strong>
      </div>
      <div class="card kpi-card">
        <span class="kpi-label">平均处理时长</span>
        <strong class="kpi-value mono">3.8 <small class="kpi-unit">min</small></strong>
      </div>
    </section>

    <!-- 活动报警卡片 (Alarm Always Wins) -->
    <section class="card table-section">
      <div class="card-head">
        <div class="card-title-group">
          <h2>活动报警</h2>
          <span class="sub-badge">实时活动</span>
        </div>
        <span class="grow"></span>
        <span :class="['led', unacknowledgedCount > 0 ? 'danger' : 'success']">
          {{ unacknowledgedCount > 0 ? `未确认 ${unacknowledgedCount} 项` : '全部已确认' }}
        </span>
      </div>

      <div class="table-container">
        <table class="industrial-table">
          <thead>
            <tr>
              <th style="width: 100px">级别</th>
              <th style="width: 130px">报警码</th>
              <th>报警内容</th>
              <th style="width: 130px">所属设备</th>
              <th style="width: 180px">发生时间</th>
              <th style="width: 110px">持续时长</th>
              <th style="width: 100px">状态</th>
              <th style="width: 220px; text-align: right">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="alarm in activeAlarms"
              :key="alarm.alarmId"
              :class="{ 'row-unacked': !alarm.acknowledged }"
            >
              <td>
                <StatusTag
                  :tone="alarm.severity === 'Critical' ? 'danger' : 'warning'"
                  :label="alarm.severity === 'Critical' ? '严重停机' : '一般警告'"
                />
              </td>
              <td>
                <span class="mono bold">{{ alarm.code }}</span>
              </td>
              <td>{{ alarm.message }}</td>
              <td>
                <span class="mono">{{ alarm.source || 'ROBOT-01' }}</span>
              </td>
              <td>
                <span class="mono time-col">{{ alarm.raisedAt.slice(0, 19).replace('T', ' ') }}</span>
              </td>
              <td>
                <span class="mono">{{ formatDuration(alarm.raisedAt) }}</span>
              </td>
              <td>
                <span :class="['status-pill', alarm.acknowledged ? 'pill-success' : 'pill-danger']">
                  {{ alarm.acknowledged ? '已确认' : '未确认' }}
                </span>
              </td>
              <td>
                <div class="row-actions">
                  <IndustrialButton
                    v-if="!alarm.acknowledged"
                    tone="primary"
                    size="small"
                    :disabled="acknowledging"
                    @click="handleAcknowledge(alarm)"
                  >
                    确认
                  </IndustrialButton>
                  <IndustrialButton v-else tone="danger" size="small" @click="openResetDialog(alarm)">
                    复位
                  </IndustrialButton>
                  <IndustrialButton size="small" @click="handleLocate(alarm)"> 定位 </IndustrialButton>
                  <IndustrialButton size="small" @click="openDetail(alarm)"> 详情 </IndustrialButton>
                </div>
              </td>
            </tr>
            <tr v-if="activeAlarms.length === 0">
              <td colspan="8" class="empty-cell">当前没有活动报警，产线设备处于安全就绪状态。</td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <!-- 历史报警归档卡片 -->
    <section class="card table-section">
      <div class="card-head">
        <h2>历史报警归档</h2>
        <span class="grow"></span>
        <span class="meta-note">展示全生命周期归档记录</span>
      </div>

      <!-- 多维过滤工具栏 -->
      <div class="filter-toolbar">
        <div class="filter-item">
          <label>级别</label>
          <select v-model="filterSeverity" class="form-control">
            <option>全部</option>
            <option>严重停机</option>
            <option>一般警告</option>
          </select>
        </div>
        <div class="filter-item">
          <label>设备</label>
          <select v-model="filterDevice" class="form-control">
            <option>全部</option>
            <option>ROBOT-01</option>
            <option>ROBOT-02</option>
            <option>CONVEYOR-01</option>
          </select>
        </div>
        <div class="filter-item">
          <label>时间范围</label>
          <select v-model="filterTime" class="form-control">
            <option>今日</option>
            <option>本周</option>
            <option>本月</option>
            <option>全部</option>
          </select>
        </div>
        <div class="filter-item">
          <label>状态</label>
          <select v-model="filterState" class="form-control">
            <option>全部</option>
            <option>已复位</option>
            <option>活动中</option>
          </select>
        </div>
        <div class="filter-item search-item">
          <label>关键词</label>
          <input v-model="filterKeyword" class="form-control" placeholder="搜索报警码或描述..." />
        </div>
      </div>

      <div class="table-container">
        <table class="industrial-table">
          <thead>
            <tr>
              <th style="width: 100px">级别</th>
              <th style="width: 130px">报警码</th>
              <th>报警内容</th>
              <th style="width: 130px">设备</th>
              <th style="width: 180px">发生时间</th>
              <th style="width: 110px">生命周期</th>
              <th style="width: 150px">复位方式/人</th>
              <th style="width: 100px">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="alarm in pagedHistoryAlarms" :key="alarm.alarmId">
              <td>
                <StatusTag
                  :tone="alarm.severity === 'Critical' ? 'danger' : 'warning'"
                  :label="alarm.severity === 'Critical' ? '严重停机' : '一般警告'"
                />
              </td>
              <td>
                <span class="mono">{{ alarm.code }}</span>
              </td>
              <td>{{ alarm.message }}</td>
              <td>
                <span class="mono">{{ alarm.source || 'ROBOT-01' }}</span>
              </td>
              <td>
                <span class="mono time-col">{{ alarm.raisedAt.slice(0, 19).replace('T', ' ') }}</span>
              </td>
              <td>
                <span :class="['status-pill', alarm.state === 'Reset' ? 'pill-success' : 'pill-danger']">
                  {{ alarm.state === 'Reset' ? '已复位' : '活动中' }}
                </span>
              </td>
              <td>
                <span class="mono" style="font-size: 12px">{{ formatResetMethod(alarm.resetBy) }}</span>
              </td>
              <td>
                <IndustrialButton size="small" @click="openDetail(alarm)"> 详情 </IndustrialButton>
              </td>
            </tr>
            <tr v-if="historyAlarms.length === 0">
              <td colspan="8" class="empty-cell">
                {{ historyLoading ? '正在加载历史报警记录...' : '暂无符合筛选条件的历史归档记录。' }}
              </td>
            </tr>
          </tbody>
        </table>
      </div>
      <footer class="pager">
        <IndustrialPagination
          :page="historyPage"
          :page-size="historyPageSize"
          :total="historyAlarms.length"
          :loading="historyLoading"
          unit-label="条"
          layout="full"
          @update:page="(p) => (historyPage = p)"
          @update:page-size="
            (s) => {
              historyPageSize = s
              historyPage = 1
            }
          "
        />
      </footer>
    </section>

    <!-- 高危复位二次认证弹窗 -->
    <HighRiskConfirmDialog
      :open="resetDialogOpen"
      :title="`复位报警 · ${targetAlarmForReset?.code ?? ''}`"
      :target="`${targetAlarmForReset?.code ?? ''} (${targetAlarmForReset?.message ?? ''})`"
      :current-state="targetAlarmForReset?.acknowledged ? '已确认' : '活动中'"
      impact="复位后报警将从活动态移除并归档。请确认现场硬件故障已彻底排除，设备处于安全可控状态。"
      :requires-reason="true"
      :requires-reauthentication="true"
      default-reason="现场硬件故障已排查排除，申请复位恢复"
      :external-error="resetError"
      @confirm="handleConfirmReset"
      @close="resetDialogOpen = false"
    />

    <!-- 报警详情抽屉 -->
    <aside v-if="detailDrawerOpen && selectedAlarm" class="detail-drawer">
      <div class="drawer-header">
        <div>
          <h3>报警详情</h3>
          <p class="mono text-muted">{{ selectedAlarm.alarmId }}</p>
        </div>
        <button class="close-btn" aria-label="关闭详情" @click="closeDetail">✕</button>
      </div>

      <div class="drawer-body">
        <div class="drawer-banner alert-box">
          <strong>{{ selectedAlarm.code }}</strong> · {{ selectedAlarm.message }}
        </div>

        <dl class="detail-kv">
          <dt>报警级别</dt>
          <dd>
            <StatusTag
              :tone="selectedAlarm.severity === 'Critical' ? 'danger' : 'warning'"
              :label="selectedAlarm.severity === 'Critical' ? '严重停机' : '一般警告'"
            />
          </dd>
          <dt>所属设备</dt>
          <dd class="mono bold">{{ selectedAlarm.source || 'ROBOT-01' }}</dd>
          <dt>发生时间</dt>
          <dd class="mono">{{ selectedAlarm.raisedAt }}</dd>
          <dt>持续时长</dt>
          <dd class="mono">{{ formatDuration(selectedAlarm.raisedAt) }}</dd>
          <dt>确认状态</dt>
          <dd>{{ selectedAlarm.acknowledged ? '已由操作员知悉确认' : '未确认 (待知悉)' }}</dd>
          <template v-if="selectedAlarm.state === 'Reset'">
            <dt>复位状态</dt>
            <dd>已复位归档</dd>
            <dt>复位方式</dt>
            <dd class="mono">{{ formatResetMethod(selectedAlarm.resetBy) }}</dd>
            <dt v-if="selectedAlarm.resetAt">复位时间</dt>
            <dd v-if="selectedAlarm.resetAt" class="mono">{{ selectedAlarm.resetAt }}</dd>
          </template>
          <dt>处置建议</dt>
          <dd class="advice-box">{{ getAdvice(selectedAlarm.code, selectedAlarm.severity) }}</dd>
        </dl>

        <div class="drawer-actions">
          <IndustrialButton
            v-if="!selectedAlarm.acknowledged"
            tone="primary"
            @click="handleAcknowledgeAndClose(selectedAlarm)"
          >
            确认该报警
          </IndustrialButton>
          <IndustrialButton
            v-else-if="selectedAlarm.state !== 'Reset'"
            tone="danger"
            @click="handleResetAndClose(selectedAlarm)"
          >
            复位该报警
          </IndustrialButton>
          <IndustrialButton @click="handleLocateAndClose(selectedAlarm)"> 定位对应设备 </IndustrialButton>
        </div>
      </div>
    </aside>
  </div>
</template>

<style scoped>
.page {
  display: flex;
  flex-direction: column;
  gap: 16px;
  padding: 16px;
}

.page-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
  flex-wrap: wrap;
  gap: 12px;
}

.head-actions {
  display: flex;
  gap: 8px;
}

.feedback-banner {
  padding: 8px 16px;
  border-radius: 4px;
  font-size: 14px;
}

.feedback-banner.success {
  background: var(--dps-success-bg, #e8f5e9);
  color: var(--dps-success-text, #2e7d32);
  border: 1px solid var(--dps-success-border, #c8e6c9);
}

.feedback-banner.danger {
  background: var(--dps-danger-bg, #ffebee);
  color: var(--dps-danger-text, #c62828);
  border: 1px solid var(--dps-danger-border, #ffcdd2);
}

/* 4 大 KPI 仪表盘 */
.kpi-grid {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 12px;
}

.kpi-card {
  padding: 14px 18px;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.kpi-label {
  font-size: 13px;
  color: var(--text-muted, #666);
}

.kpi-value {
  font-size: 26px;
  line-height: 1.2;
}

.kpi-unit {
  font-size: 14px;
  font-weight: normal;
  color: var(--text-muted, #888);
}

/* 表格区域 */
.table-section {
  padding: 0;
  overflow: hidden;
}

.card-head {
  padding: 12px 16px;
  display: flex;
  align-items: center;
  border-bottom: 1px solid var(--border, #e0e0e0);
}

.card-title-group {
  display: flex;
  align-items: center;
  gap: 8px;
}

.card-title-group h2 {
  font-size: 16px;
  margin: 0;
}

.sub-badge {
  font-size: 12px;
  padding: 2px 6px;
  border-radius: 3px;
  background: var(--dps-warning-bg, #fff3e0);
  color: var(--dps-warning-text, #e65100);
  font-weight: 500;
}

.grow {
  flex-grow: 1;
}

.led {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: 13px;
  font-weight: 500;
}

.led.danger {
  color: #d32f2f;
}

.led.success {
  color: #2e7d32;
}

.led::before {
  content: '';
  width: 8px;
  height: 8px;
  border-radius: 50%;
  background: currentcolor;
}

.table-container {
  overflow-x: auto;
}

.industrial-table {
  width: 100%;
  border-collapse: collapse;
  text-align: left;
  font-size: 13px;
}

.industrial-table th {
  padding: 10px 14px;
  background: var(--table-head-bg, #f5f5f5);
  border-bottom: 1px solid var(--border, #e0e0e0);
  font-weight: 600;
  color: var(--text-muted, #555);
}

.industrial-table td {
  padding: 10px 14px;
  border-bottom: 1px solid var(--border, #f0f0f0);
}

.industrial-table tr.row-unacked {
  background: rgb(211 47 47 / 4%);
}

.row-actions {
  display: flex;
  justify-content: flex-end;
  gap: 6px;
}

.status-pill {
  display: inline-block;
  padding: 2px 8px;
  border-radius: 10px;
  font-size: 12px;
  font-weight: 500;
}

.pill-danger {
  background: var(--dps-danger-bg, #ffebee);
  color: var(--dps-danger-text, #d32f2f);
}

.pill-success {
  background: var(--dps-success-bg, #e8f5e9);
  color: var(--dps-success-text, #2e7d32);
}

.time-col {
  color: var(--text-muted, #666);
}

.empty-cell {
  text-align: center;
  padding: 32px 16px;
  color: var(--text-muted, #888);
}

/* 多维过滤条 */
.filter-toolbar {
  padding: 10px 16px;
  display: flex;
  gap: 12px;
  align-items: center;
  flex-wrap: wrap;
  background: var(--filter-bg, #fafafa);
  border-bottom: 1px solid var(--border, #e0e0e0);
}

.filter-item {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 13px;
}

.filter-item label {
  color: var(--text-muted, #666);
  white-space: nowrap;
}

.form-control {
  height: 36px;
  padding: 4px 8px;
  border: 1px solid var(--border, #ccc);
  border-radius: 4px;
  font-size: 13px;
  background: var(--dps-surface, #fff);
  color: var(--dps-text, inherit);
}

.search-item {
  flex-grow: 1;
}

.search-item .form-control {
  width: 100%;
}

/* 详情抽屉 */
.detail-drawer {
  position: fixed;
  top: 0;
  right: 0;
  bottom: 0;
  width: 440px;
  background: var(--dps-surface, #fff);
  color: var(--dps-text, inherit);
  box-shadow: -4px 0 16px rgb(0 0 0 / 15%);
  z-index: 1000;
  display: flex;
  flex-direction: column;
}

.drawer-header {
  padding: 16px;
  display: flex;
  justify-content: space-between;
  align-items: center;
  border-bottom: 1px solid var(--border, #e0e0e0);
}

.drawer-header h3 {
  margin: 0;
  font-size: 16px;
}

.close-btn {
  background: none;
  border: none;
  font-size: 18px;
  cursor: pointer;
  color: var(--text-muted, #888);
}

.drawer-body {
  padding: 16px;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.drawer-banner {
  padding: 12px;
  border-radius: 4px;
  background: var(--dps-warning-bg, #fff3e0);
  color: var(--dps-warning-text, #d84315);
  border: 1px solid var(--dps-warning-border, #ffe0b2);
}

.detail-kv {
  display: grid;
  grid-template-columns: 80px 1fr;
  gap: 10px 12px;
  font-size: 13px;
  margin: 0;
}

.detail-kv dt {
  color: var(--text-muted, #666);
}

.detail-kv dd {
  margin: 0;
}

.advice-box {
  padding: 8px 10px;
  background: var(--dps-surface-subtle, #f5f5f5);
  border-radius: 4px;
  line-height: 1.5;
  color: var(--dps-text, #333);
}

.drawer-actions {
  display: flex;
  gap: 8px;
  margin-top: 10px;
  flex-wrap: wrap;
}

.pager {
  padding: 8px 12px;
  border-top: 1px solid var(--dps-border);
}
</style>
