<script setup lang="ts">
import StatusTag from '@/components/StatusTag.vue'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>通信观测</h1>
        <p>区分 SignalR、Server 与设备连接，不把它们合并成单一在线状态。</p>
      </div>
      <StatusTag :tone="runtime.live ? 'success' : 'danger'" :label="runtime.clientState" />
    </header>
    <article class="card card__body">
      <dl class="projection-details">
        <dt>ServerEpoch</dt>
        <dd class="mono">
          {{ runtime.snapshot?.serverEpoch ?? 'Unknown' }}
        </dd>
        <dt>SnapshotVersion</dt>
        <dd class="mono">
          {{ runtime.snapshot?.snapshotVersion ?? '—' }}
        </dd>
        <dt>StreamSeq</dt>
        <dd class="mono">
          {{ runtime.snapshot?.lastStreamSeq ?? '—' }}
        </dd>
        <dt>Resync Reason</dt>
        <dd>{{ runtime.resyncReason ?? '—' }}</dd>
      </dl>
    </article>
  </div>
</template>

<style scoped>
.projection-details {
  display: grid;
  grid-template-columns: 160px 1fr;
  margin: 0;
  gap: 8px;
}

.projection-details dd {
  margin: 0;
}
</style>
