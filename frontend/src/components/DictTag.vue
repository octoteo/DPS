<script setup lang="ts">
import { computed, onMounted, watch } from 'vue'
import { useDictStore } from '@/stores/dict.store'

const props = withDefaults(
  defineProps<{
    /**
     * 字典类型唯一编码（如 'UnitOfMeasure', 'MaterialKind'）
     */
    typeCode: string
    /**
     * 当前字典项编码值（如 'piece', 'kg', 'FinishedGoods'）
     */
    value?: string | null
    /**
     * 无法匹配时的备用回显文本
     */
    fallback?: string
    /**
     * 是否在标签前展示小圆点图标
     */
    icon?: string
  }>(),
  {
    value: null,
    fallback: '',
    icon: '●',
  },
)

const dictStore = useDictStore()

// 当组件挂载或 typeCode 变化时，按需懒加载对应字典类型的快照
onMounted(() => {
  if (props.typeCode) {
    void dictStore.loadSnapshot(props.typeCode).catch(() => undefined)
  }
})

watch(
  () => props.typeCode,
  (nextTypeCode) => {
    if (nextTypeCode) {
      void dictStore.loadSnapshot(nextTypeCode).catch(() => undefined)
    }
  },
)

function hasValue(val: string | null | undefined): val is string {
  return typeof val === 'string' && val.trim().length > 0
}

const dictItem = computed(() => {
  if (!hasValue(props.value)) {
    return null
  }
  return dictStore.getItem(props.typeCode, props.value)
})

const isMatched = computed(() => dictItem.value !== null && dictItem.value !== undefined)

const STANDARD_FALLBACKS: Record<string, string> = {
  Active: '在役',
  NeedsMapping: '草稿',
  Inactive: '已停用',
  FinishedGoods: '成品物料',
  Packaging: '包装物料',
}

const displayLabel = computed(() => {
  if (!hasValue(props.value)) {
    return '-'
  }
  if (dictItem.value) {
    return dictItem.value.label
  }
  if (props.fallback) return props.fallback
  return STANDARD_FALLBACKS[props.value] ?? props.value
})

const tone = computed<'success' | 'warning' | 'danger' | 'info' | 'neutral'>(() => {
  if (!hasValue(props.value)) {
    return 'neutral'
  }
  const val = props.value.toLowerCase()
  if (['piece', 'set', 'finishedgoods', 'active', 'ok', 'published'].includes(val)) return 'success'
  if (['box', 'packaging', 'warning', 'needsmapping', 'draft'].includes(val)) return 'warning'
  if (['kg', 'g', 'info', 'primary'].includes(val)) return 'info'
  if (['inactive', 'archived'].includes(val)) return 'neutral'
  if (dictItem.value?.isCore) return 'danger'
  if (!dictItem.value) return 'warning'
  return 'neutral'
})
</script>

<template>
  <span
    class="dict-tag"
    :class="[`dict-tag--${tone}`, { 'dict-tag--unmatched': !isMatched && value }]"
    :title="!isMatched && value ? `未匹配字典项 [${typeCode}:${value}]` : undefined"
  >
    <span v-if="icon" aria-hidden="true" class="dict-tag__icon">{{ icon }}</span>
    <span class="dict-tag__label">{{ displayLabel }}</span>
  </span>
</template>

<style scoped>
.dict-tag {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  min-height: 24px;
  padding: 2px 8px;
  border: 1px solid currentcolor;
  border-radius: 999px;
  font-size: 11px;
  font-weight: 700;
  white-space: nowrap;
  line-height: 1.2;
}

.dict-tag__icon {
  font-size: 8px;
  line-height: 1;
}

.dict-tag--success {
  color: var(--dps-success);
  background: color-mix(in srgb, var(--dps-success) 10%, transparent);
}

.dict-tag--warning {
  color: var(--dps-warning);
  background: color-mix(in srgb, var(--dps-warning) 10%, transparent);
}

.dict-tag--danger {
  color: var(--dps-danger);
  background: color-mix(in srgb, var(--dps-danger) 9%, transparent);
}

.dict-tag--info {
  color: var(--dps-info);
  background: color-mix(in srgb, var(--dps-info) 9%, transparent);
}

.dict-tag--neutral {
  color: var(--dps-muted);
  background: var(--dps-surface-2);
}

.dict-tag--unmatched {
  border-style: dashed;
}
</style>
