<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { SubscriptionDetailResponse } from '@/contracts/subscriptions'

const props = defineProps<{
  open: boolean
  subscription: SubscriptionDetailResponse | null
  saving?: boolean
}>()

const emit = defineEmits<{
  close: []
  save: [
    payload: {
      deviceId: string
      publishIntervalMs: number
      samplingIntervalMs: number
      removedOptionalPoints: string[]
    },
  ]
}>()

const activeDeviceTab = ref('')
const publishInterval = ref(100)
const samplingInterval = ref(50)
const removedPoints = ref<string[]>([])

// 模拟或根据设备展示点位
interface ConfigPoint {
  key: string
  name: string
  isRequired: boolean
  desc: string
}

const devicePointsMap: Record<string, ConfigPoint[]> = {
  'ROBOT-01': [
    { key: 'Manual.A.AxisEnable', name: 'A区伺服使能', isRequired: true, desc: 'A区运动使能核心控制点位' },
    { key: 'IO.A.Input.Interlock', name: 'A区安全互锁', isRequired: true, desc: 'A区安全光栅与急停状态' },
    { key: 'Task.A.CurrentStep', name: 'A区执行步序号', isRequired: true, desc: 'A区生产任务调度步进' },
    { key: 'Param.A.CycleTime', name: 'A区节拍周期', isRequired: false, desc: '统计节拍耗时监控项' },
    { key: 'Status.A.MotorTemp', name: 'A区电机温度', isRequired: false, desc: '电机运行状态辅助监控' },
    { key: 'Status.A.CurrentLoad', name: 'A区负载率', isRequired: false, desc: '实时负载波动统计' },
  ],
  'ROBOT-02': [
    { key: 'Manual.B.AxisEnable', name: 'B区伺服使能', isRequired: true, desc: 'B区运动使能核心控制点位' },
    { key: 'IO.B.Input.Interlock', name: 'B区安全互锁', isRequired: true, desc: 'B区安全门禁与光幕状态' },
    { key: 'Task.B.CurrentStep', name: 'B区执行步序号', isRequired: true, desc: 'B区生产任务调度步进' },
    { key: 'Param.B.CycleTime', name: 'B区节拍周期', isRequired: false, desc: '统计节拍耗时监控项' },
    { key: 'Status.B.MotorTemp', name: 'B区电机温度', isRequired: false, desc: '电机运行状态辅助监控' },
    { key: 'Status.B.CurrentLoad', name: 'B区负载率', isRequired: false, desc: '实时负载波动统计' },
  ],
}

const currentPoints = computed(() => {
  return (
    devicePointsMap[activeDeviceTab.value] || [
      { key: 'System.Heartbeat', name: '上位机在线看门狗', isRequired: true, desc: '系统 1Hz 保活脉冲' },
      { key: 'System.AlarmSummary', name: '综合报警摘要', isRequired: true, desc: 'PLC 汇总报警字' },
      { key: 'Param.DiagnosticCounter', name: '通信重试计数器', isRequired: false, desc: '报文重传频次监控' },
    ]
  )
})

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen && props.subscription) {
      publishInterval.value = props.subscription.publishingIntervalMs || 100
      samplingInterval.value = 50
      removedPoints.value = []
      const firstDev = props.subscription.associatedDevices[0]
      if (firstDev) {
        activeDeviceTab.value = firstDev.deviceId
      }
    }
  },
  { immediate: true },
)

function togglePoint(key: string, isReq: boolean) {
  if (isReq) return
  const idx = removedPoints.value.indexOf(key)
  if (idx >= 0) {
    removedPoints.value.splice(idx, 1)
  } else {
    removedPoints.value.push(key)
  }
}

function handleSave() {
  emit('save', {
    deviceId: activeDeviceTab.value,
    publishIntervalMs: publishInterval.value,
    samplingIntervalMs: samplingInterval.value,
    removedOptionalPoints: [...removedPoints.value],
  })
}

function handleCancel() {
  emit('close')
}
</script>

<template>
  <div v-if="open" class="dialog-backdrop" role="dialog" aria-modal="true" @click.self="handleCancel">
    <div class="dialog-card card">
      <header class="dialog-header">
        <div class="dialog-title-group">
          <h3>配置 OPC UA 订阅参数与点位</h3>
          <p class="dialog-subtitle">
            终结点：<code>{{ subscription?.endpointUrl }}</code> ·
            订阅随设备配置生成，提交后将保存为未生效草稿。
          </p>
        </div>
        <button type="button" class="close-btn" aria-label="关闭" @click="handleCancel">×</button>
      </header>

      <div class="dialog-body">
        <!-- 关联逻辑设备 Tabs -->
        <nav v-if="subscription && subscription.associatedDevices.length > 1" class="device-tabs">
          <button
            v-for="dev in subscription.associatedDevices"
            :key="dev.deviceId"
            type="button"
            class="tab-btn"
            :class="{ 'tab-btn--active': activeDeviceTab === dev.deviceId }"
            @click="activeDeviceTab = dev.deviceId"
          >
            {{ dev.deviceName }} ({{ dev.deviceId }})
          </button>
        </nav>

        <!-- 采集参数调整 -->
        <section class="section-block">
          <h4 class="section-title">订阅与采样周期配置</h4>
          <div class="form-grid">
            <div class="form-item">
              <label class="form-label" for="pub-interval">发布周期 (Publishing Interval)</label>
              <div class="input-with-unit">
                <input
                  id="pub-interval"
                  v-model.number="publishInterval"
                  type="number"
                  min="50"
                  max="5000"
                  step="50"
                  class="dps-input"
                />
                <span class="unit-text">ms</span>
              </div>
              <p class="form-tip">服务器向上位机推送数据变更通知的基准周期（默认 100ms）。</p>
            </div>

            <div class="form-item">
              <label class="form-label" for="samp-interval">采样周期 (Sampling Interval)</label>
              <div class="input-with-unit">
                <input
                  id="samp-interval"
                  v-model.number="samplingInterval"
                  type="number"
                  min="20"
                  max="2000"
                  step="10"
                  class="dps-input"
                />
                <span class="unit-text">ms</span>
              </div>
              <p class="form-tip">底座驱动对物理 PLC 标签进行硬件采样的最小间隔（默认 50ms）。</p>
            </div>
          </div>

          <div class="queue-policy-note">
            <StatusTag tone="info" label="队列策略只读" />
            <span>监控项队列深度固定为 10，采样溢出时策略固定为丢弃最旧数据（Discard Oldest）。</span>
          </div>
        </section>

        <!-- 点位观察列表管理 -->
        <section class="section-block">
          <div class="section-header">
            <h4 class="section-title">点位观察清单管理 ({{ activeDeviceTab }})</h4>
            <span class="section-hint"
              >必需点位受安全保护固定选中；移除可选点位不影响其他共享设备的物理点位。</span
            >
          </div>

          <div class="points-table-wrap">
            <table class="dps-table">
              <thead>
                <tr>
                  <th style="width: 80px">状态</th>
                  <th>点位标识</th>
                  <th>点位名称</th>
                  <th>类型</th>
                  <th>说明</th>
                  <th style="width: 100px">操作</th>
                </tr>
              </thead>
              <tbody>
                <tr
                  v-for="pt in currentPoints"
                  :key="pt.key"
                  :class="{ 'row-removed': removedPoints.includes(pt.key) }"
                >
                  <td>
                    <StatusTag v-if="pt.isRequired" tone="danger" label="必需" />
                    <StatusTag v-else-if="removedPoints.includes(pt.key)" tone="neutral" label="已移除" />
                    <StatusTag v-else tone="success" label="已订阅" />
                  </td>
                  <td>
                    <code>{{ pt.key }}</code>
                  </td>
                  <td>
                    <strong>{{ pt.name }}</strong>
                  </td>
                  <td>
                    <span v-if="pt.isRequired" class="text-bold">必需点位</span>
                    <span v-else class="text-muted">可选点位</span>
                  </td>
                  <td class="text-muted">{{ pt.desc }}</td>
                  <td>
                    <button
                      v-if="!pt.isRequired"
                      type="button"
                      class="dps-link-btn"
                      :class="{ 'dps-link-btn--danger': !removedPoints.includes(pt.key) }"
                      @click="togglePoint(pt.key, pt.isRequired)"
                    >
                      {{ removedPoints.includes(pt.key) ? '恢复订阅' : '移除观察' }}
                    </button>
                    <span v-else class="text-disabled" title="必需点位不可移除">固定监控</span>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </section>
      </div>

      <footer class="dialog-footer">
        <div class="footer-left-hint">
          <span>提示：点击“取消”仅关闭弹窗，不修改已保存的任何草稿配置。</span>
        </div>
        <div class="footer-buttons">
          <IndustrialButton @click="handleCancel">取消</IndustrialButton>
          <IndustrialButton tone="primary" :busy="saving" @click="handleSave"> 保存草稿 </IndustrialButton>
        </div>
      </footer>
    </div>
  </div>
</template>

<style scoped>
.dialog-backdrop {
  position: fixed;
  inset: 0;
  background: rgb(15 23 42 / 65%);
  backdrop-filter: blur(2px);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
  padding: 1.5rem;
}

.dialog-card {
  width: 100%;
  max-width: 860px;
  max-height: 90vh;
  display: flex;
  flex-direction: column;
  background: #fff;
  border-radius: 8px;
  box-shadow: 0 20px 25px -5px rgb(0 0 0 / 20%);
  overflow: hidden;
}

.dialog-header {
  padding: 1.25rem 1.5rem;
  border-bottom: 1px solid #e2e8f0;
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  background: #f8fafc;
}

.dialog-title-group h3 {
  margin: 0 0 0.25rem;
  font-size: 1.125rem;
  font-weight: 600;
  color: #0f172a;
}

.dialog-subtitle {
  margin: 0;
  font-size: 0.8125rem;
  color: #64748b;
}

.dialog-subtitle code {
  background: #e2e8f0;
  padding: 0.125rem 0.375rem;
  border-radius: 4px;
  color: #1e293b;
}

.close-btn {
  background: none;
  border: none;
  font-size: 1.5rem;
  color: #94a3b8;
  cursor: pointer;
  line-height: 1;
}

.close-btn:hover {
  color: #0f172a;
}

.dialog-body {
  padding: 1.5rem;
  overflow-y: auto;
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 1.5rem;
}

.device-tabs {
  display: flex;
  gap: 0.5rem;
  border-bottom: 2px solid #e2e8f0;
  padding-bottom: 0.25rem;
}

.tab-btn {
  padding: 0.5rem 1rem;
  border: none;
  background: transparent;
  font-size: 0.875rem;
  font-weight: 500;
  color: #64748b;
  cursor: pointer;
  border-radius: 4px 4px 0 0;
  transition: all 0.2s;
}

.tab-btn:hover {
  color: #0284c7;
  background: #f1f5f9;
}

.tab-btn--active {
  color: #0284c7;
  background: #e0f2fe;
  font-weight: 600;
  border-bottom: 2px solid #0284c7;
}

.section-block {
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
}

.section-title {
  margin: 0;
  font-size: 0.9375rem;
  font-weight: 600;
  color: #1e293b;
}

.section-header {
  display: flex;
  justify-content: space-between;
  align-items: baseline;
}

.section-hint {
  font-size: 0.75rem;
  color: #64748b;
}

.form-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 1rem;
}

.form-item {
  display: flex;
  flex-direction: column;
  gap: 0.375rem;
}

.form-label {
  font-size: 0.8125rem;
  font-weight: 500;
  color: #334155;
}

.input-with-unit {
  display: flex;
  align-items: center;
  position: relative;
}

.input-with-unit input {
  padding-right: 2.5rem;
  width: 100%;
}

.unit-text {
  position: absolute;
  right: 0.75rem;
  font-size: 0.8125rem;
  color: #94a3b8;
  pointer-events: none;
}

.form-tip {
  margin: 0;
  font-size: 0.75rem;
  color: #94a3b8;
}

.queue-policy-note {
  display: flex;
  align-items: center;
  gap: 0.75rem;
  padding: 0.625rem 0.875rem;
  background: #f8fafc;
  border: 1px solid #e2e8f0;
  border-radius: 6px;
  font-size: 0.8125rem;
  color: #475569;
}

.points-table-wrap {
  border: 1px solid #e2e8f0;
  border-radius: 6px;
  overflow: hidden;
  max-height: 240px;
  overflow-y: auto;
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
  padding: 0.5rem 0.75rem;
  border-bottom: 1px solid #e2e8f0;
  position: sticky;
  top: 0;
  z-index: 1;
}

.dps-table td {
  padding: 0.5rem 0.75rem;
  border-bottom: 1px solid #f1f5f9;
  color: #1e293b;
}

.row-removed {
  opacity: 0.55;
  background: #fdf2f2;
}

.dps-link-btn {
  background: none;
  border: none;
  padding: 0;
  font-size: 0.8125rem;
  color: #0284c7;
  cursor: pointer;
  text-decoration: underline;
}

.dps-link-btn--danger {
  color: #ef4444;
}

.text-disabled {
  color: #94a3b8;
  font-size: 0.75rem;
}

.dialog-footer {
  padding: 1rem 1.5rem;
  border-top: 1px solid #e2e8f0;
  background: #f8fafc;
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.footer-left-hint {
  font-size: 0.75rem;
  color: #64748b;
}

.footer-buttons {
  display: flex;
  gap: 0.75rem;
}
</style>
