<script setup lang="ts">
import { computed } from 'vue'
import {
  calculatePageEnd,
  calculatePageStart,
  calculateTotalPages,
  generatePageItems,
} from '@/utils/pagination'

/**
 * 工业级统一分页组件 (IndustrialPagination)
 * 遵循 DPS HMI 视觉语言与《DESIGN.md》盒模型铁律：
 * 1. 根节点无外部 margin / flex-basis，min-width: 0 杜绝布局溢出与变形；
 * 2. 严格对齐三级工控高度标尺（touch: 42-46px, compact: 36px, dense: 28-30px）；
 * 3. 统计数字一律使用等宽字体 var(--dps-font-mono)；
 * 4. 操作员界面纯正简体中文，技术无感知，按钮包含确切的 disabled-reason 阻断说明。
 */

export interface PaginationProps {
  /** 当前页码（从 1 开始计），支持 v-model:page */
  page: number
  /** 每页显示记录数，支持 v-model:pageSize */
  pageSize?: number
  /** 总记录数 */
  total: number
  /** 可选的每页条数选项列表，传空数组则不展示条数切换 */
  pageSizeOptions?: number[]
  /** 标尺阶梯尺寸：
   * - touch: 触控级 (42px~46px)，适合现场手指点按
   * - compact: 紧凑级 (36px)，适合桌面主卡片与表格 (默认)
   * - dense: 致密级 (28px~30px)，适合高度受限面板或右侧检视抽屉
   */
  size?: 'touch' | 'compact' | 'dense'
  /** 布局形态：
   * - standard: 标准版（区间信息 + 智能折叠页码 + 上下页，默认）
   * - simple: 极简版（区间或页码标签 + 上下页，专用于窄抽屉和审计日志）
   * - full: 完整版（区间信息 + 每页条数选择器 + 智能页码 + 上下页）
   */
  layout?: 'standard' | 'simple' | 'full'
  /** 计量单位标签（默认 '条'，如可定制为 '台'、'批'、'例'） */
  unitLabel?: string
  /** 是否处于加载中（忙碌状态物理屏蔽翻页交互） */
  loading?: boolean
  /** 加载中的阻断提示文案 */
  loadingReason?: string | null
  /** 是否展示左侧数据量区间统计 */
  showTotal?: boolean
  /** 是否展示每页条数选择器（默认在 layout 为 full 或 standard 时为 true） */
  showPageSize?: boolean | null
  /** 上一页按钮文案（默认 '上一页'） */
  prevText?: string
  /** 下一页按钮文案（默认 '下一页'） */
  nextText?: string
}

const props = withDefaults(defineProps<PaginationProps>(), {
  pageSize: 20,
  pageSizeOptions: () => [10, 20, 50, 100],
  size: 'compact',
  layout: 'standard',
  unitLabel: '条',
  loading: false,
  loadingReason: null,
  showTotal: true,
  showPageSize: null,
  prevText: '上一页',
  nextText: '下一页',
})

const emit = defineEmits<{
  'update:page': [page: number]
  'update:pageSize': [pageSize: number]
  change: [params: { page: number; pageSize: number }]
}>()

const totalPages = computed(() => calculateTotalPages(props.total, props.pageSize))
const pageStart = computed(() => calculatePageStart(props.page, props.pageSize, props.total))
const pageEnd = computed(() => calculatePageEnd(props.page, props.pageSize, props.total))

const canPrev = computed(() => props.page > 1 && !props.loading)
const canNext = computed(() => props.page < totalPages.value && !props.loading)

const effectiveLoadingReason = computed(() => props.loadingReason || '数据读取中，翻页暂时锁定。')

const prevDisabledReason = computed(() => {
  if (props.loading) return effectiveLoadingReason.value
  if (props.page <= 1) return '已是第一页。'
  return null
})

const nextDisabledReason = computed(() => {
  if (props.loading) return effectiveLoadingReason.value
  if (props.page >= totalPages.value) return '已是最后一页。'
  return null
})

const isPageSizeVisible = computed(() => {
  if (props.showPageSize !== undefined && props.showPageSize !== null) {
    return Boolean(props.showPageSize)
  }
  return props.layout === 'full' || props.layout === 'standard'
})

const pageItems = computed(() => generatePageItems(props.page, totalPages.value, 7))

function handlePageChange(targetPage: number): void {
  const safePage = Math.max(1, Math.min(totalPages.value, targetPage))
  if (safePage !== props.page && !props.loading) {
    emit('update:page', safePage)
    emit('change', { page: safePage, pageSize: props.pageSize })
  }
}

function handlePageSizeChange(event: Event): void {
  const select = event.target as HTMLSelectElement
  const newSize = parseInt(select.value, 10)
  if (!Number.isNaN(newSize) && newSize !== props.pageSize) {
    emit('update:pageSize', newSize)
    // 条数变更后若当前页码超出新总页数，自动对齐至新尾页
    const newTotalPages = calculateTotalPages(props.total, newSize)
    const safePage = Math.min(props.page, newTotalPages)
    if (safePage !== props.page) {
      emit('update:page', safePage)
    }
    emit('change', { page: safePage, pageSize: newSize })
  }
}
</script>

<template>
  <nav
    class="industrial-pagination"
    :class="[`industrial-pagination--${size}`, `industrial-pagination--${layout}`, { 'is-loading': loading }]"
    role="navigation"
    aria-label="分页导航"
  >
    <!-- 左侧或首段：记录区间统计 -->
    <div v-if="showTotal" class="pagination-info">
      <slot
        name="info"
        :page="page"
        :page-size="pageSize"
        :total="total"
        :total-pages="totalPages"
        :page-start="pageStart"
        :page-end="pageEnd"
      >
        <span
          >第 <span class="pagination-num">{{ pageStart }}</span
          >–<span class="pagination-num">{{ pageEnd }}</span> {{ unitLabel }} / 共
          <span class="pagination-num">{{ total }}</span> {{ unitLabel }}</span
        >
      </slot>
    </div>

    <div class="pagination-actions">
      <!-- 完整模式下展示每页条数下拉选择器 -->
      <div v-if="isPageSizeVisible && pageSizeOptions.length > 0" class="pagination-sizes">
        <label class="pagination-sizes__label">每页</label>
        <select
          class="pagination-sizes__select dps-select"
          :value="pageSize"
          :disabled="loading"
          aria-label="每页显示条数"
          @change="handlePageSizeChange"
        >
          <option v-for="opt in pageSizeOptions" :key="opt" :value="opt">{{ opt }} {{ unitLabel }}/页</option>
        </select>
      </div>

      <!-- 翻页控制按钮组 -->
      <div class="pagination-controls">
        <button
          type="button"
          class="pagination-btn pagination-btn--prev"
          :disabled="!canPrev"
          :aria-disabled="!canPrev"
          :title="prevDisabledReason ?? undefined"
          :data-disabled-reason="prevDisabledReason ?? undefined"
          @click="handlePageChange(page - 1)"
        >
          {{ prevText }}
        </button>

        <!-- 标准模式与完整模式：展示带省略折叠的页码按钮序列 -->
        <template v-if="layout !== 'simple'">
          <template v-for="(item, idx) in pageItems" :key="idx">
            <span v-if="item === '...'" class="pagination-ellipsis" aria-hidden="true">…</span>
            <button
              v-else
              type="button"
              class="pagination-btn pagination-btn--number"
              :class="{ 'is-active': item === page }"
              :aria-current="item === page ? 'page' : undefined"
              :aria-label="`第 ${item} 页`"
              :disabled="loading"
              @click="handlePageChange(item)"
            >
              {{ item }}
            </button>
          </template>
        </template>

        <!-- 极简模式：居中展示当前页码指示 -->
        <template v-else>
          <span class="pagination-page-indicator">
            <span>第 </span>
            <span class="pagination-num">{{ page }}</span>
            <span> / </span>
            <span class="pagination-num">{{ totalPages }}</span>
            <span> 页</span>
          </span>
        </template>

        <button
          type="button"
          class="pagination-btn pagination-btn--next"
          :disabled="!canNext"
          :aria-disabled="!canNext"
          :title="nextDisabledReason ?? undefined"
          :data-disabled-reason="nextDisabledReason ?? undefined"
          @click="handlePageChange(page + 1)"
        >
          {{ nextText }}
        </button>
      </div>
    </div>
  </nav>
</template>

<style scoped>
/* 根容器：无外部排版污染，自适应填充父容器 */
.industrial-pagination {
  --pagination-control-height: var(--dps-input-height, 36px);
  --pagination-btn-padding: 0 10px;
  --pagination-btn-font-size: 12px;
  --pagination-text-font-size: 12px;
  --pagination-gap: 8px 12px;

  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: var(--pagination-gap);
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
  font-family: var(--dps-font-body);
  color: var(--dps-text);
}

/* ================= 标尺阶梯契约 (CSS 变量自适应) ================= */
.industrial-pagination--touch {
  --pagination-control-height: var(--dps-touch, 46px);
  --pagination-btn-padding: 0 14px;
  --pagination-btn-font-size: 13px;
  --pagination-text-font-size: 13px;
  --pagination-gap: 12px 16px;
}

.industrial-pagination--compact {
  --pagination-control-height: var(--dps-input-height, 36px);
  --pagination-btn-padding: 0 10px;
  --pagination-btn-font-size: 12px;
  --pagination-text-font-size: 12px;
  --pagination-gap: 8px 12px;
}

.industrial-pagination--dense {
  --pagination-control-height: var(--dps-control-height-dense, 28px);
  --pagination-btn-padding: 0 8px;
  --pagination-btn-font-size: 11px;
  --pagination-text-font-size: 11px;
  --pagination-gap: 6px 8px;
}

/* 区间信息：等宽数字展示，清晰防撑裂 */
.pagination-info {
  display: inline-flex;
  align-items: center;
  min-width: 0;
  font-size: var(--pagination-text-font-size);
  color: var(--dps-muted);
  white-space: nowrap;
  user-select: none;
}

.pagination-num {
  font-family: var(--dps-font-mono);
  font-weight: 650;
  color: var(--dps-text);
  margin: 0 2px;
}

/* 操作区域：条数选择与控制器容器 */
.pagination-actions {
  display: inline-flex;
  align-items: center;
  gap: 12px;
  min-width: 0;
  margin-left: auto;
}

.pagination-sizes {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: var(--pagination-text-font-size);
  color: var(--dps-muted);
  white-space: nowrap;
}

.pagination-sizes__label {
  user-select: none;
}

.pagination-sizes__select {
  height: var(--pagination-control-height);
  padding: 0 8px;
  font-size: var(--pagination-text-font-size);
  font-family: var(--dps-font-body);
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  color: var(--dps-text);
  cursor: pointer;
  outline: none;
  transition: border-color 120ms ease;
}

.pagination-sizes__select:focus {
  border-color: var(--dps-primary);
}

.pagination-sizes__select:hover:not(:disabled) {
  border-color: var(--dps-border-strong);
}

/* 按钮组 */
.pagination-controls {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  user-select: none;
}

.pagination-page-indicator {
  padding: 0 6px;
  font-size: var(--pagination-text-font-size);
  color: var(--dps-muted);
  white-space: nowrap;
}

/* 工业按钮通用基类 */
.pagination-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  height: var(--pagination-control-height);
  min-height: var(--pagination-control-height);
  padding: var(--pagination-btn-padding);
  font-size: var(--pagination-btn-font-size);
  font-weight: 650;
  color: var(--dps-text);
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: var(--dps-radius, 4px);
  cursor: pointer;
  white-space: nowrap;
  box-sizing: border-box;
  transition:
    background 120ms ease,
    border-color 120ms ease,
    color 120ms ease;
}

.pagination-btn--number {
  min-width: var(--pagination-control-height);
  padding: 0 4px;
  font-family: var(--dps-font-mono);
  font-weight: 600;
}

.pagination-btn:disabled {
  opacity: 0.48;
  cursor: not-allowed;
  border-color: var(--dps-border);
}

.pagination-btn:hover:not(:disabled) {
  border-color: var(--dps-primary);
  background: color-mix(in srgb, var(--dps-primary) 8%, var(--dps-surface));
}

.pagination-btn:active:not(:disabled) {
  transform: translateY(1px);
}

.pagination-btn.is-active {
  background: var(--dps-primary);
  border-color: var(--dps-primary-strong, var(--dps-primary));
  color: #fff;
  cursor: default;
}

.pagination-ellipsis {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 20px;
  color: var(--dps-muted);
  font-family: var(--dps-font-mono);
  font-size: 13px;
}
</style>
