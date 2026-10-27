import { describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import {
  calculatePageEnd,
  calculatePageStart,
  calculateTotalPages,
  generatePageItems,
  usePagination,
} from '@/utils/pagination'

describe('IndustrialPagination 组件', () => {
  it('正确渲染标准模式下的区间统计与禁用理由', () => {
    const wrapper = mount(IndustrialPagination, {
      props: {
        page: 1,
        pageSize: 50,
        total: 120,
      },
    })

    // 区间统计
    expect(wrapper.text()).toContain('第 1–50 条 / 共 120 条')

    // 上一页在第一页时禁用，并具有工业阻断理由
    const prevBtn = wrapper.find('button.pagination-btn--prev')
    expect(prevBtn.attributes('disabled')).toBeDefined()
    expect(prevBtn.attributes('data-disabled-reason')).toBe('已是第一页。')

    // 下一页在未到尾页时可用
    const nextBtn = wrapper.find('button.pagination-btn--next')
    expect(nextBtn.attributes('disabled')).toBeUndefined()
  })

  it('在最后一页时，下一页按钮被禁用并附带明确理由', () => {
    const wrapper = mount(IndustrialPagination, {
      props: {
        page: 3,
        pageSize: 50,
        total: 120,
      },
    })

    expect(wrapper.text()).toContain('第 101–120 条 / 共 120 条')

    const nextBtn = wrapper.find('button.pagination-btn--next')
    expect(nextBtn.attributes('disabled')).toBeDefined()
    expect(nextBtn.attributes('data-disabled-reason')).toBe('已是最后一页。')

    const prevBtn = wrapper.find('button.pagination-btn--prev')
    expect(prevBtn.attributes('disabled')).toBeUndefined()
  })

  it('空数据态（total=0）时优雅展示且禁用所有翻页', () => {
    const wrapper = mount(IndustrialPagination, {
      props: {
        page: 1,
        pageSize: 50,
        total: 0,
      },
    })

    expect(wrapper.text()).toContain('第 0–0 条 / 共 0 条')
    const prevBtn = wrapper.find('button.pagination-btn--prev')
    const nextBtn = wrapper.find('button.pagination-btn--next')
    expect(prevBtn.attributes('disabled')).toBeDefined()
    expect(nextBtn.attributes('disabled')).toBeDefined()
  })

  it('自定义计量单位 unitLabel（如 台/批）', () => {
    const wrapper = mount(IndustrialPagination, {
      props: {
        page: 1,
        pageSize: 20,
        total: 45,
        unitLabel: '台',
      },
    })

    expect(wrapper.text()).toContain('第 1–20 台 / 共 45 台')
  })

  it('智能折叠页码并在点击时派发事件', async () => {
    const wrapper = mount(IndustrialPagination, {
      props: {
        page: 5,
        pageSize: 10,
        total: 100, // 10 页
      },
    })

    // 居中模式：1 ... 4 5 6 ... 10
    const ellipsis = wrapper.findAll('.pagination-ellipsis')
    expect(ellipsis.length).toBe(2)

    const numberBtns = wrapper.findAll('button.pagination-btn--number')
    const pageNumbers = numberBtns.map((b) => b.text())
    expect(pageNumbers).toEqual(['1', '4', '5', '6', '10'])

    // 当前页拥有高亮激活态与 aria-current
    const activeBtn = wrapper.find('button.pagination-btn--number.is-active')
    expect(activeBtn.text()).toBe('5')
    expect(activeBtn.attributes('aria-current')).toBe('page')

    // 点击页码 6
    const btn6 = numberBtns.find((b) => b.text() === '6')
    expect(btn6).toBeDefined()
    await btn6?.trigger('click')

    expect(wrapper.emitted('update:page')?.[0]).toEqual([6])
    expect(wrapper.emitted('change')?.[0]).toEqual([{ page: 6, pageSize: 10 }])
  })

  it('点击上一页与下一页按钮派发正确页码', async () => {
    const wrapper = mount(IndustrialPagination, {
      props: {
        page: 2,
        pageSize: 10,
        total: 50,
      },
    })

    const prevBtn = wrapper.find('button.pagination-btn--prev')
    await prevBtn.trigger('click')
    expect(wrapper.emitted('update:page')?.[0]).toEqual([1])

    const nextBtn = wrapper.find('button.pagination-btn--next')
    await nextBtn.trigger('click')
    expect(wrapper.emitted('update:page')?.[1]).toEqual([3])
  })

  it('极简模式 layout="simple" 渲染紧凑页码指示，不生成复杂按钮群', () => {
    const wrapper = mount(IndustrialPagination, {
      props: {
        page: 2,
        pageSize: 20,
        total: 100,
        layout: 'simple',
      },
    })

    expect(wrapper.find('.pagination-page-indicator').exists()).toBe(true)
    expect(wrapper.text()).toContain('第 2 / 5 页')
    expect(wrapper.findAll('.pagination-btn--number').length).toBe(0)
  })

  it('完整模式 layout="full" 支持每页条数切换', async () => {
    const wrapper = mount(IndustrialPagination, {
      props: {
        page: 2,
        pageSize: 20,
        total: 100,
        layout: 'full',
        pageSizeOptions: [10, 20, 50],
      },
    })

    const select = wrapper.find('select.pagination-sizes__select')
    expect(select.exists()).toBe(true)

    await select.setValue('50')
    expect(wrapper.emitted('update:pageSize')?.[0]).toEqual([50])
    expect(wrapper.emitted('change')?.[0]).toEqual([{ page: 2, pageSize: 50 }])
  })

  it('加载中状态 loading=true 物理屏蔽操作并暴露加载阻断理由', async () => {
    const wrapper = mount(IndustrialPagination, {
      props: {
        page: 2,
        pageSize: 20,
        total: 100,
        loading: true,
        loadingReason: '正在拉取审计事实...',
      },
    })

    const prevBtn = wrapper.find('button.pagination-btn--prev')
    const nextBtn = wrapper.find('button.pagination-btn--next')
    expect(prevBtn.attributes('disabled')).toBeDefined()
    expect(prevBtn.attributes('data-disabled-reason')).toBe('正在拉取审计事实...')
    expect(nextBtn.attributes('disabled')).toBeDefined()
    expect(nextBtn.attributes('data-disabled-reason')).toBe('正在拉取审计事实...')

    await prevBtn.trigger('click')
    expect(wrapper.emitted('update:page')).toBeUndefined()
  })

  it('精准应用三级工控高度阶梯类名', () => {
    const touchWrapper = mount(IndustrialPagination, { props: { page: 1, total: 10, size: 'touch' } })
    expect(touchWrapper.classes()).toContain('industrial-pagination--touch')

    const compactWrapper = mount(IndustrialPagination, { props: { page: 1, total: 10, size: 'compact' } })
    expect(compactWrapper.classes()).toContain('industrial-pagination--compact')

    const denseWrapper = mount(IndustrialPagination, { props: { page: 1, total: 10, size: 'dense' } })
    expect(denseWrapper.classes()).toContain('industrial-pagination--dense')
  })
})

describe('pagination 工具函数与 usePagination Composable', () => {
  it('calculateTotalPages 边界测试', () => {
    expect(calculateTotalPages(0, 50)).toBe(1)
    expect(calculateTotalPages(50, 50)).toBe(1)
    expect(calculateTotalPages(51, 50)).toBe(2)
    expect(calculateTotalPages(100, 20)).toBe(5)
    expect(calculateTotalPages(-5, 50)).toBe(1)
  })

  it('calculatePageStart 与 calculatePageEnd 边界测试', () => {
    expect(calculatePageStart(1, 20, 0)).toBe(0)
    expect(calculatePageEnd(1, 20, 0)).toBe(0)

    expect(calculatePageStart(1, 20, 55)).toBe(1)
    expect(calculatePageEnd(1, 20, 55)).toBe(20)

    expect(calculatePageStart(3, 20, 55)).toBe(41)
    expect(calculatePageEnd(3, 20, 55)).toBe(55)
  })

  it('generatePageItems 各分支测试', () => {
    // 总页数少于等于 7
    expect(generatePageItems(1, 5)).toEqual([1, 2, 3, 4, 5])
    // 靠近头部
    expect(generatePageItems(2, 10)).toEqual([1, 2, 3, 4, 5, '...', 10])
    // 靠近尾部
    expect(generatePageItems(8, 10)).toEqual([1, '...', 6, 7, 8, 9, 10])
    // 居中
    expect(generatePageItems(5, 10)).toEqual([1, '...', 4, 5, 6, '...', 10])
  })

  it('usePagination 组合式状态流动', () => {
    const pager = usePagination({ initialPage: 1, initialPageSize: 20 })
    pager.setTotal(55)

    expect(pager.totalPages.value).toBe(3)
    expect(pager.pageStart.value).toBe(1)
    expect(pager.pageEnd.value).toBe(20)
    expect(pager.hasPrev.value).toBe(false)
    expect(pager.hasNext.value).toBe(true)

    pager.nextPage()
    expect(pager.page.value).toBe(2)
    expect(pager.pageStart.value).toBe(21)
    expect(pager.pageEnd.value).toBe(40)

    pager.nextPage()
    expect(pager.page.value).toBe(3)
    expect(pager.pageStart.value).toBe(41)
    expect(pager.pageEnd.value).toBe(55)
    expect(pager.hasNext.value).toBe(false)

    // 条数变更自适应
    pager.changePageSize(100)
    expect(pager.pageSize.value).toBe(100)
    expect(pager.totalPages.value).toBe(1)
    expect(pager.page.value).toBe(1)
  })
})
