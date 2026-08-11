<script setup lang="ts">
import { computed } from 'vue'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()
const alarm = computed(() => runtime.criticalAlarm)
</script>

<template>
  <div v-if="alarm" class="critical-banner" role="alert" aria-live="assertive">
    <strong>⚠ 活动严重报警</strong>
    <span class="mono">{{ alarm.code }}</span>
    <span>{{ alarm.message }}</span>
    <span class="critical-banner__grow" />
    <RouterLink to="/alarms"> 查看报警中心 </RouterLink>
  </div>
  <div v-else class="critical-banner--clear" />
</template>

<style scoped>
.critical-banner__grow {
  flex: 1;
}

a {
  min-height: 28px;
  display: inline-flex;
  align-items: center;
  padding: 0 9px;
  border: 1px solid rgb(255 255 255 / 65%);
  border-radius: 3px;
}
</style>
