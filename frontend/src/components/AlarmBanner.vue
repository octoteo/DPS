<script setup lang="ts">
import { computed } from 'vue'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()
const alarm = computed(() => (runtime.clientState === 'Live' ? runtime.criticalAlarm : null))
</script>

<template>
  <section
    v-if="alarm"
    class="titlebar-alarm-pill"
    data-priority="40"
    role="alert"
    aria-live="assertive"
    aria-atomic="true"
    :title="`严重停机报警 · ${alarm.code}: ${alarm.message}`"
  >
    <span class="pill-icon" aria-hidden="true">⚠</span>
    <span class="pill-signal mono">{{ alarm.code }}</span>
    <strong class="pill-title">{{ alarm.message }}</strong>
    <RouterLink class="pill-action" to="/alarms">
      处理报警 <span aria-hidden="true">→</span>
    </RouterLink>
  </section>
</template>

<style scoped>
.titlebar-alarm-pill {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  height: 28px;
  padding: 0 10px;
  background: linear-gradient(90deg, #7d0712, #bc0717);
  border: 1px solid #ffb000;
  border-radius: 4px;
  color: #fff;
  font-size: 11px;
  white-space: nowrap;
  animation: alarm-pulse 1.8s infinite ease-in-out;
  box-shadow: 0 0 0 1px #ffb000;
  flex-shrink: 0;
}

@keyframes alarm-pulse {
  0%, 100% {
    box-shadow: 0 0 0 1px #ffb000;
  }

  50% {
    box-shadow: 0 0 0 3px rgb(255 176 0 / 45%);
  }
}

.pill-icon {
  color: #ffcf4d;
  font-size: 13px;
  font-weight: 700;
}

.pill-signal {
  font-family: var(--dps-font-mono);
  font-size: 10px;
  font-weight: 700;
  color: #ffdba1;
  background: rgb(0 0 0 / 25%);
  padding: 1px 5px;
  border-radius: 3px;
}

.pill-title {
  font-weight: 600;
  max-width: 220px;
  overflow: hidden;
  text-overflow: ellipsis;
}

.pill-action {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  height: 20px;
  padding: 0 6px;
  background: rgb(255 255 255 / 20%);
  border: 1px solid rgb(255 255 255 / 60%);
  border-radius: 3px;
  color: #fff;
  text-decoration: none;
  font-size: 10px;
  font-weight: 600;
  transition: all 0.15s ease;
}

.pill-action:hover {
  background: #fff;
  color: #7d0712;
}

@media (width <= 1180px) {
  .pill-title {
    max-width: 140px;
  }
}

@media (width <= 1024px) {
  .pill-action {
    display: none;
  }
}
</style>
