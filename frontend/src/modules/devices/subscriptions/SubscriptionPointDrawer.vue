<script setup lang="ts">
import StatusTag from '@/components/StatusTag.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import type { SubscriptionPointItem } from '@/contracts/subscriptions'

defineProps<{
  open: boolean
  point: SubscriptionPointItem | null
}>()

const emit = defineEmits<{
  close: []
}>()
</script>

<template>
  <div v-if="open" class="drawer-backdrop" @click.self="emit('close')">
    <aside class="drawer-container card" role="dialog" aria-modal="true">
      <header class="drawer-header">
        <div class="drawer-title-group">
          <h3>监控点位详情</h3>
          <p class="drawer-subtitle">
            点位标识：<code>{{ point?.pointId }}</code>
          </p>
        </div>
        <button type="button" class="close-btn" aria-label="关闭" @click="emit('close')">×</button>
      </header>

      <div class="drawer-body">
        <section class="info-group">
          <h4 class="group-title">基本元数据</h4>
          <div class="prop-grid">
            <div class="prop-item">
              <span class="prop-label">点位名称</span>
              <span class="prop-val font-bold">{{ point?.pointName }}</span>
            </div>
            <div class="prop-item">
              <span class="prop-label">OPC UA NodeId</span>
              <span class="prop-val"
                ><code>{{ point?.nodeId }}</code></span
              >
            </div>
            <div class="prop-item">
              <span class="prop-label">数据类型</span>
              <span class="prop-val">{{ point?.dataType }}</span>
            </div>
            <div class="prop-item">
              <span class="prop-label">点位属性</span>
              <span class="prop-val">
                <StatusTag v-if="point?.isRequired" tone="danger" label="必需点位" />
                <StatusTag v-else tone="neutral" label="可选点位" />
              </span>
            </div>
            <div class="prop-item">
              <span class="prop-label">关联逻辑设备</span>
              <span class="prop-val">{{ point?.assignedDevices?.join(', ') || '-' }}</span>
            </div>
            <div class="prop-item">
              <span class="prop-label">基准采样频率</span>
              <span class="prop-val">{{ point?.samplingIntervalMs }} ms</span>
            </div>
          </div>
        </section>

        <section class="info-group">
          <h4 class="group-title">实时采样状态与数据质量</h4>
          <div class="prop-grid">
            <div class="prop-item">
              <span class="prop-label">当前采样值</span>
              <span class="prop-val val-display">
                <code>{{
                  point?.value !== undefined && point?.value !== null ? point.value : '未取得'
                }}</code>
              </span>
            </div>
            <div class="prop-item">
              <span class="prop-label">数据质量状态</span>
              <span class="prop-val">
                <StatusTag
                  :tone="
                    point?.quality === 'Good' ? 'success' : point?.quality === 'Bad' ? 'danger' : 'warning'
                  "
                  :label="point?.qualityText || '未取得'"
                />
              </span>
            </div>
            <div class="prop-item full-width">
              <span class="prop-label">最后更新时间</span>
              <span class="prop-val">{{ point?.lastUpdatedUtc || '-' }}</span>
            </div>
          </div>

          <div v-if="point?.failureReason" class="error-notice">
            <StatusTag tone="danger" label="异常诊断" />
            <span class="error-text">{{ point.failureReason }}</span>
          </div>
        </section>
      </div>

      <footer class="drawer-footer">
        <IndustrialButton @click="emit('close')">关闭</IndustrialButton>
      </footer>
    </aside>
  </div>
</template>

<style scoped>
.drawer-backdrop {
  position: fixed;
  inset: 0;
  background: rgb(15 23 42 / 50%);
  backdrop-filter: blur(2px);
  z-index: 1000;
  display: flex;
  justify-content: flex-end;
}

.drawer-container {
  width: 100%;
  max-width: 540px;
  height: 100%;
  background: #fff;
  display: flex;
  flex-direction: column;
  box-shadow: -4px 0 24px rgb(0 0 0 / 15%);
  animation: slide-in 0.25s ease-out;
}

@keyframes slide-in {
  from {
    transform: translateX(100%);
  }

  to {
    transform: translateX(0);
  }
}

.drawer-header {
  padding: 1.25rem 1.5rem;
  border-bottom: 1px solid #e2e8f0;
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  background: #f8fafc;
}

.drawer-title-group h3 {
  margin: 0 0 0.25rem;
  font-size: 1.125rem;
  font-weight: 600;
  color: #0f172a;
}

.drawer-subtitle {
  margin: 0;
  font-size: 0.8125rem;
  color: #64748b;
}

.drawer-subtitle code {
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

.drawer-body {
  padding: 1.5rem;
  overflow-y: auto;
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 1.5rem;
}

.info-group {
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
}

.group-title {
  margin: 0;
  font-size: 0.9375rem;
  font-weight: 600;
  color: #1e293b;
  border-bottom: 1px solid #f1f5f9;
  padding-bottom: 0.5rem;
}

.prop-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 0.875rem;
}

.prop-item {
  display: flex;
  flex-direction: column;
  gap: 0.25rem;
}

.prop-item.full-width {
  grid-column: 1 / -1;
}

.prop-label {
  font-size: 0.75rem;
  color: #64748b;
}

.prop-val {
  font-size: 0.8125rem;
  color: #1e293b;
}

.prop-val.font-bold {
  font-weight: 600;
}

.val-display code {
  font-size: 0.875rem;
  background: #f1f5f9;
  padding: 0.25rem 0.5rem;
  border-radius: 4px;
  color: #0369a1;
  font-weight: 600;
}

.error-notice {
  margin-top: 0.5rem;
  padding: 0.75rem 1rem;
  background: #fef2f2;
  border: 1px solid #fecaca;
  border-radius: 6px;
  display: flex;
  align-items: center;
  gap: 0.75rem;
}

.error-text {
  font-size: 0.8125rem;
  color: #991b1b;
}

.drawer-footer {
  padding: 1rem 1.5rem;
  border-top: 1px solid #e2e8f0;
  background: #f8fafc;
  display: flex;
  justify-content: flex-end;
}
</style>
