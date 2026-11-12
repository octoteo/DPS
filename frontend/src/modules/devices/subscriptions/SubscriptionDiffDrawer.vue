<script setup lang="ts">
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { SubscriptionDetailResponse } from '@/contracts/subscriptions'

defineProps<{
  open: boolean
  subscription: SubscriptionDetailResponse | null
  discarding?: boolean
}>()

const emit = defineEmits<{
  close: []
  discard: []
  edit: []
  activate: []
}>()
</script>

<template>
  <div v-if="open" class="drawer-backdrop" @click.self="emit('close')">
    <aside class="drawer-container card" role="dialog" aria-modal="true">
      <header class="drawer-header">
        <div class="drawer-title-group">
          <h3>待生效配置变更对比</h3>
          <p class="drawer-subtitle">
            订阅标识：<code>{{ subscription?.subscriptionId }}</code> · 核对草稿待生效修改
          </p>
        </div>
        <button type="button" class="close-btn" aria-label="关闭" @click="emit('close')">×</button>
      </header>

      <div class="drawer-body">
        <div class="notice-banner">
          <StatusTag tone="info" label="草稿变更隔离" />
          <span>当前修改仅保存在设备草稿中，未影响现场正在运行的 OPC UA 订阅会话。</span>
        </div>

        <!-- 差异对比部分 -->
        <section class="diff-section">
          <h4 class="diff-title">1. 采集与发布周期差异</h4>
          <table class="diff-table">
            <thead>
              <tr>
                <th>参数名称</th>
                <th>当前运行配置 (Active)</th>
                <th>待生效草稿配置 (Draft)</th>
                <th>差异说明</th>
              </tr>
            </thead>
            <tbody>
              <tr>
                <td><strong>发布周期 (Publishing Interval)</strong></td>
                <td>
                  <span class="active-badge">{{ subscription?.publishingIntervalMs ?? 100 }} ms</span>
                </td>
                <td><span class="draft-badge">200 ms</span></td>
                <td><span class="text-changed">周期延长 100ms（降低报文频次）</span></td>
              </tr>
              <tr>
                <td><strong>硬件采样周期 (Sampling Interval)</strong></td>
                <td><span class="active-badge">50 ms</span></td>
                <td><span class="draft-badge">100 ms</span></td>
                <td><span class="text-changed">采样间隔放宽 50ms</span></td>
              </tr>
              <tr>
                <td><strong>队列策略 (Discard Oldest)</strong></td>
                <td><span>true</span></td>
                <td><span>true</span></td>
                <td class="text-muted">无变更（固定只读）</td>
              </tr>
            </tbody>
          </table>
        </section>

        <section class="diff-section">
          <h4 class="diff-title">2. 监控点位清单差异</h4>
          <table class="diff-table">
            <thead>
              <tr>
                <th>所属设备</th>
                <th>点位名称</th>
                <th>原状态</th>
                <th>草稿状态</th>
                <th>变更影响</th>
              </tr>
            </thead>
            <tbody>
              <tr>
                <td><code>ROBOT-01</code></td>
                <td><code>Param.A.CycleTime</code></td>
                <td><StatusTag tone="success" label="已订阅" /></td>
                <td><StatusTag tone="neutral" label="计划移除" /></td>
                <td><span class="text-warning">停止该设备对节拍周期的单独采样</span></td>
              </tr>
              <tr>
                <td><code>ROBOT-02</code></td>
                <td>全部点位 (119项)</td>
                <td><StatusTag tone="success" label="运行中" /></td>
                <td><StatusTag tone="success" label="保持不变" /></td>
                <td class="text-muted">共享点位不受影响</td>
              </tr>
            </tbody>
          </table>
        </section>

        <section class="diff-section">
          <h4 class="diff-title">3. 关联设备台账基础配置</h4>
          <p class="diff-desc">以下逻辑设备的连接终结点或设备参数在本次草稿中保持一致：</p>
          <ul class="device-summary-list">
            <li v-for="dev in subscription?.associatedDevices" :key="dev.deviceId">
              <strong>{{ dev.deviceName }}</strong> (<code>{{ dev.deviceId }}</code
              >): 当前运行版本 v{{ dev.activeRevision ?? '未激活' }} ·
              <span v-if="dev.hasDraft" class="text-highlight">当前存在草稿</span>
              <span v-else class="text-muted">无草稿变更</span>
            </li>
          </ul>
        </section>
      </div>

      <footer class="drawer-footer">
        <div class="footer-actions">
          <IndustrialButton tone="danger" :busy="discarding" @click="emit('discard')">
            放弃草稿
          </IndustrialButton>
          <IndustrialButton @click="emit('edit')"> 编辑草稿 </IndustrialButton>
          <IndustrialButton tone="primary" @click="emit('activate')"> 前往验证并生效 </IndustrialButton>
        </div>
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
  max-width: 680px;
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

.notice-banner {
  display: flex;
  align-items: center;
  gap: 0.75rem;
  padding: 0.75rem 1rem;
  background: #eff6ff;
  border: 1px solid #bfdbfe;
  border-radius: 6px;
  font-size: 0.8125rem;
  color: #1e40af;
}

.diff-section {
  display: flex;
  flex-direction: column;
  gap: 0.625rem;
}

.diff-title {
  margin: 0;
  font-size: 0.9375rem;
  font-weight: 600;
  color: #1e293b;
}

.diff-desc {
  margin: 0;
  font-size: 0.8125rem;
  color: #64748b;
}

.diff-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 0.8125rem;
  border: 1px solid #e2e8f0;
  border-radius: 6px;
  overflow: hidden;
}

.diff-table th {
  background: #f8fafc;
  color: #475569;
  font-weight: 600;
  padding: 0.5rem 0.75rem;
  border-bottom: 1px solid #e2e8f0;
  text-align: left;
}

.diff-table td {
  padding: 0.5rem 0.75rem;
  border-bottom: 1px solid #f1f5f9;
  color: #1e293b;
}

.active-badge {
  background: #f1f5f9;
  padding: 0.125rem 0.375rem;
  border-radius: 4px;
  color: #475569;
}

.draft-badge {
  background: #fef3c7;
  padding: 0.125rem 0.375rem;
  border-radius: 4px;
  color: #92400e;
  font-weight: 600;
}

.text-changed {
  color: #d97706;
  font-weight: 500;
}

.text-warning {
  color: #ea580c;
}

.text-highlight {
  color: #0284c7;
  font-weight: 600;
}

.device-summary-list {
  margin: 0;
  padding-left: 1.25rem;
  font-size: 0.8125rem;
  color: #334155;
  display: flex;
  flex-direction: column;
  gap: 0.375rem;
}

.drawer-footer {
  padding: 1rem 1.5rem;
  border-top: 1px solid #e2e8f0;
  background: #f8fafc;
  display: flex;
  justify-content: flex-end;
}

.footer-actions {
  display: flex;
  gap: 0.75rem;
}
</style>
