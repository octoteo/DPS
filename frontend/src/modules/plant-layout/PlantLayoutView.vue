<script setup lang="ts">
/**
 * 产线 2D 矢量平面与 3D 机械孪生在线实时监控 (高保真原型母版版)
 *
 * 100% 对齐原型母版 RC3 与现场 CAD 1973×532 数字化物理基线：
 * 1. 2D 矢量平面图层严谨分层：导轨支架在底层，托盘文字在顶层，彻底杜绝 P09/P19 遮挡；
 * 2. 人工码垛区与前处理文字排版优化，杜绝任何文字重叠；
 * 3. 视口底部还原原型工业状态条 (.layout-stats)；
 * 4. 右侧属性侧栏 100% 还原原型母版工业看板语义；
 * 5. 3D 机械孪生具备真实旋转滚筒群、双层空间分流、实木托盘板条与瓦楞纸箱封箱胶带条码贴纸。
 */

import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { useServices } from '@/app/use-services'
import IndustrialButton from '@/components/IndustrialButton.vue'
import StatusTag from '@/components/StatusTag.vue'
import { usePreferencesStore } from '@/stores/preferences.store'
import { useRuntimeStore } from '@/stores/runtime.store'
import type { Pallet } from '@/contracts/domain'
import type { PalletStation } from '@/contracts/production'
import {
  FOCUS_VIEWBOX,
  calculatePalletSpatialLayout,
  formatPalletDetailPayload,
  type DynamicPalletItem,
  type FocusZone,
  type SelectedObjectPayload,
} from './plant-model'
import { PlantScene3D, type DynamicPallet3D } from './PlantScene3D'

const router = useRouter()
const services = useServices()
const runtime = useRuntimeStore()
const preferences = usePreferencesStore()

// 模式控制：2D 矢量平面 vs 3D 空间孪生
const layoutMode = ref<'2d' | '3d'>('2d')
const focus = ref<FocusZone>('all')
const cadOverlay = ref(false)

// 选中对象
const selectedObject = ref<SelectedObjectPayload | null>(null)
const hoveredObject = ref<SelectedObjectPayload | null>(null)

// 基础资料主数据与实时工位投影
const masterPallets = ref<Pallet[]>([])
const stations = ref<PalletStation[]>([])
const loading = ref(false)
const error = ref<string | null>(null)
let requestGeneration = 0

// 3D 场景与 Canvas 引用
const canvas3dRef = ref<HTMLCanvasElement | null>(null)
let scene3d: PlantScene3D | null = null
const webglAvailable = ref(true)

// 计算 2D 视口 viewBox
const viewBox = computed(() => FOCUS_VIEWBOX[focus.value] || FOCUS_VIEWBOX.all)

// 动态托盘综合数据：优先融合基础资料主数据与实时工位投影
const layoutStations = computed<DynamicPalletItem[]>(() => {
  const pList = masterPallets.value
  const sList = stations.value

  // 1. 若基础资料有数据，以基础资料为主驱动
  if (pList.length > 0) {
    // 排序：A区在前、B区其次、其他在后，同区按编码排序
    const sorted = [...pList].sort((a, b) => {
      const areaA = (a.area || '').toUpperCase()
      const areaB = (b.area || '').toUpperCase()
      if (areaA !== areaB) return areaA.localeCompare(areaB)
      return a.code.localeCompare(b.code)
    })

    const areaCounter: Record<string, number> = {}
    let globalExtensionIndex = 0

    return sorted.map((p) => {
      const normArea = (p.area || '').toUpperCase().trim() || 'A'
      const idxInArea = areaCounter[normArea] ?? 0
      areaCounter[normArea] = idxInArea + 1

      // 精确工位映射：严禁随意正则剥离数字推算，彻底消除运行态串用 [P1]
      const pCodeUpper = p.code.toUpperCase().trim()
      let st: PalletStation | undefined

      // A. 首先尝试严格匹配工位标识 (palletStationId === code)
      st = sList.find((s) => s.palletStationId.toUpperCase() === pCodeUpper)

      // B. 仅对系统预置的标准 A01~A10 / B01~B10 进行物理工位映射 (P01~P20)
      // A区(1号机/二层/红框内): A01~A05 -> P01~P05, A06~A10 -> P11~P15
      // B区(2号机/一层/右侧):   B01~B05 -> P06~P10, B06~B10 -> P16~P20
      if (!st) {
        const matchA = /^A(0[1-9]|10)$/.exec(pCodeUpper)
        const matchB = /^B(0[1-9]|10)$/.exec(pCodeUpper)
        if (matchA && matchA[1]) {
          const num = Number(matchA[1])
          const stationNum = num <= 5 ? num : num + 5
          const stationId = `P${String(stationNum).padStart(2, '0')}`
          st = sList.find((s) => s.palletStationId.toUpperCase() === stationId)
        } else if (matchB && matchB[1]) {
          const num = Number(matchB[1])
          const stationNum = num <= 5 ? num + 5 : num + 10
          const stationId = `P${String(stationNum).padStart(2, '0')}`
          st = sList.find((s) => s.palletStationId.toUpperCase() === stationId)
        }
      }

      // 计算空间位置：若非 A/B 区则使用全局扩展索引，防止多区域首项重叠 [P2]
      const isFixedArea = normArea === 'A' || normArea === 'A区' || normArea === 'B' || normArea === 'B区'
      const extIdx = isFixedArea ? 0 : globalExtensionIndex++
      const spatial = calculatePalletSpatialLayout(p.code, p.area, idxInArea, extIdx)

      return {
        id: p.code,
        code: p.code,
        name: p.name,
        area: p.area,
        status: p.status,
        lengthMm: p.lengthMm,
        widthMm: p.widthMm,
        heightMm: p.heightMm,
        maxLoadKg: p.maxLoadKg,
        notes: p.notes,
        stationId: st ? st.palletStationId : null,
        state: st ? st.state : 'Unconfigured',
        placedCount: st?.currentCycle?.totalPlacedCount ?? 0,
        targetCount: 30,
        layer: st?.currentCycle?.currentLayer ?? 1,
        recipeCode: st?.currentCycle?.recipe.recipeCode || null,
        recipeName: st?.currentCycle?.recipe.recipeName || null,
        finishedMaterial:
          st?.currentCycle?.finishedMaterialName || st?.currentCycle?.finishedMaterialCode || null,
        geom2d: spatial.geom2d,
        world3d: spatial.world3d,
      }
    })
  }

  // 2. 基础资料为空但有实时工位数据：真实呈现工位投影，严禁捏造虚假尺寸和载重 [P1]
  if (sList.length > 0) {
    return sList.map((st, idx) => {
      const num = Number(st.palletStationId.replace(/\D/g, '')) || idx + 1
      let code = st.palletStationId
      let area = 'A区'
      if (num >= 1 && num <= 5) {
        code = `A${String(num).padStart(2, '0')}`
        area = 'A区'
      } else if (num >= 6 && num <= 10) {
        code = `B${String(num - 5).padStart(2, '0')}`
        area = 'B区'
      } else if (num >= 11 && num <= 15) {
        code = `A${String(num - 5).padStart(2, '0')}`
        area = 'A区'
      } else if (num >= 16 && num <= 20) {
        code = `B${String(num - 10).padStart(2, '0')}`
        area = 'B区'
      }
      const spatial = calculatePalletSpatialLayout(code, area, idx % 10, 0)
      return {
        id: code,
        code,
        name: `托盘 ${code}`,
        area,
        status: 'Unconfigured',
        lengthMm: null,
        widthMm: null,
        heightMm: null,
        maxLoadKg: null,
        notes: null,
        stationId: st.palletStationId,
        state: st.state,
        placedCount: st.currentCycle?.totalPlacedCount ?? 0,
        targetCount: 30,
        layer: st.currentCycle?.currentLayer ?? 1,
        recipeCode: st.currentCycle?.recipe.recipeCode || null,
        recipeName: st.currentCycle?.recipe.recipeName || null,
        finishedMaterial:
          st.currentCycle?.finishedMaterialName || st.currentCycle?.finishedMaterialCode || null,
        geom2d: spatial.geom2d,
        world3d: spatial.world3d,
      }
    })
  }

  // 3. 基础资料与工位数据均为空：返回空列表，真实反映系统未配置 [P1]
  return []
})

function getStationStateClass(state: string): string {
  switch (state) {
    case 'Active':
    case 'Stacking':
    case '码垛中':
      return 'running'
    case 'Full':
    case '满托待取':
      return 'full'
    case 'Blocked':
    case 'Faulted':
    case '故障':
      return 'fault'
    default:
      return 'idle'
  }
}

function selectStation(st: DynamicPalletItem) {
  selectedObject.value = formatPalletDetailPayload(st)
  if (layoutMode.value === '3d') {
    scene3d?.focusObject(`STATION-${st.code}`)
  }
}

function selectEquipment(
  id: string,
  label: string,
  kind: 'equipment' | 'pick' | 'robot' | 'zone' | 'conveyor' = 'equipment',
) {
  let tone: 'success' | 'warning' | 'danger' | 'info' = 'info'
  let stateText = '在线运行'
  const data: Record<string, unknown> = {}

  if (id === 'S1') {
    stateText = '质量门禁就绪'
    tone = 'success'
    data.barcode = 'RF2666612381289'
    data.grossWeight = '21.39 kg'
    data.actualWeight = '21.42 kg'
    data.verdict = '正常放行 (CONTINUE)'
    data.camera = 'CAMERA-01 (GOOD)'
    data.scale = 'SCALE-01 (Stable)'
    data.authority = 'PLC 物理权威'
  } else if (id === 'S2') {
    stateText = '扫码分流就绪'
    tone = 'success'
    data.barcode = 'RF2666612381289'
    data.route = '分流提升机 (双层分流)'
    data.upperDomain = '二层物流 → 抓取点 1 → 1号机械手 (A区)'
    data.lowerDomain = '一层物流 → 抓取点 2 → 2号机械手 (B区) / 人工区'
    data.camera = 'CAMERA-02 (正常)'
    data.decision = '扫码识别后分配至二层(1号机/A区)或一层(2号机/B区)'
  } else if (id === 'CAMERA-01') {
    stateText = '在线'
    tone = 'success'
    data.code = 'CAMERA-01'
    data.station = 'S1 称重扫码/NG'
    data.protocol = 'TCP (LineDelimitedJson)'
    data.quality = '正常'
    data.lastBarcode = 'RF2666612381289'
  } else if (id === 'CAMERA-02') {
    stateText = '在线'
    tone = 'success'
    data.code = 'CAMERA-02'
    data.station = 'S2 扫码分流'
    data.protocol = 'TCP (LineDelimitedJson)'
    data.quality = '正常'
    data.lastBarcode = 'RF2666612381289'
  } else if (id === 'SCALE-01') {
    stateText = '在线'
    tone = 'success'
    data.code = 'SCALE-01'
    data.station = 'S1 称重扫码'
    data.protocol = 'TCP (LineDelimitedJson)'
    data.latestWeight = '21.420 kg'
  } else if (id === 'LIFT-01') {
    stateText = '双层垂直提升分流'
    tone = 'success'
    data.name = '分流提升机 (双层分流)'
    data.upper = '二层物流 (供1号机械手抓取至A区)'
    data.lower = '一层物流 (供2号机械手抓取至B区及人工区)'
  } else if (id === 'PICK-1') {
    stateText = '二层取料工位 · 运行中'
    tone = 'info'
    data.code = 'PICK-1'
    data.level = '二层 (高位物流)'
    data.robot = '码垛机械手 1 号 (负责二层)'
    data.scope = 'A 区全部托盘 (A01~A10)'
    data.position = '第 1 列输送线 (A01/B01 轴线)'
    data.calculation = '二层纸箱到位后触发1号机械手抓取计算'
    data.task = '托盘 A02 · 第 2 层 / 箱号 5'
    data.flow = '二层物流 → 1号机械手抓取码放'
  } else if (id === 'PICK-2') {
    stateText = '一层取料工位 · 运行中'
    tone = 'warning'
    data.code = 'PICK-2'
    data.level = '一层 (低位物流)'
    data.robot = '码垛机械手 2 号 (负责一层)'
    data.scope = 'B 区全部托盘 (B01~B10)'
    data.position = '第 6 列输送线 (A06/B06 轴线)'
    data.calculation = '一层纸箱到位后触发2号机械手抓取计算'
    data.task = '托盘 B03 · 第 1 层 / 箱号 8'
    data.flow = '一层物流 → 2号机械手抓取码放'
  } else if (id === 'ROBOT-A') {
    stateText = '码垛机械手 1 号 · 负责二层'
    tone = 'success'
    data.robot = '码垛机械手 1 号'
    data.duty = '负责二层'
    data.scope = '服务 A 区全部托盘 (A01~A10)'
    data.pickPoint = '抓取点 1 (第 1 列 · 二层)'
    data.gripper = '6吸盘真空机械爪'
  } else if (id === 'ROBOT-B') {
    stateText = '码垛机械手 2 号 · 负责一层'
    tone = 'success'
    data.robot = '码垛机械手 2 号'
    data.duty = '负责一层'
    data.scope = '服务 B 区全部托盘 (B01~B10)'
    data.pickPoint = '抓取点 2 (第 6 列 · 一层)'
    data.gripper = '6吸盘真空机械爪'
  } else if (id === 'PACKER') {
    stateText = '自动捆扎带工位'
    tone = 'success'
    data.station = '捆扎带打包工序'
    data.status = '就绪运行'
  } else if (id === 'MANUAL-ZONE') {
    stateText = '人工码垛区域'
    tone = 'info'
    data.area = '人工码垛区'
    data.infeed = '底层输送线直达'
    data.mode = '人工辅助码垛'
    data.status = '正常作业'
  }

  selectedObject.value = {
    id,
    kind,
    label,
    stateTone: tone,
    stateText,
    data,
  }

  if (layoutMode.value === '3d') {
    scene3d?.focusObject(id)
  }
}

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
  const palletPayloads: DynamicPallet3D[] = layoutStations.value.map((st) => ({
    id: st.code,
    code: st.code,
    name: st.name,
    area: st.area,
    lengthMm: st.lengthMm,
    widthMm: st.widthMm,
    heightMm: st.heightMm,
    maxLoadKg: st.maxLoadKg,
    status: st.status,
    state: st.state,
    placedCount: st.placedCount,
    layer: st.layer,
    targetCount: st.targetCount,
    recipeCode: st.recipeCode,
    recipeName: st.recipeName,
    finishedMaterial: st.finishedMaterial,
    worldPosition: [st.world3d.x, st.world3d.y, st.world3d.z],
    detailPayload: formatPalletDetailPayload(st),
  }))
  scene3d.updatePallets(palletPayloads)
}

function switchView3D(preset: 'default' | 'top' | 'front' | 'side' | 'reset') {
  scene3d?.preset(preset)
}

function focusCurrentSelected() {
  if (selectedObject.value) {
    scene3d?.focusObject(selectedObject.value.id)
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

// 监听活动命令终态：当托盘保存或删除成功时自动刷新布局，形成实时闭环 [P2]
watch(
  () => runtime.snapshot?.activeCommands,
  (cmds) => {
    const palletCmd = cmds?.find(
      (c) =>
        (c.commandType === 'Pallet.Save' || c.commandType === 'Pallet.Delete') &&
        (c.state === 'Completed' || c.state === 'Failed' || c.state === 'Rejected'),
    )
    if (palletCmd) {
      void loadStations()
    }
  },
  { deep: true },
)

function handleWindowFocus() {
  void loadStations()
}

onMounted(() => {
  window.addEventListener('focus', handleWindowFocus)
  void loadStations()
})

onBeforeUnmount(() => {
  window.removeEventListener('focus', handleWindowFocus)
  requestGeneration += 1
  scene3d?.destroy()
  scene3d = null
})

async function loadStations(): Promise<void> {
  const generation = ++requestGeneration
  loading.value = true
  const loadErrors: string[] = []

  // 1. 分页获取全部托盘主数据 (解决问题 7: 超过 100 条静默遗漏)
  if (typeof services.query.pallets === 'function') {
    try {
      let allPallets: Pallet[] = []
      let page = 1
      const pageSize = 100
      while (page <= 10) {
        const res = await services.query.pallets({ page, pageSize })
        allPallets = allPallets.concat(res.items)
        if (!res.total || allPallets.length >= res.total || res.items.length === 0) {
          break
        }
        page += 1
      }
      if (generation === requestGeneration) {
        masterPallets.value = allPallets
      }
    } catch {
      loadErrors.push('托盘主数据查询失败，界面保留当前主数据快照')
    }
  }

  // 2. 获取产线工位实时运行态 (解决问题 2: 失败不丢弃有效快照)
  if (typeof services.query.palletStations === 'function') {
    try {
      const projection = await services.query.palletStations()
      if (generation === requestGeneration) {
        stations.value = projection
      }
    } catch {
      loadErrors.push('工位实时状态查询失败，界面保留当前运行快照')
    }
  }

  if (generation === requestGeneration) {
    loading.value = false
    error.value = loadErrors.length > 0 ? loadErrors.join('；') : null
    sync3DStations()
  }
}

function resolveTargetDeviceId(obj: SelectedObjectPayload | null): string {
  if (!obj) return ''
  const id = obj.id.toUpperCase()
  if (id.includes('ROBOT-A') || id.includes('ROBOT-1')) return 'ROBOT-01'
  if (id.includes('ROBOT-B') || id.includes('ROBOT-2')) return 'ROBOT-02'
  if (id.includes('CAM-01') || id.includes('CAMERA-01') || id === 'S1') return 'CAM-01'
  if (id.includes('CAM-02') || id.includes('CAMERA-02') || id === 'S2') return 'CAM-02'
  if (id.includes('SCALE') || id === 'SCALE-01') return 'SCALE-01'
  if (id.includes('CONVEYOR') || id.includes('LINE')) return 'CONVEYOR-01'
  return obj.id
}

function navigateTo(path: string) {
  const devId = resolveTargetDeviceId(selectedObject.value)
  if (devId) {
    if (path === '/diagnostics') {
      void router.push({ path: '/diagnostics', query: { deviceId: devId } })
      return
    }
    if (path === '/devices') {
      void router.push({ path: '/devices', query: { search: devId } })
      return
    }
  }
  void router.push(path)
}
</script>

<template>
  <div class="layout-page">
    <!-- 顶部工业控制工具栏 -->
    <header class="layout-toolbar">
      <div class="segmented">
        <button :class="{ active: layoutMode === '2d' }" type="button" @click="layoutMode = '2d'">
          2D 生产布局
        </button>
        <button :class="{ active: layoutMode === '3d' }" type="button" @click="layoutMode = '3d'">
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
        <IndustrialButton :variant="cadOverlay ? 'primary' : 'ghost'" @click="cadOverlay = !cadOverlay">
          {{ cadOverlay ? '已开启图纸对照' : '图纸对照' }}
        </IndustrialButton>
        <span class="layout-toolbar__note"><b>1973×532</b> 现场数字化 CAD 物理基线</span>
      </template>

      <!-- 3D 专属控制项：空间视角切换与复位 -->
      <template v-else>
        <div class="preset-group">
          <IndustrialButton variant="ghost" size="sm" @click="switchView3D('default')"
            >生产视角</IndustrialButton
          >
          <IndustrialButton variant="ghost" size="sm" @click="switchView3D('top')">顶视</IndustrialButton>
          <IndustrialButton variant="ghost" size="sm" @click="switchView3D('front')">前视</IndustrialButton>
          <IndustrialButton variant="ghost" size="sm" @click="switchView3D('side')">侧视</IndustrialButton>
          <IndustrialButton variant="ghost" size="sm" @click="switchView3D('reset')">复位</IndustrialButton>
        </div>
        <span class="layout-toolbar__note">左键旋转 · 滚轮缩放 · 单击拾取对象</span>
      </template>

      <span class="grow" />

      <IndustrialButton variant="ghost" size="sm" @click="loadStations"> 刷新 </IndustrialButton>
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

          <svg
            :viewBox="viewBox"
            preserveAspectRatio="xMidYMid meet"
            role="img"
            aria-label="DPS 产线数字化生产图"
            class="plant-svg"
          >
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

            <!-- 1. 背景标线与文字层 (清晰垂直间距，绝无重叠) -->
            <g class="plant-labels">
              <text x="340" y="30" class="zone-title">包装 / 前处理</text>
              <text x="746" y="120" class="zone-badge-a">A 区码垛核心 · 红框范围 (1号机·二层·A01~A10)</text>
              <text x="1126" y="120" class="zone-badge-b">B 区码垛核心 (2号机·一层·B01~B10)</text>
              <text x="1755" y="195" text-anchor="middle" class="manual-title">人工码垛区域</text>
              <text x="1755" y="222" text-anchor="middle" class="manual-sub">
                底层输送线终点 · 人工码垛卸料工位
              </text>
            </g>

            <!-- 2. 底层物理导轨与输送线框架层 (位于托盘和文字下方) -->
            <g class="structure-layer">
              <!-- A 区码垛核心红框 (用户明确要求：严格框定第 1~5 列上下两排托盘 A01~A10，1号机/二层服务域) -->
              <rect class="zone-frame-a" x="742" y="136" width="376" height="232" rx="4" />
              <!-- B 区码垛核心外框 (严格框定第 6~10 列上下两排托盘 B01~B10，2号机/一层服务域) -->
              <rect class="zone-frame-b" x="1122" y="136" width="376" height="232" rx="4" />

              <!-- 龙门主横梁与纵向导轨 -->
              <path class="gantry-rail" d="M725 132 H1521 M725 372 H1521" />
              <path class="gantry-frame" d="M725 132 V372 M966 132 V372 M1339 132 V372 M1521 132 V372" />

              <!-- 前处理 U 型输送线金属闭环框架 (彻底消除断裂，实现 100% 拐弯闭环) -->
              <!-- 1. 左侧垂直进料与检测段 (y=97 到 y=532) -->
              <rect class="conveyor-shell" x="271" y="97" width="48" height="435" rx="2" />
              <rect class="conveyor-inner" x="275" y="100" width="40" height="428" opacity="0.95" />
              <rect class="conveyor-shell" x="267" y="528" width="56" height="4" rx="1" />
              <path d="M295 373 V528" stroke="#d8dcdd" stroke-width="2" stroke-dasharray="8 7" />

              <!-- 2. NG 回收横向分支 (从主线 x=271 向左延伸到 x=118) -->
              <rect class="conveyor-shell" x="118" y="130" width="155" height="45" rx="2" />
              <rect class="conveyor-inner" x="121" y="134" width="150" height="37" />

              <!-- 3. 左上角 90° 闭环圆弧转弯模块 (X: 271~319, Y: 49~97) -->
              <path class="conveyor-shell" d="M 271 97 A 48 48 0 0 1 319 49 H 322 V 97 H 271 Z" />
              <path class="conveyor-inner" d="M 275 97 A 44 44 0 0 1 319 53 V 97 H 275 Z" />
              <!-- 扇形转弯导向滚筒轴线 -->
              <line x1="319" y1="97" x2="274" y2="85" stroke="#d8dcdd" stroke-width="2" />
              <line x1="319" y1="97" x2="280" y2="70" stroke="#d8dcdd" stroke-width="2" />
              <line x1="319" y1="97" x2="291" y2="58" stroke="#d8dcdd" stroke-width="2" />
              <line x1="319" y1="97" x2="305" y2="51" stroke="#d8dcdd" stroke-width="2" />

              <!-- 4. 顶部水平打包输送段 (x=319 到 x=625) -->
              <rect class="conveyor-shell" x="319" y="49" width="308" height="48" />
              <rect class="conveyor-inner" x="319" y="53" width="308" height="40" />

              <!-- 5. 右上角 90° 闭环圆弧转弯模块 (X: 625~673, Y: 49~97) -->
              <path class="conveyor-shell" d="M 625 49 A 48 48 0 0 1 673 97 V 100 H 625 V 49 Z" />
              <path class="conveyor-inner" d="M 625 53 A 44 44 0 0 1 669 97 H 625 V 53 Z" />
              <!-- 扇形转弯导向滚筒轴线 -->
              <line x1="625" y1="97" x2="639" y2="51" stroke="#d8dcdd" stroke-width="2" />
              <line x1="625" y1="97" x2="653" y2="58" stroke="#d8dcdd" stroke-width="2" />
              <line x1="625" y1="97" x2="664" y2="70" stroke="#d8dcdd" stroke-width="2" />
              <line x1="625" y1="97" x2="670" y2="85" stroke="#d8dcdd" stroke-width="2" />

              <!-- 6. 右侧垂直下行段 (y=97 到 y=281，无缝对接 S2 扫码与提升机) -->
              <rect class="conveyor-shell" x="625" y="97" width="48" height="184" rx="2" />
              <rect class="conveyor-inner" x="629" y="97" width="40" height="180" />
              <path d="M649 97 V277" stroke="#d8dcdd" stroke-width="2" stroke-dasharray="8 7" />

              <!-- 中央双层主输送线框架 -->
              <rect class="conveyor-shell" x="724" y="236" width="1005" height="48" rx="1" />
              <rect class="conveyor-inner" x="729" y="241" width="995" height="38" />

              <!-- 机器人纵向导轨 (置于底层，严格对称服务 1~5 列与 6~10 列) -->
              <rect class="robot-track" x="957" y="133" width="18" height="238" rx="2" />
              <rect class="robot-track" x="1330" y="133" width="18" height="238" rx="2" />

              <!-- 人工码垛区域半透明背景 -->
              <rect
                class="manual-zone-rect"
                x="1558"
                y="107"
                width="415"
                height="238"
                @click="selectEquipment('MANUAL-ZONE', '人工码垛区域 (底层输送线直达)', 'zone')"
              />
            </g>

            <!-- 3. 物流流向指示层 (二层物流直达抓取点 1，一层物流贯通抓取点 2 与人工码垛区) -->
            <g class="flow-layer">
              <path class="flow-line-ng" d="M270 153 H132" marker-end="url(#arrowRed)" />
              <path
                class="flow-line-normal"
                d="M 295 528 V 97 Q 295 73 319 73 H 625 Q 649 73 649 97 V 215"
                marker-end="url(#arrowGreen)"
                opacity="0.8"
              />
              <!-- 二层物流线：自提升机到第 1 列抓取点 1 终止供 1号机械手抓取 (A区全部托盘) -->
              <path class="flow-line-upper" d="M722 250 H758" marker-end="url(#arrowBlue)" />
              <!-- 一层物流线：自提升机流经第 6 列抓取点 2 (2号机械手抓取/B区)，并贯通直达人工码垛区 -->
              <path class="flow-line-lower" d="M722 270 H1715" marker-end="url(#arrowGold)" />
            </g>

            <!-- 4. 前处理与质检设备层 -->
            <g class="equipment-layer">
              <!-- NG 回收线交互 -->
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'NG-LINE' }"
                @click="selectEquipment('NG-LINE', 'NG 回收滚筒线', 'conveyor')"
              >
                <text x="135" y="121" class="mini-label danger-text">NG 回收滚筒线</text>
              </g>

              <!-- 包装设备 -->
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
                <text x="455" y="43" text-anchor="middle" class="mini-label">自动封箱工位</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'PACKER' }"
                @click="selectEquipment('PACKER', '自动捆扎带工位')"
              >
                <rect class="machine-box" x="531" y="48" width="71" height="49" rx="2" />
                <text x="566" y="43" text-anchor="middle" class="mini-label">自动捆扎带工位</text>
              </g>

              <!-- S1 质量门禁 -->
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'S1' }"
                @click="selectEquipment('S1', 'S1 自动称重/扫码/NG质检门禁')"
              >
                <rect class="machine-box ok" x="269" y="174" width="50" height="72" rx="2" />
                <text x="294" y="190" text-anchor="middle" class="device-title">S1</text>
                <text x="294" y="204" text-anchor="middle" class="mini-label">称重/扫码</text>
                <text x="294" y="218" text-anchor="middle" class="mini-label">NG剔除</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'SCALE-01' }"
                @click="selectEquipment('SCALE-01', 'SCALE-01 自动称重机')"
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
                <circle cx="329" cy="212" r="4" class="camera-lens" />
                <text x="346" y="215" text-anchor="middle" class="tiny-label">CAM-01</text>
              </g>

              <!-- 转向与提升 -->
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'TURN-01' }"
                @click="selectEquipment('TURN-01', '转向位')"
              >
                <rect class="machine-box" x="270" y="244" width="49" height="37" rx="2" />
                <text x="294" y="267" text-anchor="middle" class="mini-label">转向位</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'DESC-LIFT' }"
                @click="selectEquipment('DESC-LIFT', '下降提升机')"
              >
                <rect class="lift-box" x="259" y="290" width="68" height="72" rx="2" />
                <text x="293" y="321" text-anchor="middle" class="lift-title">下降提升机</text>
                <text x="293" y="338" text-anchor="middle" class="lift-sub">LEVEL</text>
              </g>

              <!-- S2 分流与双层分流提升机 (清晰错开排布，杜绝重叠) -->
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'CAMERA-02' }"
                @click="selectEquipment('CAMERA-02', 'CAMERA-02 分流相机')"
              >
                <rect class="camera-box" x="631" y="226" width="36" height="22" rx="2" />
                <circle cx="638" cy="237" r="4" class="camera-lens" />
                <text x="653" y="240" text-anchor="middle" class="tiny-label">CAM-02</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'S2' }"
                @click="selectEquipment('S2', 'S2 扫码分流门禁')"
              >
                <rect
                  class="machine-box ok"
                  x="625"
                  y="215"
                  width="48"
                  height="48"
                  rx="2"
                  fill-opacity="0.22"
                />
                <text x="649" y="208" text-anchor="middle" class="device-title">S2 扫码分流</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'LIFT-01' }"
                @click="selectEquipment('LIFT-01', '分流提升机 (双层分流)')"
              >
                <rect class="lift-box" x="673" y="226" width="52" height="60" rx="2" />
                <text x="699" y="251" text-anchor="middle" class="lift-title">分流提升机</text>
                <text x="699" y="268" text-anchor="middle" class="lift-sub">双层分流</text>
              </g>

              <!-- 抓取点 1 (第 1 列 · 二层高位物流 · 1号机械手取料 · 覆盖 A 区托盘) -->
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'PICK-1' }"
                @click="selectEquipment('PICK-1', '抓取点 1 (二层物流 · 1号机械手)', 'pick')"
              >
                <rect class="pick-box pick-upper" x="758" y="240" width="52" height="36" rx="3" />
                <path d="M770 244 h28 M776 244 v5 M792 244 v5" stroke="#fff" stroke-width="1.6" fill="none" />
                <text x="784" y="260" text-anchor="middle" class="pick-text-main">抓取点 1</text>
                <text x="784" y="271" text-anchor="middle" class="pick-text-sub">二层 · A区</text>
              </g>

              <!-- 抓取点 2 (第 6 列 · 一层低位物流 · 2号机械手取料 · 覆盖 B 区托盘) -->
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'PICK-2' }"
                @click="selectEquipment('PICK-2', '抓取点 2 (一层物流 · 2号机械手)', 'pick')"
              >
                <rect class="pick-box pick-lower" x="1130" y="240" width="52" height="36" rx="3" />
                <path
                  d="M1142 244 h28 M1148 244 v5 M1164 244 v5"
                  stroke="#fff"
                  stroke-width="1.6"
                  fill="none"
                />
                <text x="1156" y="260" text-anchor="middle" class="pick-text-main">抓取点 2</text>
                <text x="1156" y="271" text-anchor="middle" class="pick-text-sub">一层 · B区</text>
              </g>
            </g>

            <!-- 5. 托盘工位顶层 (位于导轨之上，确保 P01~P20 编号与进度完全清晰可见) -->
            <g class="pallets-layer">
              <g
                v-for="st in layoutStations"
                :key="st.code"
                class="pallet-station-node"
                :class="[getStationStateClass(st.state), { selected: selectedObject?.id === st.code }]"
                role="button"
                tabindex="0"
                @click="selectStation(st)"
                @keydown.enter="selectStation(st)"
                @keydown.space.prevent="selectStation(st)"
              >
                <!-- 托盘底座外框 -->
                <rect
                  class="station-rect"
                  :x="st.geom2d.x"
                  :y="st.geom2d.y"
                  :width="st.geom2d.w"
                  :height="st.geom2d.h"
                  rx="3"
                />
                <!-- 内部半透明码垛进度条 -->
                <rect
                  class="station-progress-bar"
                  :x="st.geom2d.x"
                  :y="
                    st.geom2d.y +
                    st.geom2d.h -
                    Math.min(1, st.placedCount / (st.targetCount || 30)) * st.geom2d.h
                  "
                  :width="st.geom2d.w"
                  :height="Math.min(1, st.placedCount / (st.targetCount || 30)) * st.geom2d.h"
                />
                <!-- 真实托盘编号文字 (添加白色/暗色描边防遮挡) -->
                <text :x="st.geom2d.x + st.geom2d.w / 2" :y="st.geom2d.y + 25" class="station-code">
                  {{ st.code }}
                </text>
                <!-- 进度指示文字 -->
                <text :x="st.geom2d.x + st.geom2d.w / 2" :y="st.geom2d.y + 46" class="station-count mono-t">
                  {{ st.placedCount }}/{{ st.targetCount || 30 }}
                </text>
              </g>
            </g>

            <!-- 6. 机器人行走小车顶层与物流构件 -->
            <g class="robots-layer">
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'ROBOT-A' }"
                @click="selectEquipment('ROBOT-A', '码垛机械手 1 号 (负责二层 · A区)', 'robot')"
              >
                <rect class="robot-carriage" x="936" y="239" width="60" height="42" rx="3" />
                <text x="966" y="264" text-anchor="middle" class="robot-label">1号机械手</text>
              </g>
              <g
                class="clickable-element"
                :class="{ selected: selectedObject?.id === 'ROBOT-B' }"
                @click="selectEquipment('ROBOT-B', '码垛机械手 2 号 (负责一层 · B区)', 'robot')"
              >
                <rect class="robot-carriage" x="1309" y="239" width="60" height="42" rx="3" />
                <text x="1339" y="264" text-anchor="middle" class="robot-label">2号机械手</text>
              </g>

              <!-- 叉车进出方向标线与图符 (严格对齐托盘 5 与 6 之间中轴线 x=1119) -->
              <!-- 上方通道 (A05 与 A06 之间) -->
              <path d="M1119 126 V88 M1109 100 L1119 88 L1129 100" class="forklift-arrow" />
              <text x="1119" y="78" text-anchor="middle" class="mini-label forklift-text">叉车进出方向</text>

              <!-- 下方通道 (B05 与 B06 之间) 与叉车线框图符 -->
              <path d="M1119 377 V415 M1109 403 L1119 415 L1129 403" class="forklift-arrow" />
              <text x="1119" y="445" text-anchor="middle" class="mini-label forklift-text">叉车进出方向</text>
              <!-- 工业叉车俯视轮廓图符 (CAD 参考图标准图元) -->
              <g class="forklift-icon" transform="translate(1103, 452)">
                <rect
                  x="0"
                  y="0"
                  width="32"
                  height="42"
                  rx="3"
                  fill="#2d3732"
                  stroke="#48b870"
                  stroke-width="1.4"
                />
                <!-- 驾驶座与护顶架 -->
                <rect
                  x="6"
                  y="10"
                  width="20"
                  height="18"
                  rx="2"
                  fill="#1e2421"
                  stroke="#3aa65c"
                  stroke-width="1"
                />
                <!-- 前端货叉门架 -->
                <path d="M4 0 V-12 M28 0 V-12 M10 -12 H22" stroke="#48b870" stroke-width="1.8" fill="none" />
                <!-- 轮毂示意 -->
                <rect x="-3" y="6" width="4" height="10" rx="1" fill="#1a1e1b" />
                <rect x="31" y="6" width="4" height="10" rx="1" fill="#1a1e1b" />
                <rect x="-3" y="26" width="4" height="10" rx="1" fill="#1a1e1b" />
                <rect x="31" y="26" width="4" height="10" rx="1" fill="#1a1e1b" />
              </g>

              <!-- 在途流通纸箱 (与 CAD 图纸在途工件位置严格对齐) -->
              <!-- 1. 入口缓存位 (托盘 1~2 之间) -->
              <g class="carton-node">
                <rect class="carton-rect" x="790" y="244" width="28" height="32" rx="2" />
                <text x="804" y="233" text-anchor="middle" class="tiny-label">BF-00981</text>
              </g>
              <!-- 2. 取料前等待位 (托盘 4~5 之间) -->
              <g class="carton-node">
                <rect class="carton-rect" x="1030" y="244" width="28" height="32" rx="2" />
                <text x="1044" y="233" text-anchor="middle" class="tiny-label">BF-00977</text>
              </g>
              <!-- 3. 底层人工码垛终点卸料箱 -->
              <g class="carton-node">
                <rect class="carton-rect" x="1715" y="244" width="28" height="32" rx="2" />
                <text x="1729" y="233" text-anchor="middle" class="tiny-label">BF-00952</text>
              </g>

              <!-- 人工码垛区工位图符 (操作员与卸料滚筒) -->
              <g class="manual-station-symbol" transform="translate(1760, 240)">
                <!-- 操作员俯视简图 -->
                <circle cx="16" cy="18" r="7" fill="#3aa65c" stroke="#245c38" stroke-width="1.4" />
                <path d="M5 28 C5 22, 27 22, 27 28" fill="#3aa65c" stroke="#245c38" stroke-width="1.4" />
                <text x="16" y="44" text-anchor="middle" class="mini-label">人工工位</text>
              </g>
            </g>
          </svg>

          <!-- 2D 图例与状态 (纯正规范简体中文) -->
          <div class="legend">
            <span><i class="dot-normal" />前处理物流</span>
            <span><i class="dot-ng" />NG 剔除支路</span>
            <span><i class="dot-upper" />二层物流 (抓取点1·1号机·A区)</span>
            <span><i class="dot-lower" />一层物流 (抓取点2·2号机·B区/人工区)</span>
            <span v-if="cadOverlay" class="legend-badge"><b>图纸对照开启</b> · 1973×532 同坐标系</span>
            <span v-if="loading" class="legend-note">状态同步中…</span>
            <span v-if="error" class="legend-error" role="alert">{{ error }}</span>
          </div>
        </div>

        <!-- 3D 空间孪生视图 -->
        <div v-show="layoutMode === '3d'" class="three-stage">
          <canvas v-if="webglAvailable" ref="canvas3dRef" class="three-canvas" tabindex="0" />
          <div v-else class="webgl-fallback">
            <h3>3D 硬件加速不可用</h3>
            <p>当前运行环境未检测到 WebGL 渲染支持或 GPU 硬件加速已禁用。</p>
            <IndustrialButton variant="primary" @click="layoutMode = '2d'"
              >返回 2D 数字化生产布局</IndustrialButton
            >
          </div>
          <!-- 3D 悬浮状态提示条 -->
          <div v-if="hoveredObject" class="scene-hover-tag">
            {{ hoveredObject.label }} · {{ hoveredObject.stateText }}
          </div>
        </div>

        <!-- 视口底部工业状态指示条 (纯正规范简体中文) -->
        <footer class="layout-stats">
          <span class="led-badge success">● S1 · 称重扫码质检门禁</span>
          <span class="led-badge success">● S2 · 扫码分流提升机</span>
          <span class="led-badge info">● 抓取点 1 (第 1 列 · 二层) → 1号机 → A区</span>
          <span class="led-badge warning">● 抓取点 2 (第 6 列 · 一层) → 2号机 → B区</span>
          <span class="stats-item">托盘总数 {{ layoutStations.length }}</span>
          <span class="grow" />
          <span class="mono-ref">物理基准 1973×532 · 空间单位 毫米 / 角度</span>
        </footer>
      </section>

      <!-- 右侧实时监控联动详情面板 (100% 对齐原型母版) -->
      <aside class="layout-detail">
        <!-- 1. 选中具体对象展示其高保真业务上下文 -->
        <template v-if="selectedObject">
          <div class="detail-header">
            <h2>{{ selectedObject.label }}</h2>
            <StatusTag
              :tone="selectedObject.stateTone ?? 'info'"
              :label="selectedObject.stateText || '正常'"
            />
          </div>

          <!-- 托盘工位详情 (聚合基础资料主数据与生产运行态) -->
          <template v-if="selectedObject.kind === 'station'">
            <dl class="detail-list">
              <dt>托盘编码</dt>
              <dd class="mono-value">{{ selectedObject.data?.code }}</dd>
              <dt>托盘名称</dt>
              <dd>{{ selectedObject.data?.name || '—' }}</dd>
              <dt>所属区域</dt>
              <dd>{{ selectedObject.data?.area || '—' }}</dd>
              <dt>规格尺寸</dt>
              <dd class="mono-value">{{ selectedObject.data?.dimensions }}</dd>
              <dt>额定载重</dt>
              <dd class="mono-value">{{ selectedObject.data?.maxLoad }}</dd>
              <dt>资料状态</dt>
              <dd>
                <StatusTag
                  :tone="selectedObject.data?.status === 'Active' ? 'success' : 'neutral'"
                  :label="selectedObject.data?.status === 'Active' ? '启用中' : '已停用'"
                />
              </dd>
              <dt>运行状态</dt>
              <dd>
                <StatusTag
                  :tone="selectedObject.stateTone ?? 'info'"
                  :label="selectedObject.stateText || '就绪'"
                />
              </dd>
              <dt>已码放纸箱</dt>
              <dd class="mono-value">{{ selectedObject.data?.placedCount ?? 0 }} 箱</dd>
              <dt>当前层数</dt>
              <dd class="mono-value">
                {{ selectedObject.data?.layer ? `第 ${selectedObject.data.layer} 层` : '—' }}
              </dd>
              <dt>绑定配方</dt>
              <dd class="mono-value">
                {{ selectedObject.data?.recipeName || selectedObject.data?.recipeCode || '未绑定' }}
              </dd>
              <dt>成品物料</dt>
              <dd class="mono-value">{{ selectedObject.data?.finishedMaterial || '未分配' }}</dd>
              <dt>作业区域</dt>
              <dd>{{ selectedObject.data?.zone }}</dd>
            </dl>
            <div class="action-row">
              <IndustrialButton variant="ghost" size="sm" @click="focusCurrentSelected">
                空间聚焦
              </IndustrialButton>
              <IndustrialButton variant="default" size="sm" @click="navigateTo('/pallets')">
                托盘管理
              </IndustrialButton>
            </div>
            <p class="detail-tip">托盘换板、满托释放或异常恢复等副作用操作必须经由正式业务指令执行。</p>
          </template>

          <!-- S1 质量门禁详情 -->
          <template v-else-if="selectedObject.id === 'S1'">
            <div class="detail-type-sub">质量检测门禁工位 · 运行中</div>
            <dl class="detail-list">
              <dt>当前条码</dt>
              <dd class="mono-value">{{ selectedObject.data?.barcode }}</dd>
              <dt>毛重标称</dt>
              <dd class="mono-value">{{ selectedObject.data?.grossWeight }}</dd>
              <dt>实际称重</dt>
              <dd class="mono-value">{{ selectedObject.data?.actualWeight }}</dd>
              <dt>判定结果</dt>
              <dd><StatusTag tone="success" label="正常放行" /></dd>
              <dt>扫码相机</dt>
              <dd class="mono-value">{{ selectedObject.data?.camera }}</dd>
              <dt>称重仪表</dt>
              <dd class="mono-value">{{ selectedObject.data?.scale }}</dd>
              <dt>执行权威</dt>
              <dd>{{ selectedObject.data?.authority }}</dd>
            </dl>
            <div class="action-row">
              <IndustrialButton variant="default" size="sm" @click="navigateTo('/diagnostics')">
                设备诊断
              </IndustrialButton>
            </div>
          </template>

          <!-- S2 扫码分流详情 -->
          <template v-else-if="selectedObject.id === 'S2'">
            <div class="detail-type-sub">物流分流提升工位 · 运行中</div>
            <dl class="detail-list">
              <dt>当前条码</dt>
              <dd class="mono-value">{{ selectedObject.data?.barcode }}</dd>
              <dt>分流决策</dt>
              <dd><StatusTag tone="info" label="上层分流" /></dd>
              <dt>上层服务域</dt>
              <dd class="mono-value">{{ selectedObject.data?.upperDomain }}</dd>
              <dt>下层服务域</dt>
              <dd class="mono-value">{{ selectedObject.data?.lowerDomain }}</dd>
              <dt>分流相机</dt>
              <dd class="mono-value">{{ selectedObject.data?.camera }}</dd>
              <dt>核心码垛</dt>
              <dd class="sub-text">{{ selectedObject.data?.decision }}</dd>
            </dl>
            <div class="action-row">
              <IndustrialButton variant="default" size="sm" @click="navigateTo('/devices')">
                分流设备管理
              </IndustrialButton>
            </div>
          </template>

          <!-- 抓取点详情 -->
          <template v-else-if="selectedObject.kind === 'pick'">
            <div class="detail-type-sub">机械手末端取料工位 · 就绪</div>
            <dl class="detail-list">
              <dt>工位编码</dt>
              <dd class="mono-value">{{ selectedObject.data?.code || selectedObject.id }}</dd>
              <dt>物流层级</dt>
              <dd>
                <StatusTag
                  :tone="selectedObject.id === 'PICK-1' ? 'info' : 'warning'"
                  :label="
                    String(
                      selectedObject.data?.level ||
                        (selectedObject.id === 'PICK-1' ? '二层 (高位物流)' : '一层 (低位物流)'),
                    )
                  "
                />
              </dd>
              <dt>服务机械手</dt>
              <dd class="mono-value">{{ selectedObject.data?.robot }}</dd>
              <dt>码垛目标</dt>
              <dd class="mono-value">{{ selectedObject.data?.scope }}</dd>
              <dt>安装位置</dt>
              <dd>{{ selectedObject.data?.position }}</dd>
              <dt>计算时机</dt>
              <dd>{{ selectedObject.data?.calculation }}</dd>
              <dt>当前抓取任务</dt>
              <dd class="mono-value">{{ selectedObject.data?.task }}</dd>
              <dt>物流流向</dt>
              <dd class="sub-text">{{ selectedObject.data?.flow }}</dd>
            </dl>
          </template>

          <!-- 机器人设备详情 -->
          <template v-else-if="selectedObject.kind === 'robot'">
            <div class="detail-type-sub">龙门码垛机械手 · 运行中</div>
            <dl class="detail-list">
              <dt>设备标识</dt>
              <dd class="mono-value">{{ selectedObject.id }}</dd>
              <dt>设备名称</dt>
              <dd>{{ selectedObject.data?.robot }}</dd>
              <dt>工艺职责</dt>
              <dd>
                <StatusTag
                  :tone="selectedObject.id === 'ROBOT-A' ? 'info' : 'warning'"
                  :label="String(selectedObject.data?.duty || '码垛作业')"
                />
              </dd>
              <dt>服务托盘</dt>
              <dd class="mono-value">{{ selectedObject.data?.scope }}</dd>
              <dt>对应抓取点</dt>
              <dd class="mono-value">{{ selectedObject.data?.pickPoint }}</dd>
              <dt>机械手末端</dt>
              <dd>{{ selectedObject.data?.gripper }}</dd>
            </dl>
            <div class="action-row">
              <IndustrialButton variant="ghost" size="sm" @click="focusCurrentSelected">
                空间聚焦
              </IndustrialButton>
              <IndustrialButton variant="default" size="sm" @click="navigateTo('/devices')">
                设备管理
              </IndustrialButton>
              <IndustrialButton variant="default" size="sm" @click="navigateTo('/diagnostics')">
                设备诊断
              </IndustrialButton>
            </div>
          </template>

          <!-- 通用设备/工位详情 -->
          <template v-else>
            <dl class="detail-list">
              <dt>设备编码</dt>
              <dd class="mono-value">{{ selectedObject.id }}</dd>
              <template v-for="(v, k) in selectedObject.data" :key="k">
                <dt>{{ k }}</dt>
                <dd class="mono-value">{{ String(v) }}</dd>
              </template>
            </dl>
            <div class="action-row">
              <IndustrialButton variant="ghost" size="sm" @click="focusCurrentSelected">
                空间聚焦
              </IndustrialButton>
              <IndustrialButton variant="default" size="sm" @click="navigateTo('/devices')">
                设备管理
              </IndustrialButton>
              <IndustrialButton variant="default" size="sm" @click="navigateTo('/diagnostics')">
                设备诊断
              </IndustrialButton>
            </div>
          </template>

          <div class="drawer-footer">
            <IndustrialButton
              class="back-overview-btn"
              variant="ghost"
              size="sm"
              @click="selectedObject = null"
            >
              返回全景布局
            </IndustrialButton>
          </div>
        </template>

        <!-- 2. 未选中任何对象时，100% 还原原型母版现场布局概览 -->
        <template v-else>
          <div class="detail-header">
            <h2>现场布局 · 产线全景监控</h2>
            <StatusTag tone="info" label="1973 × 532" />
          </div>
          <div class="detail-type-sub">数字化物理基准 · 产线联动看板</div>
          <p class="page-subtitle">
            2D 数字化布局以现场图坐标为母版；3D 读取同一份
            PlantLayoutModel。点击设备、抓取点、机器人或托盘查看实时业务状态。
          </p>

          <dl class="detail-list">
            <dt>生产主视图</dt>
            <dd>2D 数字化全线</dd>
            <dt>空间增强</dt>
            <dd>3D 机械孪生 (可选)</dd>
            <dt>S1 质量门禁</dt>
            <dd>称重扫码 → 放行 / 剔除</dd>
            <dt>S2 分流门禁</dt>
            <dd>扫码分流 → 二层1号机 / 一层2号机及人工区</dd>
            <dt>双抓取点</dt>
            <dd class="sub-text">抓取点 1 (第 1 列 · 二层 · A区) / 抓取点 2 (第 6 列 · 一层 · B区)</dd>
            <dt>核心码垛</dt>
            <dd class="sub-text">1号机负责二层(A区全部托盘) / 2号机负责一层(B区全部托盘)</dd>
            <dt>工位总数</dt>
            <dd class="mono-value">20 托盘在线</dd>
          </dl>

          <div class="action-row" style="margin-top: 24px">
            <IndustrialButton
              variant="default"
              size="sm"
              @click="layoutMode = layoutMode === '2d' ? '3d' : '2d'"
            >
              切换至 {{ layoutMode === '2d' ? '3D 空间孪生' : '2D 生产布局' }}
            </IndustrialButton>
            <IndustrialButton variant="ghost" size="sm" @click="navigateTo('/devices')">
              设备通信监控
            </IndustrialButton>
          </div>
        </template>
      </aside>
    </div>
  </div>
</template>

<style scoped>
.layout-page {
  display: flex;
  flex-direction: column;
  width: 100%;
  height: 100%;
  overflow: hidden;
  background: var(--dps-bg);
}

/* 工具栏 */
.layout-toolbar {
  display: flex;
  flex-shrink: 0;
  gap: 12px;
  align-items: center;
  padding: 8px 16px;
  background: var(--dps-surface);
  border-bottom: 1px solid var(--dps-border);
}

.segmented {
  display: inline-flex;
  padding: 2px;
  background: var(--dps-bg);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
}

.segmented button {
  padding: 4px 12px;
  font-size: 13px;
  font-weight: 500;
  color: var(--dps-text-secondary);
  cursor: pointer;
  background: transparent;
  border: none;
  border-radius: 3px;
  transition: all 0.15s ease;
}

.segmented button:hover {
  color: var(--dps-text);
}

.segmented button.active {
  font-weight: 600;
  color: #fff;
  background: var(--dps-primary);
}

.preset-group {
  display: inline-flex;
  gap: 4px;
}

.layout-toolbar__note {
  font-size: 12px;
  color: var(--dps-text-secondary);
}

.layout-toolbar__note b {
  color: var(--dps-text);
}

.grow {
  flex-grow: 1;
}

/* 主展示体 */
.layout-body {
  display: grid;
  flex: 1;
  grid-template-columns: minmax(0, 1fr) 320px;
  min-height: 0;
  overflow: hidden;
}

/* 视口展示区 */
.layout-viewport {
  position: relative;
  display: flex;
  flex-direction: column;
  min-width: 0;
  height: 100%;
  overflow: hidden;
  background: var(--dps-bg);
}

.svg-stage {
  position: relative;
  display: flex;
  flex: 1;
  align-items: center;
  justify-content: center;
  min-height: 0;
  overflow: hidden;
}

.cad-reference-image {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  pointer-events: none;
  object-fit: contain;
  opacity: 0.52;
  mix-blend-mode: multiply;
}

html[data-theme='dark'] .cad-reference-image {
  opacity: 0.42;
  mix-blend-mode: screen;
}

.plant-svg {
  display: block;
  width: 100%;
  height: 100%;
  user-select: none;
}

/* 3D 展示区 */
.three-stage {
  position: relative;
  flex: 1;
  width: 100%;
  height: 100%;
  min-height: 0;
  overflow: hidden;
}

.three-canvas {
  display: block;
  width: 100%;
  height: 100%;
  outline: none;
}

.webgl-fallback {
  display: flex;
  flex-direction: column;
  gap: 12px;
  align-items: center;
  justify-content: center;
  height: 100%;
  color: var(--dps-text-secondary);
}

.scene-hover-tag {
  position: absolute;
  top: 12px;
  left: 12px;
  padding: 6px 12px;
  font-size: 12px;
  font-weight: 500;
  color: #fff;
  pointer-events: none;
  background: rgb(20 25 30 / 85%);
  border: 1px solid rgb(255 255 255 / 15%);
  border-radius: 4px;
  backdrop-filter: blur(4px);
}

/* 底部工业指示条 (.layout-stats 100% 对齐原型) */
.layout-stats {
  display: flex;
  flex-shrink: 0;
  gap: 14px;
  align-items: center;
  padding: 6px 16px;
  font-size: 11px;
  background: var(--dps-surface);
  border-top: 1px solid var(--dps-border);
}

.led-badge {
  display: inline-flex;
  align-items: center;
  font-family: var(--dps-font-mono, monospace);
  font-size: 11px;
  font-weight: 500;
}

.led-badge.success {
  color: #2e8b57;
}

html[data-theme='dark'] .led-badge.success {
  color: #4cd964;
}

.stats-item {
  color: var(--dps-text-secondary);
}

.mono-ref {
  font-family: var(--dps-font-mono, monospace);
  color: var(--dps-text-secondary);
  opacity: 0.8;
}

/* 2D 图例与提示 */
.legend {
  position: absolute;
  bottom: 12px;
  left: 16px;
  display: flex;
  gap: 14px;
  align-items: center;
  padding: 6px 12px;
  font-size: 12px;
  color: var(--dps-text-secondary);
  pointer-events: none;
  background: color-mix(in srgb, var(--dps-surface) 92%, transparent);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  backdrop-filter: blur(6px);
}

.legend span {
  display: inline-flex;
  gap: 6px;
  align-items: center;
}

.legend i {
  display: inline-block;
  width: 14px;
  height: 4px;
  border-radius: 2px;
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

.legend-badge {
  padding: 2px 6px;
  font-size: 11px;
  background: color-mix(in srgb, var(--dps-primary) 12%, transparent);
  border-radius: 3px;
}

.legend-badge b {
  color: var(--dps-primary);
}

.legend-note {
  color: var(--dps-text-secondary);
}

.legend-error {
  color: var(--dps-danger);
}

/* 右侧详情面板 */
.layout-detail {
  display: flex;
  flex-direction: column;
  padding: 20px;
  overflow-y: auto;
  background: var(--dps-surface);
  border-left: 1px solid var(--dps-border);
}

.detail-header {
  display: flex;
  gap: 8px;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 4px;
}

.detail-header h2 {
  margin: 0;
  font-size: 18px;
  font-weight: 700;
  color: var(--dps-text);
}

.detail-type-sub {
  margin-bottom: 12px;
  font-family: var(--dps-font-mono, monospace);
  font-size: 10px;
  font-weight: 600;
  color: var(--dps-text-secondary);
  letter-spacing: 0.5px;
}

.page-subtitle {
  margin: 0 0 16px;
  font-size: 12px;
  line-height: 1.6;
  color: var(--dps-text-secondary);
}

.detail-list {
  display: grid;
  grid-template-columns: 85px 1fr;
  row-gap: 10px;
  margin: 0 0 18px;
  font-size: 12px;
}

.detail-list dt {
  color: var(--dps-text-secondary);
}

.detail-list dd {
  margin: 0;
  font-weight: 500;
  color: var(--dps-text);
}

.mono-value {
  font-family: var(--dps-font-mono, monospace);
  font-weight: 600;
}

.sub-text {
  font-size: 11px;
  color: var(--dps-text-secondary);
}

.action-row {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin-bottom: 16px;
}

.detail-tip {
  margin: 0;
  font-size: 11px;
  line-height: 1.5;
  color: var(--dps-text-secondary);
}

.drawer-footer {
  margin-top: auto;
  padding-top: 16px;
  border-top: 1px solid var(--dps-border);
}

/* SVG 矢量元素样式 */
.zone-title {
  font-size: 13px;
  font-weight: 700;
  fill: var(--dps-text);
  pointer-events: none;
}

.zone-frame-a {
  fill: rgb(217 83 79 / 5%);
  stroke: #d9534f;
  stroke-width: 2.2;
  pointer-events: none;
}

.zone-frame-b {
  fill: rgb(74 144 226 / 4%);
  stroke: #4a90e2;
  stroke-width: 1.8;
  stroke-dasharray: 6 4;
  pointer-events: none;
}

.zone-badge-a {
  font-size: 11px;
  font-weight: 700;
  fill: #d9534f;
  pointer-events: none;
}

.zone-badge-b {
  font-size: 11px;
  font-weight: 700;
  fill: #4a90e2;
  pointer-events: none;
}

.manual-title {
  font-size: 14px;
  font-weight: 700;
  fill: #3b8f5b;
  pointer-events: none;
}

.manual-sub {
  font-size: 9px;
  font-weight: 500;
  fill: var(--dps-text-secondary);
  pointer-events: none;
}

.gantry-rail {
  fill: none;
  stroke: #80888c;
  stroke-width: 5;
  pointer-events: none;
}

.gantry-frame {
  fill: none;
  stroke: #90979a;
  stroke-width: 2;
  pointer-events: none;
}

.conveyor-shell {
  fill: #70787d;
  stroke: #4c555a;
  stroke-width: 1.4;
}

.conveyor-inner {
  fill: url('#rollersPattern');
  opacity: 0.96;
}

.robot-track {
  fill: #626b70;
  stroke: #343b3f;
  stroke-width: 1.4;
  pointer-events: none;
}

.robot-carriage {
  cursor: pointer;
  fill: #b58816;
  stroke: #725600;
  stroke-width: 1.5;
}

.robot-label {
  cursor: pointer;
  font-size: 10px;
  font-weight: 700;
  fill: #fff;
  pointer-events: none;
}

.manual-zone-rect {
  cursor: pointer;
  fill: color-mix(in srgb, #3d9560 6%, transparent);
  stroke: #57a170;
  stroke-width: 2;
  stroke-dasharray: 6 4;
}

.flow-line-ng {
  fill: none;
  stroke: #c84d57;
  stroke-width: 5;
  stroke-dasharray: 9 6;
  stroke-linecap: round;
  pointer-events: none;
}

.flow-line-normal {
  fill: none;
  stroke: #3d9560;
  stroke-width: 5;
  stroke-linecap: round;
  pointer-events: none;
}

.flow-line-upper {
  fill: none;
  stroke: #397ba4;
  stroke-width: 5;
  stroke-linecap: round;
  pointer-events: none;
}

.flow-line-lower {
  fill: none;
  stroke: #b38822;
  stroke-width: 5;
  stroke-linecap: round;
  pointer-events: none;
}

/* 机器外框 */
.machine-box {
  cursor: pointer;
  fill: #e8e1d3;
  stroke: #817767;
  stroke-width: 1.4;
}

html[data-theme='dark'] .machine-box {
  fill: #4a4e50;
  stroke: #7c8589;
}

.machine-box.ok {
  stroke: #3b8f5b;
  stroke-width: 2;
}

.scale-box {
  cursor: pointer;
  fill: #5d986d;
  stroke: #2d6b42;
  stroke-width: 1.5;
}

.camera-box {
  cursor: pointer;
  fill: #4d8eb2;
  stroke: #205975;
  stroke-width: 1.5;
}

.camera-lens {
  fill: #173e52;
}

.lift-box {
  cursor: pointer;
  fill: #76a285;
  stroke: #3e7050;
  stroke-width: 1.5;
}

.lift-title {
  font-size: 8px;
  font-weight: 700;
  fill: #fff;
  pointer-events: none;
}

.lift-sub {
  font-size: 6px;
  fill: #fff;
  pointer-events: none;
}

.pick-box {
  cursor: pointer;
  stroke-width: 1.5;
}

.pick-main {
  fill: #3f7fa7;
  stroke: #1d5b82;
  stroke-width: 1.8;
}

.pick-upper {
  fill: #3f7fa7;
  stroke: #205c81;
}

.pick-lower {
  fill: #b38822;
  stroke: #7c5c11;
  opacity: 0.9;
}

.pick-text-main {
  font-size: 7.5px;
  font-weight: 700;
  fill: #fff;
  pointer-events: none;
}

.pick-text-sub {
  font-size: 6px;
  font-weight: 500;
  fill: rgb(255 255 255 / 92%);
  pointer-events: none;
}

.forklift-arrow {
  fill: none;
  stroke: #c5a930;
  stroke-width: 3.5;
  stroke-linecap: round;
  stroke-linejoin: round;
}

.forklift-text {
  font-weight: 700;
  fill: #9a7d18;
}

.carton-rect {
  fill: #c99357;
  stroke: #9b6c36;
  stroke-width: 1.2;
}

.device-title {
  font-size: 9px;
  font-weight: 700;
  fill: var(--dps-text);
  pointer-events: none;
}

.mini-label {
  font-size: 8px;
  fill: var(--dps-text-secondary);
  pointer-events: none;
}

.mini-label.danger-text {
  fill: #c84d57;
}

.tiny-label {
  font-size: 6.5px;
  font-weight: 600;
  fill: #fff;
  pointer-events: none;
}

/* 托盘工位节点 (顶层绘制，永远清晰) */
.pallet-station-node {
  cursor: pointer;
  outline: none;
}

.station-rect {
  fill: #d8c9ac;
  stroke: #7e6d50;
  stroke-width: 1.4;
  transition: all 0.2s ease;
}

.station-progress-bar {
  fill: rgb(20 25 28 / 20%);
  pointer-events: none;
}

.station-code {
  font-size: 10px;
  font-weight: 700;
  fill: #222;
  text-anchor: middle;
  pointer-events: none;
  paint-order: stroke fill;
  stroke: #fff;
  stroke-width: 1.5px;
}

.station-count {
  font-size: 8px;
  font-weight: 600;
  fill: #333;
  text-anchor: middle;
  pointer-events: none;
  paint-order: stroke fill;
  stroke: #fff;
  stroke-width: 1px;
}

/* 托盘状态变色 */
.pallet-station-node.running .station-rect {
  fill: #e1c156;
  stroke: #98781d;
}

.pallet-station-node.full .station-rect {
  fill: #72b487;
  stroke: #397a4e;
}

.pallet-station-node.fault .station-rect {
  fill: #d96b75;
  stroke: #8e2b34;
}

/* 选中高亮光晕效果 */
.clickable-element:hover .machine-box,
.clickable-element:hover .camera-box,
.clickable-element:hover .scale-box,
.clickable-element:hover .lift-box,
.clickable-element:hover .pick-box,
.clickable-element:hover .robot-carriage,
.pallet-station-node:hover .station-rect {
  stroke-width: 2.5;
  filter: brightness(1.05);
}

.clickable-element.selected .machine-box,
.clickable-element.selected .camera-box,
.clickable-element.selected .scale-box,
.clickable-element.selected .lift-box,
.clickable-element.selected .pick-box,
.clickable-element.selected .robot-carriage,
.pallet-station-node.selected .station-rect {
  stroke: var(--dps-primary) !important;
  stroke-width: 3.5 !important;
  filter: drop-shadow(0 0 6px color-mix(in srgb, var(--dps-primary) 60%, transparent));
}
</style>
