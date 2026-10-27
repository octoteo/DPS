import { computed, ref, type Ref } from 'vue'

/**
 * 分页计算核心辅助工具与组合式 API
 * 遵循 DPS 工业交互规范：
 * 1. 最小页码恒定为 1，空列表时总页数保底为 1（避免除以 0 或展示 0 页）；
 * 2. 真实区间计算精确反映当前视口物理记录范围；
 * 3. 页码折叠算法满足高密度触摸屏与桌面宽屏自适应。
 */

/**
 * 计算总页数
 * @param total 总记录数
 * @param pageSize 每页条数
 * @returns 向上取整后的总页数，无数据时保底为 1
 */
export function calculateTotalPages(total: number, pageSize: number): number {
  const safePageSize = Math.max(1, pageSize)
  if (total <= 0) return 1
  return Math.max(1, Math.ceil(total / safePageSize))
}

/**
 * 计算当前页起始记录序号（从 1 开始计）
 * @param page 当前页码
 * @param pageSize 每页条数
 * @param total 总记录数
 * @returns 起始序号，若总数为 0 则返回 0
 */
export function calculatePageStart(page: number, pageSize: number, total: number): number {
  if (total <= 0) return 0
  const safePage = Math.max(1, page)
  return (safePage - 1) * pageSize + 1
}

/**
 * 计算当前页结束记录序号
 * @param page 当前页码
 * @param pageSize 每页条数
 * @param total 总记录数
 * @returns 结束序号，若总数为 0 则返回 0
 */
export function calculatePageEnd(page: number, pageSize: number, total: number): number {
  if (total <= 0) return 0
  const safePage = Math.max(1, page)
  return Math.min(total, safePage * pageSize)
}

/**
 * 生成带省略号的紧凑页码序列
 * 算法保证：
 * 1. 始终展示第 1 页和最后一页；
 * 2. 当前页附近保持连续，远离当前页的区间折叠为 '...'；
 * 3. 当总页数小于等于 maxVisible 时全量平铺，不出现多余折叠。
 *
 * @param currentPage 当前页码
 * @param totalPages 总页数
 * @param maxVisible 最大可见完整页码数（默认 7）
 */
export function generatePageItems(
  currentPage: number,
  totalPages: number,
  maxVisible = 7,
): Array<number | '...'> {
  if (totalPages <= 1) return [1]
  if (totalPages <= maxVisible) {
    return Array.from({ length: totalPages }, (_, i) => i + 1)
  }

  const items: Array<number | '...'> = []
  const current = Math.min(Math.max(1, currentPage), totalPages)

  // 靠前区间：当前页靠近头部
  if (current <= 4) {
    for (let i = 1; i <= 5; i++) {
      items.push(i)
    }
    items.push('...')
    items.push(totalPages)
    return items
  }

  // 靠后区间：当前页靠近尾部
  if (current >= totalPages - 3) {
    items.push(1)
    items.push('...')
    for (let i = totalPages - 4; i <= totalPages; i++) {
      items.push(i)
    }
    return items
  }

  // 居中区间：两侧均有折叠
  items.push(1)
  items.push('...')
  items.push(current - 1)
  items.push(current)
  items.push(current + 1)
  items.push('...')
  items.push(totalPages)
  return items
}

export interface UsePaginationOptions {
  /** 初始页码，默认 1 */
  initialPage?: number
  /** 初始每页条数，默认 50 */
  initialPageSize?: number
  /** 页码或条数变化时的异步或同步回调 */
  onChange?: (params: { page: number; pageSize: number }) => void | Promise<void>
}

export interface UsePaginationReturn {
  page: Ref<number>
  pageSize: Ref<number>
  total: Ref<number>
  totalPages: Ref<number>
  pageStart: Ref<number>
  pageEnd: Ref<number>
  hasPrev: Ref<boolean>
  hasNext: Ref<boolean>
  setTotal: (newTotal: number) => void
  goToPage: (targetPage: number) => void
  prevPage: () => void
  nextPage: () => void
  changePageSize: (newSize: number) => void
}

/**
 * 工业分页状态管理 Composable
 */
export function usePagination(options: UsePaginationOptions = {}): UsePaginationReturn {
  const page = ref(Math.max(1, options.initialPage ?? 1))
  const pageSize = ref(Math.max(1, options.initialPageSize ?? 50))
  const total = ref(0)

  const totalPages = computed(() => calculateTotalPages(total.value, pageSize.value))
  const pageStart = computed(() => calculatePageStart(page.value, pageSize.value, total.value))
  const pageEnd = computed(() => calculatePageEnd(page.value, pageSize.value, total.value))
  const hasPrev = computed(() => page.value > 1)
  const hasNext = computed(() => page.value < totalPages.value)

  function setTotal(newTotal: number): void {
    total.value = Math.max(0, newTotal)
    // 若重设总数后当前页超出最大页，自动修正到合法最后一页
    if (page.value > totalPages.value) {
      page.value = totalPages.value
    }
  }

  function goToPage(targetPage: number): void {
    const safeTarget = Math.max(1, Math.min(totalPages.value, targetPage))
    if (safeTarget !== page.value) {
      page.value = safeTarget
      void options.onChange?.({ page: page.value, pageSize: pageSize.value })
    }
  }

  function prevPage(): void {
    if (hasPrev.value) {
      goToPage(page.value - 1)
    }
  }

  function nextPage(): void {
    if (hasNext.value) {
      goToPage(page.value + 1)
    }
  }

  function changePageSize(newSize: number): void {
    const safeSize = Math.max(1, newSize)
    if (safeSize !== pageSize.value) {
      pageSize.value = safeSize
      // 条数改变后重新计算页码，保持第一条记录大致可见，避免页码越界
      const newTotalPages = calculateTotalPages(total.value, safeSize)
      if (page.value > newTotalPages) {
        page.value = newTotalPages
      }
      void options.onChange?.({ page: page.value, pageSize: pageSize.value })
    }
  }

  return {
    page,
    pageSize,
    total,
    totalPages,
    pageStart,
    pageEnd,
    hasPrev,
    hasNext,
    setTotal,
    goToPage,
    prevPage,
    nextPage,
    changePageSize,
  }
}
