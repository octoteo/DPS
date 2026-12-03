<script setup lang="ts">
import { computed } from 'vue'

const props = withDefaults(
  defineProps<{
    variant?: 'default' | 'primary' | 'danger' | 'danger-outline' | 'ghost'
    size?: 'touch' | 'compact' | 'dense' | 'sm' | 'small'
    disabled?: boolean
    disabledReason?: string | null
    busy?: boolean
    loading?: boolean
    type?: 'button' | 'submit'
  }>(),
  {
    variant: 'default',
    size: 'touch',
    disabled: false,
    disabledReason: null,
    busy: false,
    loading: false,
    type: 'button',
  },
)

const normalizedSize = computed(() => (props.size === 'sm' || props.size === 'small' ? 'dense' : props.size))
const isBusy = computed(() => props.busy || props.loading)
const effectivelyDisabled = computed(() => props.disabled || isBusy.value)
</script>

<template>
  <button
    class="industrial-button"
    :class="[`industrial-button--${variant}`, `industrial-button--size-${normalizedSize}`]"
    :type="type"
    :disabled="effectivelyDisabled"
    :aria-disabled="effectivelyDisabled"
    :title="effectivelyDisabled ? (disabledReason ?? '操作当前不可用') : undefined"
    :data-disabled-reason="effectivelyDisabled ? (disabledReason ?? '操作当前不可用') : undefined"
  >
    <span v-if="isBusy" class="industrial-button__spinner" aria-hidden="true" />
    <slot />
  </button>
</template>

<style scoped>
.industrial-button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  min-height: var(--dps-touch);
  padding: 0 14px;
  color: var(--dps-button-text, inherit);
  cursor: pointer;
  background: var(--dps-button-background, var(--dps-surface));
  border: 1px solid var(--dps-button-border, var(--dps-border-strong));
  border-radius: 4px;
  font-size: 12px;
  font-weight: 650;
  white-space: nowrap;
  transition:
    border-color 120ms,
    background 120ms,
    color 120ms,
    transform 80ms;
}

.industrial-button--size-compact {
  min-height: var(--dps-input-height, 36px);
  height: var(--dps-input-height, 36px);
  padding: 0 12px;
  font-size: 12.5px;
}

.industrial-button--size-dense {
  min-height: var(--dps-control-height-dense, 28px);
  height: var(--dps-control-height-dense, 28px);
  padding: 0 10px;
  font-size: 12px;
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

.industrial-button--danger-outline {
  color: var(--dps-danger, #dc2626);
  background: transparent;
  border-color: color-mix(in srgb, var(--dps-danger, #dc2626) 45%, var(--dps-border));
}

.industrial-button--danger-outline:hover:not(:disabled) {
  color: #fff;
  background: var(--dps-danger, #dc2626);
  border-color: var(--dps-danger, #dc2626);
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
