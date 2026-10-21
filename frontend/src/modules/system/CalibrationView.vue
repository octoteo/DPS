<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { useServices } from '@/app/use-services'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'
import type {
  CalibrationSavePayload,
  PalletStationCalibrationResponse,
  PickPointCalibrationResponse,
} from '@/contracts/calibration'

const services = useServices()
const runtime = useRuntimeStore()

const saveGate = useCommandGate('Calibration.Save', {
  targetStateEvidence: true,
})

// 实时机械手四轴物理遥测坐标（模拟或真实通道读取）
const currentRobotPositions = ref<{ X: number; Y: number; Z: number; R: number }>({
  X: 1500.0,
  Y: 800.0,
  Z: 850.0,
  R: 0.0,
})

// 标定快照数据模型
const loading = ref(false)
const saving = ref(false)
const feedbackMessage = ref<string | null>(null)
const feedbackTone = ref<'success' | 'warning' | 'danger'>('success')

const stations = ref<PalletStationCalibrationResponse[]>([])
const pickPoints = ref<PickPointCalibrationResponse[]>([])

// 选中正在编辑/示教的工位（抽屉或弹窗模式）
const editingStation = ref<PalletStationCalibrationResponse | null>(null)
const stationDraft = ref<{
  originX: number
  originY: number
  originZ: number
  originR: number
  notes: string
}>({
  originX: 0,
  originY: 0,
  originZ: 0,
  originR: 0,
  notes: '',
})

// 进料抓取基准编辑草稿（A区与 B区）
const pickDraftA = ref<{ pickX: number; pickY: number; pickZ: number; pickR: number; notes: string }>({
  pickX: 500,
  pickY: 1200,
  pickZ: 300,
  pickR: 0,
  notes: '',
})

const pickDraftB = ref<{ pickX: number; pickY: number; pickZ: number; pickR: number; notes: string }>({
  pickX: 500,
  pickY: -1200,
  pickZ: 300,
  pickR: 0,
  notes: '',
})

function showFeedback(msg: string, tone: 'success' | 'warning' | 'danger' = 'success'): void {
  feedbackMessage.value = msg
  feedbackTone.value = tone
  setTimeout(() => {
    if (feedbackMessage.value === msg) feedbackMessage.value = null
  }, 4000)
}

// 加载标定快照
async function loadCalibrationData(): Promise<void> {
  loading.value = true
  try {
    const snapshot = await services.query.calibrationOverview()
    stations.value = snapshot.stations
    pickPoints.value = snapshot.pickPoints

    const pickA = snapshot.pickPoints.find((p: PickPointCalibrationResponse) => p.area === 'A')
    if (pickA) {
      pickDraftA.value = {
        pickX: pickA.pickX,
        pickY: pickA.pickY,
        pickZ: pickA.pickZ,
        pickR: pickA.pickR,
        notes: pickA.notes ?? '',
      }
    }

    const pickB = snapshot.pickPoints.find((p: PickPointCalibrationResponse) => p.area === 'B')
    if (pickB) {
      pickDraftB.value = {
        pickX: pickB.pickX,
        pickY: pickB.pickY,
        pickZ: pickB.pickZ,
        pickR: pickB.pickR,
        notes: pickB.notes ?? '',
      }
    }
  } catch (err) {
    showFeedback(`拉取标定数据失败：${err instanceof Error ? err.message : '网络或服务异常'}`, 'danger')
  } finally {
    loading.value = false
  }
}

// 工位筛选
const stationAreaFilter = ref<'ALL' | 'A' | 'B'>('ALL')
const filteredStations = computed(() => {
  if (stationAreaFilter.value === 'ALL') return stations.value
  return stations.value.filter((s) => s.area === stationAreaFilter.value)
})

// 打开工位编辑与示教抽屉
function openStationEdit(station: PalletStationCalibrationResponse): void {
  editingStation.value = station
  stationDraft.value = {
    originX: station.originX,
    originY: station.originY,
    originZ: station.originZ,
    originR: station.originR,
    notes: station.notes ?? '',
  }
}

function closeStationEdit(): void {
  editingStation.value = null
}

// 一键示教当前遥测物理坐标填入工位表单
function teachInCurrentCoordinatesToStation(): void {
  stationDraft.value.originX = Number(currentRobotPositions.value.X.toFixed(2))
  stationDraft.value.originY = Number(currentRobotPositions.value.Y.toFixed(2))
  stationDraft.value.originZ = Number(currentRobotPositions.value.Z.toFixed(2))
  stationDraft.value.originR = Number(currentRobotPositions.value.R.toFixed(2))
  showFeedback('已将机械手当前四轴实时物理坐标填入工位原点表单', 'success')
}

// 一键示教填入抓取点基准
function teachInToPickBaseline(area: 'A' | 'B'): void {
  const target = area === 'A' ? pickDraftA.value : pickDraftB.value
  target.pickX = Number(currentRobotPositions.value.X.toFixed(2))
  target.pickY = Number(currentRobotPositions.value.Y.toFixed(2))
  target.pickZ = Number(currentRobotPositions.value.Z.toFixed(2))
  target.pickR = Number(currentRobotPositions.value.R.toFixed(2))
  showFeedback(`已将当前四轴坐标填入 ${area} 区来料抓取点基准`, 'success')
}

// 保存工位原点标定（携带 expectedVersion，UI 绝不展示 Version 文本）
async function saveStationCalibration(): Promise<void> {
  if (!editingStation.value) return
  if (!saveGate.value.allowed) {
    showFeedback(saveGate.value.disabledReason ?? '当前安全门禁禁止保存标定。', 'danger')
    return
  }

  saving.value = true
  const station = editingStation.value
  const payload: CalibrationSavePayload = {
    targetType: 'Station',
    targetId: station.stationId,
    x: stationDraft.value.originX,
    y: stationDraft.value.originY,
    z: stationDraft.value.originZ,
    r: stationDraft.value.originR,
    notes: stationDraft.value.notes.trim() || null,
  }

  try {
    await services.commands.submit(
      'Calibration.Save',
      {
        commandId: crypto.randomUUID(),
        clientTimestamp: new Date().toISOString(),
        expectedVersion: station.version,
        reason: `操作员修改 ${station.stationId} 工位物理原点标定`,
        payload,
      },
      { targetStateEvidence: true },
    )

    showFeedback(`工位 ${station.stationId} 物理原点标定已成功保存！`, 'success')
    closeStationEdit()
    await loadCalibrationData()
  } catch (err) {
    showFeedback(`保存工位标定失败：${err instanceof Error ? err.message : '服务拒绝或版本冲突'}`, 'danger')
  } finally {
    saving.value = false
  }
}

// 保存抓取基准标定
async function savePickBaseline(area: 'A' | 'B'): Promise<void> {
  if (!saveGate.value.allowed) {
    showFeedback(saveGate.value.disabledReason ?? '当前安全门禁禁止保存标定。', 'danger')
    return
  }

  const existingPick = pickPoints.value.find((p) => p.area === area)
  const draft = area === 'A' ? pickDraftA.value : pickDraftB.value

  saving.value = true
  const payload: CalibrationSavePayload = {
    targetType: 'PickPoint',
    targetId: area,
    x: draft.pickX,
    y: draft.pickY,
    z: draft.pickZ,
    r: draft.pickR,
    notes: draft.notes.trim() || null,
  }

  try {
    await services.commands.submit(
      'Calibration.Save',
      {
        commandId: crypto.randomUUID(),
        clientTimestamp: new Date().toISOString(),
        expectedVersion: existingPick?.version ?? 1,
        reason: `操作员更新 ${area} 区进料抓取点基准绝对坐标`,
        payload,
      },
      { targetStateEvidence: true },
    )

    showFeedback(`${area} 区进料输送线抓取点基准标定保存成功！`, 'success')
    await loadCalibrationData()
  } catch (err) {
    showFeedback(`保存抓取点标定失败：${err instanceof Error ? err.message : '服务拒绝或冲突'}`, 'danger')
  } finally {
    saving.value = false
  }
}

onMounted(() => {
  void loadCalibrationData()
})
</script>

<template>
  <div class="page calibration-page">
    <!-- 标定台主标题栏 -->
    <header class="page-head">
      <div class="page-head-lead">
        <div class="title-with-tag">
          <h1>码垛机械手与工位标定管理台</h1>
          <StatusTag tone="warning" label="受控标定管理" />
        </div>
        <p class="page-sub">
          管理 20 个托盘工位物理世界原点偏置与 A/B
          区进料输送线抓取基准绝对坐标。系统遵循绝对解耦原则：配方仅维护局部排布，放料绝对坐标由标定原点与相对排布矢量叠加计算生成。
        </p>
      </div>

      <div class="page-head-actions">
        <IndustrialButton
          type="button"
          variant="default"
          class="touch-btn"
          :busy="loading"
          @click="loadCalibrationData"
        >
          刷新标定快照
        </IndustrialButton>
        <StatusTag
          :tone="runtime.live ? 'success' : 'danger'"
          :label="runtime.live ? '实时在线' : '离线同步中'"
        />
      </div>
    </header>

    <!-- 工业级操作通知提示条 -->
    <div
      v-if="feedbackMessage"
      class="feedback-banner"
      :class="`feedback-banner--${feedbackTone}`"
      role="status"
    >
      <span class="feedback-icon" aria-hidden="true">ℹ</span>
      <span class="feedback-text">{{ feedbackMessage }}</span>
    </div>

    <!-- 实时机械手四轴遥测监视条 (JetBrains Mono 等宽字体，供示教参考) -->
    <section class="card telemetry-monitor-strip">
      <div class="monitor-left">
        <span class="monitor-badge">实时机械手遥测</span>
        <span class="monitor-title">当前停靠物理坐标（示教基准点）：</span>
      </div>

      <div class="monitor-coords-row">
        <div class="coord-pill">
          <span class="coord-axis">X:</span>
          <span class="coord-val mono">{{ currentRobotPositions.X.toFixed(2) }} mm</span>
        </div>
        <div class="coord-pill">
          <span class="coord-axis">Y:</span>
          <span class="coord-val mono">{{ currentRobotPositions.Y.toFixed(2) }} mm</span>
        </div>
        <div class="coord-pill">
          <span class="coord-axis">Z:</span>
          <span class="coord-val mono">{{ currentRobotPositions.Z.toFixed(2) }} mm</span>
        </div>
        <div class="coord-pill">
          <span class="coord-axis">R:</span>
          <span class="coord-val mono">{{ currentRobotPositions.R.toFixed(2) }} °</span>
        </div>
      </div>
    </section>

    <!-- 主体布局：双栏自适应网格 -->
    <div class="calibration-layout-grid">
      <!-- 左栏 / 上部：A/B 双工区进料输送线抓取点基准标定 -->
      <section class="card pick-points-card">
        <div class="card-head">
          <div class="card-head-title">
            <span class="head-badge">进料基准</span>
            <h3>来料输送线抓取点基准绝对坐标配置</h3>
          </div>
        </div>

        <div class="pick-baselines-grid">
          <!-- A 区抓取基准 -->
          <div class="pick-item-box">
            <div class="pick-item-head">
              <span class="pick-title">A 区来料抓取基准 (Robot 1)</span>
              <IndustrialButton
                type="button"
                variant="default"
                class="teach-in-btn"
                title="读取机械手当前四轴实时坐标填入 A 区抓取点"
                @click="teachInToPickBaseline('A')"
              >
                示教当前坐标填入
              </IndustrialButton>
            </div>

            <div class="pick-form-grid">
              <div class="form-item">
                <label class="form-label" for="pick-x-a">X 抓取位 (mm)</label>
                <input
                  id="pick-x-a"
                  v-model.number="pickDraftA.pickX"
                  type="number"
                  step="0.01"
                  class="dps-input mono"
                />
              </div>
              <div class="form-item">
                <label class="form-label" for="pick-y-a">Y 抓取位 (mm)</label>
                <input
                  id="pick-y-a"
                  v-model.number="pickDraftA.pickY"
                  type="number"
                  step="0.01"
                  class="dps-input mono"
                />
              </div>
              <div class="form-item">
                <label class="form-label" for="pick-z-a">Z 抓取位 (mm)</label>
                <input
                  id="pick-z-a"
                  v-model.number="pickDraftA.pickZ"
                  type="number"
                  step="0.01"
                  class="dps-input mono"
                />
              </div>
              <div class="form-item">
                <label class="form-label" for="pick-r-a">R 抓取角 (°)</label>
                <input
                  id="pick-r-a"
                  v-model.number="pickDraftA.pickR"
                  type="number"
                  step="0.01"
                  class="dps-input mono"
                />
              </div>
            </div>

            <div class="pick-item-notes">
              <input
                v-model="pickDraftA.notes"
                type="text"
                class="dps-input notes-input"
                placeholder="标定备注说明（如：1号线光电对齐基准）"
              />
            </div>

            <div class="pick-item-footer">
              <span class="audit-info">
                最后更新：{{
                  pickPoints.find((p) => p.area === 'A')?.updatedAt
                    ? new Date(pickPoints.find((p) => p.area === 'A')!.updatedAt).toLocaleString('zh-CN')
                    : '系统初始化'
                }}
                · {{ pickPoints.find((p) => p.area === 'A')?.updatedBy ?? '操作员' }}
              </span>
              <IndustrialButton
                type="button"
                variant="primary"
                class="touch-btn save-pick-btn"
                :busy="saving"
                @click="savePickBaseline('A')"
              >
                保存 A 区抓取基准
              </IndustrialButton>
            </div>
          </div>

          <!-- B 区抓取基准 -->
          <div class="pick-item-box">
            <div class="pick-item-head">
              <span class="pick-title">B 区来料抓取基准 (Robot 2)</span>
              <IndustrialButton
                type="button"
                variant="default"
                class="teach-in-btn"
                title="读取机械手当前四轴实时坐标填入 B 区抓取点"
                @click="teachInToPickBaseline('B')"
              >
                示教当前坐标填入
              </IndustrialButton>
            </div>

            <div class="pick-form-grid">
              <div class="form-item">
                <label class="form-label" for="pick-x-b">X 抓取位 (mm)</label>
                <input
                  id="pick-x-b"
                  v-model.number="pickDraftB.pickX"
                  type="number"
                  step="0.01"
                  class="dps-input mono"
                />
              </div>
              <div class="form-item">
                <label class="form-label" for="pick-y-b">Y 抓取位 (mm)</label>
                <input
                  id="pick-y-b"
                  v-model.number="pickDraftB.pickY"
                  type="number"
                  step="0.01"
                  class="dps-input mono"
                />
              </div>
              <div class="form-item">
                <label class="form-label" for="pick-z-b">Z 抓取位 (mm)</label>
                <input
                  id="pick-z-b"
                  v-model.number="pickDraftB.pickZ"
                  type="number"
                  step="0.01"
                  class="dps-input mono"
                />
              </div>
              <div class="form-item">
                <label class="form-label" for="pick-r-b">R 抓取角 (°)</label>
                <input
                  id="pick-r-b"
                  v-model.number="pickDraftB.pickR"
                  type="number"
                  step="0.01"
                  class="dps-input mono"
                />
              </div>
            </div>

            <div class="pick-item-notes">
              <input
                v-model="pickDraftB.notes"
                type="text"
                class="dps-input notes-input"
                placeholder="标定备注说明（如：2号线进料点基准）"
              />
            </div>

            <div class="pick-item-footer">
              <span class="audit-info">
                最后更新：{{
                  pickPoints.find((p) => p.area === 'B')?.updatedAt
                    ? new Date(pickPoints.find((p) => p.area === 'B')!.updatedAt).toLocaleString('zh-CN')
                    : '系统初始化'
                }}
                · {{ pickPoints.find((p) => p.area === 'B')?.updatedBy ?? '操作员' }}
              </span>
              <IndustrialButton
                type="button"
                variant="primary"
                class="touch-btn save-pick-btn"
                :busy="saving"
                @click="savePickBaseline('B')"
              >
                保存 B 区抓取基准
              </IndustrialButton>
            </div>
          </div>
        </div>
      </section>

      <!-- 右栏 / 下部：20 托盘工位物理原点偏置标定表格与操作 -->
      <section class="card stations-table-card">
        <div class="card-head">
          <div class="card-head-title">
            <span class="head-badge">工位原点</span>
            <h3>20 托盘工位物理世界原点偏置矩阵 (A101~A110, B101~B110)</h3>
          </div>
          <div class="filter-controls">
            <div class="seg-pill-group">
              <button
                type="button"
                class="seg-pill-btn"
                :class="{ 'seg-pill-btn--active': stationAreaFilter === 'ALL' }"
                @click="stationAreaFilter = 'ALL'"
              >
                全部工位 (20个)
              </button>
              <button
                type="button"
                class="seg-pill-btn"
                :class="{ 'seg-pill-btn--active': stationAreaFilter === 'A' }"
                @click="stationAreaFilter = 'A'"
              >
                A区工位 (A101~A110)
              </button>
              <button
                type="button"
                class="seg-pill-btn"
                :class="{ 'seg-pill-btn--active': stationAreaFilter === 'B' }"
                @click="stationAreaFilter = 'B'"
              >
                B区工位 (B101~B110)
              </button>
            </div>
          </div>
        </div>

        <!-- 结构化标定表格 (纯正中文、等宽对齐、零版本号暴露) -->
        <div class="table-container">
          <table class="dps-table">
            <thead>
              <tr>
                <th style="width: 110px">工位编号</th>
                <th style="width: 90px">所属工区</th>
                <th style="width: 140px">原点 X 偏置 (mm)</th>
                <th style="width: 140px">原点 Y 偏置 (mm)</th>
                <th style="width: 140px">原点 Z 偏置 (mm)</th>
                <th style="width: 140px">基准方位 R (°)</th>
                <th>标定备注说明</th>
                <th style="width: 160px">最后更新时间</th>
                <th style="width: 100px; text-align: center">操作</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="st in filteredStations" :key="st.stationId">
                <td class="mono font-bold">{{ st.stationId }}</td>
                <td>
                  <span class="area-chip" :class="`area-chip--${st.area.toLowerCase()}`">
                    {{ st.area }}区
                  </span>
                </td>
                <td class="mono">{{ st.originX.toFixed(2) }}</td>
                <td class="mono">{{ st.originY.toFixed(2) }}</td>
                <td class="mono">{{ st.originZ.toFixed(2) }}</td>
                <td class="mono">{{ st.originR.toFixed(2) }}</td>
                <td class="truncate-cell">{{ st.notes ?? '—' }}</td>
                <td class="text-muted font-11">
                  {{ st.updatedAt ? new Date(st.updatedAt).toLocaleString('zh-CN') : '—' }}
                </td>
                <td style="text-align: center">
                  <button type="button" class="table-action-btn" @click="openStationEdit(st)">
                    示教/编辑
                  </button>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>
    </div>

    <!-- 工位原点标定与示教抽屉/模态弹窗 -->
    <div
      v-if="editingStation"
      class="drawer-overlay"
      role="dialog"
      aria-modal="true"
      aria-labelledby="drawer-title"
    >
      <div class="drawer-box">
        <header class="drawer-head">
          <div class="drawer-head-lead">
            <span class="head-badge">原点示教</span>
            <h3 id="drawer-title">工位 {{ editingStation.stationId }} 物理世界原点偏置标定</h3>
          </div>
          <button type="button" class="drawer-close-btn" @click="closeStationEdit">✕</button>
        </header>

        <div class="drawer-body">
          <div class="teach-action-strip">
            <div class="teach-desc">
              <span>可一键将机械手当前停靠位置的实时物理坐标读取并填入下方原点偏置表单：</span>
            </div>
            <IndustrialButton
              type="button"
              variant="default"
              class="touch-btn teach-big-btn"
              @click="teachInCurrentCoordinatesToStation"
            >
              一键读取机械手当前实时坐标填入
            </IndustrialButton>
          </div>

          <div class="drawer-form-grid">
            <div class="form-item">
              <label class="form-label" for="edit-x">原点 X0 偏置 (mm)</label>
              <input
                id="edit-x"
                v-model.number="stationDraft.originX"
                type="number"
                step="0.01"
                class="dps-input mono"
              />
            </div>

            <div class="form-item">
              <label class="form-label" for="edit-y">原点 Y0 偏置 (mm)</label>
              <input
                id="edit-y"
                v-model.number="stationDraft.originY"
                type="number"
                step="0.01"
                class="dps-input mono"
              />
            </div>

            <div class="form-item">
              <label class="form-label" for="edit-z">原点 Z0 偏置 (mm)</label>
              <input
                id="edit-z"
                v-model.number="stationDraft.originZ"
                type="number"
                step="0.01"
                class="dps-input mono"
              />
            </div>

            <div class="form-item">
              <label class="form-label" for="edit-r">基准方位 R0 (°)</label>
              <input
                id="edit-r"
                v-model.number="stationDraft.originR"
                type="number"
                step="0.01"
                class="dps-input mono"
              />
            </div>
          </div>

          <!-- 差异指示 -->
          <div class="diff-indicator-box">
            <span class="diff-label">标定变动差异对比：</span>
            <div class="diff-values-row mono font-12">
              <span>ΔX: {{ (stationDraft.originX - editingStation.originX).toFixed(2) }} mm</span>
              <span>ΔY: {{ (stationDraft.originY - editingStation.originY).toFixed(2) }} mm</span>
              <span>ΔZ: {{ (stationDraft.originZ - editingStation.originZ).toFixed(2) }} mm</span>
              <span>ΔR: {{ (stationDraft.originR - editingStation.originR).toFixed(2) }} °</span>
            </div>
          </div>

          <div class="form-item">
            <label class="form-label" for="edit-notes">标定审计备注</label>
            <textarea
              id="edit-notes"
              v-model="stationDraft.notes"
              rows="3"
              class="dps-textarea"
              placeholder="请输入标定修改原因或现场对齐依据（如：101号工位地面沉降微调标定）"
            />
          </div>
        </div>

        <footer class="drawer-foot">
          <IndustrialButton type="button" variant="default" @click="closeStationEdit">
            取消
          </IndustrialButton>
          <IndustrialButton
            type="button"
            variant="primary"
            class="touch-btn confirm-save-btn"
            :busy="saving"
            @click="saveStationCalibration"
          >
            确认保存工位偏置
          </IndustrialButton>
        </footer>
      </div>
    </div>
  </div>
</template>

<style scoped>
.calibration-page {
  width: 100%;
  max-width: 100%;
  min-width: 0;
  box-sizing: border-box;
  overflow-x: hidden;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.page-head {
  display: flex;
  align-items: flex-end;
  justify-content: space-between;
  gap: 16px;
  flex-wrap: wrap;
  padding-bottom: 4px;
}

.page-head-lead {
  display: flex;
  flex-direction: column;
  gap: 4px;
  min-width: 0;
}

.title-with-tag {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.page-head h1 {
  margin: 0;
  font: 800 22px var(--dps-font-display);
  color: var(--dps-text);
  letter-spacing: -0.01em;
}

.page-sub {
  margin: 0;
  color: var(--dps-muted);
  font-size: 12px;
  line-height: 1.5;
}

.page-head-actions {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.touch-btn {
  min-height: var(--dps-touch, 46px);
  height: var(--dps-touch, 46px);
  box-sizing: border-box;
}

/* 反馈提示条 */
.feedback-banner {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 10px 14px;
  border-radius: var(--dps-radius, 4px);
  font-size: 12px;
  font-weight: 600;
  box-sizing: border-box;
}

.feedback-banner--success {
  background: color-mix(in srgb, var(--dps-success) 14%, var(--dps-surface));
  border: 1px solid var(--dps-success);
  color: var(--dps-success);
}

.feedback-banner--warning {
  background: color-mix(in srgb, var(--dps-warning) 14%, var(--dps-surface));
  border: 1px solid var(--dps-warning);
  color: var(--dps-warning);
}

.feedback-banner--danger {
  background: color-mix(in srgb, var(--dps-danger) 14%, var(--dps-surface));
  border: 1px solid var(--dps-danger);
  color: var(--dps-danger);
}

.feedback-icon {
  font-size: 16px;
}

/* 实时遥测监视条 */
.telemetry-monitor-strip {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 14px;
  padding: 10px 16px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  flex-wrap: wrap;
  box-sizing: border-box;
}

.monitor-left {
  display: flex;
  align-items: center;
  gap: 8px;
}

.monitor-badge {
  padding: 2px 8px;
  background: color-mix(in srgb, var(--dps-primary) 12%, var(--dps-surface));
  border: 1px solid var(--dps-primary);
  color: var(--dps-primary-strong, var(--dps-primary));
  font-size: 11px;
  font-weight: 750;
  border-radius: 3px;
}

.monitor-title {
  font-size: 12px;
  font-weight: 600;
  color: var(--dps-text);
}

.monitor-coords-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.coord-pill {
  display: inline-flex;
  align-items: baseline;
  gap: 6px;
  padding: 4px 10px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  transition: all 120ms ease;
}

.coord-axis {
  font-size: 11px;
  font-weight: 700;
  color: var(--dps-muted);
  font-family: var(--dps-font-mono);
}

.coord-val {
  font-size: 13px;
  font-weight: 750;
  color: var(--dps-info);
  font-family: var(--dps-font-mono);
}

html[data-theme='dark'] .coord-val {
  text-shadow: 0 0 6px color-mix(in srgb, var(--dps-info) 40%, transparent);
}

/* 标定内容双栏网格 */
.calibration-layout-grid {
  display: flex;
  flex-direction: column;
  gap: 16px;
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
}

.card {
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: var(--dps-radius, 4px);
  padding: 14px;
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding-bottom: 10px;
  border-bottom: 1px solid var(--dps-border);
  flex-wrap: wrap;
}

.card-head-title {
  display: flex;
  align-items: center;
  gap: 8px;
}

.head-badge {
  padding: 2px 8px;
  background: color-mix(in srgb, var(--dps-primary) 12%, var(--dps-surface));
  border: 1px solid var(--dps-primary);
  color: var(--dps-primary-strong, var(--dps-primary));
  font-size: 11px;
  font-weight: 700;
  border-radius: 3px;
}

.card-head-title h3 {
  margin: 0;
  font-size: 14px;
  font-weight: 700;
  color: var(--dps-text);
}

/* 抓取点基准网格 */
.pick-baselines-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(320px, 1fr));
  gap: 14px;
  width: 100%;
  box-sizing: border-box;
}

.pick-item-box {
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  padding: 12px;
  display: flex;
  flex-direction: column;
  gap: 10px;
  min-width: 0;
  box-sizing: border-box;
}

.pick-item-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.pick-title {
  font-size: 13px;
  font-weight: 750;
  color: var(--dps-text);
}

.teach-in-btn {
  height: 28px;
  min-height: 28px;
  font-size: 11px;
}

.pick-form-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(120px, 1fr));
  gap: 10px;
}

.form-item {
  display: flex;
  flex-direction: column;
  gap: 5px;
  min-width: 0;
  box-sizing: border-box;
}

.form-label {
  font-size: 11px;
  font-weight: 600;
  color: var(--dps-muted);
}

.dps-input {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
  height: var(--dps-input-height, 36px);
  min-height: var(--dps-input-height, 36px);
  padding: 0 10px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  font-size: 13px;
  color: var(--dps-text);
  transition: border-color 120ms ease;
}

.dps-input:focus {
  outline: none;
  border-color: var(--dps-primary);
}

.notes-input {
  font-size: 12px;
}

.pick-item-footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
  margin-top: 4px;
}

.audit-info {
  font-size: 11px;
  color: var(--dps-muted);
}

.save-pick-btn {
  min-width: 130px;
}

/* 标定表格 */
.seg-pill-group {
  display: inline-flex;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  padding: 2px;
}

.seg-pill-btn {
  height: 28px;
  padding: 0 10px;
  font-size: 12px;
  font-weight: 600;
  border: none;
  background: transparent;
  color: var(--dps-muted);
  cursor: pointer;
  border-radius: 3px;
  transition: all 120ms ease;
}

.seg-pill-btn--active {
  background: var(--dps-primary);
  color: #fff;
}

.table-container {
  width: 100%;
  overflow-x: auto;
  box-sizing: border-box;
}

.dps-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
  text-align: left;
}

.dps-table th,
.dps-table td {
  padding: 8px 10px;
  border-bottom: 1px solid var(--dps-border);
  box-sizing: border-box;
}

.dps-table th {
  background: var(--dps-surface-2);
  color: var(--dps-muted);
  font-weight: 700;
  font-size: 11px;
}

.dps-table tbody tr:hover {
  background: color-mix(in srgb, var(--dps-primary) 4%, var(--dps-surface));
}

.font-bold {
  font-weight: 750;
}

.font-11 {
  font-size: 11px;
}

.font-12 {
  font-size: 12px;
}

.area-chip {
  padding: 2px 6px;
  border-radius: 3px;
  font-size: 11px;
  font-weight: 700;
}

.area-chip--a {
  background: color-mix(in srgb, var(--dps-info) 14%, var(--dps-surface));
  color: var(--dps-info);
}

.area-chip--b {
  background: color-mix(in srgb, var(--dps-primary) 14%, var(--dps-surface));
  color: var(--dps-primary-strong, var(--dps-primary));
}

.truncate-cell {
  max-width: 180px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--dps-muted);
}

.text-muted {
  color: var(--dps-muted);
}

.table-action-btn {
  height: 28px;
  min-height: 28px;
  padding: 0 10px;
  font-size: 11px;
  font-weight: 650;
  border: 1px solid var(--dps-border-strong);
  border-radius: 3px;
  background: var(--dps-surface);
  color: var(--dps-text);
  cursor: pointer;
  transition: all 120ms ease;
}

.table-action-btn:hover {
  border-color: var(--dps-primary);
  background: color-mix(in srgb, var(--dps-primary) 8%, var(--dps-surface));
}

/* 编辑/示教抽屉 */
.drawer-overlay {
  position: fixed;
  inset: 0;
  background: rgb(0 0 0 / 60%);
  backdrop-filter: blur(2px);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1000;
  padding: 20px;
}

.drawer-box {
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 6px;
  width: 100%;
  max-width: 520px;
  box-shadow: var(--dps-shadow);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.drawer-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 12px 16px;
  background: linear-gradient(var(--dps-surface), var(--dps-surface-2));
  border-bottom: 1px solid var(--dps-border);
}

.drawer-head-lead {
  display: flex;
  align-items: center;
  gap: 8px;
}

.drawer-head h3 {
  margin: 0;
  font-size: 14px;
  font-weight: 750;
}

.drawer-close-btn {
  border: none;
  background: transparent;
  font-size: 16px;
  cursor: pointer;
  color: var(--dps-muted);
}

.drawer-body {
  padding: 16px;
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.teach-action-strip {
  background: color-mix(in srgb, var(--dps-primary) 8%, var(--dps-surface));
  border: 1px dashed var(--dps-primary);
  border-radius: 4px;
  padding: 10px 12px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.teach-desc {
  font-size: 12px;
  color: var(--dps-text);
  line-height: 1.4;
}

.teach-big-btn {
  width: 100%;
}

.drawer-form-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
}

.diff-indicator-box {
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  padding: 8px 12px;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.diff-label {
  font-size: 11px;
  color: var(--dps-muted);
  font-weight: 600;
}

.diff-values-row {
  display: flex;
  justify-content: space-between;
  gap: 8px;
  color: var(--dps-text);
}

.dps-textarea {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
  padding: 8px 10px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  font-size: 12px;
  color: var(--dps-text);
  resize: vertical;
}

.dps-textarea:focus {
  outline: none;
  border-color: var(--dps-primary);
}

.drawer-foot {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 10px;
  padding: 12px 16px;
  background: var(--dps-surface-2);
  border-top: 1px solid var(--dps-border);
}

.confirm-save-btn {
  min-width: 140px;
}

.mono {
  font-family: var(--dps-font-mono);
}
</style>
