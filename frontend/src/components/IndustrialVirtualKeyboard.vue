<script setup lang="ts">
import { computed, ref, watch } from 'vue'

const props = withDefaults(
  defineProps<{
    modelValue: string
    open: boolean
    title?: string
    isPassword?: boolean
    defaultMode?: 'letters' | 'numpad'
  }>(),
  {
    title: '屏幕键盘',
    isPassword: false,
    defaultMode: 'letters',
  },
)

const emit = defineEmits<{
  'update:modelValue': [value: string]
  'update:open': [value: boolean]
  submit: []
}>()

type KeyboardMode = 'lowercase' | 'uppercase' | 'symbols' | 'numpad'

const mode = ref<KeyboardMode>(props.defaultMode === 'numpad' ? 'numpad' : 'lowercase')

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) {
      mode.value = props.defaultMode === 'numpad' ? 'numpad' : 'lowercase'
    }
  },
)

// 按键布局定义
const lowerRows = [
  ['q', 'w', 'e', 'r', 't', 'y', 'u', 'i', 'o', 'p'],
  ['a', 's', 'd', 'f', 'g', 'h', 'j', 'k', 'l'],
  ['z', 'x', 'c', 'v', 'b', 'n', 'm'],
]

const upperRows = [
  ['Q', 'W', 'E', 'R', 'T', 'Y', 'U', 'I', 'O', 'P'],
  ['A', 'S', 'D', 'F', 'G', 'H', 'J', 'K', 'L'],
  ['Z', 'X', 'C', 'V', 'B', 'N', 'M'],
]

const symbolRows = [
  ['1', '2', '3', '4', '5', '6', '7', '8', '9', '0'],
  ['@', '#', '$', '%', '&', '*', '-', '_', '+', '='],
  ['(', ')', '/', '\\', ':', ';', '"', "'", '!', '?'],
]

const numpadRows = [
  ['1', '2', '3'],
  ['4', '5', '6'],
  ['7', '8', '9'],
  ['-', '0', '.'],
]

function handleKeyPress(char: string): void {
  const next = (props.modelValue ?? '') + char
  emit('update:modelValue', next)
}

function handleBackspace(): void {
  const current = props.modelValue ?? ''
  if (current.length > 0) {
    emit('update:modelValue', current.slice(0, -1))
  }
}

function handleClear(): void {
  emit('update:modelValue', '')
}

function handleShift(): void {
  if (mode.value === 'lowercase') {
    mode.value = 'uppercase'
  } else if (mode.value === 'uppercase') {
    mode.value = 'lowercase'
  }
}

function toggleSymbols(): void {
  if (mode.value === 'symbols') {
    mode.value = 'lowercase'
  } else {
    mode.value = 'symbols'
  }
}

function toggleNumpad(): void {
  if (mode.value === 'numpad') {
    mode.value = 'lowercase'
  } else {
    mode.value = 'numpad'
  }
}

function handleDone(): void {
  emit('submit')
  emit('update:open', false)
}

function handleClose(): void {
  emit('update:open', false)
}

const displayValue = computed(() => {
  if (!props.modelValue) return '（空）'
  if (props.isPassword) {
    return '●'.repeat(props.modelValue.length)
  }
  return props.modelValue
})
</script>

<template>
  <Transition name="kiosk-kb-slide">
    <div
      v-if="open"
      class="industrial-virtual-keyboard"
      role="region"
      aria-label="工控触控屏幕键盘"
      @pointerdown.stop
    >
      <!-- 键盘顶部控制栏 -->
      <div class="keyboard-header">
        <div class="input-preview">
          <span class="preview-label">{{ title }}：</span>
          <span class="preview-text" :class="{ empty: !modelValue }">{{ displayValue }}</span>
        </div>
        <div class="header-actions">
          <button
            type="button"
            class="kb-ctrl-btn"
            :class="{ active: mode === 'numpad' }"
            @pointerdown.prevent="toggleNumpad"
          >
            {{ mode === 'numpad' ? '全键盘' : '数字键' }}
          </button>
          <button
            type="button"
            class="kb-ctrl-btn danger"
            @pointerdown.prevent="handleClear"
          >
            清空
          </button>
          <button
            type="button"
            class="kb-ctrl-btn close-btn"
            title="收起键盘"
            @pointerdown.prevent="handleClose"
          >
            ✕ 收起
          </button>
        </div>
      </div>

      <!-- 键盘主按键区域 -->
      <div class="keyboard-body">
        <!-- 1. QWERTY / 符号全键盘布局 -->
        <template v-if="mode !== 'numpad'">
          <!-- 第一行 -->
          <div class="kb-row">
            <button
              v-for="char in (mode === 'symbols' ? symbolRows[0] : (mode === 'uppercase' ? upperRows[0] : lowerRows[0]))"
              :key="'r1-' + char"
              type="button"
              class="kb-key"
              @pointerdown.prevent="handleKeyPress(char)"
            >
              {{ char }}
            </button>
          </div>

          <!-- 第二行 -->
          <div class="kb-row indent-row">
            <button
              v-for="char in (mode === 'symbols' ? symbolRows[1] : (mode === 'uppercase' ? upperRows[1] : lowerRows[1]))"
              :key="'r2-' + char"
              type="button"
              class="kb-key"
              @pointerdown.prevent="handleKeyPress(char)"
            >
              {{ char }}
            </button>
          </div>

          <!-- 第三行（含 Shift 与 退格） -->
          <div class="kb-row">
            <button
              type="button"
              class="kb-key fn-key shift-key"
              :class="{ active: mode === 'uppercase' }"
              :disabled="mode === 'symbols'"
              @pointerdown.prevent="handleShift"
            >
              {{ mode === 'uppercase' ? '⬆ 大写' : '⇧ 小写' }}
            </button>

            <button
              v-for="char in (mode === 'symbols' ? symbolRows[2] : (mode === 'uppercase' ? upperRows[2] : lowerRows[2]))"
              :key="'r3-' + char"
              type="button"
              class="kb-key"
              @pointerdown.prevent="handleKeyPress(char)"
            >
              {{ char }}
            </button>

            <button
              type="button"
              class="kb-key fn-key backspace-key"
              @pointerdown.prevent="handleBackspace"
            >
              ⌫ 退格
            </button>
          </div>

          <!-- 第四行功能控制行 -->
          <div class="kb-row bottom-row">
            <button
              type="button"
              class="kb-key fn-key mode-key"
              @pointerdown.prevent="toggleSymbols"
            >
              {{ mode === 'symbols' ? 'ABC 字母' : '?123 符号' }}
            </button>

            <button
              type="button"
              class="kb-key space-key"
              @pointerdown.prevent="handleKeyPress(' ')"
            >
              空格 (Space)
            </button>

            <button
              type="button"
              class="kb-key fn-key enter-key"
              @pointerdown.prevent="handleDone"
            >
              ✓ 完成
            </button>
          </div>
        </template>

        <!-- 2. 九宫格大号数字键盘布局 -->
        <template v-else>
          <div class="numpad-container">
            <div class="numpad-grid">
              <div v-for="(row, rIdx) in numpadRows" :key="'num-row-' + rIdx" class="numpad-row">
                <button
                  v-for="char in row"
                  :key="'num-key-' + char"
                  type="button"
                  class="kb-key numpad-key"
                  @pointerdown.prevent="handleKeyPress(char)"
                >
                  {{ char }}
                </button>
              </div>
            </div>

            <div class="numpad-sidebar">
              <button
                type="button"
                class="kb-key fn-key numpad-side-key"
                @pointerdown.prevent="handleBackspace"
              >
                ⌫ 退格
              </button>
              <button
                type="button"
                class="kb-key fn-key numpad-side-key"
                @pointerdown.prevent="handleClear"
              >
                清空
              </button>
              <button
                type="button"
                class="kb-key fn-key numpad-side-key"
                @pointerdown.prevent="toggleNumpad"
              >
                全键盘
              </button>
              <button
                type="button"
                class="kb-key fn-key enter-key numpad-side-key"
                @pointerdown.prevent="handleDone"
              >
                ✓ 完成
              </button>
            </div>
          </div>
        </template>
      </div>
    </div>
  </Transition>
</template>

<style scoped>
.industrial-virtual-keyboard {
  position: fixed;
  bottom: 0;
  left: 0;
  right: 0;
  z-index: 100000;
  display: flex;
  flex-direction: column;
  background: var(--dps-surface, #1e293b);
  border-top: 2px solid var(--dps-primary, #2563eb);
  box-shadow: 0 -8px 32px rgba(0, 0, 0, 0.45);
  user-select: none;
  touch-action: manipulation;
  padding-bottom: max(6px, env(safe-area-inset-bottom));
}

.keyboard-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  height: 42px;
  padding: 0 16px;
  background: var(--dps-surface-2, #0f172a);
  border-bottom: 1px solid var(--dps-border, #334155);
}

.input-preview {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 14px;
  font-weight: 600;
  color: var(--dps-text, #f8fafc);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.preview-label {
  color: var(--dps-muted, #94a3b8);
  font-size: 13px;
}

.preview-text {
  font-family: var(--dps-font-mono, monospace);
  color: var(--dps-primary-light, #60a5fa);
  letter-spacing: 1px;
}

.preview-text.empty {
  color: var(--dps-muted, #64748b);
  font-style: italic;
}

.header-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.kb-ctrl-btn {
  height: 30px;
  padding: 0 12px;
  font-size: 13px;
  font-weight: 600;
  color: var(--dps-text, #f8fafc);
  background: var(--dps-surface, #1e293b);
  border: 1px solid var(--dps-border, #334155);
  border-radius: 4px;
  cursor: pointer;
  transition: all 0.15s ease;
}

.kb-ctrl-btn:hover {
  border-color: var(--dps-primary, #2563eb);
}

.kb-ctrl-btn.active {
  background: var(--dps-primary, #2563eb);
  border-color: var(--dps-primary, #2563eb);
  color: #fff;
}

.kb-ctrl-btn.danger:hover {
  background: rgba(239, 68, 68, 0.2);
  border-color: #ef4444;
  color: #ef4444;
}

.kb-ctrl-btn.close-btn {
  background: var(--dps-surface-2, #0f172a);
}

.keyboard-body {
  padding: 10px 14px;
  display: flex;
  flex-direction: column;
  gap: 7px;
  max-width: 980px;
  margin: 0 auto;
  width: 100%;
}

.kb-row {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  width: 100%;
}

.kb-key {
  flex: 1;
  min-width: 0;
  height: 52px;
  font-size: 20px;
  font-weight: 600;
  font-family: var(--dps-font-mono, monospace);
  color: var(--dps-text, #f8fafc);
  background: var(--dps-surface-2, #1e293b);
  border: 1px solid var(--dps-border, #334155);
  border-radius: 6px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  cursor: pointer;
  box-shadow: 0 2px 4px rgba(0, 0, 0, 0.2);
  transition: transform 0.05s ease, background-color 0.1s ease;
}

.kb-key:active {
  transform: translateY(2px);
  background: var(--dps-primary, #2563eb);
  color: #fff;
}

.fn-key {
  flex: 1.5;
  font-size: 14px;
  font-family: system-ui, -apple-system, sans-serif;
  font-weight: 600;
  background: var(--dps-surface, #0f172a);
}

.shift-key.active {
  background: var(--dps-primary, #2563eb);
  color: #fff;
}

.backspace-key {
  color: #fca5a5;
}

.mode-key {
  flex: 1.4;
}

.space-key {
  flex: 5;
  font-size: 14px;
  font-family: system-ui, -apple-system, sans-serif;
  color: var(--dps-muted, #94a3b8);
}

.enter-key {
  flex: 1.8;
  background: var(--dps-primary, #2563eb);
  color: #fff;
  border-color: var(--dps-primary-dark, #1d4ed8);
}

.enter-key:hover {
  background: var(--dps-primary-hover, #3b82f6);
}

/* 九宫格大数字键盘 */
.numpad-container {
  display: flex;
  gap: 12px;
  max-width: 520px;
  margin: 0 auto;
  width: 100%;
}

.numpad-grid {
  flex: 3;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.numpad-row {
  display: flex;
  gap: 8px;
}

.numpad-key {
  height: 58px;
  font-size: 26px;
}

.numpad-sidebar {
  flex: 1.2;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.numpad-side-key {
  flex: 1;
  height: auto;
  font-size: 15px;
}

/* 键盘滑入滑出过渡动画 */
.kiosk-kb-slide-enter-active,
.kiosk-kb-slide-leave-active {
  transition: transform 0.22s cubic-bezier(0.16, 1, 0.3, 1), opacity 0.2s ease;
}

.kiosk-kb-slide-enter-from,
.kiosk-kb-slide-leave-to {
  transform: translateY(100%);
  opacity: 0;
}
</style>
