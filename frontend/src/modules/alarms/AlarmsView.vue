<script setup lang="ts">
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()
const disabledReason = 'Alarm Acknowledge Command Contract 尚未冻结。'
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>报警中心</h1>
        <p>当前仅展示 Server Alarm Projection。</p>
      </div>
    </header>
    <section class="stack">
      <article
        v-for="alarm in runtime.snapshot?.activeAlarms ?? []"
        :key="alarm.alarmId"
        class="card card__body alarm-card"
      >
        <StatusTag :tone="alarm.severity === 'Critical' ? 'danger' : 'warning'" :label="alarm.severity" />
        <div>
          <strong>{{ alarm.code }}</strong>
          <p>{{ alarm.message }}</p>
          <small class="mono"
            >{{ alarm.raisedAt }} · {{ alarm.acknowledged ? 'Acknowledged' : 'Active' }}</small
          >
        </div>
        <IndustrialButton disabled :disabled-reason="disabledReason"> 确认报警 </IndustrialButton>
      </article>
      <article v-if="!runtime.snapshot?.activeAlarms.length" class="card empty-state">
        当前没有活动报警，或 Runtime Snapshot 不可用。
      </article>
    </section>
  </div>
</template>

<style scoped>
.alarm-card {
  display: grid;
  grid-template-columns: auto 1fr auto;
  align-items: center;
  gap: 12px;
}

.alarm-card p {
  margin: 5px 0;
}
</style>
