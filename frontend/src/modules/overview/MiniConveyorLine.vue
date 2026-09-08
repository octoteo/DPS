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
const normalizedStations = computed(() => {
  const map = new Map<string, PalletStation>()
  for (const s of props.stations) {
    map.set(s.palletStationId, s)
  }

  const list = []
  // Top: L01 ~ L10
  for (let i = 1; i <= 10; i++) {
    const id = `L${String(i).padStart(2, '0')}`
    const st = map.get(id)
    list.push(formatStation(id, 'L', i, topY, st))
  }
  // Bottom: R01 ~ R10
  for (let i = 1; i <= 10; i++) {
    const id = `R${String(i).padStart(2, '0')}`
    const st = map.get(id)
    list.push(formatStation(id, 'R', i, bottomY, st))
  }
  return list
})

function formatStation(
  id: string,
  side: 'L' | 'R',
  col: number,
  y: number,
  st: PalletStation | undefined,
) {
  const x = startX + (col - 1) * step
  const rawState = st?.state ?? 'Empty'
  const done = st?.currentCycle?.totalPlacedCount ?? 0
  const total = st?.currentCycle?.recipe?.totalBoxes ?? 48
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
    side,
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
  if (router) {
    void router.push({ path: '/pallets', query: { highlight: id } })
  }
}
</script>

<template>
  <div class="mini-conveyor-container">
    <svg
      class="plant-svg runtime"
      viewBox="0 0 1200 500"
      preserveAspectRatio="xMidYMid meet"
      role="img"
      aria-label="DPS 双龙门智能码垛实时微缩产线"
    >
      <!-- 背景基座 -->
      <rect width="1200" height="500" fill="var(--dps-canvas-bg)" rx="4" />

      <!-- A区与B区服务域底层色块 -->
      <rect class="zone-a" x="78" y="38" width="510" height="425" rx="6" />
      <rect class="zone-b" x="588" y="38" width="530" height="425" rx="6" />

      <!-- 10 列导轨中心参考虚线 -->
      <g class="rail-guides">
        <template v-for="c in 10" :key="c">
          <line
            class="grid-line"
            :x1="colCenterX(c)"
            y1="45"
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
        <rect
          class="conveyor-box"
          :x="currentBoxX.toFixed(1)"
          y="228"
          width="38"
          height="44"
          rx="3"
        />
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

      <!-- 抓取点 1 (第 1 列上部) 与 抓取点 2 (第 6 列上部) -->
      <g class="pick-stations">
        <!-- 抓取点 1 -->
        <g :transform="`translate(${colCenterX(1) - 43}, 208)`">
          <rect class="pick" width="86" height="84" rx="5" />
          <text x="43" y="36" text-anchor="middle" font-size="12" font-weight="700" fill="#fff">
            抓取点 1
          </text>
          <text x="43" y="58" text-anchor="middle" font-size="10" fill="#e0f2fe">第 1 列</text>
        </g>
        <!-- 抓取点 2 -->
        <g :transform="`translate(${colCenterX(6) - 43}, 208)`">
          <rect class="pick" width="86" height="84" rx="5" />
          <text x="43" y="36" text-anchor="middle" font-size="12" font-weight="700" fill="#fff">
            抓取点 2
          </text>
          <text x="43" y="58" text-anchor="middle" font-size="10" fill="#e0f2fe">第 6 列</text>
        </g>
      </g>

      <!-- 20 个托盘工位矩阵 (上排 L01~L10，下排 R01~R10) -->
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
          <text
            :x="st.x + stationW / 2"
            :y="st.y + 26"
            text-anchor="middle"
            font-size="13"
            font-weight="750"
          >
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

      <!-- 1号龙门机械手 (服务列 1~5) -->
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
        />
        <rect class="carriage" x="-30" y="209" width="60" height="82" rx="5" />
        <text x="0" y="201" text-anchor="middle" font-size="12" font-weight="800">
          {{ props.robotA.name }}
        </text>
        <circle
          v-if="props.robotA.state === 'fault'"
          class="alarm-ring"
          cx="0"
          cy="250"
          r="42"
        />
      </g>

      <!-- 2号龙门机械手 (服务列 6~10) -->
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
        />
        <rect class="carriage" x="-30" y="209" width="60" height="82" rx="5" />
        <text x="0" y="201" text-anchor="middle" font-size="12" font-weight="800">
          {{ props.robotB.name }}
        </text>
        <circle
          v-if="props.robotB.state === 'fault'"
          class="alarm-ring"
          cx="0"
          cy="250"
          r="42"
        />
      </g>

      <!-- 底部服务域说明 -->
      <text x="330" y="485" text-anchor="middle" font-size="11" fill="var(--dps-info)">
        1号龙门 · Robot 1 服务域 (列 1–5)
      </text>
      <text x="850" y="485" text-anchor="middle" font-size="11" fill="var(--dps-primary)">
        2号龙门 · Robot 2 服务域 (列 6–10)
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
</style>
