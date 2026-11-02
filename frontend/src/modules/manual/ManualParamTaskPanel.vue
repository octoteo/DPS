<script setup lang="ts">
import { computed, ref } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'

interface Props {
  currentZone: 'A' | 'B'
  robotId: string
  disabled?: boolean
  pointsValues?: Record<string, unknown>
}

const props = withDefaults(defineProps<Props>(), {
  disabled: false,
  pointsValues: () => ({}),
})

const emit = defineEmits<{
  (e: 'writePoint', payload: { pointKey: string; value: unknown; pointName: string }): void
}>()

// 1号机对应 1，2号机对应 2
const axisSuffix = computed(() => (props.currentZone === 'A' ? '1' : '2'))

interface AxisParamRow {
  axisName: string
  axisKeyPrefix: string
  fastSpeed: number | null
  slowSpeed: number | null
  manualSpeed: number | null
  acceleration: number | null
  deceleration: number | null
  positiveLimit: number | null
  negativeLimit: number | null
}

function getNumVal(key: string): number | null {
  const v = props.pointsValues[key]
  if (v === undefined || v === null || v === '') return null
  if (typeof v === 'number') return Number(v.toFixed(2))
  if (typeof v === 'string') {
    const parsed = Number.parseFloat(v)
    return isNaN(parsed) ? null : Number(parsed.toFixed(2))
  }
  return null
}

function formatNumVal(val: number | null, prefix = ''): string {
  if (val === null) return '-'
  return prefix ? `${prefix}${String(val)}` : String(val)
}

function getRawVal(key: string): unknown {
  return props.pointsValues[key] ?? '-'
}

const axisParams = computed<AxisParamRow[]>(() => {
  const s = axisSuffix.value
  const axes = ['X', 'Y', 'Z', 'R']
  return axes.map((axis) => {
    const prefix = `Param.${axis}${s}`
    return {
      axisName: `${axis} 轴`,
      axisKeyPrefix: prefix,
      fastSpeed: getNumVal(`${prefix}.FastSpeed`),
      slowSpeed: getNumVal(`${prefix}.SlowSpeed`),
      manualSpeed: getNumVal(`${prefix}.ManualSpeed`),
      acceleration: getNumVal(`${prefix}.Acceleration`),
      deceleration: getNumVal(`${prefix}.Deceleration`),
      positiveLimit: getNumVal(`${prefix}.SoftLimitPositive`),
      negativeLimit: getNumVal(`${prefix}.SoftLimitNegative`),
    }
  })
})

// 任务报文比较项
interface TaskCompareField {
  label: string
  pcKey: string
  plcKey: string
}

const taskFields = computed<TaskCompareField[]>(() => {
  const z = props.currentZone
  return [
    { label: '命令请求标志 (Request)', pcKey: `Task.${z}.Request`, plcKey: `Task.${z}.ReplyRequest` },
    { label: '命令任务号 (CommandId)', pcKey: `Task.${z}.CommandId`, plcKey: `Task.${z}.ReplyCommandId` },
    { label: '箱码标识 (BoxCode)', pcKey: `Task.${z}.BoxCode`, plcKey: `Task.${z}.EchoBoxCode` },
    { label: '托盘码 (PalletCode)', pcKey: `Task.${z}.PalletCode`, plcKey: `Task.${z}.EchoPalletCode` },
    { label: '取料位 X (mm)', pcKey: `Task.${z}.PickCoordX`, plcKey: `Task.${z}.EchoPickCoordX` },
    { label: '取料位 Y (mm)', pcKey: `Task.${z}.PickCoordY`, plcKey: `Task.${z}.EchoPickCoordY` },
    { label: '取料位 Z (mm)', pcKey: `Task.${z}.PickCoordZ`, plcKey: `Task.${z}.EchoPickCoordZ` },
    { label: '取料位 R (°)', pcKey: `Task.${z}.PickCoordR`, plcKey: `Task.${z}.EchoPickCoordR` },
    { label: '预放位 X (mm)', pcKey: `Task.${z}.PrePlaceCoordX`, plcKey: `Task.${z}.EchoPrePlaceCoordX` },
    { label: '预放位 Y (mm)', pcKey: `Task.${z}.PrePlaceCoordY`, plcKey: `Task.${z}.EchoPrePlaceCoordY` },
    { label: '预放位 Z (mm)', pcKey: `Task.${z}.PrePlaceCoordZ`, plcKey: `Task.${z}.EchoPrePlaceCoordZ` },
    { label: '预放位 R (°)', pcKey: `Task.${z}.PrePlaceCoordR`, plcKey: `Task.${z}.EchoPrePlaceCoordR` },
    { label: '目标位 X (mm)', pcKey: `Task.${z}.TargetCoordX`, plcKey: `Task.${z}.EchoTargetCoordX` },
    { label: '目标位 Y (mm)', pcKey: `Task.${z}.TargetCoordY`, plcKey: `Task.${z}.EchoTargetCoordY` },
    { label: '目标位 Z (mm)', pcKey: `Task.${z}.TargetCoordZ`, plcKey: `Task.${z}.EchoTargetCoordZ` },
    { label: '目标位 R (°)', pcKey: `Task.${z}.TargetCoordR`, plcKey: `Task.${z}.EchoTargetCoordR` },
    { label: '目标层号 / 总层数', pcKey: `Task.${z}.TargetLayer`, plcKey: `Task.${z}.EchoTargetLayer` },
    { label: '目标箱号 / 总箱数', pcKey: `Task.${z}.TargetBox`, plcKey: `Task.${z}.EchoTargetBox` },
    { label: '吸盘开启矩阵', pcKey: `Task.${z}.SuctionCups`, plcKey: `Task.${z}.EchoSuctionCups` },
  ]
})

// 单参数快速修改弹窗
interface EditParamModalData {
  pointKey: string
  pointName: string
  currentVal: number | null
  newVal: number | string
  validationError?: string | null
}
const editModal = ref<EditParamModalData | null>(null)

function openEditParam(pointKey: string, pointName: string): void {
  const currentVal = getNumVal(pointKey)
  editModal.value = {
    pointKey,
    pointName,
    currentVal,
    newVal: currentVal !== null ? currentVal : '',
    validationError: null,
  }
}

function closeEditParam(): void {
  editModal.value = null
}

function submitEditParam(): void {
  if (!editModal.value) return
  const rawVal = editModal.value.newVal
  if (rawVal === '') {
    editModal.value.validationError = '参数值不能为空。'
    return
  }
  const num = Number(rawVal)
  if (isNaN(num)) {
    editModal.value.validationError = '请输入合法的数值。'
    return
  }

  // 速度与加速度防呆拦截 (不得为负)
  const isSpeedOrAcc =
    editModal.value.pointKey.includes('Speed') ||
    editModal.value.pointKey.includes('Acceleration') ||
    editModal.value.pointKey.includes('Deceleration')
  if (isSpeedOrAcc && num < 0) {
    editModal.value.validationError = '速度与加速度参数不能为负数。'
    return
  }

  emit('writePoint', {
    pointKey: editModal.value.pointKey,
    value: num,
    pointName: editModal.value.pointName,
  })
  editModal.value = null
}
</script>

<template>
  <div class="manual-param-task-panel">
    <!-- 头部说明 -->
    <div class="panel-section-header">
      <div class="header-info">
        <h2 class="panel-title">{{ currentZone }}区 轴运动参数与任务交互协议报文</h2>
        <span class="panel-desc">
          查看 4 轴速度与软限位配置，监控上位机与 PLC 交互任务报文的一致性与回执。
        </span>
      </div>
      <div class="header-stats">
        <StatusTag tone="info" :label="`${currentZone}区 · ${robotId}`" />
      </div>
    </div>

    <!-- 上部：4 轴运动参数网格卡片 -->
    <section class="card-box">
      <div class="card-header">
        <h3 class="card-title">四轴速度、加速度与软限位参数 (Param)</h3>
        <span class="card-sub">点击具体数值可发起受控参数修改写入</span>
      </div>

      <div class="table-responsive">
        <table class="dps-data-table">
          <thead>
            <tr>
              <th>轴名称</th>
              <th>快移速度 (mm/s)</th>
              <th>慢移速度 (mm/s)</th>
              <th>点动速度 (mm/s)</th>
              <th>加速度 (mm/s²)</th>
              <th>减速度 (mm/s²)</th>
              <th>正向软限位 (mm)</th>
              <th>反向软限位 (mm)</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="row in axisParams" :key="row.axisName">
              <td class="font-bold">{{ row.axisName }}</td>
              <td>
                <button
                  type="button"
                  class="param-cell-btn"
                  :disabled="disabled"
                  @click="openEditParam(`${row.axisKeyPrefix}.FastSpeed`, `${row.axisName} 快移速度`)"
                >
                  {{ formatNumVal(row.fastSpeed) }}
                </button>
              </td>
              <td>
                <button
                  type="button"
                  class="param-cell-btn"
                  :disabled="disabled"
                  @click="openEditParam(`${row.axisKeyPrefix}.SlowSpeed`, `${row.axisName} 慢移速度`)"
                >
                  {{ formatNumVal(row.slowSpeed) }}
                </button>
              </td>
              <td>
                <button
                  type="button"
                  class="param-cell-btn"
                  :disabled="disabled"
                  @click="openEditParam(`${row.axisKeyPrefix}.ManualSpeed`, `${row.axisName} 手动速度`)"
                >
                  {{ formatNumVal(row.manualSpeed) }}
                </button>
              </td>
              <td>
                <button
                  type="button"
                  class="param-cell-btn"
                  :disabled="disabled"
                  @click="openEditParam(`${row.axisKeyPrefix}.Acceleration`, `${row.axisName} 加速度`)"
                >
                  {{ formatNumVal(row.acceleration) }}
                </button>
              </td>
              <td>
                <button
                  type="button"
                  class="param-cell-btn"
                  :disabled="disabled"
                  @click="openEditParam(`${row.axisKeyPrefix}.Deceleration`, `${row.axisName} 减速度`)"
                >
                  {{ formatNumVal(row.deceleration) }}
                </button>
              </td>
              <td>
                <button
                  type="button"
                  class="param-cell-btn limit-btn"
                  :disabled="disabled"
                  @click="openEditParam(`${row.axisKeyPrefix}.SoftLimitPositive`, `${row.axisName} 正向限位`)"
                >
                  {{ formatNumVal(row.positiveLimit, '+') }}
                </button>
              </td>
              <td>
                <button
                  type="button"
                  class="param-cell-btn limit-btn"
                  :disabled="disabled"
                  @click="openEditParam(`${row.axisKeyPrefix}.SoftLimitNegative`, `${row.axisName} 反向限位`)"
                >
                  {{ formatNumVal(row.negativeLimit) }}
                </button>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <!-- 下部：任务交互报文双栏对照 -->
    <section class="card-box">
      <div class="card-header">
        <h3 class="card-title">任务交互报文监控 (Task Protocol Mirror)</h3>
        <span class="card-sub">PC 下发报文 vs PLC 回读校验镜像</span>
      </div>

      <div class="table-responsive">
        <table class="dps-data-table">
          <thead>
            <tr>
              <th style="width: 25%">协议交互字段</th>
              <th style="width: 37%">上位机发送区 (PC -> PLC)</th>
              <th style="width: 38%">PLC 应答镜像区 (PLC -> PC)</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="f in taskFields" :key="f.label">
              <td class="font-bold">{{ f.label }}</td>
              <td class="code-cell">
                <span class="mono-code">{{ getRawVal(f.pcKey) }}</span>
                <span class="key-sub">{{ f.pcKey }}</span>
              </td>
              <td class="code-cell">
                <span class="mono-code">{{ getRawVal(f.plcKey) }}</span>
                <span class="key-sub">{{ f.plcKey }}</span>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <!-- 参数快速修改弹窗 (带防呆验证) -->
    <div v-if="editModal" class="modal-backdrop" @click.self="closeEditParam">
      <div class="modal-content" role="dialog" aria-modal="true" :aria-label="editModal.pointName">
        <h3 class="modal-title">修改运动参数 · {{ editModal.pointName }}</h3>
        <div class="modal-form">
          <div class="form-row">
            <span class="form-label">点位标识 (Key):</span>
            <span class="form-static mono-code">{{ editModal.pointKey }}</span>
          </div>
          <div class="form-row">
            <span class="form-label">当前物理采样值:</span>
            <span class="form-static mono-code">{{ formatNumVal(editModal.currentVal) }}</span>
          </div>
          <div class="form-row">
            <label class="form-label" for="new-param-val">设定新数值:</label>
            <input
              id="new-param-val"
              v-model="editModal.newVal"
              type="number"
              step="0.1"
              class="dps-input"
              autofocus
              @input="editModal.validationError = null"
            />
          </div>
          <div v-if="editModal.validationError" class="validation-error-row">
            <span class="error-text">⚠️ {{ editModal.validationError }}</span>
          </div>
        </div>
        <div class="modal-actions">
          <IndustrialButton type="button" variant="default" size="compact" @click="closeEditParam">
            取消
          </IndustrialButton>
          <IndustrialButton type="button" variant="primary" size="compact" @click="submitEditParam">
            确认写入 PLC
          </IndustrialButton>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.manual-param-task-panel {
  display: flex;
  flex-direction: column;
  gap: var(--dps-space-md, 16px);
  width: 100%;
}

.panel-section-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 12px 16px;
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: var(--dps-radius-md, 6px);
}

.panel-title {
  font-size: 16px;
  font-weight: 700;
  color: var(--dps-text-primary, #1e293b);
  margin: 0;
}

.panel-desc {
  font-size: 13px;
  color: var(--dps-text-secondary, #64748b);
  margin-top: 4px;
  display: block;
}

.header-stats {
  display: flex;
  gap: 8px;
}

.card-box {
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: var(--dps-radius-md, 6px);
  overflow: hidden;
}

.card-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
  padding: 10px 16px;
  background: var(--dps-surface-2, #f3efe6);
  border-bottom: 1px solid var(--dps-border, #dfd7c8);
}

.card-title {
  font-size: 14px;
  font-weight: 700;
  color: var(--dps-text-primary, #1e293b);
  margin: 0;
}

.card-sub {
  font-size: 12px;
  color: var(--dps-text-muted, #94a3b8);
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
  padding: 10px 12px;
  font-weight: 700;
  border-bottom: 1px solid var(--dps-border, #dfd7c8);
  white-space: nowrap;
  text-align: left;
}

.dps-data-table td {
  padding: 8px 12px;
  border-bottom: 1px solid var(--dps-border-subtle, #ede8df);
  color: var(--dps-text-primary, #1e293b);
}

.dps-data-table tr:hover td {
  background: var(--dps-surface-hover, #faf8f5);
}

.font-bold {
  font-weight: 700;
}

.param-cell-btn {
  background: transparent;
  border: 1px dashed var(--dps-border, #dfd7c8);
  border-radius: 4px;
  padding: 4px 8px;
  font-family: var(--dps-font-mono, monospace);
  font-size: 13px;
  font-weight: 600;
  color: var(--dps-primary, #b8860b);
  cursor: pointer;
  transition: all 0.15s ease;
  min-width: 60px;
  text-align: right;
}

.param-cell-btn:hover:not(:disabled) {
  border-color: var(--dps-primary, #b8860b);
  background: rgb(184 134 11 / 8%);
}

.limit-btn {
  color: #0284c7;
}

.limit-btn:hover:not(:disabled) {
  border-color: #0284c7;
  background: rgb(2 132 199 / 8%);
}

.code-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.mono-code {
  font-family: var(--dps-font-mono, monospace);
  font-size: 13px;
  font-weight: 600;
  color: var(--dps-text-primary, #1e293b);
}

.key-sub {
  font-family: var(--dps-font-mono, monospace);
  font-size: 11px;
  color: var(--dps-text-muted, #94a3b8);
}

/* 模态框 */
.modal-backdrop {
  position: fixed;
  inset: 0;
  background: rgb(0 0 0 / 50%);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
}

.modal-content {
  background: var(--dps-surface, #fcfbf9);
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: var(--dps-radius-lg, 8px);
  width: 440px;
  box-shadow: 0 10px 25px rgb(0 0 0 / 20%);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.modal-title {
  margin: 0;
  padding: 14px 18px;
  background: var(--dps-surface-2, #f3efe6);
  border-bottom: 1px solid var(--dps-border, #dfd7c8);
  font-size: 15px;
  font-weight: 700;
  color: var(--dps-text-primary, #1e293b);
}

.modal-form {
  padding: 18px;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.form-row {
  display: flex;
  align-items: center;
}

.form-label {
  width: 120px;
  font-size: 13px;
  color: var(--dps-text-secondary, #64748b);
  flex-shrink: 0;
}

.form-static {
  font-size: 13px;
  color: var(--dps-text-primary, #1e293b);
}

.dps-input {
  flex: 1;
  height: 36px;
  padding: 0 10px;
  border: 1px solid var(--dps-border, #dfd7c8);
  border-radius: var(--dps-radius-sm, 4px);
  font-family: var(--dps-font-mono, monospace);
  font-size: 14px;
  background: #fff;
  color: var(--dps-text-primary, #1e293b);
}

.dps-input:focus {
  outline: none;
  border-color: var(--dps-primary, #b8860b);
  box-shadow: 0 0 0 2px rgb(184 134 11 / 20%);
}

.validation-error-row {
  padding: 4px 0 0 120px;
}

.error-text {
  font-size: 12px;
  color: var(--dps-danger, #dc2626);
  font-weight: 600;
}

.modal-actions {
  display: flex;
  justify-content: flex-end;
  gap: 10px;
  padding: 12px 18px;
  background: var(--dps-surface-2, #f3efe6);
  border-top: 1px solid var(--dps-border, #dfd7c8);
}
</style>
