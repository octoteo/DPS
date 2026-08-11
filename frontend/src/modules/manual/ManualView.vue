<script setup lang="ts">
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useCommandGate } from '@/security/use-command-gate'

const runtime = useRuntimeStore()
const jogGate = useCommandGate('Device.StartJog')
</script>

<template>
  <div class="page">
    <header class="page-head">
      <div>
        <h1>手动控制</h1>
        <p>StartJog/StopJog 必须经过 Command API，并由 Server 重新验证全部门禁。</p>
      </div>
      <StatusTag :tone="runtime.live ? 'warning' : 'danger'" :label="runtime.clientState" />
    </header>
    <article class="card">
      <header class="card__head">Manual Command · 未启用</header>
      <div class="card__body manual-actions">
        <IndustrialButton
          v-for="axis in ['X+', 'X−', 'Y+', 'Y−', 'Z+', 'Z−']"
          :key="axis"
          disabled
          :disabled-reason="jogGate.disabledReason"
        >
          {{ axis }}
        </IndustrialButton>
      </div>
      <p class="card__body muted">
        {{ jogGate.disabledReason }}
      </p>
    </article>
  </div>
</template>

<style scoped>
.manual-actions {
  display: grid;
  grid-template-columns: repeat(3, minmax(100px, 180px));
  gap: 10px;
}
</style>
