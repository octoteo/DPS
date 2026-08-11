<script setup lang="ts">
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()
const disabledReason = 'Manual/Jog Command Contract 与 StopJog Watchdog 尚未冻结。'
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
          :disabled-reason="disabledReason"
        >
          {{ axis }}
        </IndustrialButton>
      </div>
      <p class="card__body muted">
        {{ disabledReason }}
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
