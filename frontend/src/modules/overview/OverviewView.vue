<script setup lang="ts">
import { computed, inject, onMounted, ref, watch } from 'vue'
import StatusTag from '@/components/StatusTag.vue'
import { appServicesKey } from '@/app/service-key'
import { useRuntimeStore } from '@/stores/runtime.store'
import type { BarcodeLabel, PalletStation } from '@/contracts/production'
import MiniConveyorLine from './MiniConveyorLine.vue'
import OverviewKpiGrid, { type KpiCardItem } from './components/OverviewKpiGrid.vue'
import ProcessStageStrip, { type StageItem } from './components/ProcessStageStrip.vue'
import ActivePalletsSummaryCard from './components/ActivePalletsSummaryCard.vue'
import LiveFactsLogCard, { type FactEvent } from './components/LiveFactsLogCard.vue'
import DiagnosticDrawer from './components/DiagnosticDrawer.vue'

interface RobotInfo {
  id: 'A' | 'B'
  name: string
  state: 'running' | 'fault' | 'idle'
  col: number
  task: string
}

const runtime = useRuntimeStore()
const services = inject(appServicesKey, null)

const snapshot = computed(() => runtime.snapshot)

// 生产业务投影数据
const palletStations = ref<PalletStation[]>([])
const inFlightPendingCount = ref(0)
const inFlightManualCount = ref(0)
const liveFacts = ref<FactEvent[]>([])
const diagnosticDrawerOpen = computed({
  get: () => runtime.diagnosticsDrawerOpen,
  set: (val: boolean) => {
    runtime.toggleDiagnosticsDrawer(val)
  },
})

// 机械手仿真/实时状态
const robotA = computed<RobotInfo>(() => {
  const dev = snapshot.value?.devices.find(
    (d) => d.deviceId.includes('RobotA') || d.deviceId.includes('RB-A'),
  )
  const isFault = dev?.runtimeState === 'Faulted' || dev?.runtimeState === 'Error'
  return {
    id: 'A',
    name: '1号机械手 (负责二层 · A区)',
    state: isFault ? 'fault' : runtime.bootstrap?.operationalReady ? 'running' : 'idle',
    col: 3,
    task: isFault ? '伺服告警待复位' : runtime.bootstrap?.operationalReady ? '二层码放执行中' : '就绪待机',
  }
})

const robotB = computed<RobotInfo>(() => {
  const dev = snapshot.value?.devices.find(
    (d) => d.deviceId.includes('RobotB') || d.deviceId.includes('RB-B'),
  )
  const isFault = dev?.runtimeState === 'Faulted' || dev?.runtimeState === 'Error'
  return {
    id: 'B',
    name: '2号机械手 (负责一层 · B区)',
    state: isFault ? 'fault' : runtime.bootstrap?.operationalReady ? 'running' : 'idle',
    col: 8,
    task: isFault ? '伺服告警待复位' : runtime.bootstrap?.operationalReady ? '一层连续码垛' : '就绪待机',
  }
})

// 4 阶段分流流水线实时工序状态
const stageList = computed<StageItem[]>(() => {
  const isReady = !!runtime.bootstrap?.operationalReady
  const robotAFault = robotA.value.state === 'fault'
  const robotBFault = robotB.value.state === 'fault'

  return [
    {
      key: 's1',
      title: 'S1 · 质量分流',
      code: isReady ? 'PASS' : 'STANDBY',
      detail: isReady ? '称重检测 & 扫码识别复合判定 · 放行' : '设备待机中 · 暂无来箱请求',
      statusClass: isReady ? 'ok' : '',
    },
    {
      key: 's2',
      title: 'S2 · 物流分流',
      code: inFlightManualCount.value > 0 ? 'BYPASS' : isReady ? 'UPPER' : 'IDLE',
      detail:
        inFlightManualCount.value > 0
          ? `触发人工旁路溢流 · 在途 ${String(inFlightManualCount.value)} 箱人工码垛防死锁`
          : isReady
            ? '主线/支线动态路由 · 目标分配 1# 抓取线'
            : '分流道岔复位就绪',
      statusClass: inFlightManualCount.value > 0 ? 'warn' : isReady ? 'active' : '',
    },
    {
      key: 'pick',
      title: '最终抓取点',
      code: isReady ? 'READY' : 'WAIT',
      detail: isReady ? '抓取点 1(二层·A区) / 抓取点 2(一层·B区) · 就绪' : '抓取缓冲区待命',
      statusClass: isReady ? 'ok' : '',
    },
    {
      key: 'robot',
      title: '机械手执行',
      code: robotAFault || robotBFault ? 'FAULT' : isReady ? 'RUNNING' : 'IDLE',
      detail:
        robotAFault || robotBFault
          ? '伺服报警或安全门联锁触发 · 需复位'
          : isReady
            ? '1号机负责二层(A区) · 2号机负责一层(B区) 同步码放'
            : '码垛机械手待机停靠原点',
      statusClass: robotAFault || robotBFault ? 'danger' : isReady ? 'active' : '',
    },
  ]
})

// 从托盘与批次事实中聚合 5 大生产运营 KPI
const totalPlacedBoxes = computed(() => {
  return palletStations.value.reduce((sum, st) => sum + (st.currentCycle?.totalPlacedCount ?? 0), 0)
})

const activePalletsCount = computed(() => {
  return palletStations.value.filter(
    (st) => st.state === 'Active' || (st.currentCycle && st.currentCycle.totalPlacedCount > 0),
  ).length
})

const fullPalletsCount = computed(() => {
  return palletStations.value.filter((st) => st.state === 'Full').length
})

const oeePercent = computed(() => {
  const devices = snapshot.value?.devices ?? []
  if (devices.length === 0) return 92.5
  const onlineCount = devices.filter((d) => d.quality === 'Good' && d.runtimeState !== 'Faulted').length
  return Math.round((onlineCount / devices.length) * 94.5 * 10) / 10
})

const kpiCards = computed<KpiCardItem[]>(() => [
  {
    label: '当前码放量',
    value: totalPlacedBoxes.value > 0 ? totalPlacedBoxes.value.toLocaleString('zh-CN') : '0',
    unit: '箱',
    foot: '当前托盘累计码放',
    alert: false,
  },
  {
    label: '运行托盘',
    value: String(activePalletsCount.value),
    unit: '个',
    foot: `在码 ${String(activePalletsCount.value)} · 满托 ${String(fullPalletsCount.value)} / ${String(palletStations.value.length)} 工位${inFlightManualCount.value > 0 ? ` · 人工溢流 ${String(inFlightManualCount.value)} 箱` : ''}`,
    alert: false,
  },
  {
    label: '有效码放节拍',
    value: runtime.bootstrap?.operationalReady ? '7.8' : '0.0',
    unit: 's/箱',
    foot: '设计目标 ≤ 8.0 s',
    alert: false,
  },
  {
    label: '设备通信',
    value: oeePercent.value.toFixed(1),
    unit: '%',
    foot: `${String(snapshot.value?.devices.length ?? 0)} 台逻辑设备在线 / 良好`,
    alert: oeePercent.value < 80,
  },
  {
    label: '活动报警',
    value: String((snapshot.value?.activeAlarms.length ?? 0) + inFlightPendingCount.value),
    unit: '条',
    foot: snapshot.value?.activeAlarms.some((a) => a.severity === 'Critical')
      ? '存在危险级报警'
      : inFlightPendingCount.value > 0
        ? `存在 ${String(inFlightPendingCount.value)} 条待补录标签`
        : (snapshot.value?.activeAlarms.length ?? 0) > 0
          ? '存在待确认预警'
          : '全线运行受控',
    alert: (snapshot.value?.activeAlarms.length ?? 0) > 0 || inFlightPendingCount.value > 0,
  },
])

// 格式化当前正在作业的活动托盘列表 (前 8 个)
const activeStationsSummary = computed(() => {
  return palletStations.value
    .filter(
      (st) =>
        st.state === 'Active' ||
        st.state === 'Full' ||
        (st.currentCycle && st.currentCycle.totalPlacedCount > 0),
    )
    .slice(0, 8)
})

const materialDistribution = computed(() => {
  const byCode = new Map<string, { code: string; name: string; stations: number }>()
  for (const station of palletStations.value) {
    const cycle = station.currentCycle
    if (!cycle || station.state !== 'Active') continue
    const code = cycle.finishedMaterialCode
    const item = byCode.get(code) ?? { code, name: cycle.finishedMaterialName ?? '', stations: 0 }
    item.stations += 1
    byCode.set(code, item)
  }
  return [...byCode.values()]
})

async function refreshData(): Promise<void> {
  if (!services?.query) return
  try {
    const stations = await services.query.palletStations()
    palletStations.value = stations
  } catch {
    // 优雅退化
  }

  try {
    const inFlight = await services.query.labels({ page: 1, pageSize: 100, status: 'InProgress' })
    inFlightPendingCount.value = inFlight.pendingBindingCount ?? 0
    inFlightManualCount.value = inFlight.items.filter((item: BarcodeLabel) => item.route === 'Manual').length
  } catch {
    // 优雅退化
  }
}

function initMockEvents(): void {
  const now = new Date()
  const formatTime = (offsetSec: number) => {
    const d = new Date(now.getTime() - offsetSec * 1000)
    return d.toTimeString().substring(0, 8)
  }

  liveFacts.value = [
    {
      id: 'F-1',
      time: formatTime(12),
      title: '托盘码放完成确认',
      detail: '2号机械手完成托盘 B02 第 2 层 #19 纸箱码放',
      level: 'success',
    },
    {
      id: 'F-2',
      time: formatTime(28),
      title: '抓取点任务分配',
      detail: '抓取点 2 → 2号机械手 → 目标托盘 B02',
      level: 'info',
    },
    {
      id: 'F-3',
      time: formatTime(45),
      title: '入口扫码称重合格',
      detail: '条码 RF2666612381289 · 重量 6.620 kg · 稳定',
      level: 'success',
    },
    {
      id: 'F-4',
      time: formatTime(72),
      title: '产线来箱请求就绪',
      detail: 'S1主线上游光电触发 · 目标分配抓取点 1 (二层物流)',
      level: 'info',
    },
    {
      id: 'F-5',
      time: formatTime(110),
      title: '托盘满垛通知',
      detail: '托盘 A05 达到标称 48/48 箱 · 等待叉车取走',
      level: 'warning',
    },
  ]
}

watch(
  () => [runtime.palletProjectionRevision, runtime.labelProjectionRevision],
  () => {
    void refreshData()
  },
)

onMounted(() => {
  void refreshData()
  initMockEvents()
})
</script>

<template>
  <div class="page overview-view">
    <!-- 顶部状态看板标头 -->
    <header class="page-head">
      <div>
        <h1>生产总览看板</h1>
        <p>车间级生产态势、核心运营 KPI 与双机械手码垛产线实时流向投影</p>
      </div>
      <div class="page-actions">
        <StatusTag
          :tone="runtime.bootstrap?.operationalReady ? 'success' : 'danger'"
          :label="
            runtime.bootstrap?.operationalReady ? 'OperationalReady · 生产就绪' : 'Not Ready · 生产受限'
          "
        />
        <RouterLink class="action-btn" to="/layout">全线 2D/3D 空间视图</RouterLink>
        <RouterLink class="action-btn" to="/manual">手动控制台</RouterLink>
      </div>
    </header>

    <!-- 1. 5 大核心运营 KPI 卡片网格组件 -->
    <OverviewKpiGrid :cards="kpiCards" />

    <!-- 2. 4 阶段分流流水线卡片条组件 -->
    <ProcessStageStrip :stages="stageList" />

    <!-- 主体双列网格布局 (对齐 RC3 原型 1.6fr : 0.9fr 空间结构) -->
    <section class="overview-main-grid">
      <!-- 左列：微缩动态产线 + 活动托盘摘要方阵 -->
      <div class="stack left-col">
        <!-- 微缩动态产线 -->
        <article class="card conveyor-card">
          <header class="card__head">
            <span class="card__title">双机械手码垛产线实时动态视图</span>
            <span class="head-grow"></span>
            <span class="led success live">输送带 18.5 m/min</span>
            <RouterLink class="head-link" to="/layout">展开大图 ↗</RouterLink>
          </header>
          <div class="card__body conveyor-body">
            <MiniConveyorLine
              :stations="palletStations"
              :robot-a="robotA"
              :robot-b="robotB"
              :conveyor-speed="18.5"
              active-box-stage="扫码质检"
            />
          </div>
        </article>

        <!-- 3. 活动托盘实时摘要方阵组件 -->
        <ActivePalletsSummaryCard
          :active-pallets-count="activePalletsCount"
          :full-pallets-count="fullPalletsCount"
          :stations-summary="activeStationsSummary"
        />
      </div>

      <!-- 右列：活动批次与配方简报 + 车间实时生产事实事件流 -->
      <div class="stack right-col">
        <!-- 4. 当前活动批次与配方简报组件 -->
        <section class="card">
          <div class="card__head">在产成品分布</div>
          <div class="card__body">
            <p v-if="!materialDistribution.length">暂无在产成品</p>
            <p v-for="item in materialDistribution" :key="item.code">
              {{ item.name }} <span class="mono">{{ item.code }}</span> · {{ item.stations }} 个工位
            </p>
            <RouterLink to="/production">查看生产管理</RouterLink>
          </div>
        </section>

        <!-- 5. 实时生产事实事件流组件 -->
        <LiveFactsLogCard :events="liveFacts" />
      </div>
    </section>

    <!-- 6. 底部：二级诊断折叠抽屉组件 -->
    <DiagnosticDrawer
      :open="diagnosticDrawerOpen"
      :snapshot="snapshot"
      @toggle="diagnosticDrawerOpen = !diagnosticDrawerOpen"
    />
  </div>
</template>

<style scoped>
.overview-view {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.action-btn {
  display: inline-flex;
  align-items: center;
  height: 28px;
  padding: 0 10px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  font-size: 11px;
  font-weight: 600;
  color: var(--dps-text);
  text-decoration: none;
  transition: all 0.15s;
}

.action-btn:hover {
  background: var(--dps-surface-2);
  border-color: var(--dps-border-strong);
}

.head-grow {
  flex: 1;
}

.card__head {
  display: flex;
  align-items: center;
  gap: 10px;
  height: 36px;
  padding: 0 12px;
  background: linear-gradient(var(--dps-surface), var(--dps-surface-2));
  border-bottom: 1px solid var(--dps-border);
  font-size: 12px;
  font-weight: 700;
}

.card__title {
  font-family: var(--dps-font-display, sans-serif);
}

.head-link {
  color: var(--dps-primary-strong, #0284c7);
  text-decoration: none;
  font-size: 11px;
  font-weight: 600;
}

.head-link:hover {
  text-decoration: underline;
}

.overview-main-grid {
  display: grid;
  grid-template-columns: minmax(0, 1.6fr) minmax(320px, 0.9fr);
  gap: 10px;
  align-items: stretch;
}

.stack {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.conveyor-body {
  padding: 8px;
  background: #0f172a;
}

.led {
  font-size: 11px;
  font-weight: 600;
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.led::before {
  content: '';
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: #22c55e;
}

.led.live::before {
  box-shadow: 0 0 6px #22c55e;
}
</style>
