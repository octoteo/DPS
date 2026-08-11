<script setup lang="ts">
import { computed } from 'vue'
import CommandProgressPanel from '@/components/CommandProgressPanel.vue'
import ConnectionBadge from '@/components/ConnectionBadge.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()
const snapshot = computed(() => runtime.snapshot)
const kpis = computed(() => [
  { label: 'SnapshotVersion', value: snapshot.value?.snapshotVersion ?? '—', unit: '' },
  { label: 'StreamSeq', value: snapshot.value?.lastStreamSeq ?? '—', unit: '' },
  { label: 'Logical Devices', value: snapshot.value?.devices.length ?? '—', unit: '台' },
  { label: '活动命令', value: snapshot.value?.activeCommands.length ?? '—', unit: '项' },
  { label: '活动报警', value: snapshot.value?.activeAlarms.length ?? '—', unit: '条' },
])
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>生产总览</h1>
        <p>当前 Draft Contract 可证明的 Runtime Projection。</p>
      </div>
      <div class="page-actions">
        <StatusTag
          :tone="runtime.bootstrap?.operationalReady ? 'success' : 'danger'"
          :label="runtime.bootstrap?.operationalReady ? 'OperationalReady' : 'Not OperationalReady'"
        />
        <RouterLink class="overview-link" to="/layout">进入参考布局</RouterLink>
      </div>
    </header>
    <section class="grid kpi-grid">
      <article v-for="kpi in kpis" :key="kpi.label" class="card kpi">
        <div class="kpi__label">{{ kpi.label }}</div>
        <div class="kpi__value">
          {{ kpi.value }}<span class="kpi__unit">{{ kpi.unit }}</span>
        </div>
      </article>
    </section>
    <section class="grid two-column">
      <div class="stack">
        <article class="card">
          <header class="card__head">当前命令生命周期</header>
          <div class="card__body"><CommandProgressPanel :commands="snapshot?.activeCommands ?? []" /></div>
        </article>
        <article class="card">
          <header class="card__head">Logical Device Health</header>
          <div class="card__body device-list">
            <ConnectionBadge
              v-for="device in snapshot?.devices ?? []"
              :key="device.deviceId"
              :device="device"
            />
            <p v-if="!snapshot?.devices.length" class="muted">当前 Snapshot 尚无 Device Health。</p>
          </div>
        </article>
      </div>
      <div class="stack">
        <article class="card">
          <header class="card__head">Runtime Ready Evidence</header>
          <dl class="card__body runtime-evidence">
            <dt>RuntimeState</dt>
            <dd>{{ snapshot?.runtimeState ?? 'Unknown' }}</dd>
            <dt>ServiceReady</dt>
            <dd>{{ snapshot?.serviceReady ?? false }}</dd>
            <dt>OperationalReady</dt>
            <dd>{{ snapshot?.operationalReady ?? false }}</dd>
            <dt>DisabledReasons</dt>
            <dd>{{ snapshot?.operationalDisabledReasons.join('；') || '—' }}</dd>
          </dl>
        </article>
        <article class="card">
          <header class="card__head">活动报警</header>
          <div class="card__body">
            <div v-for="alarm in snapshot?.activeAlarms ?? []" :key="alarm.alarmId" class="alarm-row">
              <StatusTag
                :tone="alarm.severity === 'Critical' ? 'danger' : 'warning'"
                :label="alarm.severity"
              />
              <div>
                <b>{{ alarm.code }}</b
                ><small>{{ alarm.message }}</small>
              </div>
            </div>
            <p v-if="!snapshot?.activeAlarms.length" class="muted">当前无活动报警。</p>
          </div>
        </article>
      </div>
    </section>
  </div>
</template>

<style scoped>
.overview-link {
  display: inline-flex;
  align-items: center;
  min-height: 30px;
  padding: 0 10px;
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  font-weight: 650;
}

.device-list {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}

.runtime-evidence {
  display: grid;
  grid-template-columns: 130px 1fr;
  gap: 8px;
  margin: 0;
}

.runtime-evidence dd {
  margin: 0;
  overflow-wrap: anywhere;
}

.alarm-row {
  display: flex;
  align-items: center;
  padding: 8px 0;
  gap: 10px;
  border-bottom: 1px solid var(--dps-border);
}

.alarm-row b,
.alarm-row small {
  display: block;
}

.alarm-row small {
  margin-top: 3px;
  color: var(--dps-muted);
}
</style>
