<script setup lang="ts">
withDefaults(
  defineProps<{
    tone?: 'success' | 'warning' | 'danger' | 'info' | 'neutral'
    label: string
    icon?: string
  }>(),
  { tone: 'neutral', icon: '●' },
)
</script>

<template>
  <span class="status-tag" :class="`status-tag--${tone}`"
    ><span aria-hidden="true">{{ icon }}</span
    >{{ label }}</span
  >
</template>

<style scoped>
.status-tag {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  min-height: 24px;
  padding: 2px 8px;
  border: 1px solid currentcolor;
  border-radius: 999px;
  font-size: 10px;
  font-weight: 700;
  white-space: nowrap;
}

.status-tag--success {
  color: var(--dps-success);
  background: color-mix(in srgb, var(--dps-success) 10%, transparent);
}

.status-tag--warning {
  color: var(--dps-warning);
  background: color-mix(in srgb, var(--dps-warning) 10%, transparent);
}

.status-tag--danger {
  color: var(--dps-danger);
  background: color-mix(in srgb, var(--dps-danger) 9%, transparent);
}

.status-tag--info {
  color: var(--dps-info);
  background: color-mix(in srgb, var(--dps-info) 9%, transparent);
}

.status-tag--neutral {
  color: var(--dps-muted);
  background: var(--dps-surface-2);
}
</style>
