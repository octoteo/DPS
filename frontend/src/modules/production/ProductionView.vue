<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, reactive, ref, watch } from 'vue'
import { useGlobalVirtualKeyboard } from '@/app/use-global-virtual-keyboard'
import { useServices } from '@/app/use-services'
import DataTable from '@/components/DataTable.vue'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type {
  PalletRouteDomain,
  PalletStation,
  PalletStationState,
  StationConfigPayload,
} from '@/contracts/production'
import OverviewKpiGrid from '@/modules/overview/components/OverviewKpiGrid.vue'
import { useCommandGate } from '@/security/use-command-gate'
import { useRuntimeStore } from '@/stores/runtime.store'
import { formatCommandError, submitAndReconcile } from '@/utils/command-reconcile'
import { createUuid } from '@/utils/uuid'

const services = useServices()
const runtime = useRuntimeStore()
const stations = ref<PalletStation[]>([])
const selectedId = ref<string | null>(null)
const detail = ref<PalletStation | null>(null)
const zone = ref('')
const state = ref<PalletStationState | ''>('')
const keyword = ref('')
const view = ref<'matrix' | 'table'>('matrix')
const loading = ref(false)
const loadingDetail = ref(false)
const busy = ref(false)
const error = ref('')
const detailError = ref('')
const notice = ref('')
const layer = ref(1)
const material = ref('')
const editor = ref<'register' | 'configure' | null>(null)
const confirmation = ref<'request' | 'confirm' | 'presence' | null>(null)
let listGeneration = 0
let detailGeneration = 0
const keyboard = useGlobalVirtualKeyboard()
const keyboardHeight = ref(0)
const panelStyle = computed(() => ({ insetBlockEnd: String(keyboardHeight.value) + 'px' }))
let keyboardObserver: ResizeObserver | undefined
watch(keyboard.visible, async (visible) => {
  keyboardObserver?.disconnect()
  keyboardHeight.value = 0
  if (!visible) return
  await nextTick()
  const element = document.querySelector('.industrial-virtual-keyboard')
  if (!element || !keyboard.visible.value) return
  keyboardObserver = new ResizeObserver(() => {
    keyboardHeight.value = element.getBoundingClientRect().height
  })
  keyboardObserver.observe(element)
})
onBeforeUnmount(() => keyboardObserver?.disconnect())

const defaultConfig: StationConfigPayload = {
  palletStationId: '',
  routeDomain: 'ManualOrAgv',
  zoneName: '',
  displayOrder: 0,
  isEnabled: true,
  dispatchMode: 'Auto',
  lockedMaterialCode: null,
}
const form = reactive<StationConfigPayload>({ ...defaultConfig })
const states: Record<PalletStationState, string> = {
  Empty: '空闲',
  Active: '码放中',
  Full: '满垛',
  Clearing: '清线中',
  Reconciling: '待核对',
  Blocked: '已阻断',
}
const routes: Record<PalletRouteDomain, string> = {
  Upper: '上层',
  Lower: '下层',
  ManualOrAgv: '人工或自动导引车',
}
const zones = computed(() => [...new Set(stations.value.map((station) => station.zoneName))])
const filtered = computed(() => {
  const term = keyword.value.trim().toLocaleLowerCase()
  return stations.value.filter((station) => {
    const cycle = station.currentCycle
    return (
      (!zone.value || station.zoneName === zone.value) &&
      (!state.value || station.state === state.value) &&
      [
        station.palletStationId,
        cycle?.finishedMaterialCode,
        cycle?.finishedMaterialName,
        cycle?.recipe.recipeCode,
      ].some((value) => value?.toLocaleLowerCase().includes(term))
    )
  })
})
const cards = computed(() =>
  [
    { label: '登记工位', value: stations.value.length },
    {
      label: '空盘就绪',
      value: stations.value.filter((s) => s.state === 'Empty' && s.isEnabled && s.isPalletPresent).length,
    },
    { label: '码放中', value: stations.value.filter((s) => s.state === 'Active').length },
    { label: '满垛待出', value: stations.value.filter((s) => s.state === 'Full').length },
    {
      label: '清线及阻断',
      value: stations.value.filter((s) => ['Clearing', 'Blocked', 'Reconciling'].includes(s.state)).length,
    },
  ].map((card) => ({ ...card, value: String(card.value), unit: '个', foot: '', alert: false })),
)

const rows = computed(() =>
  filtered.value.map((station) => ({
    id: station.palletStationId,
    zone: station.zoneName,
    route: routes[station.routeDomain],
    status: statusLabel(station),
    presence: presenceLabel(station),
    material: materialLabel(station),
    carton: cartonLabel(station),
    recipe: station.currentCycle?.recipe.recipeCode ?? '—',
    progress: progressLabel(station),
    mode: dispatchLabel(station),
  })),
)
const columns: { key: keyof (typeof rows.value)[number]; label: string }[] = [
  { key: 'id', label: '工位' },
  { key: 'zone', label: '工区' },
  { key: 'route', label: '执行域' },
  { key: 'status', label: '状态' },
  { key: 'presence', label: '托盘在位' },
  { key: 'material', label: '成品' },
  { key: 'carton', label: '纸箱规格' },
  { key: 'recipe', label: '配方' },
  { key: 'progress', label: '码放进度' },
  { key: 'mode', label: '调度' },
]
const layerPositions = computed(
  () => detail.value?.currentCycle?.recipe.positions.filter((pos) => pos.layerNumber === layer.value) ?? [],
)
const placed = computed(
  () => new Set(detail.value?.currentCycle?.placements.map((pos) => pos.globalSequence)),
)
const expectedVersion = () => detail.value?.stateVersion ?? null
const target = { targetStateEvidence: true, expectedVersion }
const registerGate = useCommandGate('Station.Register', { targetStateEvidence: true })
const configGate = useCommandGate('Station.UpdateConfig', target)
const presenceGate = useCommandGate('Station.SetPalletPresence', { ...target, reason: '确认托盘在位状态' })
const startGate = useCommandGate('Pallet.StartCycle', target)
const clearGate = useCommandGate('Pallet.RequestClear', { ...target, reason: '申请出垛清线' })
const clearedGate = useCommandGate('Pallet.ConfirmCleared', {
  ...target,
  reason: '确认托盘离位',
  goodFreshDeviceEvidence: true,
})
const configDisabled = computed(
  () =>
    !form.palletStationId.trim() ||
    !form.zoneName.trim() ||
    form.displayOrder < 0 ||
    (form.dispatchMode === 'Locked' && !form.lockedMaterialCode?.trim()),
)

function statusLabel(station: PalletStation) {
  return station.isEnabled ? states[station.state] : '已停用'
}
function presenceLabel(station: PalletStation) {
  return station.isPalletPresent ? (station.state === 'Empty' ? '空盘就绪' : '托盘在位') : '未放盘'
}
function materialLabel(station: PalletStation) {
  const cycle = station.currentCycle
  return cycle ? [cycle.finishedMaterialName, cycle.finishedMaterialCode].filter(Boolean).join(' · ') : '—'
}
function cartonLabel(station: PalletStation) {
  const recipe = station.currentCycle?.recipe
  if (!recipe) return '—'
  if (
    !recipe.packagingMaterialLengthMm ||
    !recipe.packagingMaterialWidthMm ||
    !recipe.packagingMaterialHeightMm
  )
    return recipe.packagingMaterialCode
  return `${String(recipe.packagingMaterialLengthMm)} × ${String(recipe.packagingMaterialWidthMm)} × ${String(recipe.packagingMaterialHeightMm)}`
}
function progressLabel(station: PalletStation) {
  const cycle = station.currentCycle
  return cycle
    ? `${String(cycle.totalPlacedCount)}/${String(cycle.recipe.totalBoxes)} 箱 · ${String(cycle.currentLayer)}/${String(cycle.recipe.layerCount)} 层`
    : '—'
}
function dispatchLabel(station: PalletStation) {
  return station.dispatchMode === 'Locked' ? `锁定 · ${station.lockedMaterialCode ?? '待配置'}` : '自动认领'
}
function canOpenConfirmation(gate: typeof clearGate.value) {
  return gate.allowed || gate.code === 'RecentReauthenticationRequired'
}

async function refreshList() {
  const generation = ++listGeneration
  loading.value = true
  try {
    const result = await services.query.palletStations()
    if (generation === listGeneration) {
      stations.value = result
      error.value = ''
      const summary = result.find((station) => station.palletStationId === selectedId.value)
      if (summary && detail.value && summary.stateVersion !== detail.value.stateVersion)
        void refreshDetail(summary.palletStationId)
    }
  } catch (cause) {
    if (generation === listGeneration) error.value = formatCommandError(cause, '工位列表加载失败，请重试。')
  } finally {
    if (generation === listGeneration) loading.value = false
  }
}
async function refreshDetail(id: string) {
  const generation = ++detailGeneration
  loadingDetail.value = true
  try {
    const result = await services.query.palletStation(id)
    if (generation === detailGeneration && selectedId.value === id) detail.value = result
  } catch (cause) {
    if (generation === detailGeneration)
      detailError.value = formatCommandError(cause, '工位详情加载失败，请重试。')
  } finally {
    if (generation === detailGeneration) loadingDetail.value = false
  }
}
function openDetail(id: string) {
  selectedId.value = id
  detail.value = null
  detailError.value = ''
  layer.value = 1
  material.value = ''
  void refreshDetail(id)
}
function closeDetail() {
  selectedId.value = null
  detail.value = null
  detailGeneration += 1
}
function openEditor(mode: 'register' | 'configure') {
  const station = mode === 'configure' ? detail.value : null
  Object.assign(
    form,
    station
      ? {
          palletStationId: station.palletStationId,
          routeDomain: station.routeDomain,
          zoneName: station.zoneName,
          displayOrder: station.displayOrder,
          isEnabled: station.isEnabled,
          dispatchMode: station.dispatchMode,
          lockedMaterialCode: station.lockedMaterialCode,
        }
      : defaultConfig,
  )
  detailError.value = ''
  editor.value = mode
}
type StationCommand =
  | 'Station.Register'
  | 'Station.UpdateConfig'
  | 'Station.SetPalletPresence'
  | 'Pallet.StartCycle'
  | 'Pallet.RequestClear'
  | 'Pallet.ConfirmCleared'
async function runCommand(type: StationCommand, payload: object, expected?: number, reason?: string) {
  if (busy.value) return
  busy.value = true
  detailError.value = ''
  notice.value = ''
  try {
    await services.auth.refreshAntiforgery()
    await submitAndReconcile(
      services,
      type,
      {
        commandId: createUuid(),
        payload,
        clientTimestamp: new Date().toISOString(),
        ...(expected === undefined ? {} : { expectedVersion: expected }),
        ...(reason ? { reason } : {}),
      },
      {
        prerequisites: {
          targetStateEvidence: true,
          goodFreshDeviceEvidence: type === 'Pallet.ConfirmCleared',
        },
      },
    )
    editor.value = null
    confirmation.value = null
    notice.value = '工位操作已完成。'
    await refreshList()
    if (selectedId.value) await refreshDetail(selectedId.value)
  } catch (cause) {
    detailError.value = formatCommandError(cause, '工位操作失败，请核对工位状态。')
  } finally {
    busy.value = false
  }
}
function saveConfig() {
  if (configDisabled.value) return
  void runCommand(
    editor.value === 'register' ? 'Station.Register' : 'Station.UpdateConfig',
    { ...form },
    editor.value === 'register' ? undefined : detail.value?.stateVersion,
  )
}
function setPresence(reason: string) {
  const station = detail.value
  if (station)
    void runCommand(
      'Station.SetPalletPresence',
      { palletStationId: station.palletStationId, isPalletPresent: !station.isPalletPresent },
      station.stateVersion,
      reason,
    )
}
function startCycle() {
  const station = detail.value
  if (station && material.value.trim())
    void runCommand(
      'Pallet.StartCycle',
      { palletStationId: station.palletStationId, finishedMaterialCode: material.value.trim() },
      station.stateVersion,
    )
}
function clearPallet(reason: string) {
  const station = detail.value
  if (!station) return
  const payload = { palletStationId: station.palletStationId }
  if (confirmation.value === 'presence') setPresence(reason)
  else if (confirmation.value === 'request')
    void runCommand('Pallet.RequestClear', payload, station.stateVersion, reason)
  else
    void runCommand(
      'Pallet.ConfirmCleared',
      { ...payload, physicalPalletAbsentConfirmed: true, plcResult: '操作员确认托盘已移走' },
      station.stateVersion,
      reason,
    )
}

watch(() => runtime.palletProjectionRevision, refreshList)
watch(
  () => runtime.live,
  (live, previous) => {
    if (live || previous === undefined) {
      void refreshList()
      if (selectedId.value) void refreshDetail(selectedId.value)
    }
  },
  { immediate: true },
)
</script>

<template>
  <div class="production-page">
    <header class="production-header">
      <h1>生产管理</h1>
      <IndustrialButton
        variant="primary"
        :disabled="!registerGate.allowed"
        :disabled-reason="registerGate.disabledReason"
        @click="openEditor('register')"
        >新增扩展工位</IndustrialButton
      >
    </header>
    <OverviewKpiGrid :cards="cards" />

    <section class="card production-panel" aria-label="托盘工位">
      <div class="production-toolbar">
        <label
          >工区
          <select v-model="zone">
            <option value="">全部工区</option>
            <option v-for="item in zones" :key="item">{{ item }}</option>
          </select></label
        >
        <label
          >状态
          <select v-model="state">
            <option value="">全部状态</option>
            <option v-for="(label, id) in states" :key="id" :value="id">{{ label }}</option>
          </select></label
        >
        <label class="keyword">搜索 <input v-model="keyword" placeholder="工位、成品或配方" /></label>
        <div class="view-switch" role="group" aria-label="工位视图">
          <IndustrialButton
            size="compact"
            :variant="view === 'matrix' ? 'primary' : 'default'"
            :aria-pressed="view === 'matrix'"
            @click="view = 'matrix'"
            >可视化矩阵</IndustrialButton
          >
          <IndustrialButton
            size="compact"
            :variant="view === 'table' ? 'primary' : 'default'"
            :aria-pressed="view === 'table'"
            @click="view = 'table'"
            >高密度列表</IndustrialButton
          >
        </div>
      </div>
      <p v-if="error" class="production-message" role="alert">
        {{ error }} <IndustrialButton size="compact" @click="refreshList">重试</IndustrialButton>
      </p>
      <p v-if="notice" class="production-message" role="status">{{ notice }}</p>
      <p v-if="!filtered.length" class="production-message">
        {{ loading ? '正在加载工位…' : '没有符合条件的工位' }}
      </p>
      <div v-else-if="view === 'matrix'" class="station-matrix">
        <button
          v-for="station in filtered"
          :key="station.palletStationId"
          class="station-card"
          type="button"
          @click="openDetail(station.palletStationId)"
        >
          <div class="station-heading">
            <strong class="mono">{{ station.palletStationId }}</strong>
            <StatusTag
              :tone="
                station.state === 'Active'
                  ? 'success'
                  : station.state === 'Full' || station.state === 'Clearing'
                    ? 'warning'
                    : 'neutral'
              "
              :label="statusLabel(station)"
            />
          </div>
          <div class="station-subtitle">
            {{ station.zoneName }} · {{ routes[station.routeDomain] }} · {{ presenceLabel(station) }}
          </div>
          <dl>
            <dt>成品</dt>
            <dd>{{ materialLabel(station) }}</dd>
            <dt>箱规</dt>
            <dd class="mono">{{ cartonLabel(station) }}</dd>
            <dt>配方</dt>
            <dd class="mono">{{ station.currentCycle?.recipe.recipeCode ?? '—' }}</dd>
            <dt>进度</dt>
            <dd class="mono">{{ progressLabel(station) }}</dd>
            <dt>调度</dt>
            <dd>{{ dispatchLabel(station) }}</dd>
          </dl>
        </button>
      </div>
      <DataTable
        v-else
        class="station-table"
        label="托盘工位列表"
        wrap-cells
        :columns="columns"
        :rows="rows"
        row-key="id"
      >
        <template #cell-id="{ row }"
          ><IndustrialButton size="dense" class="mono" @click="openDetail(row.id)">{{
            row.id
          }}</IndustrialButton></template
        >
        <template #cell-carton="{ row }"
          ><span class="mono">{{ row.carton }}</span></template
        >
        <template #cell-recipe="{ row }"
          ><span class="mono">{{ row.recipe }}</span></template
        >
        <template #cell-progress="{ row }"
          ><span class="mono">{{ row.progress }}</span></template
        >
      </DataTable>
    </section>

    <Teleport to="body">
      <div
        v-if="selectedId && !editor"
        class="panel-backdrop"
        :style="panelStyle"
        data-keyboard-dismiss-on-click
        @click.self="closeDetail"
      >
        <aside
          class="station-drawer"
          role="dialog"
          aria-modal="true"
          aria-label="工位详情"
          @keydown.esc="closeDetail"
        >
          <header class="production-header">
            <h2>
              工位 <span class="mono">{{ selectedId }}</span>
            </h2>
            <IndustrialButton size="compact" @click="closeDetail">关闭</IndustrialButton>
          </header>
          <p v-if="detailError && !confirmation" role="alert">{{ detailError }}</p>
          <p v-if="loadingDetail && !detail" role="status">正在读取工位详情…</p>
          <template v-if="detail">
            <p>
              {{ detail.zoneName }} · {{ routes[detail.routeDomain] }} · {{ statusLabel(detail) }} ·
              {{ presenceLabel(detail) }}
            </p>
            <div v-if="detail.state === 'Empty'" class="station-actions">
              <IndustrialButton
                size="compact"
                :disabled="!configGate.allowed"
                :disabled-reason="configGate.disabledReason"
                @click="openEditor('configure')"
                >工位配置</IndustrialButton
              >
              <IndustrialButton
                size="compact"
                :disabled="!canOpenConfirmation(presenceGate)"
                :disabled-reason="presenceGate.disabledReason"
                :busy="busy"
                @click="confirmation = 'presence'"
                >{{ detail.isPalletPresent ? '取消空盘就绪' : '确认空盘就绪' }}</IndustrialButton
              >
              <form
                v-if="detail.isPalletPresent && detail.isEnabled"
                class="start-form"
                @submit.prevent="startCycle"
              >
                <label
                  >成品编码 <input v-model="material" maxlength="128" placeholder="输入成品物料编码"
                /></label>
                <IndustrialButton
                  type="submit"
                  size="compact"
                  variant="primary"
                  :disabled="!startGate.allowed || !material.trim()"
                  :disabled-reason="startGate.disabledReason"
                  :busy="busy"
                  >指定成品开工</IndustrialButton
                >
              </form>
            </div>
            <template v-if="detail.currentCycle">
              <dl>
                <dt>成品</dt>
                <dd>{{ materialLabel(detail) }}</dd>
                <dt>配方</dt>
                <dd class="mono">{{ detail.currentCycle.recipe.recipeCode }}</dd>
                <dt>纸箱规格</dt>
                <dd class="mono">{{ cartonLabel(detail) }}</dd>
                <dt>进度</dt>
                <dd class="mono">{{ progressLabel(detail) }}</dd>
              </dl>
              <IndustrialButton
                v-if="detail.state === 'Active' || detail.state === 'Full'"
                size="compact"
                :disabled="!canOpenConfirmation(clearGate)"
                :disabled-reason="clearGate.disabledReason"
                @click="confirmation = 'request'"
                >申请出垛清线</IndustrialButton
              >
              <IndustrialButton
                v-if="detail.state === 'Clearing'"
                size="compact"
                :disabled="!canOpenConfirmation(clearedGate)"
                :disabled-reason="clearedGate.disabledReason"
                @click="confirmation = 'confirm'"
                >确认托盘离位</IndustrialButton
              >
              <h3>层排布</h3>
              <label
                >层号
                <select v-model.number="layer">
                  <option v-for="index in detail.currentCycle.recipe.layerCount" :key="index" :value="index">
                    第 {{ index }} 层
                  </option>
                </select></label
              >
              <table class="layout-table">
                <thead>
                  <tr>
                    <th>箱位</th>
                    <th>横向（毫米）</th>
                    <th>纵向（毫米）</th>
                    <th>高度（毫米）</th>
                    <th>状态</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="position in layerPositions" :key="position.placementId">
                    <td>{{ position.globalSequence }}</td>
                    <td>{{ position.xMm }}</td>
                    <td>{{ position.yMm }}</td>
                    <td>{{ position.zMm }}</td>
                    <td>{{ placed.has(position.globalSequence) ? '已码放' : '待码放' }}</td>
                  </tr>
                </tbody>
              </table>
            </template>
          </template>
        </aside>
      </div>
      <div
        v-if="editor"
        class="panel-backdrop"
        :style="panelStyle"
        data-keyboard-dismiss-on-click
        @click.self="!busy && (editor = null)"
      >
        <form
          class="station-editor"
          role="dialog"
          aria-modal="true"
          :aria-label="editor === 'register' ? '新增扩展工位' : '工位配置'"
          @submit.prevent="saveConfig"
        >
          <h2>{{ editor === 'register' ? '新增扩展工位' : '工位配置' }}</h2>
          <div class="station-form">
            <label
              >工位号<input
                v-model="form.palletStationId"
                required
                maxlength="32"
                :readonly="editor === 'configure'"
            /></label>
            <label>工区<input v-model="form.zoneName" required maxlength="64" /></label>
            <label
              >执行域<select
                v-model="form.routeDomain"
                :disabled="editor === 'configure' && detail?.plcIndex != null"
              >
                <option v-for="(name, key) in routes" :key="key" :value="key">{{ name }}</option>
              </select></label
            >
            <label
              >显示顺序<input v-model.number="form.displayOrder" type="number" min="0" step="1" required
            /></label>
            <label
              >可用状态<select v-model="form.isEnabled">
                <option :value="true">启用</option>
                <option :value="false">停用</option>
              </select></label
            >
            <label
              >调度模式<select v-model="form.dispatchMode">
                <option value="Auto">自动认领</option>
                <option value="Locked">锁定成品</option>
              </select></label
            >
            <label v-if="form.dispatchMode === 'Locked'"
              >锁定成品编码<input v-model="form.lockedMaterialCode" required maxlength="128"
            /></label>
          </div>
          <p v-if="detailError" role="alert">{{ detailError }}</p>
          <div class="editor-actions">
            <IndustrialButton size="compact" :disabled="busy" @click="editor = null">取消</IndustrialButton>
            <IndustrialButton
              type="submit"
              size="compact"
              variant="primary"
              :disabled="configDisabled"
              :busy="busy"
              >保存</IndustrialButton
            >
          </div>
        </form>
      </div>
    </Teleport>
    <HighRiskConfirmDialog
      :open="confirmation !== null"
      :title="
        confirmation === 'presence'
          ? '确认空盘状态'
          : confirmation === 'request'
            ? '申请出垛清线'
            : '确认托盘离位'
      "
      :target="selectedId ?? ''"
      :current-state="detail ? statusLabel(detail) : ''"
      :impact="
        confirmation === 'presence'
          ? '请现场核对空托盘的实际状态。确认在位后工位才可开工。'
          : confirmation === 'request'
            ? '停止向此工位分配新纸箱。达到换托条件后才能移走托盘。'
            : '请确认原托盘已移走。清线后须重新确认空盘就绪。'
      "
      requires-reason
      requires-reauthentication
      :keyboard-inset="keyboardHeight"
      :external-error="detailError"
      :external-busy="busy"
      @close="confirmation = null"
      @confirm="clearPallet"
    />
  </div>
</template>

<style scoped>
.production-page,
.production-panel {
  min-width: 0;
  display: grid;
  gap: 12px;
}

.production-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 12px;
}

.production-header h1,
.production-header h2,
.station-editor h2 {
  margin: 0;
}

.production-toolbar {
  display: flex;
  align-items: end;
  gap: 10px;
  flex-wrap: wrap;
  padding: 12px;
}

.production-toolbar label,
.station-form label {
  display: grid;
  gap: 4px;
  min-width: 0;
}

.keyword {
  flex: 1 1 12rem;
}

.view-switch,
.station-actions,
.editor-actions,
.start-form {
  display: flex;
  align-items: end;
  gap: 8px;
  flex-wrap: wrap;
}

.production-message {
  padding: 0 12px;
}

.station-matrix {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(min(100%, 220px), 1fr));
  gap: 10px;
  padding: 0 12px 12px;
}

.station-card {
  min-width: 0;
  text-align: start;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  color: inherit;
  border-radius: 4px;
  padding: 12px;
  cursor: pointer;
}

.station-card:hover {
  border-color: var(--dps-primary);
}

.station-heading {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.station-subtitle {
  color: var(--dps-muted);
  margin: 6px 0;
}

dl {
  display: grid;
  grid-template-columns: max-content minmax(0, 1fr);
  gap: 4px 10px;
}

dt {
  color: var(--dps-muted);
}

dd {
  margin: 0;
  overflow-wrap: anywhere;
}

.station-table {
  min-width: 0;
}

.panel-backdrop {
  position: fixed;
  inset: 0;
  z-index: 100;
  display: flex;
  justify-content: end;
  background: var(--dps-overlay, rgb(0 0 0 / 35%));
}

.station-drawer,
.station-editor {
  background: var(--dps-surface);
  color: var(--dps-ink);
  min-width: 0;
  padding: 18px;
  overflow: auto;
}

.station-drawer {
  width: min(100%, 600px);
}

.station-editor {
  margin: clamp(12px, 6vh, 48px) auto auto;
  width: min(calc(100% - 28px), 530px);
  max-height: calc(100% - 64px);
  border-radius: 4px;
}

.station-form {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
  margin: 14px 0;
}

.station-form input,
.station-form select,
.production-toolbar input,
.production-toolbar select,
.start-form input,
.station-drawer select {
  min-width: 0;
  max-width: 100%;
  box-sizing: border-box;
  height: var(--dps-input-height, 36px);
}

.editor-actions {
  justify-content: end;
}

.layout-table {
  width: 100%;
  border-collapse: collapse;
  margin-top: 12px;
  table-layout: fixed;
}

.layout-table th,
.layout-table td {
  text-align: start;
  padding: 7px;
  border-bottom: 1px solid var(--dps-border);
  overflow-wrap: anywhere;
}

.layout-table td {
  font-family: var(--dps-font-mono);
}

.mono {
  font-family: var(--dps-font-mono);
}
</style>
