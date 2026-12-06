<script setup lang="ts" generic="T extends object">
defineProps<{
  columns: { key: Extract<keyof T, string>; label: string }[]
  rows: T[]
  rowKey: Extract<keyof T, string>
  label?: string
  wrapCells?: boolean
}>()
</script>

<template>
  <div class="data-table-region" role="region" :aria-label="label ?? '数据表'" tabindex="0">
    <table class="data-table" :class="{ 'wrap-cells': wrapCells }">
      <thead>
        <tr>
          <th v-for="column in columns" :key="column.key">
            {{ column.label }}
          </th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="row in rows" :key="String(row[rowKey])">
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
</style>
