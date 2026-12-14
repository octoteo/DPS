import { describe, expect, it } from 'vitest'
import { ref } from 'vue'
import { useRowSelection } from '@/composables/use-row-selection'

interface Row {
  id: string
}

/**
 * 台账多选逻辑测试。
 *
 * 重点覆盖边界（Why）：翻页后旧页选中项要保留，但「全选」复选框只能反映当前页，
 * 否则会出现「当前页全未勾选却显示全选」的错觉；跨页批量操作时不能丢掉别页的选择。
 */
describe('useRowSelection', () => {
  function setup(initial: Row[]) {
    const rows = ref<Row[]>(initial)
    const selection = useRowSelection(
      () => rows.value,
      (row) => row.id,
    )
    return { rows, selection }
  }

  it('单选后正确记录并可从行反查', () => {
    const { selection } = setup([{ id: 'a' }, { id: 'b' }])

    selection.toggle('a')

    expect(selection.isSelected('a')).toBe(true)
    expect(selection.isSelected('b')).toBe(false)
    expect(selection.selectedRows().map((r) => r.id)).toEqual(['a'])
  })

  it('再次点击取消选中', () => {
    const { selection } = setup([{ id: 'a' }])

    selection.toggle('a')
    selection.toggle('a')

    expect(selection.isSelected('a')).toBe(false)
    expect(selection.selectedIds.value).toEqual([])
  })

  it('全选当前页并再次点击只清除当前页', () => {
    const { rows, selection } = setup([{ id: 'a' }, { id: 'b' }])

    selection.toggleAll()
    expect(selection.allSelected.value).toBe(true)

    // 切到另一页并选中其中一项
    rows.value = [{ id: 'c' }]
    selection.toggle('c')
    expect(selection.isSelected('c')).toBe(true)

    // 回第一页取消全选：不应影响第二页的 c
    rows.value = [{ id: 'a' }, { id: 'b' }]
    selection.toggleAll()

    expect(selection.isSelected('a')).toBe(false)
    expect(selection.isSelected('b')).toBe(false)
    expect(selection.isSelected('c')).toBe(true)
  })

  it('部分选中时 allSelected 为 false 且 someSelected 为 true', () => {
    const { selection } = setup([{ id: 'a' }, { id: 'b' }])

    selection.toggle('a')

    expect(selection.allSelected.value).toBe(false)
    expect(selection.someSelected.value).toBe(true)
  })

  it('跨页时全选只反映当前页状态', () => {
    const { rows, selection } = setup([{ id: 'a' }])

    selection.toggleAll() // 选中 a
    rows.value = [{ id: 'b' }]

    // 当前页 b 未选中，即使 a 仍在选中集合中
    expect(selection.allSelected.value).toBe(false)
    expect(selection.selectedIds.value).toEqual(['a'])
  })

  it('已从列表消失的 id 不会出现在 selectedRows 中', () => {
    const { rows, selection } = setup([{ id: 'a' }, { id: 'b' }])

    selection.toggle('a')
    selection.toggle('b')
    rows.value = [{ id: 'a' }]

    expect(selection.selectedRows().map((r) => r.id)).toEqual(['a'])
  })

  it('clear 清空全部选择', () => {
    const { selection } = setup([{ id: 'a' }, { id: 'b' }])
    selection.toggleAll()

    selection.clear()

    expect(selection.selectedIds.value).toEqual([])
    expect(selection.allSelected.value).toBe(false)
  })
})
