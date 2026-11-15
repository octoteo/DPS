<script setup lang="ts">
import StatusTag from '@/components/StatusTag.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import type { SubscriptionAuditItem } from '@/contracts/subscriptions'

defineProps<{
  open: boolean
  audit: SubscriptionAuditItem | null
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
          <h3>操作记录详情</h3>
          <p class="drawer-subtitle">
            指令编号：<code>{{ audit?.auditId }}</code>
          </p>
        </div>
        <button type="button" class="close-btn" aria-label="关闭" @click="emit('close')">×</button>
      </header>

      <div class="drawer-body">
        <section class="info-group">
          <h4 class="group-title">操作基本信息</h4>
          <div class="prop-grid">
            <div class="prop-item">
              <span class="prop-label">操作类型</span>
              <span class="prop-val font-bold">{{ audit?.actionType }}</span>
            </div>
            <div class="prop-item">
              <span class="prop-label">执行结果</span>
              <span class="prop-val">
                <StatusTag
                  :tone="audit?.result === '成功' ? 'success' : 'danger'"
                  :label="audit?.result || '未知'"
                />
              </span>
            </div>
            <div class="prop-item">
              <span class="prop-label">操作人员</span>
              <span class="prop-val">{{ audit?.operator }}</span>
            </div>
            <div class="prop-item">
              <span class="prop-label">操作时间</span>
              <span class="prop-val">{{ audit?.timestampUtc }}</span>
            </div>
            <div class="prop-item full-width">
              <span class="prop-label">影响范围</span>
              <span class="prop-val"
                ><code>{{ audit?.scope }}</code></span
              >
            </div>
            <div class="prop-item full-width">
              <span class="prop-label">操作原因 / 变更申请</span>
              <span class="prop-val">{{ audit?.reason || '常规运维与参数核对' }}</span>
            </div>
          </div>
        </section>

        <section class="info-group">
          <h4 class="group-title">执行细节与诊断日志</h4>
          <div class="detail-box">
            <p class="detail-text">{{ audit?.detail }}</p>
          </div>
        </section>

        <section class="info-group">
          <h4 class="group-title">建议与下一步处置</h4>
          <div class="suggestion-box">
            <p v-if="audit?.result === '成功'" class="suggestion-text">
              ✓
              该操作已成功生效并在持久化存储中结案。若为配置生效，可通过监控点位页签核对最新采集值与数据质量。
            </p>
            <p v-else class="suggestion-text text-danger">
              ⚠
              操作执行遇到异常。请核查关联设备的物理网络连通性、安全光栅互锁信号或底座驱动状态，必要时可执行“放弃草稿”或重新同步。
            </p>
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

.prop-val code {
  background: #f1f5f9;
  padding: 0.125rem 0.375rem;
  border-radius: 4px;
}

.detail-box,
.suggestion-box {
  padding: 0.875rem 1rem;
  border-radius: 6px;
  font-size: 0.8125rem;
  line-height: 1.5;
}

.detail-box {
  background: #f8fafc;
  border: 1px solid #e2e8f0;
}

.detail-text {
  margin: 0;
  color: #334155;
  white-space: pre-wrap;
}

.suggestion-box {
  background: #f0fdf4;
  border: 1px solid #bbf7d0;
}

.suggestion-text {
  margin: 0;
  color: #166534;
}

.suggestion-text.text-danger {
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
