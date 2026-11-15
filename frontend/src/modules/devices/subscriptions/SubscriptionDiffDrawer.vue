<script setup lang="ts">
import { computed } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { SubscriptionDetailResponse, SubscriptionParameterItem } from '@/contracts/subscriptions'

const props = defineProps<{
  open: boolean
  subscription: SubscriptionDetailResponse | null
  parameters?: SubscriptionParameterItem[]
  discarding?: boolean
}>()

const emit = defineEmits<{
  close: []
  discard: [deviceId?: string]
  edit: []
  activate: []
}>()

function formatParamValue(val: unknown, unit?: string): string {
  if (val === undefined || val === null) return '-'
  let formatted = ''
  if (typeof val === 'string') {
    formatted = val
  } else if (typeof val === 'number' || typeof val === 'boolean') {
    formatted = val.toString()
  } else if (typeof val === 'object') {
    formatted = JSON.stringify(val)
  } else {
    formatted = '-'
  }
  return unit ? `${formatted} ${unit}` : formatted
}

const timingDiffList = computed(() => {
  if (!props.parameters || props.parameters.length === 0) {
    const defaultPub = String(props.subscription?.publishingIntervalMs || 100)
    return [
      {
        name: '发布周期 (Publishing Interval)',
        active: `${defaultPub} ms`,
        draft: `${defaultPub} ms`,
        changed: false,
        note: '当前配置保持不变',
      },
      {
        name: '硬件采样周期 (Sampling Interval)',
        active: '50 ms',
        draft: '50 ms',
        changed: false,
        note: '当前基准采样保持不变',
      },
    ]
  }

  return props.parameters
    .filter((p) => p.name === 'publishingInterval' || p.name === 'samplingInterval')
    .map((p) => {
      const activeStr =
        p.activeValue !== undefined && p.activeValue !== null ? formatParamValue(p.activeValue, p.unit) : '-'
      const draftStr =
        p.draftValue !== undefined && p.draftValue !== null
          ? formatParamValue(p.draftValue, p.unit)
          : activeStr
      const isChanged = p.draftValue !== undefined && p.draftValue !== p.activeValue
      return {
        name: p.displayName,
        active: activeStr,
        draft: draftStr,
        changed: isChanged,
        note: isChanged ? '草稿待生效调整' : '无变更',
      }
    })
})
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
                <th>当前运行配置</th>
                <th>待生效草稿配置</th>
                <th>说明</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="item in timingDiffList" :key="item.name">
                <td>
                  <strong>{{ item.name }}</strong>
                </td>
                <td>
                  <span class="active-badge">{{ item.active }}</span>
                </td>
                <td>
                  <span :class="item.changed ? 'draft-badge--changed' : 'draft-badge'">
                    {{ item.draft }}
                  </span>
                </td>
                <td>
                  <span :class="item.changed ? 'text-changed' : 'text-muted'">
                    {{ item.note }}
                  </span>
                </td>
              </tr>
            </tbody>
          </table>
        </section>

        <section class="diff-section">
          <h4 class="diff-title">2. 关联设备台账草稿状态</h4>
          <p class="diff-desc">查看该订阅所承载的逻辑设备及其草稿变更情况：</p>
          <ul class="device-summary-list">
            <li v-for="dev in subscription?.associatedDevices" :key="dev.deviceId">
              <strong>{{ dev.deviceName }}</strong> (<code>{{ dev.deviceId }}</code
              >): 运行状态【{{ dev.activeRevision !== null ? '已激活' : '未激活' }}】·
              <span v-if="dev.hasDraft" class="text-highlight">有待生效草稿</span>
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
  max-width: 600px;
  height: 100%;
  background: var(--dps-surface, #fff);
  border-left: 1px solid var(--dps-border, #cbd5e1);
  display: flex;
  flex-direction: column;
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
  padding: 16px 20px;
  border-bottom: 1px solid var(--dps-border, #e2e8f0);
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
}

.drawer-title-group h3 {
  margin: 0;
  font-size: 1.125rem;
  font-weight: 600;
  color: var(--dps-text-primary, #0f172a);
}

.drawer-subtitle {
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

.drawer-body {
  padding: 20px;
  overflow-y: auto;
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 20px;
}

.notice-banner {
  padding: 10px 14px;
  background: var(--dps-desktop, #f8fafc);
  border: 1px solid var(--dps-border, #e2e8f0);
  border-radius: 4px;
  display: flex;
  align-items: center;
  gap: 10px;
  font-size: 0.8125rem;
  color: var(--dps-text-secondary, #334155);
}

.diff-section {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.diff-title {
  margin: 0;
  font-size: 0.9375rem;
  font-weight: 600;
  color: var(--dps-text-primary, #1e293b);
}

.diff-desc {
  margin: 0;
  font-size: 0.8125rem;
  color: var(--dps-text-secondary, #64748b);
}

.diff-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 0.8125rem;
  text-align: left;
}

.diff-table th,
.diff-table td {
  padding: 10px 12px;
  border-bottom: 1px solid var(--dps-border, #e2e8f0);
}

.diff-table th {
  background: var(--dps-desktop, #f8fafc);
  color: var(--dps-text-secondary, #475569);
  font-weight: 600;
}

.active-badge {
  display: inline-block;
  padding: 2px 8px;
  background: var(--dps-desktop, #f1f5f9);
  border: 1px solid var(--dps-border, #cbd5e1);
  border-radius: 4px;
  font-family: var(--dps-font-mono, monospace);
  color: var(--dps-text-primary, #334155);
}

.draft-badge {
  display: inline-block;
  padding: 2px 8px;
  background: var(--dps-desktop, #f8fafc);
  border: 1px solid var(--dps-border, #e2e8f0);
  border-radius: 4px;
  font-family: var(--dps-font-mono, monospace);
  color: var(--dps-text-secondary, #475569);
}

.draft-badge--changed {
  display: inline-block;
  padding: 2px 8px;
  background: #fef3c7;
  border: 1px solid #f59e0b;
  border-radius: 4px;
  font-family: var(--dps-font-mono, monospace);
  color: #92400e;
  font-weight: 600;
}

.text-changed {
  color: #b45309;
  font-weight: 500;
}

.text-highlight {
  color: #d97706;
  font-weight: 600;
}

.text-muted {
  color: var(--dps-text-muted, #94a3b8);
}

.device-summary-list {
  margin: 0;
  padding-left: 20px;
  display: flex;
  flex-direction: column;
  gap: 8px;
  font-size: 0.8125rem;
  color: var(--dps-text-secondary, #334155);
}

.drawer-footer {
  padding: 14px 20px;
  border-top: 1px solid var(--dps-border, #e2e8f0);
  background: var(--dps-desktop, #f8fafc);
}

.footer-actions {
  display: flex;
  justify-content: flex-end;
  gap: 10px;
}
</style>
