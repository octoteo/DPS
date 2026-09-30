<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useDeviceHealthStore } from '@/stores/device-health.store'

const services = useServices()
const runtime = useRuntimeStore()
const healthStore = useDeviceHealthStore()

const loading = ref(false)
const error = ref<string | null>(null)
let requestGeneration = 0

const model = computed(() => healthStore.summary)
const realtimeTone = computed(() => (model.value?.realtimeDelivery.ready ? 'success' : 'danger'))
const databaseTone = (writable: boolean): 'success' | 'danger' => (writable ? 'success' : 'danger')

onMounted(() => void load())

async function load(): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  error.value = null
  try {
    await healthStore.poll(services.query)
  } catch (cause) {
    if (generation !== requestGeneration) return
    error.value = cause instanceof Error ? cause.message : '运行时通信观测指标查询失败。'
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
  if (!value) return '未知'
  const parsed = new Date(value)
  return Number.isNaN(parsed.getTime()) ? value : parsed.toLocaleString('zh-CN')
}

function formatRuntimeState(state: string | null | undefined): string {
  if (!state) return '未知'
  const map: Record<string, string> = {
    Running: '运行中',
    Idle: '空闲',
    Maintenance: '维护中',
    Faulted: '故障',
    Paused: '暂停',
    Starting: '启动中',
    Stopping: '停止中',
    Stopped: '已停止',
  }
  return map[state] ?? state
}

function formatOperatingMode(mode: string | null | undefined): string {
  if (!mode) return '未知模式'
  const map: Record<string, string> = {
    Manual: '手动模式',
    SemiAutomatic: '半自动模式',
    Automatic: '全自动模式',
    Maintenance: '维护模式',
    Simulation: '仿真模式',
  }
  return map[mode] ?? mode
}

function formatClientState(state: string): string {
  const map: Record<string, string> = {
    Connected: '已连接',
    Connecting: '连接中',
    Reconnecting: '重连中',
    Disconnected: '已断开',
  }
  return map[state] ?? state
}
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>通信与运行态观测</h1>
        <p>实时监控 HMI 数据流、服务器运行时状态、实时数据派发与数据库写入可用性。</p>
      </div>
      <div class="page-actions">
        <StatusTag
          :tone="runtime.live ? 'success' : 'danger'"
          :label="`实时数据流: ${formatClientState(runtime.clientState)}`"
        />
        <StatusTag v-if="healthStore.isStale" tone="warning" label="数据已失鲜" />
        <IndustrialButton :busy="loading" @click="load">刷新</IndustrialButton>
      </div>
    </header>

    <article v-if="(error || healthStore.error) && !model" class="card empty-state" role="alert">
      <div>
        <StatusTag tone="danger" label="查询失败" />
        <p>{{ error || healthStore.error }}</p>
        <IndustrialButton @click="load">重试</IndustrialButton>
      </div>
    </article>
    <article v-else-if="!model" class="card empty-state">正在读取通信观测投影数据…</article>

    <template v-else>
      <section class="grid observability-kpis">
        <article class="card kpi">
          <div class="kpi__label">服务就绪</div>
          <div class="observability-status">
            <StatusTag
              :tone="model.serviceReady ? 'success' : 'danger'"
              :label="model.serviceReady ? '已就绪' : '未就绪'"
            />
          </div>
        </article>
        <article class="card kpi">
          <div class="kpi__label">生产可用</div>
          <div class="observability-status">
            <StatusTag
              :tone="model.operationalReady ? 'success' : 'warning'"
              :label="model.operationalReady ? '可用' : '不可用'"
            />
          </div>
        </article>
        <article class="card kpi">
          <div class="kpi__label">运行状态</div>
          <div class="kpi__value observability-value">{{ formatRuntimeState(model.runtimeState) }}</div>
          <span class="kpi__unit">{{ formatOperatingMode(model.operatingMode) }}</span>
        </article>
        <article class="card kpi">
          <div class="kpi__label">工作集内存</div>
          <div class="kpi__value observability-value">{{ bytes(model.process.workingSetBytes) }}</div>
          <span class="kpi__unit">托管堆 {{ bytes(model.process.managedHeapBytes) }}</span>
        </article>
      </section>

      <section class="grid two-column observability-grid">
        <article class="card">
          <header class="card__head">运行时游标</header>
          <dl class="projection-details">
            <dt>代系 (Epoch)</dt>
            <dd class="mono">{{ model.serverEpoch }}</dd>
            <dt>流序号 (StreamSeq)</dt>
            <dd class="mono">{{ model.lastStreamSeq }}</dd>
            <dt>快照生成时间</dt>
            <dd>{{ time(model.generatedAt) }}</dd>
            <dt>重新同步原因</dt>
            <dd>{{ runtime.resyncReason ?? '—' }}</dd>
          </dl>
        </article>

        <article class="card">
          <header class="card__head">实时数据派发</header>
          <dl class="projection-details">
            <dt>派发就绪</dt>
            <dd>
              <StatusTag
                :tone="realtimeTone"
                :label="model.realtimeDelivery.ready ? '正常派发' : '派发中断'"
              />
            </dd>
            <dt>最后成功周期</dt>
            <dd>{{ time(model.realtimeDelivery.lastSuccessfulCycleAt) }}</dd>
            <dt>最后尝试时间</dt>
            <dd>{{ time(model.realtimeDelivery.lastAttemptAt) }}</dd>
            <dt>连续失败次数</dt>
            <dd>{{ model.realtimeDelivery.consecutiveFailures }}</dd>
            <dt>批次大小</dt>
            <dd>
              {{ model.realtimeDelivery.lastBatchSize }} 条
              <StatusTag v-if="model.realtimeDelivery.lastBatchSaturated" tone="warning" label="批次饱和" />
            </dd>
            <dt>不可用原因</dt>
            <dd>{{ model.realtimeDelivery.disabledReason ?? '—' }}</dd>
          </dl>
        </article>

        <article class="card">
          <header class="card__head">数据库就绪状态</header>
          <div class="database-list">
            <div class="database-row">
              <div>
                <b>production.db</b><small>表结构版本 {{ model.dpsDatabase.schemaVersion }}</small>
              </div>
              <StatusTag
                :tone="databaseTone(model.dpsDatabase.writable)"
                :label="model.dpsDatabase.writable ? '可写入' : '不可写入'"
              />
              <span>{{ model.dpsDatabase.disabledReason ?? '—' }}</span>
            </div>
            <div class="database-row">
              <div>
                <b>identity.db</b><small>表结构版本 {{ model.identityDatabase.schemaVersion }}</small>
              </div>
              <StatusTag
                :tone="databaseTone(model.identityDatabase.writable)"
                :label="model.identityDatabase.writable ? '可写入' : '不可写入'"
              />
              <span>{{ model.identityDatabase.disabledReason ?? '—' }}</span>
            </div>
          </div>
        </article>

        <article class="card">
          <header class="card__head">服务端进程资源</header>
          <dl class="projection-details">
            <dt>启动时间</dt>
            <dd>{{ time(model.process.startedAt) }}</dd>
            <dt>持续运行时间</dt>
            <dd class="mono">{{ model.process.uptime }}</dd>
            <dt>物理工作集</dt>
            <dd>{{ bytes(model.process.workingSetBytes) }}</dd>
            <dt>托管堆大小</dt>
            <dd>{{ bytes(model.process.managedHeapBytes) }}</dd>
            <dt>活动线程数</dt>
            <dd>{{ model.process.threadCount }}</dd>
          </dl>
        </article>
      </section>

      <article v-if="model.disabledReasons.length" class="card disabled-reasons">
        <header class="card__head">不可用原因阻断清单</header>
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

.projection-details dt {
  color: var(--dps-muted);
}

.projection-details dd {
  margin: 0;
}

.database-list {
  padding: 12px;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.database-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding-bottom: 8px;
  border-bottom: 1px solid var(--dps-border);
}

.database-row small {
  margin-left: 8px;
  color: var(--dps-muted);
}

.disabled-reasons {
  margin-top: 16px;
  padding: 12px;
}

.disabled-reasons ul {
  margin: 8px 0 0 16px;
  padding: 0;
}
</style>
