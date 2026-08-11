<script setup lang="ts">
import { computed } from 'vue'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()
const visible = computed(
  () =>
    runtime.clientState !== 'Live' ||
    runtime.bootstrap?.runtimeState === 'Recovery' ||
    runtime.bootstrap?.operationalReady === false,
)
const title = computed(() => {
  if (runtime.clientState === 'VersionMismatch') return '版本不一致：高风险操作已阻断'
  if (runtime.clientState === 'Offline') return 'DPS Server Offline：生产事实仍以后端/PLC为准'
  if (runtime.clientState !== 'Live') return `实时投影 ${runtime.clientState}`
  return 'OperationalReady=false：仅允许诊断与恢复'
})
</script>

<template>
  <div v-if="visible" class="recovery-banner" role="status" aria-live="polite">
    <strong>◆ {{ title }}</strong>
    <span>{{ runtime.resyncReason ?? runtime.lastError }}</span>
    <span class="grow" />
    <RouterLink v-if="runtime.bootstrap?.serviceReady" to="/system/recovery"> 打开恢复证据 </RouterLink>
  </div>
</template>

<style scoped>
.grow {
  flex: 1;
}

a {
  font-weight: 700;
  text-decoration: underline;
}
</style>
