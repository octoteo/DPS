<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import WorkstationLayout from '@/layouts/WorkstationLayout.vue'
import IndustrialVirtualKeyboard from '@/components/IndustrialVirtualKeyboard.vue'
import IndustrialToastHost from '@/components/IndustrialToastHost.vue'

const route = useRoute()
const entryRoute = computed(() => route.path === '/login')
</script>

<template>
  <div class="dps-app-root">
    <RouterView v-if="entryRoute" />
    <WorkstationLayout v-else />
    <Teleport to="body">
      <IndustrialVirtualKeyboard />
      <IndustrialToastHost />
    </Teleport>
  </div>
</template>

<style scoped>
.dps-app-root {
  width: 100%;
  height: 100%;
}
</style>
