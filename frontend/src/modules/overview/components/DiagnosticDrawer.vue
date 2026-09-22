<script setup lang="ts">
import CommandProgressPanel from '@/components/CommandProgressPanel.vue'
import ConnectionBadge from '@/components/ConnectionBadge.vue'
import type { RuntimeSnapshot } from '@/contracts/runtime'

defineProps<{
  open: boolean
  snapshot: RuntimeSnapshot | null
}>()

const emit = defineEmits<{
  toggle: []
}>()
</script>

<template>
  <div v-if="open" class="diagnostic-backdrop" @click="emit('toggle')" />
  <details class="diagnostic-drawer" :open="open">
      <summary class="diagnostic-summary" @click.prevent="emit('toggle')">
        <span class="diagnostic-summary__title">
          <span class="diagnostic-summary__icon">⚙</span>
          <span>底层运行证据与设备健康诊断</span>
        </span>
        <span class="mono diagnostic-summary__meta">
          <span>SnapshotVersion</span> v{{ snapshot?.snapshotVersion ?? '—' }} · Seq
          {{ snapshot?.lastStreamSeq ?? '—' }}
        </span>
        <button
          class="diagnostic-close-btn"
          type="button"
          aria-label="关闭诊断抽屉"
          @click.stop="emit('toggle')"
        >
          ✕
        </button>
      </summary>
      <div class="diagnostic-content">
        <div class="diagnostic-grid">
          <!-- 命令进度 -->
          <article class="card">
            <header class="card__head">当前活动命令生命周期</header>
            <div class="card__body">
              <CommandProgressPanel :commands="snapshot?.activeCommands ?? []" />
            </div>
          </article>

          <!-- 逻辑设备通信健康 -->
          <article class="card">
            <header class="card__head">逻辑设备通信链路 (Logical Device Health)</header>
            <div class="card__body device-badge-grid">
              <ConnectionBadge
                v-for="device in snapshot?.devices ?? []"
                :key="device.deviceId"
                :device="device"
              />
              <p v-if="!snapshot?.devices.length" class="muted-note">当前 Snapshot 尚无 Device Health 数据。</p>
            </div>
          </article>

          <!-- Runtime 状态门禁证据 -->
          <article class="card">
            <header class="card__head">Runtime Ready 证据快照</header>
            <dl class="card__body runtime-evidence-list">
              <dt>RuntimeState</dt>
              <dd class="mono">{{ snapshot?.runtimeState ?? 'Unknown' }}</dd>
              <dt>ServiceReady</dt>
              <dd class="mono">{{ snapshot?.serviceReady ?? false }}</dd>
              <dt>OperationalReady</dt>
              <dd class="mono">{{ snapshot?.operationalReady ?? false }}</dd>
              <dt>DisabledReasons</dt>
              <dd class="mono">{{ snapshot?.operationalDisabledReasons.join('；') || '无阻断原因' }}</dd>
            </dl>
          </article>
        </div>
      </div>
    </details>
</template>

<style scoped>
.diagnostic-backdrop {
  position: fixed;
  inset: 0;
  z-index: 140;
  background: rgba(30, 24, 18, 0.45);
  backdrop-filter: blur(1.5px);
  animation: fadeIn 0.18s ease-out;
}

.diagnostic-drawer:not([open]) {
  display: none !important;
}

.diagnostic-drawer[open] {
  position: fixed;
  left: 0;
  right: 0;
  bottom: 48px;
  z-index: 150;
  max-height: min(520px, calc(100vh - 120px));
  overflow: auto;
  background: var(--dps-surface, #fffdf8);
  border: 1px solid var(--dps-border-strong, #cfc4b0);
  border-bottom: 0;
  border-radius: 8px 8px 0 0;
  box-shadow: 0 -8px 32px rgba(48, 38, 24, 0.16);
  animation: drawerSlideUp 0.22s cubic-bezier(0.16, 1, 0.3, 1);
}

@keyframes drawerSlideUp {
  from {
    opacity: 0;
    transform: translateY(24px);
  }
  to {
    opacity: 1;
    transform: translateY(0);
  }
}

@keyframes fadeIn {
  from {
    opacity: 0;
  }
  to {
    opacity: 1;
  }
}

.diagnostic-summary {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 8px 16px;
  color: var(--dps-text, #2b2620);
  background: linear-gradient(180deg, var(--dps-surface, #fffdf8), var(--dps-surface-2, #f7f4ec));
  border-bottom: 1px solid var(--dps-border, #ded5c4);
  user-select: none;
  cursor: pointer;
  list-style: none;
}

.diagnostic-summary::-webkit-details-marker {
  display: none;
}

.diagnostic-summary__title {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 13px;
  font-weight: 700;
  letter-spacing: 0.02em;
}

.diagnostic-summary__icon {
  font-size: 14px;
  color: var(--dps-primary, #b8860b);
}

.diagnostic-summary__meta {
  margin-left: auto;
  font-size: 11px;
  color: var(--dps-muted, #81796c);
}

.diagnostic-close-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 26px;
  height: 26px;
  padding: 0;
  border: 1px solid var(--dps-border, #ded5c4);
  border-radius: 4px;
  background: var(--dps-surface, #fffdf8);
  color: var(--dps-muted, #81796c);
  font-size: 13px;
  cursor: pointer;
  transition: background 0.15s, border-color 0.15s, color 0.15s;
}

.diagnostic-close-btn:hover {
  background: var(--dps-surface-3, #f1ead9);
  border-color: var(--dps-border-strong, #cfc4b0);
  color: var(--dps-text, #2b2620);
}

.diagnostic-content {
  padding: 14px 16px 16px;
  background: var(--dps-surface-2, #f7f4ec);
}

.diagnostic-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 12px;
}

.card__head {
  height: 36px;
  padding: 0 12px;
  display: flex;
  align-items: center;
  background: linear-gradient(var(--dps-surface), var(--dps-surface-2));
  border-bottom: 1px solid var(--dps-border);
  font-size: 12px;
  font-weight: 700;
}

.mono {
  font-family: var(--dps-font-mono, monospace);
}

.device-badge-grid {
  padding: 10px;
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.runtime-evidence-list {
  display: grid;
  grid-template-columns: auto 1fr;
  gap: 6px 12px;
  padding: 10px 12px;
  font-size: 12px;
}

.runtime-evidence-list dt {
  color: var(--dps-muted);
}

.runtime-evidence-list dd {
  margin: 0;
  text-align: right;
  font-weight: 600;
}

.muted-note {
  padding: 12px;
  text-align: center;
  color: var(--dps-muted);
  font-size: 12px;
}
</style>
