<script setup lang="ts">
import ConnectionBadge from '@/components/ConnectionBadge.vue'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>设备诊断</h1>
        <p>仅展示 Logical Device Health；协议地址与写操作不进入普通诊断视图。</p>
      </div>
    </header>
    <section class="stack">
      <article
        v-for="device in runtime.snapshot?.devices ?? []"
        :key="device.deviceId"
        class="card card__body"
      >
        <ConnectionBadge :device="device" />
        <p>{{ device.disabledReason ?? `${device.runtimeState} · ${device.freshness}` }}</p>
        <small class="mono"
          >Source {{ device.sourceTimestamp ?? 'Unknown' }} · Received
          {{ device.receivedAt ?? 'Unknown' }}</small
        >
      </article>
      <article v-if="!runtime.snapshot" class="card empty-state">Runtime Snapshot 不可用。</article>
    </section>
  </div>
</template>
