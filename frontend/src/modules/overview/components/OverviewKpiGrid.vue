<script setup lang="ts">
export interface KpiCardItem {
  label: string
  value: string
  unit: string
  foot: string
  alert: boolean
}

defineProps<{
  cards: KpiCardItem[]
}>()
</script>

<template>
  <section class="grid kpi-grid" aria-label="核心生产KPI">
    <article v-for="kpi in cards" :key="kpi.label" :class="['card', 'kpi', kpi.alert ? 'alert' : '']">
      <div class="kpi__label">{{ kpi.label }}</div>
      <div class="kpi__value">
        {{ kpi.value }}<span class="kpi__unit">{{ kpi.unit }}</span>
      </div>
      <div class="kpi__foot">{{ kpi.foot }}</div>
    </article>
  </section>
</template>

<style scoped>
.kpi-grid {
  grid-template-columns: repeat(5, minmax(0, 1fr));
  gap: 10px;
}

.kpi {
  padding: 12px 14px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  display: flex;
  flex-direction: column;
  gap: 4px;
  position: relative;
  overflow: hidden;
}

.kpi.alert {
  border-color: var(--dps-danger);
  background: #fff8f8;
}

.kpi.alert::before {
  content: '';
  position: absolute;
  top: 0;
  left: 0;
  bottom: 0;
  width: 4px;
  background: var(--dps-danger);
}

.kpi__label {
  font-size: 11px;
  color: var(--dps-muted);
  font-weight: 600;
  text-transform: uppercase;
  letter-spacing: 0.5px;
}

.kpi__value {
  font-family: var(--dps-font-display, sans-serif);
  font-size: 26px;
  font-weight: 800;
  color: var(--dps-text);
  line-height: 1.1;
  display: flex;
  align-items: baseline;
  gap: 3px;
}

.kpi__unit {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-muted);
}

.kpi__foot {
  font-size: 11px;
  color: var(--dps-muted);
  margin-top: 2px;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
</style>
