<script setup lang="ts">
import { computed, ref, onMounted, onBeforeUnmount } from 'vue'
import { useRouter } from 'vue-router'
import type { PalletStation } from '@/contracts/production'

export interface RobotInfo {
  id: 'A' | 'B'
  name: string
  state: 'running' | 'fault' | 'idle'
  col: number
  task: string
}

const props = withDefaults(
  defineProps<{
    stations?: PalletStation[]
    robotA?: RobotInfo
    robotB?: RobotInfo
    conveyorSpeed?: number
    activeBoxStage?: string
  }>(),
  {
    stations: () => [],
    robotA: () => ({
      id: 'A',
      name: '1号龙门',
      state: 'idle',
      col: 3,
      task: '等待调度',
    }),
    robotB: () => ({
      id: 'B',
      name: '2号龙门',
      state: 'idle',
      col: 8,
      task: '等待调度',
    }),
    conveyorSpeed: 18.5,
    activeBoxStage: '正常输送',
  },
)

const emit = defineEmits<{
  (e: 'select-station', stationId: string): void
}>()

const router = useRouter()

// 产线几何常量 (对齐 RC3 原型坐标系统)
const startX = 105
const step = 100
const stationW = 78
const stationH = 66
const topY = 64
const bottomY = 386

// 动画模拟进箱位置 (0% ~ 100%)
const boxPct = ref(25)
let animTimer: number | null = null

onMounted(() => {
  animTimer = window.setInterval(() => {
    boxPct.value = (boxPct.value + 1.2) % 100
  }, 100)
})

onBeforeUnmount(() => {
  if (animTimer !== null) {
    window.clearInterval(animTimer)
  }
})

// 归一化 20 个托盘工位状态数据
// 物理与工艺不变量：
// A 区 (1号机械手服务域 · 红框内第 1~5 列上下两排)：上排 A01~A05，下排 A06~A10
// B 区 (2号机械手服务域 · 第 6~10 列上下两排)：上排 B01~B05，下排 B06~B10
const normalizedStations = computed(() => {
  const map = new Map<string, PalletStation>()
  for (const s of props.stations) {
    map.set(s.palletStationId.toUpperCase(), s)
  }

  function getStationFor(code: string, pNum: number, legacyId: string): PalletStation | undefined {
    return (
      map.get(code.toUpperCase()) ??
      map.get(`P${String(pNum).padStart(2, '0')}`) ??
      map.get(legacyId.toUpperCase())
    )
  }

  const list = []

  // 1. A 区上排 (第 1~5 列，A01~A05，对应 CAD P01~P05，legacy L01~L05)
  for (let col = 1; col <= 5; col++) {
    const code = `A${String(col).padStart(2, '0')}`
    const st = getStationFor(code, col, `L${String(col).padStart(2, '0')}`)
    list.push(formatStation(code, 'A区', col, topY, st))
  }

  // 2. B 区上排 (第 6~10 列，B01~B05，对应 CAD P06~P10，legacy L06~L10)
  for (let col = 6; col <= 10; col++) {
    const subIdx = col - 5
    const code = `B${String(subIdx).padStart(2, '0')}`
    const st = getStationFor(code, col, `L${String(col).padStart(2, '0')}`)
    list.push(formatStation(code, 'B区', col, topY, st))
  }

  // 3. A 区下排 (第 1~5 列，A06~A10，对应 CAD P11~P15，legacy R01~R05)
  for (let col = 1; col <= 5; col++) {
    const subIdx = col + 5
    const code = `A${String(subIdx).padStart(2, '0')}`
    const st = getStationFor(code, col + 10, `R${String(col).padStart(2, '0')}`)
    list.push(formatStation(code, 'A区', col, bottomY, st))
  }

  // 4. B 区下排 (第 6~10 列，B06~B10，对应 CAD P16~P20，legacy R06~R10)
  for (let col = 6; col <= 10; col++) {
    const subIdx = col // 6..10
    const code = `B${String(subIdx).padStart(2, '0')}`
    const st = getStationFor(code, col + 10, `R${String(col).padStart(2, '0')}`)
    list.push(formatStation(code, 'B区', col, bottomY, st))
  }

  return list
})

function formatStation(id: string, area: string, col: number, y: number, st: PalletStation | undefined) {
  const x = startX + (col - 1) * step
  const rawState = st?.state ?? 'Empty'
  const done = st?.currentCycle?.totalPlacedCount ?? 0
  const total = st?.currentCycle?.recipe.totalBoxes ?? 48
  const progress = total > 0 ? Math.min(1, done / total) : 0

  let cssClass = 'idle'
  let label = '空闲'
  if (rawState === 'Blocked') {
    cssClass = 'fault'
    label = '故障'
  } else if (rawState === 'Full') {
    cssClass = 'full'
    label = '满托'
  } else if (rawState === 'Active' || (st?.currentCycle && done > 0)) {
    cssClass = 'running'
    label = '码垛中'
  }

  return {
    id,
    area,
    col,
    x,
    y,
    rawState,
    cssClass,
    label,
    done,
    total,
    progress,
  }
}

function colCenterX(col: number): number {
  return startX + (col - 1) * step + stationW / 2
}

const robotAX = computed(() => colCenterX(Math.max(1, Math.min(5, props.robotA.col))))
const robotBX = computed(() => colCenterX(Math.max(6, Math.min(10, props.robotB.col))))

const currentBoxX = computed(() => {
  return 80 + (boxPct.value / 100) * 1000
})

function onStationClick(id: string): void {
  emit('select-station', id)
  void router.push({ path: '/pallets', query: { highlight: id } })
}
</script>

<template>
  <div class="mini-conveyor-container">
    <svg
      class="plant-svg runtime"
      viewBox="0 0 1200 500"
      preserveAspectRatio="xMidYMid meet"
      role="img"
      aria-label="DPS 双机械手智能码垛实时微缩产线"
    >
      <!-- 背景基座 -->
      <rect width="1200" height="500" fill="var(--dps-canvas-bg)" rx="4" />

      <!-- A区与B区服务域底层色块 (A区为醒目红框，彻底完整包裹第 1~5 列上下两排全部 10 个托盘 A01~A10、抓取点 1 及 1号机械手服务域) -->
      <rect class="zone-a" x="68" y="36" width="524" height="430" rx="6" />
      <text x="78" y="56" class="zone-badge-a" font-size="11" font-weight="700" fill="#d9534f">
        A 区码垛核心 · 红框范围 (1号机 · 二层 · A01~A10)
      </text>

      <!-- B区服务域底层色块 (覆盖第 6~10 列上下两排托盘 B01~B10、抓取点 2 及 2号机械手服务域) -->
      <rect class="zone-b" x="596" y="36" width="538" height="430" rx="6" />
      <text x="606" y="56" class="zone-badge-b" font-size="11" font-weight="700" fill="#3b82f6">
        B 区码垛核心 (2号机 · 一层 · B01~B10)
      </text>

      <!-- 10 列导轨中心参考虚线 -->
      <g class="rail-guides">
        <template v-for="c in 10" :key="c">
          <line
            class="grid-line"
            :x1="colCenterX(c)"
            y1="64"
            :x2="colCenterX(c)"
            y2="455"
            stroke-dasharray="3 5"
          />
          <text :x="colCenterX(c)" y="28" text-anchor="middle" font-size="11" class="mono-t">
            第{{ c }}列
          </text>
        </template>
      </g>

      <!-- 中央主输送机机架 -->
      <rect class="conveyor" x="70" y="218" width="1060" height="64" rx="6" />

      <!-- 输送机滚筒阵列 (48 根滚柱) -->
      <g class="rollers">
        <line
          v-for="idx in 48"
          :key="idx"
          class="roller"
          :x1="80 + (idx - 1) * 22"
          y1="228"
          :x2="80 + (idx - 1) * 22"
          y2="272"
        />
      </g>

      <!-- 输送线动态流向标线 -->
      <path class="flow" d="M100 250 H1100" />
      <polygon points="1100,250 1080,241 1080,259" fill="#ffffff" />

      <!-- 输送线在途纸箱 (动态流动) -->
      <g class="box-flow-cursor" aria-label="输送纸箱">
        <rect class="conveyor-box" :x="currentBoxX.toFixed(1)" y="228" width="38" height="44" rx="3" />
        <text
          :x="(currentBoxX + 19).toFixed(1)"
          y="222"
          text-anchor="middle"
          font-size="10"
          font-weight="600"
        >
          {{ activeBoxStage }}
        </text>
      </g>

      <!-- 抓取点 1 (第 1 列 · 二层物流) 与 抓取点 2 (第 6 列 · 一层物流) -->
      <g class="pick-stations">
        <!-- 抓取点 1 -->
        <g :transform="`translate(${colCenterX(1) - 43}, 208)`">
          <rect class="pick" width="86" height="84" rx="5" />
          <text x="43" y="34" text-anchor="middle" font-size="12" font-weight="700" fill="#fff">
            抓取点 1
          </text>
          <text x="43" y="52" text-anchor="middle" font-size="10" font-weight="600" fill="#bae6fd">
            二层 · A区
          </text>
          <text x="43" y="68" text-anchor="middle" font-size="9" fill="#e0f2fe">第 1 列</text>
        </g>
        <!-- 抓取点 2 -->
        <g :transform="`translate(${colCenterX(6) - 43}, 208)`">
          <rect class="pick" width="86" height="84" rx="5" />
          <text x="43" y="34" text-anchor="middle" font-size="12" font-weight="700" fill="#fff">
            抓取点 2
          </text>
          <text x="43" y="52" text-anchor="middle" font-size="10" font-weight="600" fill="#fef08a">
            一层 · B区
          </text>
          <text x="43" y="68" text-anchor="middle" font-size="9" fill="#fef9c3">第 6 列</text>
        </g>
      </g>

      <!-- 机械手导轨与中央滑座机构 (1号机负责二层A区，2号机负责一层B区；置于托盘底层导轨层，绝不遮挡托盘编码与状态) -->
      <!-- 1号机械手 (服务列 1~5 · 二层 · A区) -->
      <g
        class="gantry-robot robot-a"
        :transform="`translate(${robotAX}, 0)`"
        @click="router?.push('/manual')"
      >
        <rect
          :class="['gantry', props.robotA.state === 'fault' ? 'fault' : '']"
          x="-16"
          y="43"
          width="32"
          height="414"
          rx="5"
          opacity="0.32"
        />
        <rect class="carriage" x="-30" y="209" width="60" height="82" rx="5" />
        <text x="0" y="201" text-anchor="middle" font-size="12" font-weight="800">
          {{ props.robotA.name }}
        </text>
        <circle v-if="props.robotA.state === 'fault'" class="alarm-ring" cx="0" cy="250" r="42" />
      </g>

      <!-- 2号机械手 (服务列 6~10 · 一层 · B区) -->
      <g
        class="gantry-robot robot-b"
        :transform="`translate(${robotBX}, 0)`"
        @click="router?.push('/manual')"
      >
        <rect
          :class="['gantry', props.robotB.state === 'fault' ? 'fault' : '']"
          x="-16"
          y="43"
          width="32"
          height="414"
          rx="5"
          opacity="0.32"
        />
        <rect class="carriage" x="-30" y="209" width="60" height="82" rx="5" />
        <text x="0" y="201" text-anchor="middle" font-size="12" font-weight="800">
          {{ props.robotB.name }}
        </text>
        <circle v-if="props.robotB.state === 'fault'" class="alarm-ring" cx="0" cy="250" r="42" />
      </g>

      <!-- 20 个托盘工位矩阵 (置于顶层，确保 A01~A10 与 B01~B10 全部 20 个托盘清晰可读可点击) -->
      <g class="stations-group">
        <g
          v-for="st in normalizedStations"
          :key="st.id"
          class="station-node"
          tabindex="0"
          :title="`托盘位 ${st.id} · ${st.label} (${st.done}/${st.total})`"
          @click="onStationClick(st.id)"
        >
          <!-- 工位外框 -->
          <rect
            :class="['station', st.cssClass]"
            :x="st.x"
            :y="st.y"
            :width="stationW"
            :height="stationH"
            rx="4"
          />

          <!-- 码放进度填充底色 (从下往上增长) -->
          <rect
            v-if="st.progress > 0"
            class="pallet-progress"
            :x="st.x"
            :y="st.y + stationH - st.progress * stationH"
            :width="stationW"
            :height="st.progress * stationH"
            rx="2"
          />

          <!-- 工位编号与箱数读数 -->
          <text :x="st.x + stationW / 2" :y="st.y + 26" text-anchor="middle" font-size="13" font-weight="750">
            {{ st.id }}
          </text>
          <text
            class="mono-t"
            :x="st.x + stationW / 2"
            :y="st.y + 46"
            text-anchor="middle"
            font-size="11"
            font-weight="600"
          >
            {{ st.done }}/{{ st.total }}
          </text>

          <!-- 故障报警光环 (如有) -->
          <circle
            v-if="st.cssClass === 'fault'"
            class="alarm-ring"
            :cx="st.x + stationW / 2"
            :cy="st.y + stationH / 2"
            r="36"
          />
        </g>
      </g>

      <!-- 底部服务域说明 -->
      <text x="330" y="485" text-anchor="middle" font-size="11" font-weight="600" fill="#d9534f">
        1号机械手 · 二层 (A区 · A01~A10 · 列 1–5)
      </text>
      <text x="810" y="485" text-anchor="middle" font-size="11" font-weight="600" fill="#3b82f6">
        2号机械手 · 一层 (B区 · B01~B10 · 列 6–10)
      </text>
    </svg>

    <!-- 底部状态图例 (Legend) -->
    <div class="plant-legend">
      <span><i class="legend-dot" style="background: #d7c5a4"></i>空闲</span>
      <span><i class="legend-dot" style="background: #e2c35d"></i>码垛中</span>
      <span><i class="legend-dot" style="background: #78b890"></i>满托</span>
      <span><i class="legend-dot" style="background: #de737c"></i>异常</span>
    </div>
  </div>
</template>

<style scoped>
.mini-conveyor-container {
  position: relative;
  width: 100%;
  height: 100%;
  min-height: 290px;
  background: var(--dps-canvas-bg);
  border-radius: 6px;
  overflow: hidden;
  border: 1px solid var(--dps-border);
}

.plant-svg {
  width: 100%;
  height: 100%;
  display: block;
}

.station-node {
  cursor: pointer;
  outline: none;
}

.station-node:hover .station {
  stroke: var(--dps-primary);
  stroke-width: 3;
}

.gantry-robot {
  cursor: pointer;
  transition: transform 0.45s cubic-bezier(0.2, 0.8, 0.3, 1);
}

.gantry-robot:hover .carriage {
  filter: brightness(1.15);
}

.plant-legend {
  position: absolute;
  right: 14px;
  bottom: 8px;
  left: auto;
  display: flex;
  gap: 10px;
  background: var(--dps-surface, #fff);
  padding: 3px 10px;
  border-radius: 4px;
  border: 1px solid var(--dps-border);
  box-shadow: 0 1px 3px rgb(0 0 0 / 8%);
  font-size: 11px;
}
</style>
