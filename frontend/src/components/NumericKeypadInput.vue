<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref, watch } from 'vue'

const props = withDefaults(
  defineProps<{
    modelValue: number | null
    min?: number
    max?: number
    unit?: string
    disabled?: boolean
    placeholder?: string
    density?: 'touch' | 'compact'
  }>(),
  {
    min: -Infinity,
    max: Infinity,
    unit: '',
    disabled: false,
    placeholder: '请输入数值',
    density: 'touch',
  },
)

const emit = defineEmits<{ 'update:modelValue': [value: number | null] }>()

const rootRef = ref<HTMLElement | null>(null)
const open = ref(false)
const draft = ref(props.modelValue !== null ? String(props.modelValue) : '')

watch(
  () => props.modelValue,
  (value) => {
    const nextText = value !== null ? String(value) : ''
    if (Number(draft.value) !== value || nextText === '') {
      draft.value = nextText
    }
  },
)

/**
 * 将当前草稿字符串同步发射为 number | null：
 * - 空字符串发射 null（允许清空选填数值）
 * - 合法有限数值立即发射 number，无需等待用户额外点击“确认”
 */
function syncModel(raw: string): void {
  const trimmed = raw.trim()
  if (trimmed === '' || trimmed === '-') {
    emit('update:modelValue', null)
    return
  }
  const parsed = Number(trimmed)
  if (Number.isFinite(parsed)) {
    emit('update:modelValue', parsed)
  }
}

function handleInput(event: Event): void {
  if (props.disabled) return
  const target = event.target as HTMLInputElement
  // 仅保留数字、小数点与首位负号
  const sanitized = target.value.replace(/[^0-9.-]/g, '')
  draft.value = sanitized
  syncModel(sanitized)
}

function toggleKeypad(): void {
  if (props.disabled) return
  open.value = !open.value
}

function append(key: string): void {
  if (props.disabled) return
  if (key === '-') {
    if (draft.value.startsWith('-')) {
      draft.value = draft.value.slice(1)
    } else if (draft.value.length === 0) {
      draft.value = '-'
    }
    syncModel(draft.value)
    return
  }
  if (key === '.' && draft.value.includes('.')) return
  draft.value += key
  syncModel(draft.value)
}

function backspace(): void {
  if (props.disabled) return
  draft.value = draft.value.slice(0, -1)
  syncModel(draft.value)
}

function clear(): void {
  if (props.disabled) return
  draft.value = ''
  emit('update:modelValue', null)
}

function commit(): void {
  syncModel(draft.value)
  open.value = false
}

function handleDocumentPointerDown(event: PointerEvent): void {
  if (!open.value || !rootRef.value) return
  const target = event.target as Node | null
  if (target && !rootRef.value.contains(target)) {
    open.value = false
  }
}

onMounted(() => {
  document.addEventListener('pointerdown', handleDocumentPointerDown)
})

onBeforeUnmount(() => {
  document.removeEventListener('pointerdown', handleDocumentPointerDown)
})
</script>

<template>
  <div
    ref="rootRef"
    class="numeric-input"
    :class="{ 'is-disabled': disabled, 'numeric-input--compact': density === 'compact' }"
  >
    <div class="numeric-input__control">
      <input
        type="text"
        inputmode="decimal"
        data-no-keyboard="true"
        :value="draft"
        :disabled="disabled"
        :placeholder="placeholder"
        :aria-label="unit || '数值输入'"
        @input="handleInput"
        @keydown.enter.prevent="open = false"
      />
      <small v-if="unit" class="numeric-input__unit">{{ unit }}</small>
      <button
        type="button"
        class="numeric-input__keypad-btn"
        :disabled="disabled"
        title="打开数字小键盘"
        aria-label="打开数字小键盘"
        @click.stop="toggleKeypad"
      >
        ⌨
      </button>
    </div>

    <div v-if="open && !disabled" class="keypad" @click.stop>
      <output>{{ draft || '—' }}</output>
      <button
        v-for="key in ['7', '8', '9', '4', '5', '6', '1', '2', '3', '-', '0', '.']"
        :key="key"
        type="button"
        @click.stop="append(key)"
      >
        {{ key }}
      </button>
      <button type="button" @click.stop="backspace">⌫</button>
      <button type="button" @click.stop="clear">清除</button>
      <button type="button" class="keypad__confirm" @click.stop="commit">完成</button>
    </div>
  </div>
</template>

<style scoped>
.numeric-input {
  position: relative;
  display: inline-flex;
  width: 100%;
  min-width: 0;
}

.numeric-input.is-disabled {
  opacity: 0.6;
}

.numeric-input__control {
  display: flex;
  align-items: center;
  width: 100%;
  min-height: var(--dps-touch, 42px);
  padding: 0 6px 0 10px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  gap: 6px;
}

.numeric-input__control:focus-within {
  border-color: var(--dps-primary);
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--dps-primary) 22%, transparent);
}

.numeric-input__control input {
  flex: 1;
  width: 100%;
  min-width: 60px;
  min-height: 38px;
  padding: 4px 0;
  border: 0;
  outline: none;
  background: transparent;
  color: var(--dps-text);
  font: 16px var(--dps-font-mono);
}

.numeric-input__control input::placeholder {
  color: var(--dps-muted);
  font: 12px var(--dps-font-body);
}

.numeric-input--compact .numeric-input__control {
  min-height: var(--dps-input-height, 36px);
  height: var(--dps-input-height, 36px);
}

.numeric-input--compact .numeric-input__control input {
  min-height: 0;
  height: 100%;
}

.numeric-input__unit {
  color: var(--dps-muted);
  font: 11px var(--dps-font-body);
  white-space: nowrap;
}

.numeric-input__keypad-btn {
  min-width: 30px;
  min-height: 30px;
  padding: 0 6px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 3px;
  color: var(--dps-text);
  cursor: pointer;
  font-size: 13px;
}

.numeric-input__keypad-btn:hover:not(:disabled) {
  border-color: var(--dps-border-strong);
}

.keypad {
  position: absolute;
  z-index: 60;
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
  background: var(--dps-surface-2);
  color: var(--dps-text);
  border: 1px solid var(--dps-border);
  border-radius: 3px;
  font: 20px var(--dps-font-mono);
}

.keypad button {
  min-height: 44px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 3px;
  color: var(--dps-text);
  font-weight: 700;
  cursor: pointer;
}

.keypad button.keypad__confirm {
  background: var(--dps-primary);
  border-color: var(--dps-primary);
  color: #fff;
}
</style>
