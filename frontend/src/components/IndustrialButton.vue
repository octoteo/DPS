<script setup lang="ts">
import { computed } from 'vue'

const props = withDefaults(
  defineProps<{
    variant?: 'default' | 'primary' | 'danger' | 'ghost'
    disabled?: boolean
    disabledReason?: string | null
    busy?: boolean
    type?: 'button' | 'submit'
  }>(),
  { variant: 'default', disabled: false, disabledReason: null, busy: false, type: 'button' },
)

const effectivelyDisabled = computed(() => props.disabled || props.busy)
</script>

<template>
  <button
    class="industrial-button"
    :class="`industrial-button--${variant}`"
    :type="type"
    :disabled="effectivelyDisabled"
    :aria-disabled="effectivelyDisabled"
    :title="effectivelyDisabled ? (disabledReason ?? '操作当前不可用') : undefined"
    :data-disabled-reason="effectivelyDisabled ? (disabledReason ?? '操作当前不可用') : undefined"
  >
    <span v-if="busy" class="industrial-button__spinner" aria-hidden="true" />
    <slot />
  </button>
</template>

<style scoped>
.industrial-button {
  min-height: var(--dps-touch);
  padding: 0 14px;
  color: var(--dps-button-text, inherit);
  cursor: pointer;
  background: var(--dps-button-background, var(--dps-surface));
  border: 1px solid var(--dps-button-border, var(--dps-border-strong));
  border-radius: 4px;
  font-size: 12px;
  font-weight: 650;
  transition:
    border-color 120ms,
    background 120ms,
    transform 80ms;
}

.industrial-button:disabled {
  cursor: not-allowed;
  opacity: 0.48;
}

.industrial-button:hover:not(:disabled) {
  border-color: var(--dps-button-hover-border, var(--dps-primary));
  background: var(
    --dps-button-hover-background,
    color-mix(in srgb, var(--dps-primary) 7%, var(--dps-surface))
  );
}

.industrial-button:active:not(:disabled) {
  transform: translateY(1px);
}

.industrial-button--primary {
  color: var(--dps-button-primary-text, #fff);
  background: var(--dps-button-primary-background, var(--dps-primary));
  border-color: var(--dps-button-primary-border, var(--dps-primary-strong));
}

.industrial-button--primary:hover:not(:disabled) {
  background: var(--dps-button-primary-hover-background, var(--dps-primary-strong));
  border-color: var(--dps-button-primary-hover-border, var(--dps-primary));
}

.industrial-button--danger {
  color: #fff;
  background: var(--dps-danger);
  border-color: #8f0010;
}

.industrial-button--ghost {
  min-height: 34px;
  padding: 0 10px;
  background: transparent;
  border-color: var(--dps-border);
}

.industrial-button__spinner {
  display: inline-block;
  width: 12px;
  height: 12px;
  margin-right: 7px;
  border: 2px solid currentcolor;
  border-right-color: transparent;
  border-radius: 50%;
  animation: spin 0.8s linear infinite;
}

@keyframes spin {
  to {
    transform: rotate(1turn);
  }
}
</style>
