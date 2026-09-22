<script setup lang="ts">
import { computed, onMounted, watch } from 'vue'
import { useDictStore } from '@/stores/dict.store'
import type { DictDataResponse } from '@/contracts/production'

const props = withDefaults(
  defineProps<{
    /**
     * 绑定的字典项编码值
     */
    modelValue?: string | null
    /**
     * 字典类型唯一编码（如 'UnitOfMeasure', 'MaterialKind'）
     */
    typeCode: string
    /**
     * 占位提示文案
     */
    placeholder?: string
    /**
     * 是否禁用选择器
     */
    disabled?: boolean
    /**
     * 是否允许清空选择
     */
    clearable?: boolean
    /**
     * 是否强制在下拉列表中展示所有已停用项（默认仅当当前选中项已停用时单独保留）
     */
    includeDisabled?: boolean
  }>(),
  {
    modelValue: null,
    placeholder: '请选择',
    disabled: false,
    clearable: false,
    includeDisabled: false,
  },
)

const emit = defineEmits<{
  (e: 'update:modelValue' | 'change', value: string | null): void
}>()

const dictStore = useDictStore()

// 挂载或 typeCode 切换时自动按需加载快照
onMounted(() => {
  if (props.typeCode) {
    void dictStore.loadSnapshot(props.typeCode).catch(() => undefined)
  }
})

watch(
  () => props.typeCode,
  (nextCode) => {
    if (nextCode) {
      void dictStore.loadSnapshot(nextCode).catch(() => undefined)
    }
  },
)

const rawItems = computed<DictDataResponse[]>(() => {
  return dictStore.getItems(props.typeCode)
})

const isLoading = computed<boolean>(() => {
  return dictStore.loading[props.typeCode] ?? false
})

/**
 * 检查当前绑定的值是否存在于字典中
 */
const isValueInDict = computed<boolean>(() => {
  if (!props.modelValue) return true
  return rawItems.value.some((item) => item.value === props.modelValue)
})

/**
 * 是否属于未知编码（绑定的非空值不在字典定义中）
 */
const isUnknownValue = computed<boolean>(() => {
  return Boolean(props.modelValue && !isValueInDict.value)
})

/**
 * 下拉选项列表计算：
 * 1. 正常启用项完整列出；
 * 2. 若当前选中的值已被停用，必须强制包含在列表中并置灰，附带 (已停用) 标识；
 * 3. 其他停用项若 props.includeDisabled=true 也可列出并置灰。
 */
const options = computed(() => {
  const currentVal = props.modelValue
  return rawItems.value
    .filter((item) => {
      if (item.isEnabled) return true
      if (item.value === currentVal) return true
      return props.includeDisabled
    })
    .map((item) => ({
      value: item.value,
      label: item.isEnabled ? item.label : `${item.label} (已停用)`,
      disabled: !item.isEnabled && item.value !== currentVal,
      isCurrentlyDisabledSelected: !item.isEnabled && item.value === currentVal,
    }))
})

function handleChange(event: Event): void {
  const target = event.target as HTMLSelectElement
  const nextVal = target.value === '' ? null : target.value
  emit('update:modelValue', nextVal)
  emit('change', nextVal)
}
</script>

<template>
  <div class="dict-select-container" :class="{ 'dict-select-container--unknown': isUnknownValue }">
    <div class="dict-select-wrapper">
      <select
        class="dict-select"
        :value="modelValue ?? ''"
        :disabled="disabled || isLoading"
        :aria-label="typeCode"
        @change="handleChange"
      >
        <option v-if="clearable || !modelValue" value="">
          {{ isLoading ? '加载字典中…' : placeholder }}
        </option>
        <!-- 当绑定了不存在的未知编码时，作为独立项显式展示，绝不静默丢失 -->
        <option v-if="isUnknownValue" :value="modelValue" disabled>⚠️ [未知编码] {{ modelValue }}</option>
        <option
          v-for="opt in options"
          :key="opt.value"
          :value="opt.value"
          :disabled="opt.disabled"
          :class="{ 'dict-option--disabled-selected': opt.isCurrentlyDisabledSelected }"
        >
          {{ opt.label }}
        </option>
      </select>
      <span v-if="isLoading" class="dict-select__spinner" aria-hidden="true">↻</span>
    </div>
    <!-- 未知编码显著告警指示器 -->
    <div v-if="isUnknownValue" class="dict-select__alert" title="当前绑定的值在数据字典中不存在">
      <span class="dict-select__alert-icon">⚠️</span>
      <span class="dict-select__alert-text">未知编码: {{ modelValue }}</span>
    </div>
  </div>
</template>

<style scoped>
.dict-select-container {
  display: inline-flex;
  flex-direction: column;
  gap: 4px;
  width: 100%;
}

.dict-select-wrapper {
  position: relative;
  display: flex;
  align-items: center;
  width: 100%;
}

.dict-select {
  width: 100%;
  min-height: 36px;
  padding: 6px 28px 6px 10px;
  background-color: var(--dps-surface-1, #1e222b);
  border: 1px solid var(--dps-border, #374151);
  border-radius: 4px;
  color: var(--dps-text, #f3f4f6);
  font-size: 13px;
  font-family: inherit;
  outline: none;
  transition:
    border-color 0.15s ease,
    box-shadow 0.15s ease;
  appearance: none;
  background-image: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='12' height='12' viewBox='0 0 24 24' fill='none' stroke='%239ca3af' stroke-width='2' stroke-linecap='round' stroke-linejoin='round'%3E%3Cpolyline points='6 9 12 15 18 9'%3E%3C/polyline%3E%3C/svg%3E");
  background-repeat: no-repeat;
  background-position: right 10px center;
}

.dict-select:focus {
  border-color: var(--dps-primary, #3b82f6);
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--dps-primary, #3b82f6) 25%, transparent);
}

.dict-select:disabled {
  background-color: var(--dps-surface-2, #111827);
  color: var(--dps-muted, #6b7280);
  cursor: not-allowed;
  opacity: 0.75;
}

.dict-select__spinner {
  position: absolute;
  right: 28px;
  animation: dict-spin 1s linear infinite;
  color: var(--dps-muted, #9ca3af);
  font-size: 14px;
  pointer-events: none;
}

.dict-select__alert {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  font-size: 11px;
  color: var(--dps-warning, #f59e0b);
}

.dict-select__alert-icon {
  font-size: 10px;
}

.dict-select-container--unknown .dict-select {
  border-color: var(--dps-warning, #f59e0b);
}

.dict-option--disabled-selected {
  color: var(--dps-warning, #f59e0b);
  font-style: italic;
}

@keyframes dict-spin {
  from {
    transform: rotate(0deg);
  }

  to {
    transform: rotate(360deg);
  }
}
</style>
