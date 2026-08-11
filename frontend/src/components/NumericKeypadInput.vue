<script setup lang="ts">
import { computed, ref, watch } from 'vue'

const props = withDefaults(
  defineProps<{ modelValue: number | null; min?: number; max?: number; unit?: string }>(),
  { min: -Infinity, max: Infinity, unit: '' },
)
const emit = defineEmits<{ 'update:modelValue': [value: number | null] }>()
const open = ref(false)
const draft = ref(props.modelValue?.toString() ?? '')
const valid = computed(
  () =>
    draft.value !== '' &&
    Number.isFinite(Number(draft.value)) &&
    Number(draft.value) >= props.min &&
    Number(draft.value) <= props.max,
)
watch(
  () => props.modelValue,
  (value) => {
    if (!open.value) draft.value = value?.toString() ?? ''
  },
)
function toggle(): void {
  open.value = !open.value
  if (open.value) draft.value = props.modelValue?.toString() ?? ''
}
function append(key: string): void {
  if (key === '-' && (draft.value.includes('-') || draft.value.length > 0)) return
  if (key === '.' && draft.value.includes('.')) return
  draft.value += key
}
function commit(): void {
  if (valid.value) {
    emit('update:modelValue', Number(draft.value))
    open.value = false
  }
}
</script>

<template>
  <div class="numeric-input">
    <button type="button" @click="toggle">
      <span>{{ modelValue ?? '—' }}</span
      ><small>{{ unit }}</small>
    </button>
    <div v-if="open" class="keypad">
      <output>{{ draft || '—' }}</output>
      <button
        v-for="key in ['7', '8', '9', '4', '5', '6', '1', '2', '3', '-', '0', '.']"
        :key="key"
        type="button"
        @click="append(key)"
      >
        {{ key }}
      </button>
      <button type="button" @click="draft = draft.slice(0, -1)">⌫</button
      ><button type="button" @click="draft = ''">清除</button
      ><button type="button" :disabled="!valid" @click="commit">确认</button>
    </div>
  </div>
</template>

<style scoped>
.numeric-input {
  position: relative;
}

.numeric-input > button {
  min-width: 140px;
  min-height: var(--dps-touch);
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  font: 18px var(--dps-font-mono);
}

.numeric-input small {
  margin-left: 6px;
  color: var(--dps-muted);
  font: 10px var(--dps-font-body);
}

.keypad {
  position: absolute;
  z-index: 50;
  top: calc(100% + 5px);
  left: 0;
  display: grid;
  grid-template-columns: repeat(3, 62px);
  gap: 5px;
  padding: 8px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 5px;
  box-shadow: var(--dps-shadow);
}

.keypad output {
  grid-column: 1 / -1;
  min-height: 42px;
  padding: 9px;
  text-align: right;
  background: var(--dps-surface-inverse);
  color: var(--dps-surface);
  font: 20px var(--dps-font-mono);
}

.keypad button {
  min-height: 48px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 3px;
  font-weight: 700;
}
</style>
