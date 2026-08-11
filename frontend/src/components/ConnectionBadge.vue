<script setup lang="ts">
import { computed } from 'vue'
import type { DeviceHealth } from '@/contracts/runtime'
import StatusTag from './StatusTag.vue'

const props = defineProps<{ device: DeviceHealth; compact?: boolean }>()
const tone = computed(() => {
  if (
    ['Bad', 'Stale', 'Unknown'].includes(props.device.quality) ||
    ['Stale', 'Unknown'].includes(props.device.freshness)
  )
    return 'danger'
  if (props.device.quality === 'Uncertain' || props.device.freshness === 'Aging') return 'warning'
  return 'success'
})
const label = computed(() =>
  props.compact
    ? `${props.device.deviceId} · ${props.device.quality}`
    : `${props.device.runtimeState} · ${props.device.quality} · ${props.device.freshness}`,
)
</script>

<template>
  <StatusTag :tone="tone" :label="label" :icon="tone === 'success' ? '●' : '▲'" />
</template>
