<script setup lang="ts">
import ConnectionBadge from '@/components/ConnectionBadge.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
const runtime = useRuntimeStore()
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>设备与通信</h1>
        <p>Logical Device · Connection + Quality + Freshness · 协议与设备类型正交</p>
      </div>
      <div class="page-actions">
        <RouterLink class="page-link" to="/diagnostics"> 工程诊断 </RouterLink
        ><RouterLink class="page-link" to="/observability"> 通信观测 </RouterLink>
      </div>
    </header>
    <section class="device-grid">
      <article
        v-for="device in runtime.snapshot?.devices ?? []"
        :key="device.deviceId"
        class="card device-card"
      >
        <header>
          <div class="device-icon">
            {{ device.deviceId.slice(0, 2).toUpperCase() }}
          </div>
          <div>
            <h2>{{ device.deviceId }}</h2>
            <span class="mono">Epoch {{ device.connectionEpoch }}</span>
          </div>
          <ConnectionBadge :device="device" />
        </header>
        <dl>
          <dt>Logical Profile</dt>
          <dd>Unconfigured</dd>
          <dt>RuntimeState</dt>
          <dd>{{ device.runtimeState }}</dd>
          <dt>Quality</dt>
          <dd>
            <StatusTag :tone="device.quality === 'Good' ? 'success' : 'danger'" :label="device.quality" />
          </dd>
          <dt>Freshness</dt>
          <dd class="mono">{{ device.freshness }}</dd>
          <dt>SourceTimestamp</dt>
          <dd class="mono">
            {{ device.sourceTimestamp ?? '—' }}
          </dd>
          <dt>Version</dt>
          <dd>{{ device.version }}</dd>
          <dt>DisabledReason</dt>
          <dd>{{ device.disabledReason ?? '—' }}</dd>
        </dl>
      </article>
    </section>
  </div>
</template>

<style scoped>
.page-link {
  min-height: 36px;
  display: inline-flex;
  align-items: center;
  padding: 0 11px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
}

.device-grid {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 10px;
}

.device-card {
  overflow: hidden;
}

.device-card header {
  display: grid;
  grid-template-columns: 42px 1fr auto;
  gap: 9px;
  align-items: center;
  padding: 11px;
  background: var(--dps-surface-2);
  border-bottom: 1px solid var(--dps-border);
}

.device-icon {
  width: 42px;
  height: 42px;
  display: grid;
  place-items: center;
  background: var(--dps-surface-inverse);
  color: var(--dps-surface);
  border-radius: 4px;
  font: 700 11px var(--dps-font-mono);
}

.device-card h2 {
  margin: 0;
  font-size: 14px;
}

.device-card header span {
  color: var(--dps-muted);
  font-size: 9px;
}

.device-card dl {
  display: grid;
  grid-template-columns: 120px 1fr;
  margin: 0;
  padding: 8px 11px;
}

.device-card dt,
.device-card dd {
  min-height: 34px;
  margin: 0;
  padding: 7px 0;
  border-bottom: 1px solid var(--dps-border);
}

.device-card dt {
  color: var(--dps-muted);
}

.device-card dd {
  text-align: right;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

@media (width <= 1250px) {
  .device-grid {
    grid-template-columns: repeat(2, 1fr);
  }
}
</style>
