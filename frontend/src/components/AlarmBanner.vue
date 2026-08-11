<script setup lang="ts">
import { computed } from 'vue'
import { useRuntimeStore } from '@/stores/runtime.store'

const runtime = useRuntimeStore()
const alarm = computed(() => (runtime.clientState === 'Live' ? runtime.criticalAlarm : null))
</script>

<template>
  <section
    v-if="alarm"
    class="critical-banner"
    data-priority="40"
    role="alert"
    aria-live="assertive"
    aria-atomic="true"
  >
    <span class="critical-banner__icon" aria-hidden="true">⚠</span>
    <span class="critical-banner__copy">
      <span class="critical-banner__signal mono">CRITICAL ALARM · {{ alarm.code }}</span>
      <strong>{{ alarm.message }}</strong>
      <time class="mono" :datetime="alarm.raisedAt">{{ alarm.raisedAt }}</time>
    </span>
    <RouterLink class="critical-banner__action" to="/alarms">
      查看报警中心 <span aria-hidden="true">→</span>
    </RouterLink>
  </section>
</template>

<style scoped>
.critical-banner {
  display: grid;
  grid-template-columns: 34px minmax(0, 1fr) auto;
  min-height: 56px;
  align-items: center;
  padding: 7px 12px 7px 10px;
  color: #fff;
  background:
    repeating-linear-gradient(-55deg, transparent 0 14px, rgb(255 255 255 / 5%) 14px 16px),
    linear-gradient(90deg, #7d0712, #bc0717 56%, #8b0712);
  border-bottom: 1px solid #5d020a;
  box-shadow: inset 6px 0 #ffb000;
}

.critical-banner__icon {
  color: #ffcf4d;
  font-size: 22px;
  text-align: center;
}

.critical-banner__copy {
  display: grid;
  min-width: 0;
  gap: 1px;
  padding-inline: 6px 12px;
}

.critical-banner__signal,
.critical-banner__copy strong,
.critical-banner__copy time {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.critical-banner__signal {
  color: #ffdba1;
  font-size: 9px;
  font-weight: 700;
  letter-spacing: 0.12em;
}

.critical-banner__copy strong {
  font: 760 14px/1.25 var(--dps-font-display);
}

.critical-banner__copy time {
  color: #ffd9dc;
  font-size: 10px;
}

.critical-banner__action {
  display: inline-flex;
  min-height: 42px;
  align-items: center;
  justify-content: center;
  gap: 9px;
  padding: 0 13px;
  border: 1px solid rgb(255 255 255 / 70%);
  border-radius: 3px;
  font-weight: 760;
  white-space: nowrap;
}

@media (width <= 1100px) {
  .critical-banner {
    grid-template-columns: 30px minmax(0, 1fr);
  }

  .critical-banner__action {
    display: none;
  }
}
</style>
