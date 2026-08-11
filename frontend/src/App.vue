<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import WorkstationLayout from '@/layouts/WorkstationLayout.vue'

const route = useRoute()
const entryRoute = computed(() => route.path === '/login')
</script>

<template>
  <RouterView v-if="entryRoute" />
  <WorkstationLayout v-else />
</template>
