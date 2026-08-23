<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { RuntimeObservability } from '@/contracts/observability'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const runtime = useRuntimeStore()
const model = ref<RuntimeObservability | null>(null)
const loading = ref(false)
const error = ref<string | null>(null)
let requestGeneration = 0

const realtimeTone = computed(() => (model.value?.realtimeDelivery.ready ? 'success' : 'danger'))
const databaseTone = (writable: boolean): 'success' | 'danger' => (writable ? 'success' : 'danger')

onMounted(() => void load())

async function load(): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  error.value = null
  try {
    const result = await services.query.runtimeObservability()
    if (generation !== requestGeneration) return
    model.value = result
  } catch (cause) {
    if (generation !== requestGeneration) return
    error.value = cause instanceof Error ? cause.message : 'Runtime Observability 查询失败。'
  } finally {
    if (generation === requestGeneration) loading.value = false
  }
}

function bytes(value: number): string {
  if (value < 1024) return `${String(value)} B`
  if (value < 1024 * 1024) return `${(value / 1024).toFixed(1)} KiB`
  return `${(value / 1024 / 1024).toFixed(1)} MiB`
}

function time(value: string | null): string {
  if (!value) return 'Unknown'
  const parsed = new Date(value)
  return Number.isNaN(parsed.getTime()) ? value : parsed.toLocaleString()
}
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>Runtime Observability</h1>
        <p>区分 HMI Stream、Server Runtime、Realtime Delivery 与数据库写入能力。</p>
      </div>
      <div class="page-actions">
        <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="`HMI ${runtime.clientState}`" />
        <IndustrialButton :busy="loading" @click="load">刷新</IndustrialButton>
      </div>
    </header>

    <article v-if="error && !model" class="card empty-state" role="alert">
      <div>
        <StatusTag tone="danger" label="Query Failed" />
        <p>{{ error }}</p>
        <IndustrialButton @click="load">重试</IndustrialButton>
      </div>
    </article>
    <article v-else-if="!model" class="card empty-state">正在读取 Server Observability Projection…</article>

    <template v-else>
      <section class="grid observability-kpis">
        <article class="card kpi">
          <div class="kpi__label">Service Ready</div>
          <div class="observability-status">
            <StatusTag
              :tone="model.serviceReady ? 'success' : 'danger'"
              :label="String(model.serviceReady)"
            />
          </div>
        </article>
        <article class="card kpi">
          <div class="kpi__label">Operational Ready</div>
          <div class="observability-status">
            <StatusTag
              :tone="model.operationalReady ? 'success' : 'warning'"
              :label="String(model.operationalReady)"
            />
          </div>
        </article>
        <article class="card kpi">
          <div class="kpi__label">Runtime</div>
          <div class="kpi__value observability-value">{{ model.runtimeState }}</div>
          <span class="kpi__unit">{{ model.operatingMode }}</span>
        </article>
        <article class="card kpi">
          <div class="kpi__label">Working Set</div>
          <div class="kpi__value observability-value">{{ bytes(model.process.workingSetBytes) }}</div>
          <span class="kpi__unit">Managed {{ bytes(model.process.managedHeapBytes) }}</span>
        </article>
      </section>

      <section class="grid two-column observability-grid">
        <article class="card">
          <header class="card__head">Runtime Cursor</header>
          <dl class="projection-details">
            <dt>ServerEpoch</dt>
            <dd class="mono">{{ model.serverEpoch }}</dd>
            <dt>SnapshotVersion</dt>
            <dd class="mono">{{ model.snapshotVersion }}</dd>
            <dt>StreamSeq</dt>
            <dd class="mono">{{ model.lastStreamSeq }}</dd>
            <dt>GeneratedAt</dt>
            <dd>{{ time(model.generatedAt) }}</dd>
            <dt>HMI Resync Reason</dt>
            <dd>{{ runtime.resyncReason ?? '—' }}</dd>
          </dl>
        </article>

        <article class="card">
          <header class="card__head">Realtime Delivery</header>
          <dl class="projection-details">
            <dt>状态</dt>
            <dd>
              <StatusTag :tone="realtimeTone" :label="model.realtimeDelivery.ready ? 'Ready' : 'Not Ready'" />
            </dd>
            <dt>Last Success</dt>
            <dd>{{ time(model.realtimeDelivery.lastSuccessfulCycleAt) }}</dd>
            <dt>Last Attempt</dt>
            <dd>{{ time(model.realtimeDelivery.lastAttemptAt) }}</dd>
            <dt>Failures</dt>
            <dd>{{ model.realtimeDelivery.consecutiveFailures }}</dd>
            <dt>Last Batch</dt>
            <dd>
              {{ model.realtimeDelivery.lastBatchSize }}
              <StatusTag v-if="model.realtimeDelivery.lastBatchSaturated" tone="warning" label="Saturated" />
            </dd>
            <dt>Disabled Reason</dt>
            <dd>{{ model.realtimeDelivery.disabledReason ?? '—' }}</dd>
          </dl>
        </article>

        <article class="card">
          <header class="card__head">Database Readiness</header>
          <div class="database-list">
            <div class="database-row">
              <div>
                <b>production.db</b><small>Schema {{ model.dpsDatabase.schemaVersion }}</small>
              </div>
              <StatusTag
                :tone="databaseTone(model.dpsDatabase.writable)"
                :label="model.dpsDatabase.writable ? 'Writable' : 'Unavailable'"
              />
              <span>{{ model.dpsDatabase.disabledReason ?? '—' }}</span>
            </div>
            <div class="database-row">
              <div>
                <b>identity.db</b><small>Schema {{ model.identityDatabase.schemaVersion }}</small>
              </div>
              <StatusTag
                :tone="databaseTone(model.identityDatabase.writable)"
                :label="model.identityDatabase.writable ? 'Writable' : 'Unavailable'"
              />
              <span>{{ model.identityDatabase.disabledReason ?? '—' }}</span>
            </div>
          </div>
        </article>

        <article class="card">
          <header class="card__head">Server Process</header>
          <dl class="projection-details">
            <dt>StartedAt</dt>
            <dd>{{ time(model.process.startedAt) }}</dd>
            <dt>Uptime</dt>
            <dd class="mono">{{ model.process.uptime }}</dd>
            <dt>WorkingSet</dt>
            <dd>{{ bytes(model.process.workingSetBytes) }}</dd>
            <dt>ManagedHeap</dt>
            <dd>{{ bytes(model.process.managedHeapBytes) }}</dd>
            <dt>Threads</dt>
            <dd>{{ model.process.threadCount }}</dd>
          </dl>
        </article>
      </section>

      <article v-if="model.disabledReasons.length" class="card disabled-reasons">
        <header class="card__head">Readiness Disabled Reasons</header>
        <ul>
          <li v-for="reason in model.disabledReasons" :key="reason">{{ reason }}</li>
        </ul>
      </article>
    </template>
  </div>
</template>

<style scoped>
.observability-kpis {
  grid-template-columns: repeat(4, minmax(150px, 1fr));
  margin-bottom: 10px;
}

.observability-status {
  margin-top: 16px;
}

.observability-value {
  font-size: 22px;
}

.observability-grid {
  align-items: stretch;
}

.projection-details {
  display: grid;
  grid-template-columns: 160px minmax(0, 1fr);
  margin: 0;
  padding: 12px;
  gap: 9px 12px;
}

.projection-details dd {
  min-width: 0;
  margin: 0;
  overflow-wrap: anywhere;
}

.database-list {
  display: grid;
}

.database-row {
  display: grid;
  grid-template-columns: minmax(130px, 1fr) auto minmax(150px, 1.4fr);
  align-items: center;
  gap: 12px;
  min-height: 64px;
  padding: 10px 12px;
  border-bottom: 1px solid var(--dps-border);
}

.database-row:last-child {
  border-bottom: 0;
}

.database-row small {
  display: block;
  margin-top: 4px;
  color: var(--dps-muted);
}

.disabled-reasons {
  margin-top: 10px;
  border-left: 3px solid var(--dps-warning);
}

.disabled-reasons ul {
  margin: 0;
  padding: 10px 12px 10px 32px;
}

@media (width <= 1250px) {
  .observability-kpis {
    grid-template-columns: repeat(2, minmax(150px, 1fr));
  }
}

@media (width <= 760px) {
  .observability-kpis {
    grid-template-columns: 1fr;
  }

  .projection-details,
  .database-row {
    grid-template-columns: 1fr;
  }
}
</style>
