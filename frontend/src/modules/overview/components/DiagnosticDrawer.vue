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
  <details class="diagnostic-drawer" :open="open">
    <summary class="diagnostic-summary" @click.prevent="emit('toggle')">
      <span>⚙ 底层运行证据与设备健康诊断（点击可展开/折叠）</span>
      <span class="mono"
        ><span>SnapshotVersion</span> v{{ snapshot?.snapshotVersion ?? '—' }} · Seq
        {{ snapshot?.lastStreamSeq ?? '—' }}</span
      >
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
            <p v-if="!snapshot?.devices.length" class="muted-note">
              当前 Snapshot 尚无 Device Health 数据。
            </p>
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

.diagnostic-drawer {
  margin-top: 5px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface);
  overflow: hidden;
}

.diagnostic-summary {
  padding: 10px 14px;
  font-size: 12px;
  font-weight: 700;
  cursor: pointer;
  background: var(--dps-surface-2);
  display: flex;
  justify-content: space-between;
  align-items: center;
  user-select: none;
}

.diagnostic-summary:hover {
  background: var(--dps-surface-3);
}

.diagnostic-content {
  padding: 12px;
  border-top: 1px solid var(--dps-border);
}

.diagnostic-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 10px;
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
