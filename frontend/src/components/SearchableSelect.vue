<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue'

/**
 * 可搜索下拉选择器（工控触摸屏友好）。
 *
 * 存在理由（Why）：成品可选范围达 428 项，原生 `<select>` 在触摸屏上难以查找；
 * 而普通输入框又没有候选约束，容易输入不存在的编码。
 * 本组件把「输入过滤 + 候选列表 + 严格选择」合并为单一控件，且不引入外部依赖。
 *
 * 关键约束：
 * 1. 只允许选中候选项：输入内容仅用于过滤，失焦时若未选中则回滚为当前值，
 *    从源头杜绝自由文本编码写入业务命令。
 * 2. 键盘可完全操作（上/下/回车/Esc），满足 DESIGN.md 的键盘可达要求。
 * 3. 组件根节点不声明污染外部布局的尺寸/外边距样式，尺寸由父容器决定。
 */

export interface SearchableOption {
  value: string
  label: string
  /** 副标题（如规格、配方编码），用于在列表中补充辨识信息 */
  hint?: string
}

const props = withDefaults(
  defineProps<{
    modelValue: string
    options: SearchableOption[]
    placeholder?: string
    disabled?: boolean
    /** 候选项为空时的提示文案 */
    emptyText?: string
    /** 已选项在输入框内的展示文本；缺省时按 options 反查 */
    selectedLabel?: string
    ariaLabel?: string
  }>(),
  {
    placeholder: '请输入关键字搜索',
    disabled: false,
    emptyText: '无可选项',
    selectedLabel: '',
    ariaLabel: '',
  },
)

const emit = defineEmits<{
  (e: 'update:modelValue', value: string): void
}>()

const root = ref<HTMLElement | null>(null)
const input = ref<HTMLInputElement | null>(null)
const query = ref('')
const open = ref(false)
const activeIndex = ref(-1)

/** 已选项的展示文本：优先取外部指定，否则按候选反查。 */
const currentLabel = computed(() => {
  if (props.selectedLabel) return props.selectedLabel
  const hit = props.options.find((option) => option.value === props.modelValue)
  return hit?.label ?? ''
})

/** 过滤后的候选：按编码或名称模糊匹配，最多保留 100 条防渲染过载。 */
const filtered = computed<SearchableOption[]>(() => {
  const keyword = query.value.trim().toLowerCase()
  const source = keyword
    ? props.options.filter(
        (option) =>
          option.label.toLowerCase().includes(keyword) ||
          option.value.toLowerCase().includes(keyword) ||
          (option.hint ?? '').toLowerCase().includes(keyword),
      )
    : props.options
  return source.slice(0, 100)
})

/** 输入框显示的文本：聚焦编辑时显示关键字，未聚焦时显示已选标签。 */
const displayValue = computed(() => (open.value ? query.value : currentLabel.value))

function openList(): void {
  if (props.disabled) return
  open.value = true
  query.value = ''
  activeIndex.value = -1
  void nextTick(() => input.value?.focus())
}

function closeList(): void {
  open.value = false
  query.value = ''
  activeIndex.value = -1
}

function select(option: SearchableOption): void {
  emit('update:modelValue', option.value)
  closeList()
}

function onInput(event: Event): void {
  query.value = (event.target as HTMLInputElement).value
  open.value = true
  activeIndex.value = filtered.value.length > 0 ? 0 : -1
}

function onKeydown(event: KeyboardEvent): void {
  if (event.key === 'Escape') {
    closeList()
    input.value?.blur()
    return
  }

  if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
    event.preventDefault()
    if (!open.value) {
      openList()
      return
    }
    if (filtered.value.length === 0) return
    const delta = event.key === 'ArrowDown' ? 1 : -1
    const next = activeIndex.value + delta
    activeIndex.value = (next + filtered.value.length) % filtered.value.length
    return
  }

  if (event.key === 'Enter') {
    event.preventDefault()
    const hit = filtered.value[activeIndex.value]
    if (hit) select(hit)
    else closeList()
    return
  }

  if (event.key === 'Tab') closeList()
}

/** 点击组件外部收起候选列表；未选中项时回滚输入，避免自由文本被当作编码。 */
function onDocumentPointerDown(event: PointerEvent): void {
  if (!open.value) return
  if (root.value?.contains(event.target as Node)) return
  closeList()
}

watch(open, (isOpen) => {
  if (isOpen) document.addEventListener('pointerdown', onDocumentPointerDown, true)
  else document.removeEventListener('pointerdown', onDocumentPointerDown, true)
})

// 显式加花括号：简写箭头函数返回 void 表达式会被 lint 判为易误解，
// 也容易让人误以为在用返回值（此处 releasePointerCapture 只产生副作用）。
onBeforeUnmount(() => {
  document.removeEventListener('pointerdown', onDocumentPointerDown, true)
})
</script>

<template>
  <div ref="root" class="searchable-select">
    <div class="searchable-select__field" :class="{ 'is-open': open }">
      <input
        ref="input"
        class="searchable-select__input"
        type="text"
        autocomplete="off"
        spellcheck="false"
        :value="displayValue"
        :placeholder="modelValue ? currentLabel : placeholder"
        :disabled="disabled"
        :aria-label="ariaLabel || placeholder"
        role="combobox"
        :aria-expanded="open"
        aria-autocomplete="list"
        @focus="openList"
        @input="onInput"
        @keydown="onKeydown"
      />
      <span class="searchable-select__caret" aria-hidden="true">▾</span>
    </div>

    <ul v-if="open" class="searchable-select__list" role="listbox">
      <li v-if="filtered.length === 0" class="searchable-select__empty" role="presentation">
        {{ emptyText }}
      </li>
      <li
        v-for="(option, index) in filtered"
        :key="option.value"
        class="searchable-select__option"
        :class="{ 'is-active': index === activeIndex, 'is-selected': option.value === modelValue }"
        role="option"
        :aria-selected="option.value === modelValue"
        @pointerdown.prevent="select(option)"
        @pointerenter="activeIndex = index"
      >
        <span class="searchable-select__label">{{ option.label }}</span>
        <span v-if="option.hint" class="searchable-select__hint">{{ option.hint }}</span>
      </li>
    </ul>
  </div>
</template>

<style scoped>
/* 根节点只做定位上下文，不声明宽度/外边距，尺寸完全由父级网格决定（DESIGN.md §4.3） */
.searchable-select {
  position: relative;
}

.searchable-select__field {
  position: relative;
  display: flex;
  align-items: center;
}

.searchable-select__input {
  width: 100%;
  min-height: 36px;
  padding: 6px 28px 6px 10px;
  background-color: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  color: var(--dps-text);
  font-size: 13px;
  font-family: inherit;
  outline: none;
  transition:
    border-color 0.15s ease,
    box-shadow 0.15s ease;
}

.searchable-select__input:focus,
/* 先声明低优先级状态，再声明 .is-open 复合选择器：
   stylelint 的 no-descending-specificity 要求特指度递增，
   否则靠后者会覆盖靠前者造成隐式失效。 */
.searchable-select__input:disabled {
  background-color: var(--dps-surface-2);
  color: var(--dps-muted);
  cursor: not-allowed;
  opacity: 0.75;
}

.searchable-select__field.is-open .searchable-select__input {
  border-color: var(--dps-primary);
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--dps-primary) 25%, transparent);
}

.searchable-select__caret {
  position: absolute;
  right: 10px;
  color: var(--dps-muted);
  font-size: 11px;
  pointer-events: none;
}

/* 候选浮层：绝对定位脱离文档流，不撑高父级表单行 */
.searchable-select__list {
  position: absolute;
  z-index: 30;
  top: calc(100% + 2px);
  left: 0;
  right: 0;
  max-height: 240px;
  margin: 0;
  padding: 4px;
  overflow-y: auto;
  list-style: none;
  background-color: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  box-shadow: 0 6px 18px rgb(0 0 0 / 18%);
}

.searchable-select__option {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding: 6px 8px;
  border-radius: 3px;
  cursor: pointer;
  font-size: 13px;
  line-height: 1.25;
}

.searchable-select__option.is-active {
  background-color: color-mix(in srgb, var(--dps-primary) 16%, transparent);
}

.searchable-select__option.is-selected .searchable-select__label {
  font-weight: 600;
}

.searchable-select__hint {
  color: var(--dps-muted);
  font-size: 11px;
}

.searchable-select__empty {
  padding: 8px;
  color: var(--dps-muted);
  font-size: 12px;
  text-align: center;
}
</style>
