import { computed, ref } from 'vue'

/**
 * 台账多选逻辑（行选择 / 全选 / 批量目标解析）。
 *
 * 存在理由（Why）：
 *   生产管理与未来的其他台账都需要「勾选多行后批量操作」。若每个页面各写一份，
 *   「全选范围」「取消勾选」这类边界行为极易不一致。抽成组合式函数后，
 *   行为集中在一处，可被单元测试直接覆盖。
 *
 * @param rows      当前页的全部行
 * @param idOf      从行中取出唯一标识
 */
export function useRowSelection<T>(rows: () => T[], idOf: (row: T) => string) {
  const selectedIds = ref<string[]>([])

  /** 当前页可见的 id 集合，用于计算「全选」状态。 */
  const pageIds = computed(() =>
    rows()
      .map((row) => idOf(row))
      .filter(Boolean),
  )

  /**
   * 已选 id 与当前页的交集。
   *
   * 为何要取交集：翻页后旧页的选中项仍需保留（用户可能跨页挑选），
   * 但「全选」复选框只能反映当前页的状态，否则会出现「当前页全未勾选却显示全选」。
   */
  const selectedOnPage = computed(() => selectedIds.value.filter((id) => pageIds.value.includes(id)))

  const allSelected = computed(
    () => pageIds.value.length > 0 && selectedOnPage.value.length === pageIds.value.length,
  )

  const someSelected = computed(
    () => selectedOnPage.value.length > 0 && selectedOnPage.value.length < pageIds.value.length,
  )

  function isSelected(id: string): boolean {
    return selectedIds.value.includes(id)
  }

  function toggle(id: string): void {
    const index = selectedIds.value.indexOf(id)
    if (index >= 0) {
      selectedIds.value.splice(index, 1)
    } else {
      selectedIds.value.push(id)
    }
  }

  function toggleAll(): void {
    if (allSelected.value) {
      // 只移除当前页的选中项，保留其他页的选择。
      selectedIds.value = selectedIds.value.filter((id) => !pageIds.value.includes(id))
    } else {
      const merged = new Set(selectedIds.value)
      for (const id of pageIds.value) merged.add(id)
      selectedIds.value = [...merged]
    }
  }

  function clear(): void {
    selectedIds.value = []
  }

  /** 把选中 id 解析为行对象；已从列表中消失的 id 自动忽略。 */
  function selectedRows(): T[] {
    return rows().filter((row) => selectedIds.value.includes(idOf(row)))
  }

  return {
    selectedIds,
    pageIds,
    allSelected,
    someSelected,
    isSelected,
    toggle,
    toggleAll,
    clear,
    selectedRows,
  }
}
