<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { useServices } from '@/app/use-services'
import ConnectionBadge from '@/components/ConnectionBadge.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { PalletStation, PalletStationState } from '@/contracts/production'
import { usePreferencesStore } from '@/stores/preferences.store'
import { useRuntimeStore } from '@/stores/runtime.store'
import {
  FOCUS_VIEWBOX,
  getPalletGeometry,
  type FocusZone,
  type SelectedObjectPayload,
} from './plant-model'
import { PlantScene3D, type Station3DState } from './PlantScene3D'

const services = useServices()
const runtime = useRuntimeStore()
const preferences = usePreferencesStore()
const router = useRouter()

// 视图模式与控制
const layoutMode = ref<'2d' | '3d'>('2d')
const focus = ref<FocusZone>('all')
const cadOverlay = ref(false)
const selectedObject = ref<SelectedObjectPayload | null>(null)
const hoveredObject = ref<SelectedObjectPayload | null>(null)

// 3D 渲染控制
const canvas3dRef = ref<HTMLCanvasElement | null>(null)
let scene3d: PlantScene3D | null = null
const webglAvailable = ref(true)

// 托盘工位数据
const stations = ref<PalletStation[]>([])
const loading = ref(false)
const error = ref<string | null>(null)
let requestGeneration = 0

interface LayoutStation {
  id: string
  numId: string
  state: PalletStationState
  placedCount: number
  layer: number | null
  recipeName: string | null
  recipeCode: string | null
}

const layoutStations = computed<LayoutStation[]>(() => {
  return stations.value.map((st, index) => {
    const num = index + 1
    const padId = `P${String(num).padStart(2, '0')}`
    return {
      id: st.palletStationId || padId,
      numId: padId,
      state: st.state,
      placedCount: st.currentCycle?.totalPlacedCount ?? 0,
      layer: st.currentCycle?.currentLayer ?? null,
      recipeName: st.currentCycle?.recipe.recipeName ?? null,
      recipeCode: st.currentCycle?.recipe.recipeCode ?? null,
    }
  })
})

const viewBox = computed(() => FOCUS_VIEWBOX[focus.value])

function getStationGeometry(index: number) {
  return getPalletGeometry(index)
}

function palletStateClass(state: PalletStationState): string {
  switch (state) {
    case 'Active':
      return 'running'
    case 'Full':
      return 'full'
    case 'Blocked':
      return 'fault'
    case 'Clearing':
    case 'Reconciling':
      return 'early'
    default:
      return 'idle'
  }
}

function palletStateLabel(state: PalletStationState): string {
  switch (state) {
    case 'Active':
      return '码垛中'
    case 'Full':
      return '满托待取'
    case 'Blocked':
      return '故障锁定'
    case 'Clearing':
      return '清理中'
    case 'Reconciling':
      return '对账中'
    case 'Empty':
      return '空闲待料'
    default:
      return '就绪'
  }
}

function palletStateTone(state: PalletStationState): 'success' | 'warning' | 'danger' | 'info' {
  switch (state) {
    case 'Active':
    case 'Clearing':
    case 'Reconciling':
      return 'warning'
    case 'Full':
      return 'success'
    case 'Blocked':
      return 'danger'
    default:
      return 'info'
  }
}

// 选中对象统一处理器
function selectStation(st: LayoutStation) {
  selectedObject.value = {
    id: st.numId,
    kind: 'station',
    label: `托盘工位 ${st.numId}`,
    stateTone: palletStateTone(st.state),
    stateText: palletStateLabel(st.state),
    data: {
      stationId: st.id,
      placedCount: st.placedCount,
      layer: st.layer,
      recipeName: st.recipeName,
      recipeCode: st.recipeCode,
      zone: Number(st.numId.replace(/\D/g, '')) <= 10 ? '上排工位 (服务机器人: Robot 1)' : '下排工位 (服务机器人: Robot 2)',
    },
  }
}

function selectEquipment(id: string, label: string, kind: 'equipment' | 'pick' | 'robot' | 'zone' = 'equipment') {
  let tone: 'success' | 'warning' | 'danger' | 'info' = 'success'
  let stateText = '在线运行'
  const data: Record<string, unknown> = {}

  if (id === 'S1') {
    stateText = '自动称重/扫码/NG质检门禁'
    data.barcode = 'RF2666612381289'
    data.grossWeight = '21.39 kg'
    data.actualWeight = '21.42 kg'
    data.verdict = '正常放行 (CONTINUE)'
    data.camera = 'CAMERA-01 (就绪)'
    data.scale = 'SCALE-01 (已校准)'
  } else if (id === 'S2') {
    stateText = '扫码分流门禁'
    data.barcode = 'RF2666612381289'
    data.route = '上层分流 (UPPER)'
    data.camera = 'CAMERA-02 (就绪)'
    data.decision = '最终抓取点到箱后计算目标工位与坐标'
  } else if (id === 'LIFT-01') {
    stateText = '双层垂直提升'
    data.upper = 'UPPER 进料口对齐'
    data.lower = 'LOWER 直通对接'
  } else if (id === 'PICK-1') {
    stateText = '高位抓取点 · UPPER'
    tone = 'info'
    data.robot = 'Robot 1'
    data.flow = '上层物流输送'
  } else if (id === 'PICK-2') {
    stateText = '低位抓取点 · LOWER'
    tone = 'info'
    data.robot = 'Robot 2'
    data.flow = '下层物流输送'
  } else if (id === 'ROBOT-A') {
    stateText = 'Robot 1 龙门机械手'
    data.scope = '服务上排 P01~P10 及 UPPER 抓取点'
  } else if (id === 'ROBOT-B') {
    stateText = 'Robot 2 龙门机械手'
    data.scope = '服务下排 P11~P20 及 LOWER 抓取点'
  }

  selectedObject.value = {
    id,
    kind,
    label,
    stateTone: tone,
    stateText,
    data,
  }
}

// 3D 场景生命周期管理
function init3DScene() {
  if (!canvas3dRef.value) return
  if (!PlantScene3D.isSupported()) {
    webglAvailable.value = false
    return
  }
  webglAvailable.value = true
  scene3d?.destroy()
  scene3d = new PlantScene3D(canvas3dRef.value, {
    theme: preferences.theme === 'dark' ? 'dark' : 'light',
    onSelect: (payload) => {
      selectedObject.value = payload
    },
    onHover: (payload) => {
      hoveredObject.value = payload
    },
  })
  sync3DStations()
}

function sync3DStations() {
  if (!scene3d) return
  const stationPayloads: Station3DState[] = layoutStations.value.map((st) => ({
    id: st.numId,
    state: st.state,
    placedCount: st.placedCount,
    layer: st.layer,
  }))
  scene3d.updateStations(stationPayloads)
}

function switchView3D(preset: 'default' | 'top' | 'front' | 'side' | 'reset') {
  scene3d?.preset(preset)
}

function focusCurrentSelected() {
  if (selectedObject.value) {
    scene3d?.focus(selectedObject.value.id)
  }
}

watch(layoutMode, async (next) => {
  if (next === '3d') {
    await nextTick()
    init3DScene()
  } else {
    scene3d?.destroy()
    scene3d = null
  }
})

watch(
  () => preferences.theme,
  (theme) => {
    if (layoutMode.value === '3d' && scene3d) {
      scene3d.setTheme(theme === 'dark' ? 'dark' : 'light')
    }
  },
)

watch(
  () => runtime.palletProjectionRevision,
  () => void loadStations(),
)

onMounted(() => {
  void loadStations()
})

onBeforeUnmount(() => {
  requestGeneration += 1
  scene3d?.destroy()
  scene3d = null
})

async function loadStations(): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  try {
    const projection = await services.query.palletStations()
    if (generation !== requestGeneration) return
    stations.value = projection
    error.value = null
    sync3DStations()
  } catch {
    if (generation === requestGeneration) {
      error.value = '托盘工位投影查询失败，界面保留当前最新状态'
    }
  } finally {
    if (generation === requestGeneration) {
      loading.value = false
    }
  }
}

function navigateTo(path: string) {
  void router.push(path)
}
</script>

<template>
  <div class="layout-page">
    <!-- 工业级顶部控制工具栏 -->
    <header class="layout-toolbar">
      <!-- 2D / 3D 模式切换分段控制器 -->
      <div class="segmented">
        <button
          :class="{ active: layoutMode === '2d' }"
          type="button"
          @click="layoutMode = '2d'"
        >
          2D 生产布局
        </button>
        <button
          :class="{ active: layoutMode === '3d' }"
          type="button"
          @click="layoutMode = '3d'"
        >
          3D 空间
        </button>
      </div>

      <!-- 2D 专属控制项：区域聚焦与图纸对照 -->
      <template v-if="layoutMode === '2d'">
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
            @click="focus = item.id as FocusZone"
          >
            {{ item.label }}
          </button>
        </div>
        <IndustrialButton
          :variant="cadOverlay ? 'primary' : 'ghost'"
          @click="cadOverlay = !cadOverlay"
        >
          {{ cadOverlay ? '已开启图纸对照' : '图纸对照' }}
        </IndustrialButton>
        <span class="layout-toolbar__note"><b>1973×532</b> 现场数字化 CAD 物理基线</span>
      </template>

      <!-- 3D 专属控制项：空间视角切换与复位 -->
      <template v-else>
        <div class="preset-group">
          <IndustrialButton variant="ghost" size="sm" @click="switchView3D('default')">生产视角</IndustrialButton>
          <IndustrialButton variant="ghost" size="sm" @click="switchView3D('top')">顶视</IndustrialButton>
          <IndustrialButton variant="ghost" size="sm" @click="switchView3D('front')">前视</IndustrialButton>
          <IndustrialButton variant="ghost" size="sm" @click="switchView3D('side')">侧视</IndustrialButton>
          <IndustrialButton variant="ghost" size="sm" @click="switchView3D('reset')">复位</IndustrialButton>
        </div>
        <span class="layout-toolbar__note">左键旋转 · 滚轮缩放 · 单击拾取对象</span>
      </template>

      <span class="grow" />

      <!-- 全局状态标识与刷新 -->
      <IndustrialButton variant="ghost" size="sm" @click="loadStations">
        刷新
      </IndustrialButton>
      <StatusTag
        :tone="runtime.live ? 'success' : 'danger'"
        :label="runtime.live ? '服务连接正常' : '已离线'"
      />
    </header>

    <!-- 主展示体：视口 + 右侧联动详情面板 -->
    <div class="layout-body">
      <!-- 视口展示区 -->
      <section class="layout-viewport">
        <!-- 2D 矢量生产视图 -->
        <div v-show="layoutMode === '2d'" class="svg-stage">
          <!-- CAD 底图对照层 (严密 1973x532 对齐) -->
          <img
            v-if="cadOverlay"
            src="/assets/plant-layout-reference.png"
            alt="现场 CAD 布局参考图"
            class="cad-reference-image"
          />

          <svg :viewBox="viewBox" role="img" aria-label="DPS 产线数字化生产图" class="plant-svg">
            <defs>
              <pattern id="rollersPattern" width="12" height="12" patternUnits="userSpaceOnUse">
                <rect width="12" height="12" fill="#727a7e" />
                <path d="M2 0v12M8 0v12" stroke="#d8dcdd" stroke-width="2" />
              </pattern>
              <marker id="arrowGreen" markerWidth="8" markerHeight="8" refX="7" refY="3" orient="auto">
                <path d="M0,0 L0,6 L7,3 z" fill="#3d9560" />
              </marker>
              <marker id="arrowRed" markerWidth="8" markerHeight="8" refX="7" refY="3" orient="auto">
                <path d="M0,0 L0,6 L7,3 z" fill="#c84d57" />
              </marker>
              <marker id="arrowBlue" markerWidth="8" markerHeight="8" refX="7" refY="3" orient="auto">
                <path d="M0,0 L0,6 L7,3 z" fill="#397ba4" />
              </marker>
              <marker id="arrowGold" markerWidth="8" markerHeight="8" refX="7" refY="3" orient="auto">
                <path d="M0,0 L0,6 L7,3 z" fill="#b38822" />
              </marker>
            </defs>

            <!-- 背景与文字标识层 -->
            <g class="plant-labels">
              <text x="340" y="35" class="zone-title">包装 / 前处理</text>
              <text x="765" y="116" class="zone-title">码垛核心 · 20 托盘工位</text>
              <text x="1730" y="202" class="zone-title">人工码垛区域</text>
            </g>

            <!-- 1. 前处理 U 型输送线 (CAD 锚点一比一) -->
            <g class="upstream-lines">
              <!-- NG 回收滚筒线 -->
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'NG-LINE' }"
                @click="selectEquipment('NG-LINE', 'NG 回收滚筒线')"
              >
                <rect class="conveyor-shell" x="118" y="130" width="154" height="45" rx="2" />
                <rect class="conveyor-inner" x="121" y="134" width="148" height="37" />
                <path class="flow-line-ng" d="M270 153 H132" marker-end="url(#arrowRed)" />
                <text x="135" y="121" class="mini-label danger-text">NG 回收滚筒线</text>
              </g>

              <!-- 左侧前处理纵向输送 -->
              <rect class="conveyor-shell" x="271" y="126" width="47" height="250" rx="2" />
              <rect class="conveyor-inner" x="276" y="130" width="37" height="242" opacity="0.9" />

              <!-- 前处理进料段 -->
              <rect class="conveyor-shell" x="271" y="369" width="47" height="163" rx="2" />
              <path d="M294 373 V528" stroke="#d8dcdd" stroke-width="2" stroke-dasharray="8 7" />

              <!-- 顶部包装输送段 -->
              <rect class="conveyor-shell" x="324" y="49" width="349" height="48" rx="2" />
              <rect class="conveyor-inner" x="329" y="54" width="339" height="38" />

              <!-- S2 前纵向输送 -->
              <rect class="conveyor-shell" x="624" y="82" width="48" height="199" rx="2" />
              <path d="M648 86 V277" stroke="#d8dcdd" stroke-width="2" stroke-dasharray="8 7" />

              <!-- 正常物流绿色流向线 -->
              <path class="flow-line-normal" d="M294 524 V362 V248 V132 Q294 66 360 66 H647 V225" marker-end="url(#arrowGreen)" opacity="0.75" />
            </g>

            <!-- 2. 包装工位设备 -->
            <g class="packaging-machines">
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'PACK-BUFFER' }"
                @click="selectEquipment('PACK-BUFFER', '打包缓存位')"
              >
                <rect class="machine-box" x="341" y="53" width="55" height="41" rx="2" />
                <text x="368" y="43" text-anchor="middle" class="mini-label">打包缓存位</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'CASE-SEALER' }"
                @click="selectEquipment('CASE-SEALER', '自动封箱工位')"
              >
                <rect class="machine-box" x="410" y="51" width="91" height="43" rx="2" />
                <text x="455" y="42" text-anchor="middle" class="mini-label">自动封箱工位</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'PACKER' }"
                @click="selectEquipment('PACKER', '自动打包工位')"
              >
                <rect class="machine-box" x="531" y="48" width="71" height="49" rx="2" />
                <text x="566" y="39" text-anchor="middle" class="mini-label">自动打包工位</text>
              </g>
            </g>

            <!-- 3. S1 质量门禁工位 -->
            <g class="s1-station">
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'S1' }"
                @click="selectEquipment('S1', 'S1 自动称重/扫码/NG工位')"
              >
                <rect class="machine-box ok" x="269" y="174" width="50" height="72" rx="2" />
                <text x="294" y="190" text-anchor="middle" class="device-title">S1</text>
                <text x="294" y="204" text-anchor="middle" class="mini-label">称重/扫码</text>
                <text x="294" y="218" text-anchor="middle" class="mini-label">NG剔除</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'SCALE-01' }"
                @click="selectEquipment('SCALE-01', 'SCALE-01 自动称重仪')"
              >
                <rect class="scale-box" x="276" y="220" width="36" height="20" rx="2" />
                <text x="294" y="233" text-anchor="middle" class="tiny-label">SCALE</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'CAMERA-01' }"
                @click="selectEquipment('CAMERA-01', 'CAMERA-01 二维码相机')"
              >
                <rect class="camera-box" x="321" y="201" width="49" height="23" rx="2" />
                <circle cx="329" cy="212" r="4" fill="#173e52" />
                <text x="346" y="215" text-anchor="middle" class="tiny-label">CAM-01</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'DESC-LIFT' }"
                @click="selectEquipment('DESC-LIFT', '下降提升机')"
              >
                <rect class="lift-box" x="259" y="290" width="68" height="72" rx="2" />
                <text x="293" y="321" text-anchor="middle" class="sub-label">下降提升机</text>
                <text x="293" y="338" text-anchor="middle" class="tiny-label">LEVEL</text>
              </g>
            </g>

            <!-- 4. S2 扫码分流与主双层提升机 -->
            <g class="s2-station">
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'S2' }"
                @click="selectEquipment('S2', 'S2 扫码分流工位')"
              >
                <rect class="machine-box ok" x="618" y="226" width="58" height="56" rx="2" />
                <text x="647" y="218" text-anchor="middle" class="device-title">S2 扫码分流</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'CAMERA-02' }"
                @click="selectEquipment('CAMERA-02', 'CAMERA-02 分流相机')"
              >
                <rect class="camera-box" x="626" y="237" width="44" height="24" rx="2" />
                <circle cx="634" cy="249" r="4" fill="#173e52" />
                <text x="651" y="252" text-anchor="middle" class="tiny-label">CAM-02</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'LIFT-01' }"
                @click="selectEquipment('LIFT-01', '主提升机 · UPPER/LOWER双层分流')"
              >
                <rect class="lift-box" x="659" y="226" width="65" height="60" rx="2" />
                <text x="691" y="251" text-anchor="middle" class="sub-label">主提升机</text>
                <text x="691" y="268" text-anchor="middle" class="tiny-label">双层分流</text>
              </g>
            </g>

            <!-- 5. 码垛核心区：主框架、双层主线、20托盘工位、抓取点、双机器人 -->
            <g class="palletizing-core">
              <!-- 龙门导轨与框架 -->
              <path class="gantry-rail" d="M725 132 H1521 M725 372 H1521" />
              <path class="gantry-frame" d="M725 132V372M966 132V372M1521 132V372" />

              <!-- 主输送线平面投影 (包含上层/下层物流流向) -->
              <rect class="conveyor-shell" x="724" y="236" width="1005" height="48" rx="1" />
              <rect class="conveyor-inner" x="729" y="241" width="995" height="38" />
              <path class="flow-line-upper" d="M722 248 H1705" marker-end="url(#arrowBlue)" />
              <path class="flow-line-lower" d="M722 272 H1705" marker-end="url(#arrowGold)" />

              <!-- 20 个托盘工位 (CAD 锚点精准定位) -->
              <g
                v-for="(st, idx) in layoutStations"
                :key="st.id"
                class="pallet-station-node"
                :class="[
                  `pallet--${palletStateClass(st.state)}`,
                  { selected: selectedObject?.id === st.numId },
                ]"
                role="button"
                tabindex="0"
                @click="selectStation(st)"
                @keydown.enter="selectStation(st)"
                @keydown.space.prevent="selectStation(st)"
              >
                <rect
                  class="station-rect"
                  :x="getStationGeometry(idx).x"
                  :y="getStationGeometry(idx).y"
                  :width="getStationGeometry(idx).w"
                  :height="getStationGeometry(idx).h"
                  rx="3"
                />
                <!-- 码垛进度指示条 -->
                <rect
                  class="station-progress-bar"
                  :x="getStationGeometry(idx).x"
                  :y="getStationGeometry(idx).y + getStationGeometry(idx).h - Math.min(1, st.placedCount / 30) * getStationGeometry(idx).h"
                  :width="getStationGeometry(idx).w"
                  :height="Math.min(1, st.placedCount / 30) * getStationGeometry(idx).h"
                />
                <text
                  :x="getStationGeometry(idx).x + getStationGeometry(idx).w / 2"
                  :y="getStationGeometry(idx).y + 25"
                  class="station-code"
                >
                  {{ st.numId }}
                </text>
                <text
                  :x="getStationGeometry(idx).x + getStationGeometry(idx).w / 2"
                  :y="getStationGeometry(idx).y + 46"
                  class="station-count"
                >
                  {{ st.placedCount }} 箱
                </text>
              </g>

              <!-- 最终抓取点 -->
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'PICK-1' }"
                @click="selectEquipment('PICK-1', 'Pick Point 1 · UPPER 抓取点', 'pick')"
              >
                <rect class="pick-box pick-upper" x="1138" y="237" width="84" height="21" rx="2" />
                <text x="1180" y="251" text-anchor="middle" class="tiny-label">Pick 1 · UPPER</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'PICK-2' }"
                @click="selectEquipment('PICK-2', 'Pick Point 2 · LOWER 抓取点', 'pick')"
              >
                <rect class="pick-box pick-lower" x="1138" y="261" width="84" height="21" rx="2" />
                <text x="1180" y="275" text-anchor="middle" class="tiny-label">Pick 2 · LOWER</text>
              </g>

              <!-- 双龙门机器人 -->
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'ROBOT-A' }"
                @click="selectEquipment('ROBOT-A', 'Robot 1 (龙门机器人)', 'robot')"
              >
                <rect class="robot-track" x="957" y="133" width="18" height="238" rx="2" />
                <rect class="robot-carriage" x="936" y="239" width="60" height="42" rx="3" />
                <text x="966" y="122" text-anchor="middle" class="robot-label">Robot 1</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'ROBOT-B' }"
                @click="selectEquipment('ROBOT-B', 'Robot 2 (龙门机器人)', 'robot')"
              >
                <rect class="robot-track" x="1366" y="133" width="18" height="238" rx="2" />
                <rect class="robot-carriage" x="1345" y="239" width="60" height="42" rx="3" />
                <text x="1375" y="122" text-anchor="middle" class="robot-label">Robot 2</text>
              </g>

              <!-- 叉车进出方向标线 -->
              <path d="M1168 126 V95 M1158 106 L1168 95 L1178 106" class="forklift-arrow" />
              <text x="1188" y="103" class="mini-label">叉车进出方向</text>
              <path d="M1082 377 V409 M1072 397 L1082 409 L1092 397" class="forklift-arrow" />

              <!-- 人工码垛区域 (现场物理空间保留) -->
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'MANUAL-ZONE' }"
                @click="selectEquipment('MANUAL-ZONE', '人工码垛区域 (物理保留)', 'zone')"
              >
                <rect class="manual-zone-rect" x="1558" y="107" width="415" height="238" />
                <text x="1755" y="205" text-anchor="middle" class="manual-title">人工码垛区域</text>
                <text x="1755" y="225" text-anchor="middle" class="manual-sub">保留现场图物理区域 · 不推断未确认旁路逻辑</text>
              </g>

              <!-- 实时流通纸箱示例 -->
              <g class="carton-node">
                <rect class="carton-rect" x="847" y="243" width="28" height="32" rx="2" />
                <text x="861" y="231" text-anchor="middle" class="tiny-label">BF-00981</text>
              </g>
              <g class="carton-node">
                <rect class="carton-rect" x="1268" y="243" width="28" height="32" rx="2" />
                <text x="1282" y="231" text-anchor="middle" class="tiny-label">BF-00977</text>
              </g>
            </g>
          </svg>

          <!-- 2D 图例与状态 -->
          <div class="legend">
            <span><i class="dot-normal" />正常物流</span>
            <span><i class="dot-ng" />NG 支路</span>
            <span><i class="dot-upper" />UPPER 上层</span>
            <span><i class="dot-lower" />LOWER 下层</span>
            <span v-if="loading" class="legend-note">状态同步中…</span>
            <span v-if="error" class="legend-error">{{ error }}</span>
          </div>
        </div>

        <!-- 3D 空间孪生视图 -->
        <div v-show="layoutMode === '3d'" class="three-stage">
          <canvas v-if="webglAvailable" ref="canvas3dRef" class="three-canvas" tabindex="0" />
          <div v-else class="webgl-fallback">
            <h3>3D 硬件加速不可用</h3>
            <p>当前运行环境未检测到 WebGL 渲染支持或 GPU 硬件加速已禁用。</p>
            <IndustrialButton variant="primary" @click="layoutMode = '2d'">返回 2D 数字化生产布局</IndustrialButton>
          </div>
          <!-- 3D 悬浮状态提示条 -->
          <div v-if="hoveredObject" class="scene-hover-tag">
            {{ hoveredObject.label }} · {{ hoveredObject.stateText }}
          </div>
        </div>
      </section>

      <!-- 右侧实时监控联动详情面板 -->
      <aside class="layout-detail">
        <!-- 1. 选中具体对象展示其业务上下文 -->
        <template v-if="selectedObject">
          <div class="detail-header">
            <h2>{{ selectedObject.label }}</h2>
            <StatusTag :tone="selectedObject.stateTone ?? 'info'" :label="selectedObject.stateText || '正常'" />
          </div>

          <!-- 托盘工位详情 -->
          <template v-if="selectedObject.kind === 'station'">
            <dl class="detail-list">
              <dt>当前状态</dt>
              <dd>
                <StatusTag :tone="selectedObject.stateTone ?? 'info'" :label="selectedObject.stateText || '就绪'" />
              </dd>
              <dt>已码放纸箱</dt>
              <dd class="mono-value">{{ selectedObject.data?.placedCount ?? 0 }} 箱</dd>
              <dt>当前层数</dt>
              <dd class="mono-value">{{ selectedObject.data?.layer ? `第 ${selectedObject.data.layer} 层` : '—' }}</dd>
              <dt>绑定配方</dt>
              <dd class="mono-value">
                {{ selectedObject.data?.recipeName || selectedObject.data?.recipeCode || '未绑定' }}
              </dd>
              <dt>作业区域</dt>
              <dd>{{ selectedObject.data?.zone }}</dd>
            </dl>
            <div class="action-row">
              <IndustrialButton variant="ghost" size="sm" @click="focusCurrentSelected">
                空间对焦
              </IndustrialButton>
              <IndustrialButton variant="default" size="sm" @click="navigateTo('/pallets')">
                托盘管理
              </IndustrialButton>
            </div>
            <p class="boundary-note">
              托盘换板、满托释放或异常恢复等副作用操作必须经由正式业务指令执行。
            </p>
          </template>

          <!-- 抓取点详情 -->
          <template v-else-if="selectedObject.kind === 'pick'">
            <dl class="detail-list">
              <dt>抓取点</dt>
              <dd class="mono-value">{{ selectedObject.id }}</dd>
              <dt>物流域</dt>
              <dd>{{ selectedObject.data?.flow }}</dd>
              <dt>服务机器人</dt>
              <dd>{{ selectedObject.data?.robot }}</dd>
              <dt>核心计算</dt>
              <dd>纸箱到箱后实时动态计算目标托盘与坐标</dd>
            </dl>
            <div class="action-row">
              <IndustrialButton variant="ghost" size="sm" @click="focusCurrentSelected">
                空间对焦
              </IndustrialButton>
            </div>
          </template>

          <!-- 设备详情 (S1 / S2 / 提升机等) -->
          <template v-else>
            <dl class="detail-list">
              <dt>设备编码</dt>
              <dd class="mono-value">{{ selectedObject.id }}</dd>
              <template v-if="selectedObject.id === 'S1'">
                <dt>当前条码</dt>
                <dd class="mono-value">{{ selectedObject.data?.barcode }}</dd>
                <dt>标准毛重</dt>
                <dd class="mono-value">{{ selectedObject.data?.grossWeight }}</dd>
                <dt>实际称重</dt>
                <dd class="mono-value">{{ selectedObject.data?.actualWeight }}</dd>
                <dt>质检判定</dt>
                <dd>{{ selectedObject.data?.verdict }}</dd>
              </template>
              <template v-else-if="selectedObject.id === 'S2'">
                <dt>扫码分流</dt>
                <dd class="mono-value">{{ selectedObject.data?.route }}</dd>
                <dt>分流决策</dt>
                <dd>{{ selectedObject.data?.decision }}</dd>
              </template>
              <template v-else-if="selectedObject.id === 'LIFT-01'">
                <dt>上层分流</dt>
                <dd>{{ selectedObject.data?.upper }}</dd>
                <dt>下层对接</dt>
                <dd>{{ selectedObject.data?.lower }}</dd>
              </template>
            </dl>
            <div class="action-row">
              <IndustrialButton variant="ghost" size="sm" @click="focusCurrentSelected">
                空间对焦
              </IndustrialButton>
              <IndustrialButton variant="default" size="sm" @click="navigateTo('/devices')">
                设备管理
              </IndustrialButton>
              <IndustrialButton variant="ghost" size="sm" @click="navigateTo('/diagnostics')">
                设备诊断
              </IndustrialButton>
            </div>
          </template>

          <IndustrialButton variant="ghost" size="sm" class="back-overview-btn" @click="selectedObject = null">
            返回全线总览
          </IndustrialButton>
        </template>

        <!-- 2. 未选中时展示产线全景总览 -->
        <template v-else>
          <h2>产线全景监控</h2>
          <p class="eyebrow">DIGITAL TWIN · REALTIME MONITORING</p>
          <p class="overview-desc">
            全线数字化生产看板与空间数字孪生。2D 布局严格对齐现场 CAD 锚点；3D 场景提供空间高度分层与实时码垛堆叠。
          </p>
          <dl class="detail-list">
            <dt>生产主视图</dt>
            <dd>2D 全线实时布局</dd>
            <dt>空间孪生</dt>
            <dd>3D 高度分层空间</dd>
            <dt>S1 质量门禁</dt>
            <dd>称重扫码 → 正常放行 / NG 剔除</dd>
            <dt>S2 分流门禁</dt>
            <dd>扫码分流 → UPPER / LOWER</dd>
            <dt>核心码垛</dt>
            <dd>20 托盘工位 · 双龙门机器人</dd>
          </dl>

          <div class="health-header">核心设备在线状态</div>
          <div class="health-stack">
            <ConnectionBadge
              v-for="device in runtime.snapshot?.devices.slice(0, 4) ?? []"
              :key="device.deviceId"
              :device="device"
            />
          </div>
        </template>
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
  padding: 6px 12px;
  background: var(--dps-surface);
  border-bottom: 1px solid var(--dps-border);
}

.segmented {
  display: flex;
}

.segmented button {
  min-height: 34px;
  padding: 0 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-right: 0;
  color: var(--dps-text);
  font: 12px var(--dps-font-body);
  cursor: pointer;
  transition: all 0.15s ease;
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
  border-color: var(--dps-primary);
}

.preset-group {
  display: flex;
  gap: 4px;
}

.layout-toolbar__note {
  color: var(--dps-muted);
  font-size: 11px;
}

.grow {
  flex: 1;
}

.layout-body {
  min-height: 0;
  display: grid;
  grid-template-columns: 1fr 340px;
}

.layout-viewport {
  min-width: 0;
  min-height: 0;
  position: relative;
  overflow: hidden;
  background: var(--dps-canvas-bg, #171b1e);
}

/* 2D 舞台与 SVG 样式 */
.svg-stage {
  width: 100%;
  height: 100%;
  position: relative;
  overflow: hidden;
}

.cad-reference-image {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  object-fit: fill;
  opacity: 0.38;
  filter: saturate(0.2);
  pointer-events: none;
  z-index: 1;
}

.plant-svg {
  width: 100%;
  height: 100%;
  position: relative;
  z-index: 2;
  user-select: none;
}

.plant-labels text {
  fill: var(--dps-text);
  font-family: var(--dps-font-display);
  font-weight: 700;
  pointer-events: none;
}

.zone-title {
  font-size: 13px;
  fill: var(--dps-muted);
}

/* 输送线与设备 */
.conveyor-shell {
  fill: #6e7478;
  stroke: #40464a;
  stroke-width: 2;
}

.conveyor-inner {
  fill: url('#rollersPattern');
}

.flow-line-normal {
  fill: none;
  stroke: #3d9560;
  stroke-width: 2.5;
  stroke-dasharray: 8 6;
}

.flow-line-ng {
  fill: none;
  stroke: #c84d57;
  stroke-width: 2.5;
  stroke-dasharray: 8 6;
}

.flow-line-upper {
  fill: none;
  stroke: #397ba4;
  stroke-width: 2.5;
  stroke-dasharray: 8 6;
}

.flow-line-lower {
  fill: none;
  stroke: #b38822;
  stroke-width: 2.5;
  stroke-dasharray: 8 6;
}

.machine-box {
  fill: #bfc5c2;
  stroke: #757c80;
  stroke-width: 2;
  cursor: pointer;
  transition: stroke 0.15s ease;
}

.machine-box.ok {
  fill: #5e9a70;
  fill-opacity: 0.25;
  stroke: #458257;
}

.scale-box {
  fill: #4b9064;
  stroke: #2e6642;
  stroke-width: 1.5;
}

.camera-box {
  fill: #397ba4;
  stroke: #255877;
  stroke-width: 1.5;
}

.lift-box {
  fill: #2d6b45;
  stroke: #1b492d;
  stroke-width: 2;
}

.gantry-rail {
  fill: none;
  stroke: #4a545a;
  stroke-width: 3;
}

.gantry-frame {
  fill: none;
  stroke: #343c40;
  stroke-width: 5;
}

.pick-box {
  stroke-width: 2;
  cursor: pointer;
}

.pick-upper {
  fill: #397ba4;
  stroke: #204c66;
}

.pick-lower {
  fill: #b38822;
  stroke: #775811;
}

.robot-track {
  fill: #4e585f;
  stroke: #31383c;
  stroke-width: 1.5;
}

.robot-carriage {
  fill: #b38822;
  stroke: #664b0a;
  stroke-width: 2;
  cursor: pointer;
}

.robot-label {
  fill: var(--dps-text);
  font: bold 10px var(--dps-font-body);
}

.forklift-arrow {
  fill: none;
  stroke: #c5a930;
  stroke-width: 3.5;
}

.manual-zone-rect {
  fill: #5d9a6d;
  fill-opacity: 0.12;
  stroke: #458257;
  stroke-width: 2;
  stroke-dasharray: 6 4;
}

.manual-title {
  fill: var(--dps-text);
  font: bold 15px var(--dps-font-display);
}

.manual-sub {
  fill: var(--dps-muted);
  font: 11px var(--dps-font-body);
}

.carton-rect {
  fill: #c99357;
  stroke: #875c2e;
  stroke-width: 1.5;
}

/* 托盘工位 */
.pallet-station-node {
  cursor: pointer;
}

.station-rect {
  fill: #d7c5a4;
  stroke: #88745a;
  stroke-width: 2;
  transition: all 0.15s ease;
}

.station-progress-bar {
  fill: rgb(0 0 0 / 18%);
}

.pallet--running .station-rect {
  fill: #e2c35d;
  stroke: #9e8125;
}

.pallet--full .station-rect {
  fill: #78b890;
  stroke: #457859;
}

.pallet--fault .station-rect {
  fill: #de737c;
  stroke: #a23841;
}

.pallet--early .station-rect {
  fill: #e6a866;
  stroke: #a66a2b;
}

.station-code {
  fill: #222;
  text-anchor: middle;
  font: bold 11px var(--dps-font-body);
  pointer-events: none;
}

.station-count {
  fill: #444;
  text-anchor: middle;
  font: 9px var(--dps-font-mono);
  pointer-events: none;
}

.clickable-element {
  cursor: pointer;
}

.clickable-element:hover .machine-box,
.clickable-element:hover .scale-box,
.clickable-element:hover .camera-box,
.clickable-element:hover .lift-box,
.clickable-element:hover .pick-box,
.clickable-element:hover .robot-carriage,
.pallet-station-node:hover .station-rect {
  stroke: var(--dps-primary);
  stroke-width: 3.5;
}

.clickable-element.selected .machine-box,
.clickable-element.selected .scale-box,
.clickable-element.selected .camera-box,
.clickable-element.selected .lift-box,
.clickable-element.selected .pick-box,
.clickable-element.selected .robot-carriage,
.pallet-station-node.selected .station-rect {
  stroke: var(--dps-primary);
  stroke-width: 4;
  filter: drop-shadow(0 0 8px rgb(200 130 30 / 60%));
}

/* 文字标签通用类 */
.device-title {
  fill: #fff;
  font: bold 10px var(--dps-font-body);
}

.mini-label {
  fill: var(--dps-text);
  font: 9px var(--dps-font-body);
}

.danger-text {
  fill: #c84d57;
  font-weight: 700;
}

.sub-label {
  fill: #fff;
  font: 9px var(--dps-font-body);
}

.tiny-label {
  fill: #fff;
  font: 7px var(--dps-font-mono);
}

/* 图例 */
.legend {
  position: absolute;
  left: 12px;
  bottom: 12px;
  display: flex;
  gap: 12px;
  padding: 6px 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  font-size: 11px;
  z-index: 5;
}

.legend span {
  display: flex;
  align-items: center;
  gap: 5px;
}

.legend i {
  width: 14px;
  height: 4px;
  border-radius: 1px;
}

.dot-normal {
  background: #3d9560;
}

.dot-ng {
  background: #c84d57;
}

.dot-upper {
  background: #397ba4;
}

.dot-lower {
  background: #b38822;
}

.legend-note {
  color: var(--dps-muted);
}

.legend-error {
  color: var(--dps-danger);
}

/* 3D 舞台样式 */
.three-stage {
  width: 100%;
  height: 100%;
  position: relative;
}

.three-canvas {
  width: 100%;
  height: 100%;
  display: block;
  outline: none;
}

.webgl-fallback {
  position: absolute;
  inset: 0;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 12px;
  background: var(--dps-surface-2);
  color: var(--dps-text);
  padding: 24px;
  text-align: center;
}

.scene-hover-tag {
  position: absolute;
  bottom: 16px;
  left: 16px;
  padding: 6px 12px;
  background: rgb(20 24 28 / 85%);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  color: #fff;
  font: 11px var(--dps-font-mono);
  pointer-events: none;
}

/* 右侧详情面板 */
.layout-detail {
  padding: 16px;
  overflow-y: auto;
  background: var(--dps-surface);
  border-left: 1px solid var(--dps-border);
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.detail-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.layout-detail h2 {
  margin: 0;
  font: 700 18px var(--dps-font-display);
}

.eyebrow {
  margin: 0;
  color: var(--dps-muted);
  font: 9px var(--dps-font-mono);
  letter-spacing: 0.05em;
}

.overview-desc {
  margin: 0;
  color: var(--dps-text-subtle);
  font-size: 12px;
  line-height: 1.5;
}

.detail-list {
  display: grid;
  grid-template-columns: 100px 1fr;
  margin: 0;
  border-top: 1px solid var(--dps-border);
}

.detail-list dt,
.detail-list dd {
  min-height: 36px;
  margin: 0;
  padding: 8px 0;
  border-bottom: 1px solid var(--dps-border);
  font-size: 12px;
}

.detail-list dt {
  color: var(--dps-muted);
}

.detail-list dd {
  text-align: right;
  color: var(--dps-text);
}

.mono-value {
  font-family: var(--dps-font-mono);
}

.action-row {
  display: flex;
  gap: 8px;
  margin-top: 4px;
}

.back-overview-btn {
  margin-top: auto;
}

.boundary-note {
  margin: 0;
  padding: 10px;
  background: var(--dps-surface-2);
  border-left: 3px solid var(--dps-info);
  font-size: 11px;
  line-height: 1.5;
  color: var(--dps-muted);
}

.health-header {
  font: 700 12px var(--dps-font-body);
  color: var(--dps-text);
  margin-top: 8px;
}

.health-stack {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

@media (width <= 1200px) {
  .layout-body {
    grid-template-columns: 1fr 280px;
  }
}
</style>
