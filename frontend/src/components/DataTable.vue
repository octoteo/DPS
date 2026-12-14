<script setup lang="ts" generic="T extends object">
defineProps<{
  columns: { key: Extract<keyof T, string>; label: string }[]
  rows: T[]
  rowKey: Extract<keyof T, string>
  label?: string
  wrapCells?: boolean
  /**
   * 是否显示首列复选框。
   * 仅生产管理启用；默认 false 保持其他台账的现有外观完全不变。
   */
  selectable?: boolean
  /** 已选行 id 集合（由父级 useRowSelection 提供） */
  selectedIds?: readonly string[]
  /** 当前页是否全部选中 */
  allSelected?: boolean
  /** 当前页是否部分选中（用于 indeterminate 视觉） */
  someSelected?: boolean
}>()

const emit = defineEmits<{
  (e: 'toggle-row', id: string): void
  (e: 'toggle-all'): void
}>()

function rowId(row: T, key: Extract<keyof T, string>): string {
  return String(row[key])
}
</script>

<template>
  <div class="data-table-region" role="region" :aria-label="label ?? '数据表'" tabindex="0">
    <table class="data-table" :class="{ 'wrap-cells': wrapCells }">
      <thead>
        <tr>
          <th v-if="selectable" class="select-cell">
            <input
              type="checkbox"
              :checked="allSelected === true"
              :indeterminate.prop="someSelected === true"
              aria-label="全选当前页"
              @change="emit('toggle-all')"
            />
          </th>
          <th v-for="column in columns" :key="column.key">
            {{ column.label }}
          </th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="row in rows" :key="rowId(row, rowKey)">
          <td v-if="selectable" class="select-cell">
            <input
              type="checkbox"
              :checked="selectedIds?.includes(rowId(row, rowKey)) ?? false"
              :aria-label="`选择 ${rowId(row, rowKey)}`"
              @change="emit('toggle-row', rowId(row, rowKey))"
            />
          </td>
          <td v-for="column in columns" :key="column.key">
            <slot :name="`cell-${column.key}`" :row="row">
              {{ row[column.key] }}
            </slot>
          </td>
        </tr>
      </tbody>
    </table>
  </div>
</template>

<style scoped>
.data-table-region {
  max-height: 58vh;
  overflow: auto;
}

thead {
  position: sticky;
  z-index: 2;
  top: 0;
}

.wrap-cells {
  table-layout: fixed;
  width: 100%;
  min-width: 0;
}

.wrap-cells td,
.wrap-cells th {
  white-space: normal;
  overflow-wrap: anywhere;
}

/* 复选框列固定窄宽，避免挤压业务列。 */
.select-cell {
  width: 36px;
  text-align: center;
}

.select-cell input {
  width: 16px;
  height: 16px;
  cursor: pointer;
}
</style>
