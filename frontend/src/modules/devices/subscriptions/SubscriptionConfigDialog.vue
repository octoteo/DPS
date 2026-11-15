<script setup lang="ts">
import { ref, watch } from 'vue'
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
    },
  ]
}>()

const activeDeviceTab = ref('')
const publishInterval = ref(100)
const samplingInterval = ref(50)

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen && props.subscription) {
      publishInterval.value = props.subscription.publishingIntervalMs || 100
      samplingInterval.value = 50
      const firstDev = props.subscription.associatedDevices[0]
      if (firstDev) {
        activeDeviceTab.value = firstDev.deviceId
      }
    }
  },
  { immediate: true },
)

function handleSave() {
  emit('save', {
    deviceId: activeDeviceTab.value,
    publishIntervalMs: publishInterval.value,
    samplingIntervalMs: samplingInterval.value,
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
          <h3>配置 OPC UA 订阅参数</h3>
          <p class="dialog-subtitle">
            终结点：<code>{{ subscription?.endpointUrl }}</code> ·
            订阅随设备配置生成，提交后将保存为未生效草稿。
          </p>
        </div>
        <button type="button" class="close-btn" aria-label="关闭" @click="handleCancel">×</button>
      </header>

      <div class="dialog-body">
        <!-- 关联逻辑设备 Tabs (单 PLC 多设备场景) -->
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
                  max="1000"
                  step="10"
                  class="dps-input"
                />
                <span class="unit-text">ms</span>
              </div>
              <p class="form-tip">底座对底层物理 PLC 标签进行硬件采样的基准频率（默认 50ms）。</p>
            </div>
          </div>
        </section>

        <!-- 关联设备与点位维护提示 -->
        <section class="section-block">
          <h4 class="section-title">监控点位与绑定说明</h4>
          <div class="info-box">
            <StatusTag tone="info" label="点位维护规范" />
            <p>
              本订阅当前承载 <strong>{{ subscription?.totalPointsCount || 238 }}</strong> 个 PLC
              监控点位。根据 PRD 规范，点位 NodeId 地址绑定与专属/公共点位正交划分由设备台账集中管理。
            </p>
            <p class="text-muted">
              如需增删监控点位或修正 NodeId 表达式，请前往「设备台账」编辑相应逻辑设备配置。
            </p>
          </div>
        </section>
      </div>

      <footer class="dialog-footer">
        <div class="footer-actions">
          <IndustrialButton @click="handleCancel"> 取消 </IndustrialButton>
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
  background: rgb(15 23 42 / 60%);
  backdrop-filter: blur(2px);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
}

.dialog-card {
  width: 90%;
  max-width: 640px;
  max-height: 85vh;
  display: flex;
  flex-direction: column;
  background: var(--dps-surface, #fff);
  border: 1px solid var(--dps-border, #cbd5e1);
  border-radius: var(--dps-radius-md, 8px);
  box-shadow: 0 20px 25px -5px rgb(0 0 0 / 10%);
}

.dialog-header {
  padding: 16px 20px;
  border-bottom: 1px solid var(--dps-border, #e2e8f0);
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
}

.dialog-title-group h3 {
  margin: 0;
  font-size: 1.125rem;
  font-weight: 600;
  color: var(--dps-text-primary, #0f172a);
}

.dialog-subtitle {
  margin: 4px 0 0;
  font-size: 0.8125rem;
  color: var(--dps-text-secondary, #64748b);
}

.close-btn {
  background: transparent;
  border: none;
  font-size: 1.5rem;
  line-height: 1;
  color: var(--dps-text-muted, #94a3b8);
  cursor: pointer;
  padding: 0 4px;
}

.close-btn:hover {
  color: var(--dps-text-primary, #0f172a);
}

.dialog-body {
  padding: 20px;
  overflow-y: auto;
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 20px;
}

.device-tabs {
  display: flex;
  gap: 8px;
  border-bottom: 1px solid var(--dps-border, #e2e8f0);
  padding-bottom: 8px;
}

.tab-btn {
  padding: 6px 14px;
  font-size: 0.875rem;
  border: 1px solid var(--dps-border, #cbd5e1);
  border-radius: 4px;
  background: var(--dps-desktop, #f8fafc);
  color: var(--dps-text-secondary, #475569);
  cursor: pointer;
  transition: all 0.15s ease;
}

.tab-btn--active {
  background: var(--dps-primary-light, #eff6ff);
  border-color: var(--dps-primary, #2563eb);
  color: var(--dps-primary, #2563eb);
  font-weight: 600;
}

.section-block {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.section-title {
  margin: 0;
  font-size: 0.9375rem;
  font-weight: 600;
  color: var(--dps-text-primary, #1e293b);
}

.form-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 16px;
}

.form-item {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.form-label {
  font-size: 0.8125rem;
  font-weight: 500;
  color: var(--dps-text-secondary, #475569);
}

.input-with-unit {
  display: flex;
  align-items: center;
  position: relative;
}

.dps-input {
  width: 100%;
  height: 36px;
  padding: 0 36px 0 10px;
  font-size: 0.875rem;
  border: 1px solid var(--dps-border, #cbd5e1);
  border-radius: 4px;
  background: var(--dps-surface, #fff);
  color: var(--dps-text-primary, #0f172a);
}

.dps-input:focus {
  outline: none;
  border-color: var(--dps-primary, #2563eb);
  box-shadow: 0 0 0 2px rgb(37 99 235 / 15%);
}

.unit-text {
  position: absolute;
  right: 12px;
  font-size: 0.8125rem;
  color: var(--dps-text-muted, #94a3b8);
  pointer-events: none;
}

.form-tip {
  margin: 0;
  font-size: 0.75rem;
  color: var(--dps-text-muted, #64748b);
  line-height: 1.4;
}

.info-box {
  padding: 12px 16px;
  background: var(--dps-desktop, #f8fafc);
  border: 1px solid var(--dps-border, #e2e8f0);
  border-radius: 4px;
  display: flex;
  flex-direction: column;
  gap: 8px;
  font-size: 0.8125rem;
  color: var(--dps-text-secondary, #334155);
}

.info-box p {
  margin: 0;
  line-height: 1.5;
}

.dialog-footer {
  padding: 14px 20px;
  border-top: 1px solid var(--dps-border, #e2e8f0);
  display: flex;
  justify-content: flex-end;
  background: var(--dps-desktop, #f8fafc);
}

.footer-actions {
  display: flex;
  gap: 10px;
}
</style>
