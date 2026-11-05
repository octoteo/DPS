<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { ROBOT_POINTS_CATALOG, type RobotPointDefinition } from './robot-points-catalog'

interface Props {
  currentZone: 'A' | 'B'
  robotId: string
  disabled?: boolean
  pointsValues?: Record<string, unknown>
  lastSampledAt?: string
  loading?: boolean
}

const props = withDefaults(defineProps<Props>(), {
  disabled: false,
  pointsValues: () => ({}),
  lastSampledAt: '',
  loading: false,
})

const emit = defineEmits<{
  (e: 'writePoint', payload: { pointKey: string; value: unknown; pointName: string }): void
  (e: 'refresh'): void
}>()

// 检索过滤状态 (默认严格限制在当前设备 256 个合法绑定测点内)
const searchQuery = ref('')
const filterScope = ref<'DEVICE' | 'EXCLUSIVE' | 'COMMON' | 'ALL'>('DEVICE')
const filterCategory = ref<string>('ALL')
const filterAccess = ref<'ALL' | 'WRITABLE' | 'READONLY'>('ALL')

// 分页状态 (必须在 watch 前声明以支持 immediate 执行)
const currentPage = ref(1)
const pageSize = ref(20)

function selectFilterScope(scope: 'DEVICE' | 'EXCLUSIVE' | 'COMMON' | 'ALL'): void {
  filterScope.value = scope
  currentPage.value = 1
}

function selectFilterAccess(access: 'ALL' | 'WRITABLE' | 'READONLY'): void {
  filterAccess.value = access
  currentPage.value = 1
}

function isPointBound(point: RobotPointDefinition): boolean {
  return point.area === props.currentZone || point.area === 'Common'
}

// 监听工区切换：重置页码并确保过滤生效
watch(
  () => props.currentZone,
  () => {
    currentPage.value = 1
  },
  { immediate: true },
)

const CATEGORIES = [
  'ALL',
  '数字量I/O',
  '运动与限位参数',
  '任务交互',
  '报警停机',
  '空间位姿',
  '机械手状态',
  '看门狗心跳',
  '垛台矩阵状态',
  '模态确认',
  '常规控制',
] as const

// 动态点位统计计数器 (消除硬编码数字技术债务)
const totalPointsCount = computed(() => ROBOT_POINTS_CATALOG.length)
const commonPointsCount = computed(() => ROBOT_POINTS_CATALOG.filter((p) => p.area === 'Common').length)
const exclusivePointsCount = computed(
  () => ROBOT_POINTS_CATALOG.filter((p) => p.area === props.currentZone).length,
)
const devicePointsCount = computed(() => exclusivePointsCount.value + commonPointsCount.value)

// 过滤计算
const filteredPoints = computed(() => {
  const query = searchQuery.value.trim().toLowerCase()
  const targetZone = props.currentZone
  return ROBOT_POINTS_CATALOG.filter((p) => {
    // 工区与设备绑定范围过滤
    if (filterScope.value === 'DEVICE') {
      if (p.area !== targetZone && p.area !== 'Common') return false
    } else if (filterScope.value === 'EXCLUSIVE') {
      if (p.area !== targetZone) return false
    } else if (filterScope.value === 'COMMON') {
      if (p.area !== 'Common') return false
    }

    // 类别过滤
    if (filterCategory.value !== 'ALL' && p.category !== filterCategory.value) {
      return false
    }

    // 权限过滤
    if (filterAccess.value === 'WRITABLE' && p.access === 'ReadOnly') {
      return false
    }
    if (filterAccess.value === 'READONLY' && p.access !== 'ReadOnly') {
      return false
    }

    // 关键字搜索 (中文名, key, nodeId)
    if (query) {
      const matchName = p.displayName.toLowerCase().includes(query)
      const matchKey = p.key.toLowerCase().includes(query)
      const matchNodeId = p.nodeId.toLowerCase().includes(query)
      if (!matchName && !matchKey && !matchNodeId) {
        return false
      }
    }

    return true
  })
})

const totalPages = computed(() => Math.max(1, Math.ceil(filteredPoints.value.length / pageSize.value)))

const pagedPoints = computed(() => {
  const start = (currentPage.value - 1) * pageSize.value
  return filteredPoints.value.slice(start, start + pageSize.value)
})

function handlePageChange(page: number): void {
  if (page >= 1 && page <= totalPages.value) {
    currentPage.value = page
  }
}

// 快速格式化采样值
function formatPointValue(key: string, dataType: string): string {
  const val = props.pointsValues[key]
  if (val === undefined || val === null) return '-'
  if (dataType === 'Boolean') {
    return val === true || val === 'true' || val === 1 ? 'ON (真)' : 'OFF (假)'
  }
  if (typeof val === 'number') {
    return dataType === 'Double' || dataType === 'Single' ? val.toFixed(2) : String(val)
  }
  if (typeof val === 'string') {
    return val
  }
  if (Array.isArray(val)) {
    return `[${String(val.length)} 项]`
  }
  if (typeof val === 'number' || typeof val === 'boolean' || typeof val === 'bigint') return String(val)
  return JSON.stringify(val)
}

function getToneForCategory(cat: string): 'info' | 'success' | 'warning' | 'danger' | 'neutral' {
  switch (cat) {
    case '数字量I/O':
      return 'info'
    case '运动与限位参数':
      return 'info'
    case '任务交互':
      return 'info'
    case '报警停机':
      return 'danger'
    case '空间位姿':
      return 'info'
    case '看门狗心跳':
      return 'warning'
    default:
      return 'neutral'
  }
}

// 单点写入弹窗
interface WriteModalData {
  point: RobotPointDefinition
  currentVal: unknown
  inputVal: unknown
}

const writeModal = ref<WriteModalData | null>(null)

function openWriteModal(point: RobotPointDefinition): void {
  const cur = props.pointsValues[point.key]
  let initialInput: unknown = cur
  if (point.dataType === 'Boolean') {
    initialInput = cur === true
  } else if (point.dataType === 'String') {
    initialInput = typeof cur === 'string' ? cur : ''
  } else {
    initialInput = typeof cur === 'number' ? cur : 0
  }

  writeModal.value = {
    point,
    currentVal: cur,
    inputVal: initialInput,
  }
}

function closeWriteModal(): void {
  writeModal.value = null
}

function submitWriteModal(): void {
  if (!writeModal.value) return
  const { point, inputVal } = writeModal.value

  let parsedVal: unknown = inputVal
  if (point.dataType === 'Boolean') {
    parsedVal = Boolean(inputVal)
  } else if (point.dataType === 'Int16' || point.dataType === 'Int32') {
    parsedVal = Math.round(Number(inputVal))
  } else if (point.dataType === 'Single' || point.dataType === 'Double') {
    parsedVal = Number(inputVal)
  } else if (point.dataType === 'String') {
    parsedVal = typeof inputVal === 'string' ? inputVal : inputVal ? JSON.stringify(inputVal) : ''
  }

  emit('writePoint', {
    pointKey: point.key,
    value: parsedVal,
    pointName: point.displayName,
  })

  writeModal.value = null
}
</script>

<template>
  <div class="manual-points-explorer">
    <!-- 头部工具栏与全局统计 -->
    <div class="explorer-toolbar">
      <div class="toolbar-search-row">
        <!-- 搜索输入框 -->
        <div class="search-input-wrap">
          <input
            v-model="searchQuery"
            type="search"
            class="dps-input search-input"
            placeholder="搜索点位名称、Key (如 IO.A.Input)、OPC UA NodeId..."
            @input="currentPage = 1"
          />
        </div>

        <!-- 刷新按钮 -->
        <IndustrialButton
          type="button"
          variant="default"
          size="compact"
          class="refresh-btn"
          :disabled="loading"
          @click="emit('refresh')"
        >
          {{ loading ? '采集中...' : '刷新采样' }}
        </IndustrialButton>
      </div>

      <!-- 快速过滤胶囊栏 (36px/30px 阶梯) -->
      <div class="toolbar-filters-row">
        <!-- 工区过滤 -->
        <div class="filter-group">
          <span class="filter-label">范围:</span>
          <div class="seg-pill-box" role="radiogroup">
            <button
              type="button"
              class="seg-pill"
              :class="{ 'seg-pill--active': filterScope === 'DEVICE' }"
              title="当前机械手台账绑定的全部点位 (专属+公共)"
              @click="selectFilterScope('DEVICE')"
            >
              当前设备 ({{ devicePointsCount }})
            </button>
            <button
              type="button"
              class="seg-pill"
              :class="{ 'seg-pill--active': filterScope === 'EXCLUSIVE' }"
              :title="currentZone + '区专属绑定的点位'"
              @click="selectFilterScope('EXCLUSIVE')"
            >
              {{ currentZone }}区专属 ({{ exclusivePointsCount }})
            </button>
            <button
              type="button"
              class="seg-pill"
              :class="{ 'seg-pill--active': filterScope === 'COMMON' }"
              title="双机械手共享的公共测点"
              @click="selectFilterScope('COMMON')"
            >
              公共 ({{ commonPointsCount }})
            </button>
            <button
              type="button"
              class="seg-pill"
              :class="{ 'seg-pill--active': filterScope === 'ALL' }"
              title="查看全线 S7-1500 PLC 全部测点字典"
              @click="selectFilterScope('ALL')"
            >
              全线总览 ({{ totalPointsCount }})
            </button>
          </div>
        </div>

        <!-- 类别过滤 -->
        <div class="filter-group">
          <span class="filter-label">分类:</span>
          <select v-model="filterCategory" class="dps-select category-select" @change="currentPage = 1">
            <option v-for="cat in CATEGORIES" :key="cat" :value="cat">
              {{ cat === 'ALL' ? '全部类别' : cat }}
            </option>
          </select>
        </div>

        <!-- 权限过滤 -->
        <div class="filter-group">
          <span class="filter-label">权限:</span>
          <div class="seg-pill-box" role="radiogroup">
            <button
              type="button"
              class="seg-pill"
              :class="{ 'seg-pill--active': filterAccess === 'ALL' }"
              @click="selectFilterAccess('ALL')"
            >
              全部
            </button>
            <button
              type="button"
              class="seg-pill"
              :class="{ 'seg-pill--active': filterAccess === 'WRITABLE' }"
              @click="selectFilterAccess('WRITABLE')"
            >
              仅可写
            </button>
            <button
              type="button"
              class="seg-pill"
              :class="{ 'seg-pill--active': filterAccess === 'READONLY' }"
              @click="selectFilterAccess('READONLY')"
            >
              仅只读
            </button>
          </div>
        </div>

        <!-- 结果计数 -->
        <div class="results-stat-badge">
          <span
            >当前显示 <strong>{{ filteredPoints.length }}</strong> /
            {{ ROBOT_POINTS_CATALOG.length }} 个点位</span
          >
        </div>
      </div>
    </div>

    <!-- 494 节点数据表格 -->
    <div class="explorer-table-card">
      <div class="table-responsive">
        <table class="dps-data-table">
          <thead>
            <tr>
              <th style="width: 20%">点位中文名称</th>
              <th style="width: 25%">逻辑点位 Key / 物理 NodeId</th>
              <th style="width: 8%">工区</th>
              <th style="width: 12%">分类</th>
              <th style="width: 8%">类型</th>
              <th style="width: 7%">权限</th>
              <th style="width: 12%">当前采样物理值</th>
              <th style="width: 8%">操作</th>
            </tr>
          </thead>
          <tbody>
            <tr v-if="pagedPoints.length === 0">
              <td colspan="8" class="empty-cell">没有找到匹配的点位节点</td>
            </tr>
            <tr v-for="p in pagedPoints" :key="p.key">
              <!-- 中文名称 -->
              <td class="font-bold text-primary">
                {{ p.displayName }}
              </td>

              <!-- 逻辑 Key / NodeId -->
              <td class="code-col">
                <span class="key-text">{{ p.key }}</span>
                <span class="node-id-text" :title="p.nodeId">{{ p.nodeId }}</span>
              </td>

              <!-- 工区 -->
              <td>
                <span class="area-tag" :class="`area-tag--${p.area.toLowerCase()}`">
                  {{ p.area === 'Common' ? '公共' : `${p.area}区` }}
                </span>
              </td>

              <!-- 分类 -->
              <td>
                <StatusTag :tone="getToneForCategory(p.category)" :label="p.category" />
              </td>

              <!-- 数据类型 -->
              <td>
                <span class="mono-badge">{{ p.dataType }}</span>
              </td>

              <!-- 访问权限 -->
              <td>
                <span
                  class="access-chip"
                  :class="p.access === 'ReadOnly' ? 'access-chip--ro' : 'access-chip--rw'"
                >
                  {{ p.access === 'ReadOnly' ? '只读' : p.access === 'WriteOnly' ? '只写' : '读写' }}
                </span>
              </td>

              <!-- 当前实时采样值 -->
              <td class="value-col">
                <span
                  class="current-value-display mono-code"
                  :class="{
                    'val-on': p.dataType === 'Boolean' && props.pointsValues[p.key] === true,
                    'val-off': p.dataType === 'Boolean' && props.pointsValues[p.key] === false,
                  }"
                >
                  {{ formatPointValue(p.key, p.dataType) }}
                </span>
              </td>

              <!-- 操作栏 -->
              <td>
                <IndustrialButton
                  v-if="p.access !== 'ReadOnly'"
                  type="button"
                  variant="primary"
                  size="compact"
                  class="action-write-btn"
                  :disabled="disabled || !isPointBound(p)"
                  :title="!isPointBound(p) ? '非当前机械手绑定点位，禁止跨设备写入' : '写入测点值'"
                  @click="openWriteModal(p)"
                >
                  写入
                </IndustrialButton>
                <span v-else class="text-disabled">-</span>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- 分页栏 -->
      <div class="pagination-footer">
        <span class="pagination-info">
          第 {{ currentPage }} / {{ totalPages }} 页 (每页 {{ pageSize }} 条)
        </span>
        <div class="pagination-controls">
          <IndustrialButton
            type="button"
            variant="default"
            size="compact"
            :disabled="currentPage <= 1"
            @click="handlePageChange(currentPage - 1)"
          >
            上一页
          </IndustrialButton>
          <IndustrialButton
            type="button"
            variant="default"
            size="compact"
            :disabled="currentPage >= totalPages"
            @click="handlePageChange(currentPage + 1)"
          >
            下一页
          </IndustrialButton>
        </div>
      </div>
    </div>

    <!-- 单点写入安全模态弹窗 -->
    <div v-if="writeModal" class="modal-backdrop" @click.self="closeWriteModal">
      <div class="modal-content" role="dialog" aria-modal="true" :aria-label="writeModal.point.displayName">
        <h3 class="modal-title">受控单点写入 · {{ writeModal.point.displayName }}</h3>

        <div class="modal-warning-bar">
          ⚠️ 此操作直接向 PLC 下发单点覆盖指令，受控于 Single Writer 与现场安全回路。
        </div>

        <div class="modal-form">
          <div class="form-row">
            <span class="form-label">点位键 (Key):</span>
            <span class="form-static mono-code">{{ writeModal.point.key }}</span>
          </div>
          <div class="form-row">
            <span class="form-label">OPC UA 物理节点:</span>
            <span class="form-static mono-code">{{ writeModal.point.nodeId }}</span>
          </div>
          <div class="form-row">
            <span class="form-label">当前物理采样值:</span>
            <span class="form-static mono-code">
              {{ formatPointValue(writeModal.point.key, writeModal.point.dataType) }}
            </span>
          </div>

          <!-- 针对布尔类型提供 Switch -->
          <div v-if="writeModal.point.dataType === 'Boolean'" class="form-row">
            <label class="form-label">设定目标值:</label>
            <div class="bool-toggle-group">
              <button
                type="button"
                class="bool-btn bool-btn--true"
                :class="{ 'bool-btn--selected': writeModal.inputVal === true }"
                @click="writeModal.inputVal = true"
              >
                ON (置位 / 导通)
              </button>
              <button
                type="button"
                class="bool-btn bool-btn--false"
                :class="{ 'bool-btn--selected': writeModal.inputVal === false }"
                @click="writeModal.inputVal = false"
              >
                OFF (复位 / 断开)
              </button>
            </div>
          </div>

          <!-- 针对数值类型提供 Number Input -->
          <div
            v-else-if="['Int16', 'Int32', 'Single', 'Double'].includes(writeModal.point.dataType)"
            class="form-row"
          >
            <label class="form-label" for="point-num-input"
              >设定数值 ({{ writeModal.point.dataType }}):</label
            >
            <input
              id="point-num-input"
              v-model.number="writeModal.inputVal"
              type="number"
              :step="writeModal.point.dataType.includes('Int') ? '1' : '0.1'"
              class="dps-input"
              autofocus
            />
          </div>

          <!-- 针对字符串类型提供 Text Input -->
          <div v-else class="form-row">
            <label class="form-label" for="point-str-input">设定文本:</label>
            <input
              id="point-str-input"
              v-model="writeModal.inputVal"
              type="text"
              class="dps-input"
              autofocus
            />
          </div>
        </div>

        <div class="modal-actions">
          <IndustrialButton type="button" variant="default" size="compact" @click="closeWriteModal">
            取消
          </IndustrialButton>
          <IndustrialButton type="button" variant="primary" size="compact" @click="submitWriteModal">
            签署维护原因并写入
          </IndustrialButton>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.manual-points-explorer {
  display: flex;
  flex-direction: column;
  gap: var(--dps-space-md, 16px);
  width: 100%;
}

.explorer-toolbar {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 12px 16px;
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: var(--dps-radius-md, 6px);
}

.toolbar-search-row {
  display: flex;
  gap: 12px;
  align-items: center;
}

.search-input-wrap {
  flex: 1;
}

.search-input {
  width: 100%;
  height: var(--dps-input-height, 36px);
  padding: 0 12px;
  font-size: 13px;
  background: #fff;
  border: 1px solid var(--dps-border-strong, #cfc4b0);
  border-radius: 4px;
}

.search-input:focus {
  outline: none;
  border-color: var(--dps-primary, #b8860b);
  box-shadow: 0 0 0 2px rgb(184 134 11 / 20%);
}

.refresh-btn {
  height: var(--dps-input-height, 36px);
  white-space: nowrap;
}

.toolbar-filters-row {
  display: flex;
  flex-wrap: wrap;
  gap: 16px;
  align-items: center;
}

.filter-group {
  display: flex;
  align-items: center;
  gap: 8px;
}

.filter-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-text-secondary, #64748b);
  white-space: nowrap;
}

.seg-pill-box {
  display: inline-flex;
  background: var(--dps-surface-2, #f3efe6);
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: 4px;
  padding: 2px;
}

.seg-pill {
  border: none;
  background: transparent;
  padding: 4px 10px;
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-text-secondary, #64748b);
  border-radius: 3px;
  cursor: pointer;
  transition: all 0.15s ease;
}

.seg-pill:hover {
  color: var(--dps-text-primary, #1e293b);
}

.seg-pill--active {
  background: #fff;
  color: var(--dps-primary, #b8860b);
  box-shadow: 0 1px 3px rgb(0 0 0 / 10%);
}

.category-select {
  height: var(--dps-control-height-dense, 30px);
  padding: 0 8px;
  font-size: 12px;
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: 4px;
  background: #fff;
  color: var(--dps-text-primary, #1e293b);
}

.results-stat-badge {
  margin-left: auto;
  font-size: 12px;
  color: var(--dps-text-muted, #94a3b8);
}

.results-stat-badge strong {
  color: var(--dps-primary, #b8860b);
}

.explorer-table-card {
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: var(--dps-radius-md, 6px);
  overflow: hidden;
}

.table-responsive {
  width: 100%;
  overflow-x: auto;
}

.dps-data-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 13px;
}

.dps-data-table th {
  background: var(--dps-surface-3, #e9e3d5);
  color: var(--dps-text-secondary, #475569);
  font-weight: 600;
  text-align: left;
  padding: 8px 12px;
  border-bottom: 1px solid var(--dps-border, #dfd7c8);
  white-space: nowrap;
}

.dps-data-table td {
  padding: 8px 12px;
  border-bottom: 1px solid var(--dps-border-subtle, #ede8df);
  color: var(--dps-text-primary, #1e293b);
}

.dps-data-table tbody tr:hover {
  background: var(--dps-surface-hover, #faf8f5);
}

.empty-cell {
  text-align: center;
  padding: 32px !important;
  color: var(--dps-text-muted, #94a3b8);
  font-size: 14px;
}

.font-bold {
  font-weight: 700;
}

.text-primary {
  color: var(--dps-text-primary, #1e293b);
}

.text-disabled {
  color: var(--dps-text-muted, #94a3b8);
}

.code-col {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.key-text {
  font-family: var(--dps-font-mono, monospace);
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-text-primary, #1e293b);
}

.node-id-text {
  font-family: var(--dps-font-mono, monospace);
  font-size: 11px;
  color: var(--dps-text-muted, #94a3b8);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  max-width: 260px;
}

.area-tag {
  display: inline-block;
  font-size: 11px;
  font-weight: 700;
  padding: 2px 6px;
  border-radius: 4px;
}

.area-tag--a {
  background: #dbeafe;
  color: #1d4ed8;
}

.area-tag--b {
  background: #fef3c7;
  color: #b45309;
}

.area-tag--common {
  background: #f1f5f9;
  color: #475569;
}

.mono-badge {
  font-family: var(--dps-font-mono, monospace);
  font-size: 11px;
  color: var(--dps-text-secondary, #64748b);
  background: var(--dps-surface-2, #f3efe6);
  padding: 2px 6px;
  border-radius: 4px;
}

.access-chip {
  display: inline-block;
  font-size: 11px;
  font-weight: 600;
  padding: 2px 6px;
  border-radius: 4px;
}

.access-chip--ro {
  background: #f1f5f9;
  color: #64748b;
}

.access-chip--rw {
  background: #dcfce7;
  color: #15803d;
}

.mono-code {
  font-family: var(--dps-font-mono, monospace);
  font-size: 12px;
  font-weight: 600;
}

.current-value-display {
  display: inline-block;
  padding: 2px 8px;
  border-radius: 4px;
  background: var(--dps-surface-2, #f3efe6);
}

.val-on {
  background: #dcfce7;
  color: #15803d;
}

.val-off {
  background: #f1f5f9;
  color: #64748b;
}

.action-write-btn {
  height: var(--dps-control-height-dense, 28px);
  padding: 0 8px;
  font-size: 12px;
}

.pagination-footer {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 10px 16px;
  background: var(--dps-surface-2, #f3efe6);
  border-top: 1px solid var(--dps-border, #dfd7c8);
}

.pagination-info {
  font-size: 12px;
  color: var(--dps-text-secondary, #64748b);
}

.pagination-controls {
  display: flex;
  gap: 8px;
}

/* 弹窗样式 */
.modal-backdrop {
  position: fixed;
  inset: 0;
  background: rgb(0 0 0 / 45%);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
}

.modal-content {
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--dps-border-strong, #cfc4b0);
  border-radius: 8px;
  width: 480px;
  max-width: 90vw;
  padding: 20px;
  box-shadow: 0 10px 25px rgb(0 0 0 / 20%);
}

.modal-title {
  font-size: 16px;
  font-weight: 700;
  color: var(--dps-text-primary, #1e293b);
  margin-top: 0;
  margin-bottom: 12px;
}

.modal-warning-bar {
  background: #fef2f2;
  border: 1px solid #fecaca;
  color: #b91c1c;
  padding: 8px 12px;
  border-radius: 4px;
  font-size: 12px;
  margin-bottom: 16px;
}

.modal-form {
  display: flex;
  flex-direction: column;
  gap: 12px;
  margin-bottom: 20px;
}

.form-row {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.form-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-text-secondary, #64748b);
}

.form-static {
  font-size: 12px;
  padding: 6px 10px;
  background: var(--dps-surface-2, #f3efe6);
  border-radius: 4px;
  border: 1px solid var(--dps-border, #dfd7c8);
  word-break: break-all;
}

.bool-toggle-group {
  display: flex;
  gap: 10px;
}

.bool-btn {
  flex: 1;
  height: var(--dps-input-height, 36px);
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: 4px;
  background: #fff;
  font-size: 13px;
  font-weight: 600;
  cursor: pointer;
  transition: all 0.15s ease;
}

.bool-btn--true.bool-btn--selected {
  background: #16a34a;
  color: #fff;
  border-color: #15803d;
}

.bool-btn--false.bool-btn--selected {
  background: #dc2626;
  color: #fff;
  border-color: #b91c1c;
}

.dps-input {
  height: var(--dps-input-height, 36px);
  padding: 0 10px;
  font-family: var(--dps-font-mono, monospace);
  font-size: 14px;
  border: 1px solid var(--dps-border-strong, #cfc4b0);
  border-radius: 4px;
  background: #fff;
  color: var(--dps-text-primary, #1e293b);
}

.dps-input:focus {
  outline: none;
  border-color: var(--dps-primary, #b8860b);
  box-shadow: 0 0 0 2px rgb(184 134 11 / 20%);
}

.modal-actions {
  display: flex;
  justify-content: flex-end;
  gap: 10px;
}
</style>
