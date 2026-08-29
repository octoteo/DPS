<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useServices } from '@/app/use-services'
import ConnectionBadge from '@/components/ConnectionBadge.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { PalletStation, PalletStationState } from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'

const services = useServices()
const runtime = useRuntimeStore()
const focus = ref<'all' | 's1' | 's2' | 'core'>('all')
const cadOverlay = ref(false)
const selected = ref<string | null>(null)
const stations = ref<PalletStation[]>([])
const loading = ref(false)
const error = ref<string | null>(null)
let requestGeneration = 0

interface LayoutStation {
  id: string
  state: PalletStationState
  placedCount: number
  layer: number | null
  recipeVersionId: string | null
  version: number
}

const layoutStations = computed<LayoutStation[]>(() =>
  stations.value.map((station) => ({
    id: station.palletStationId,
    state: station.state,
    placedCount: station.currentCycle?.totalPlacedCount ?? 0,
    layer: station.currentCycle?.currentLayer ?? null,
    recipeVersionId: station.currentCycle?.recipe.recipeVersionId ?? null,
    version: station.stateVersion,
  })),
)
const selectedStation = computed(
  () => layoutStations.value.find((station) => station.id === selected.value) ?? null,
)
const viewBox = computed(() => {
  if (focus.value === 's1') return '0 70 720 390'
  if (focus.value === 's2') return '430 100 650 330'
  if (focus.value === 'core') return '720 100 930 340'
  return '0 0 1973 532'
})

// 全线纯 2D（R10）：2D 是唯一生产视图，3D 能力已按交接边界收敛移除。
const stateTone = computed<'success' | 'warning' | 'danger'>(() => {
  const state = selectedStation.value?.state
  if (state === 'Blocked') return 'danger'
  if (state === 'Active' || state === 'Clearing' || state === 'Reconciling') return 'warning'
  return 'success'
})

function stationPosition(index: number): { x: number; y: number } {
  const column = index % 10
  const row = index < 10 ? 0 : 1
  return { x: 830 + column * 78, y: row === 0 ? 160 : 345 }
}

onMounted(() => void loadStations())
onBeforeUnmount(() => {
  requestGeneration += 1
})
watch(
  () => runtime.palletProjectionRevision,
  () => void loadStations(),
)

async function loadStations(): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  try {
    const projection = await services.query.palletStations()
    if (generation !== requestGeneration) return
    stations.value = projection
    error.value = null
  } catch {
    if (generation === requestGeneration) error.value = 'PalletStation Query 失败，布局以最后投影为准'
  } finally {
    if (generation === requestGeneration) loading.value = false
  }
}
</script>

<template>
  <div class="layout-page">
    <header class="layout-toolbar">
      <div class="segmented">
        <button class="active" type="button">2D 生产布局</button>
      </div>
      <div class="segmented">
        <button
          v-for="item in [
            { id: 'all', label: '全线' },
            { id: 's1', label: 'S1检测/NG' },
            { id: 's2', label: 'S2分流' },
            { id: 'core', label: '码垛核心' },
          ]"
          :key="item.id"
          :class="{ active: focus === item.id }"
          type="button"
          @click="focus = item.id as typeof focus"
        >
          {{ item.label }}
        </button>
      </div>
      <IndustrialButton variant="ghost" @click="cadOverlay = !cadOverlay">
        {{ cadOverlay ? '关闭图纸对照' : '图纸对照' }}
      </IndustrialButton>
      <span class="layout-toolbar__note"><b>1973×532</b> HMI CAD 坐标 · 不用于生产 XYZR</span>
      <span class="grow" /><StatusTag
        :tone="runtime.live ? 'success' : 'danger'"
        :label="runtime.clientState"
      />
    </header>
    <div class="layout-body">
      <section class="layout-viewport">
        <div class="svg-stage">
          <img v-if="cadOverlay" src="/assets/plant-layout-reference.png" alt="现场布局参考图" />
          <svg :viewBox="viewBox" role="img" aria-label="DPS 1973×532 全线数字化布局">
            <g class="plant-base">
              <rect x="65" y="204" width="182" height="30" rx="2" class="conveyor" />
              <path d="M 247 219 C 340 219 350 98 447 98 H 642 V 218" class="conveyor-line" />
              <rect x="435" y="78" width="125" height="40" class="machine" />
              <text x="497" y="102">包装/前处理</text>
              <rect x="440" y="198" width="88" height="55" class="station s1" />
              <text x="484" y="229">S1</text>
              <rect x="430" y="340" width="100" height="70" class="station ng" />
              <text x="480" y="377">NG</text>
              <rect x="625" y="191" width="86" height="64" class="station s2" />
              <text x="668" y="227">S2</text>
              <rect x="708" y="204" width="998" height="42" rx="5" class="main-conveyor" />
              <path d="M740 225H1660" class="belt-line" />
              <rect x="785" y="120" width="807" height="300" class="pallet-zone" />
              <text x="805" y="140">码垛核心 · 20 托盘工位</text>
              <rect x="914" y="135" width="28" height="310" class="robot-rail robot-rail--one" />
              <rect x="1217" y="135" width="28" height="310" class="robot-rail robot-rail--two" />
              <circle cx="928" cy="225" r="33" class="robot-head robot-head--one" />
              <circle cx="1231" cy="225" r="33" class="robot-head robot-head--two" />
              <text x="928" y="155">Robot1</text>
              <text x="1231" y="155">Robot2</text>
              <rect x="1600" y="95" width="310" height="330" class="manual-zone" />
              <text x="1755" y="260">人工码垛区域</text>
              <path d="M1706 225H1865" class="belt-line" />
              <path d="M1880 225l-22-12v24z" class="flow-arrow" />
            </g>
            <g
              v-for="(station, index) in layoutStations"
              :key="station.id"
              class="pallet-object"
              role="button"
              tabindex="0"
              @click="selected = station.id"
              @keydown.enter="selected = station.id"
            >
              <rect
                :x="stationPosition(index).x"
                :y="stationPosition(index).y"
                width="58"
                height="54"
                rx="3"
                :class="[
                  `pallet pallet--${station.state.toLowerCase()}`,
                  { selected: selected === station.id },
                ]"
              />
              <text :x="stationPosition(index).x + 29" :y="stationPosition(index).y + 21">
                {{ station.id }}
              </text>
              <text
                :x="stationPosition(index).x + 29"
                :y="stationPosition(index).y + 39"
                class="pallet-count"
              >
                {{ station.placedCount }}
              </text>
            </g>
          </svg>
          <div class="legend">
            <span><i class="good" />正常物流</span><span><i class="ng-dot" />NG</span
            ><span><i class="upper" />UPPER</span><span><i class="lower" />LOWER</span
            ><span v-if="loading">投影加载中…</span><span v-if="error" class="legend-error">{{ error }}</span>
          </div>
        </div>
      </section>
      <aside class="layout-detail">
        <template v-if="selectedStation">
          <h2>{{ selectedStation.id }}</h2>
          <p class="eyebrow">PALLET STATION · SERVER PROJECTION</p>
          <dl>
            <dt>状态</dt>
            <dd>
              <StatusTag :tone="stateTone" :label="selectedStation.state" />
            </dd>
            <dt>已码放</dt>
            <dd class="mono">{{ selectedStation.placedCount }}</dd>
            <dt>当前层</dt>
            <dd class="mono">{{ selectedStation.layer ?? '—' }}</dd>
            <dt>RecipeVersion</dt>
            <dd class="mono">
              {{ selectedStation.recipeVersionId ?? '未绑定' }}
            </dd>
            <dt>Version</dt>
            <dd class="mono">
              {{ selectedStation.version }}
            </dd>
          </dl>
          <p class="boundary-note">这里只展示 Server 投影。换板、释放或恢复必须通过 Command API。</p>
        </template>
        <template v-else>
          <h2>现场布局</h2>
          <p class="eyebrow">PLANT LAYOUT · HMI CAD COORDINATE</p>
          <p>
            全线纯 2D 生产视图；托盘工位状态来自 Server Query/Realtime 投影。生产世界坐标和 XYZR
            与此图绝对隔离。
          </p>
          <dl>
            <dt>生产主视图</dt>
            <dd>2D · P0 · 唯一视图</dd>
            <dt>S1</dt>
            <dd>扫码 + 称重 → CONTINUE / NG</dd>
            <dt>S2</dt>
            <dd>扫码 → UPPER / LOWER</dd>
            <dt>码垛核心</dt>
            <dd>20 工位 · Robot1/Robot2</dd>
          </dl>
        </template>
        <div class="health-stack">
          <ConnectionBadge
            v-for="device in runtime.snapshot?.devices.slice(0, 3) ?? []"
            :key="device.deviceId"
            :device="device"
          />
        </div>
      </aside>
    </div>
  </div>
</template>

<style scoped>
.layout-page {
  height: 100%;
  min-height: 620px;
  display: grid;
  grid-template-rows: auto 1fr;
  background: var(--dps-bg);
}

.layout-toolbar {
  display: flex;
  align-items: center;
  gap: 8px;
  min-height: 50px;
  padding: 6px 10px;
  background: var(--dps-surface);
  border-bottom: 1px solid var(--dps-border);
}

.segmented {
  display: flex;
}

.segmented button {
  min-height: 34px;
  padding: 0 11px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-right: 0;
}

.segmented button:first-child {
  border-radius: 4px 0 0 4px;
}

.segmented button:last-child {
  border-right: 1px solid var(--dps-border);
  border-radius: 0 4px 4px 0;
}

.segmented button.active {
  color: #fff;
  background: var(--dps-primary);
}

.layout-toolbar__note {
  color: var(--dps-muted);
  font-size: 10px;
}

.grow {
  flex: 1;
}

.layout-body {
  min-height: 0;
  display: grid;
  grid-template-columns: 1fr 330px;
}

.layout-viewport {
  min-width: 0;
  min-height: 0;
  position: relative;
  overflow: hidden;
}

.svg-stage {
  width: 100%;
  height: 100%;
  position: relative;
}

.svg-stage > img {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  object-fit: contain;
  opacity: 0.35;
  filter: saturate(0.3);
}

.svg-stage svg {
  width: 100%;
  height: 100%;
  position: relative;
}

.plant-base text,
.pallet-object text {
  fill: var(--dps-text);
  text-anchor: middle;
  font: 11px var(--dps-font-body);
  pointer-events: none;
}

.conveyor {
  fill: #757f84;
  stroke: #48545a;
}

.conveyor-line,
.belt-line {
  fill: none;
  stroke: #69757a;
  stroke-width: 24;
}

.belt-line {
  stroke: #b7bfc0;
  stroke-width: 3;
  stroke-dasharray: 20 12;
}

.machine {
  fill: #c8c5bc;
  stroke: #858077;
}

.station {
  stroke: #65706c;
  stroke-width: 2;
}

.s1 {
  fill: #6fa27f;
}

.s2 {
  fill: #4c91b2;
}

.ng {
  fill: #c84d57;
}

.main-conveyor {
  fill: #657078;
  stroke: #3d484d;
  stroke-width: 2;
}

.pallet-zone {
  fill: rgb(240 234 218 / 45%);
  stroke: #8d8a80;
}

.robot-rail {
  fill: #606a70;
}

.robot-head--one {
  fill: #b8860b;
  stroke: #9a0010;
  stroke-width: 4;
}

.robot-head--two {
  fill: #b8860b;
  stroke: #397ba4;
  stroke-width: 4;
}

.manual-zone {
  fill: rgb(83 139 92 / 8%);
  stroke: #4b9865;
}

.flow-arrow {
  fill: var(--dps-warning);
}

.pallet {
  fill: #d4c4a3;
  stroke: #8a785c;
  stroke-width: 1.5;
}

.pallet--active {
  fill: #e1bd4b;
}

.pallet--full {
  fill: #72ac89;
}

.pallet--blocked {
  fill: #d65a66;
}

.pallet--clearing {
  fill: #c8a25c;
}

.pallet--reconciling {
  fill: #8f7fb2;
}

.pallet.selected {
  stroke: var(--dps-info);
  stroke-width: 5;
}

.pallet-count {
  font: 8px var(--dps-font-mono) !important;
}

.legend {
  position: absolute;
  left: 12px;
  bottom: 12px;
  display: flex;
  gap: 12px;
  padding: 7px 10px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  font-size: 10px;
}

.legend span {
  display: flex;
  align-items: center;
  gap: 4px;
}

.legend i {
  width: 15px;
  height: 4px;
  background: var(--dps-success);
}

.legend .ng-dot {
  background: var(--dps-danger);
}

.legend .upper {
  background: var(--dps-info);
}

.legend .lower {
  background: var(--dps-primary);
}

.legend-error {
  color: var(--dps-danger);
}

.layout-detail {
  padding: 16px;
  overflow-y: auto;
  background: var(--dps-surface);
  border-left: 1px solid var(--dps-border);
}

.layout-detail h2 {
  margin: 0;
  font: 800 21px var(--dps-font-display);
}

.eyebrow {
  color: var(--dps-muted);
  font: 9px var(--dps-font-mono);
  letter-spacing: 0.06em;
}

.layout-detail dl {
  display: grid;
  grid-template-columns: 110px 1fr;
  margin-top: 20px;
}

.layout-detail dt,
.layout-detail dd {
  min-height: 42px;
  margin: 0;
  padding: 10px 0;
  border-bottom: 1px solid var(--dps-border);
}

.layout-detail dt {
  color: var(--dps-muted);
}

.layout-detail dd {
  text-align: right;
}

.boundary-note {
  padding: 10px;
  background: var(--dps-surface-2);
  border-left: 3px solid var(--dps-info);
  font-size: 11px;
  line-height: 1.6;
}

.health-stack {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  margin-top: 16px;
}

@media (width <= 1200px) {
  .layout-body {
    grid-template-columns: 1fr 270px;
  }

  .layout-toolbar__note {
    display: none;
  }
}
</style>
