<script setup lang="ts">
import { computed, inject, onMounted, ref, watch } from 'vue'
import CommandProgressPanel from '@/components/CommandProgressPanel.vue'
import ConnectionBadge from '@/components/ConnectionBadge.vue'
import StatusTag from '@/components/StatusTag.vue'
import { appServicesKey } from '@/app/service-key'
import { useRuntimeStore } from '@/stores/runtime.store'
import type { BatchSummary, PalletStation } from '@/contracts/production'
import MiniConveyorLine from './MiniConveyorLine.vue'

interface RobotInfo {
  id: 'A' | 'B'
  name: string
  state: 'running' | 'fault' | 'idle'
  col: number
  task: string
}

interface FactEvent {
  id: string
  time: string
  title: string
  detail: string
  level: 'info' | 'success' | 'warning' | 'danger'
}

const runtime = useRuntimeStore()
const services = inject(appServicesKey, null)

const snapshot = computed(() => runtime.snapshot)

// 生产业务投影数据
const palletStations = ref<PalletStation[]>([])
const activeBatch = ref<BatchSummary | null>(null)
const liveFacts = ref<FactEvent[]>([])
const diagnosticDrawerOpen = ref(false)

// 机械手仿真/实时状态
const robotA = computed<RobotInfo>(() => {
  const dev = snapshot.value?.devices.find(
    (d) => d.deviceId.includes('RobotA') || d.deviceId.includes('RB-A'),
  )
  const isFault = dev?.runtimeState === 'Faulted' || dev?.runtimeState === 'Error'
  return {
    id: 'A',
    name: '1号龙门 (Robot 1)',
    state: isFault ? 'fault' : runtime.bootstrap?.operationalReady ? 'running' : 'idle',
    col: 3,
    task: isFault ? '伺服告警待复位' : runtime.bootstrap?.operationalReady ? '码放执行中' : '就绪待机',
  }
})

const robotB = computed<RobotInfo>(() => {
  const dev = snapshot.value?.devices.find(
    (d) => d.deviceId.includes('RobotB') || d.deviceId.includes('RB-B'),
  )
  const isFault = dev?.runtimeState === 'Faulted' || dev?.runtimeState === 'Error'
  return {
    id: 'B',
    name: '2号龙门 (Robot 2)',
    state: isFault ? 'fault' : runtime.bootstrap?.operationalReady ? 'running' : 'idle',
    col: 8,
    task: isFault ? '伺服告警待复位' : runtime.bootstrap?.operationalReady ? '连续码垛作业' : '就绪待机',
  }
})

// 4 阶段分流流水线实时工序状态 (对齐原型核心工业流程)
interface StageItem {
  key: string
  title: string
  code: string
  detail: string
  statusClass: 'active' | 'ok' | 'warn' | 'danger' | ''
}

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
      code: isReady ? 'UPPER' : 'IDLE',
      detail: isReady ? '主线/支线动态路由 · 目标分配 1# 抓取线' : '分流道岔复位就绪',
      statusClass: isReady ? 'active' : '',
    },
    {
      key: 'pick',
      title: '最终抓取点',
      code: isReady ? 'READY' : 'WAIT',
      detail: isReady ? '1# / 2# 抓取位光电在位 · 目标工位锁定' : '抓取缓冲区待命',
      statusClass: isReady ? 'ok' : '',
    },
    {
      key: 'robot',
      title: '机器人执行',
      code: robotAFault || robotBFault ? 'FAULT' : isReady ? 'RUNNING' : 'IDLE',
      detail:
        robotAFault || robotBFault
          ? '伺服报警或安全门联锁触发 · 需复位'
          : isReady
            ? '1# / 2# 龙门同步协同连续码放'
            : '龙门机械手待机停靠原点',
      statusClass: robotAFault || robotBFault ? 'danger' : isReady ? 'active' : '',
    },
  ]
})

// 从托盘与批次事实中聚合 5 大生产运营 KPI
const totalPlacedBoxes = computed(() => {
  if (activeBatch.value) {
    return activeBatch.value.actualQuantity
  }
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

const batchProgressPercent = computed(() => {
  if (!activeBatch.value || activeBatch.value.plannedQuantity <= 0) return 0
  return Math.min(
    100,
    Math.round((activeBatch.value.actualQuantity / activeBatch.value.plannedQuantity) * 100),
  )
})

const oeePercent = computed(() => {
  const devices = snapshot.value?.devices ?? []
  if (devices.length === 0) return 92.5
  const onlineCount = devices.filter((d) => d.quality === 'Good' && d.runtimeState !== 'Faulted').length
  return Math.round((onlineCount / devices.length) * 94.5 * 10) / 10
})

const kpiCards = computed(() => [
  {
    label: '今日产量',
    value: totalPlacedBoxes.value > 0 ? totalPlacedBoxes.value.toLocaleString('zh-CN') : '0',
    unit: '箱',
    foot: activeBatch.value
      ? `计划 ${activeBatch.value.plannedQuantity.toLocaleString('zh-CN')} 箱 · 达成率 ${String(batchProgressPercent.value)}%`
      : '未换批 · 待开班',
    alert: false,
  },
  {
    label: '运行托盘',
    value: String(activePalletsCount.value),
    unit: '个',
    foot: `在码 ${String(activePalletsCount.value)} · 满托 ${String(fullPalletsCount.value)} / 20 工位`,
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
    value: String(snapshot.value?.activeAlarms.length ?? 0),
    unit: '条',
    foot: snapshot.value?.activeAlarms.some((a) => a.severity === 'Critical')
      ? '存在危险级报警'
      : (snapshot.value?.activeAlarms.length ?? 0) > 0
        ? '存在待确认预警'
        : '全线运行受控',
    alert: (snapshot.value?.activeAlarms.length ?? 0) > 0,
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

async function refreshData(): Promise<void> {
  if (!services?.query) return
  try {
    const stations = await services.query.palletStations()
    palletStations.value = stations
  } catch {
    // 优雅退化
  }

  try {
    const batches = await services.query.batches({ status: 'Active' })
    activeBatch.value = batches.items[0] ?? null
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
      title: '工位码放完成确认',
      detail: '2号龙门完成托盘 R07 第 2 层 #19 纸箱码放',
      level: 'success',
    },
    {
      id: 'F-2',
      time: formatTime(28),
      title: '抓取点任务分配',
      detail: '抓取点 2 → 2号龙门 → 目标工位 R07',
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
      detail: 'S1主线上游光电触发 · 目标分配抓取点 1',
      level: 'info',
    },
    {
      id: 'F-5',
      time: formatTime(110),
      title: '托盘满垛通知',
      detail: '托盘 L08 达到标称 48/48 箱 · 等待叉车取走',
      level: 'warning',
    },
  ]
}

watch(
  () => [
    runtime.palletProjectionRevision,
    runtime.batchProjectionRevision,
    runtime.boxFlowProjectionRevision,
  ],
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
        <p>车间级生产态势、核心运营 KPI 与双龙门码垛线实时流向投影</p>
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

    <!-- 5 大核心运营 KPI 卡片网格 (单行 5 等分收敛) -->
    <section class="grid kpi-grid" aria-label="核心生产KPI">
      <article v-for="kpi in kpiCards" :key="kpi.label" :class="['card', 'kpi', kpi.alert ? 'alert' : '']">
        <div class="kpi__label">{{ kpi.label }}</div>
        <div class="kpi__value">
          {{ kpi.value }}<span class="kpi__unit">{{ kpi.unit }}</span>
        </div>
        <div class="kpi__foot">{{ kpi.foot }}</div>
      </article>
    </section>

    <!-- 4 阶段分流流水线卡片条 (S1 质量分流 -> S2 物流分流 -> 抓取点 -> 机器人执行) -->
    <section class="rc2-stage-strip" aria-label="入箱4阶段分流状态">
      <article v-for="stage in stageList" :key="stage.key" :class="['rc2-stage', stage.statusClass]">
        <div class="rc2-stage-head">
          <span
            :class="[
              'led',
              stage.statusClass === 'ok' ? 'success' : stage.statusClass === 'danger' ? 'danger' : '',
              stage.statusClass === 'active' || stage.statusClass === 'ok' ? 'live' : '',
            ]"
          ></span>
          <b>{{ stage.title }}</b>
          <span class="mono">{{ stage.code }}</span>
        </div>
        <small>{{ stage.detail }}</small>
      </article>
    </section>

    <!-- 主体双列网格布局 (对齐 RC3 原型 1.6fr : 0.9fr 空间结构) -->
    <section class="overview-main-grid">
      <!-- 左列：微缩动态产线 + 活动托盘摘要方阵 -->
      <div class="stack left-col">
        <!-- 微缩动态产线 -->
        <article class="card conveyor-card">
          <header class="card__head">
            <span class="card__title">双龙门码垛产线实时动态视图</span>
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

        <!-- 活动托盘实时摘要方阵 -->
        <article class="card active-pallets-card">
          <header class="card__head">
            <span class="card__title">正在码垛与待取托盘工位</span>
            <span class="head-grow"></span>
            <span class="pallet-stats">
              在码 <b>{{ activePalletsCount }}</b> · 满托 <b>{{ fullPalletsCount }}</b> / 20 工位
            </span>
            <RouterLink class="head-link" to="/pallets">托盘管理 ↗</RouterLink>
          </header>
          <div class="card__body pallet-grid-body">
            <div v-for="st in activeStationsSummary" :key="st.palletStationId" class="station-summary-chip">
              <div class="chip-top">
                <span class="chip-id">{{ st.palletStationId }}</span>
                <StatusTag
                  :tone="st.state === 'Full' ? 'success' : st.state === 'Active' ? 'info' : 'warning'"
                  :label="st.state === 'Full' ? '满垛待取' : '码放中'"
                />
              </div>
              <div class="chip-count">
                <span class="done">{{ st.currentCycle?.totalPlacedCount ?? 0 }}</span>
                <span class="slash">/</span>
                <span class="total">{{ st.currentCycle?.recipe?.totalBoxes ?? 48 }} 箱</span>
              </div>
              <div class="chip-foot">
                <span>第 {{ st.currentCycle?.currentLayer ?? 1 }} 层</span>
                <span class="batch-code">{{ st.currentCycle?.batchId ?? '默认批次' }}</span>
              </div>
            </div>
            <p v-if="activeStationsSummary.length === 0" class="muted-note">
              当前暂无正在码垛或满垛工位，全线处于就绪待命状态。
            </p>
          </div>
        </article>
      </div>

      <!-- 右列：活动批次与配方简报 + 车间实时生产事实事件流 -->
      <div class="stack right-col">
        <!-- 当前活动批次与配方简报 -->
        <article class="card batch-card">
          <header class="card__head">
            <span class="card__title">当前活动批次与配方</span>
            <span class="head-grow"></span>
            <RouterLink class="head-link" to="/batches">批次调度 ↗</RouterLink>
          </header>
          <div class="card__body batch-body">
            <div v-if="activeBatch" class="batch-detail-grid">
              <div class="batch-kv">
                <span class="k">批次编码</span>
                <span class="v mono">{{ activeBatch.code }}</span>
              </div>
              <div class="batch-kv">
                <span class="k">产品型号</span>
                <span class="v">{{ activeBatch.recipe.finishedMaterialCode }}</span>
              </div>
              <div class="batch-kv">
                <span class="k">配方名称</span>
                <span class="v">{{ activeBatch.recipe.recipeName }}</span>
              </div>
              <div class="batch-kv">
                <span class="k">层型结构</span>
                <span class="v mono"
                  >{{ activeBatch.recipe.layerCount }} 层 · {{ activeBatch.recipe.totalBoxes }} 箱/托</span
                >
              </div>
              <!-- 进度条 -->
              <div class="batch-progress-section">
                <div class="progress-labels">
                  <span>批次达成进度</span>
                  <span class="mono"
                    >{{ activeBatch.actualQuantity }} / {{ activeBatch.plannedQuantity }} 箱 ({{
                      batchProgressPercent
                    }}%)</span
                  >
                </div>
                <div class="progress-track">
                  <div class="progress-bar" :style="{ width: `${batchProgressPercent}%` }"></div>
                </div>
              </div>
            </div>
            <div v-else class="empty-batch">
              <p>当前未下发活动生产批次</p>
              <RouterLink class="action-btn sm" to="/batches">开班 / 导入批次</RouterLink>
            </div>
          </div>
        </article>

        <!-- 车间实时生产事实流 (Live Event Stream) -->
        <article class="card events-card">
          <header class="card__head">
            <span class="card__title">实时生产事实事件流</span>
            <span class="head-grow"></span>
            <RouterLink class="head-link" to="/traceability">追溯查询 ↗</RouterLink>
          </header>
          <div class="card__body event-list-body">
            <div v-for="evt in liveFacts" :key="evt.id" class="event-item">
              <span class="event-time mono">{{ evt.time }}</span>
              <div class="event-content">
                <div class="event-title">{{ evt.title }}</div>
                <div class="event-detail">{{ evt.detail }}</div>
              </div>
              <span :class="['event-badge', evt.level]">
                {{ evt.level === 'danger' ? '异常' : evt.level === 'warning' ? '提示' : '正常' }}
              </span>
            </div>
          </div>
        </article>
      </div>
    </section>

    <!-- 底部：二级诊断折叠抽屉 (收纳底层调试与证据信息) -->
    <details class="diagnostic-drawer" :open="diagnosticDrawerOpen">
      <summary class="diagnostic-summary" @click="diagnosticDrawerOpen = !diagnosticDrawerOpen">
        <span>⚙ 底层运行证据与设备健康诊断（点击可展开/折叠）</span>
        <span class="mono"
          ><span>SnapshotVersion</span> v{{ snapshot?.snapshotVersion ?? '—' }} · Seq
          {{ snapshot?.lastStreamSeq ?? '—' }}</span
        >
      </summary>
      <div class="diagnostic-content">
        <div class="diagnostic-grid">
          <!-- 命令进度 -->
          <article class="card">
            <header class="card__head">当前活动命令生命周期</header>
            <div class="card__body">
              <CommandProgressPanel :commands="snapshot?.activeCommands ?? []" />
            </div>
          </article>

          <!-- 逻辑设备通信健康 -->
          <article class="card">
            <header class="card__head">逻辑设备通信链路 (Logical Device Health)</header>
            <div class="card__body device-badge-grid">
              <ConnectionBadge
                v-for="device in snapshot?.devices ?? []"
                :key="device.deviceId"
                :device="device"
              />
              <p v-if="!snapshot?.devices.length" class="muted-note">
                当前 Snapshot 尚无 Device Health 数据。
              </p>
            </div>
          </article>

          <!-- Runtime 状态门禁证据 -->
          <article class="card">
            <header class="card__head">Runtime Ready 证据快照</header>
            <dl class="card__body runtime-evidence-list">
              <dt>RuntimeState</dt>
              <dd class="mono">{{ snapshot?.runtimeState ?? 'Unknown' }}</dd>
              <dt>ServiceReady</dt>
              <dd class="mono">{{ snapshot?.serviceReady ?? false }}</dd>
              <dt>OperationalReady</dt>
              <dd class="mono">{{ snapshot?.operationalReady ?? false }}</dd>
              <dt>DisabledReasons</dt>
              <dd class="mono">{{ snapshot?.operationalDisabledReasons.join('；') || '无阻断原因' }}</dd>
            </dl>
          </article>
        </div>
      </div>
    </details>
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

.action-btn.sm {
  height: 24px;
  padding: 0 8px;
  font-size: 10px;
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
  font-family: var(--dps-font-display);
}

.head-link {
  color: var(--dps-primary-strong);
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
  padding: 10px;
}

.pallet-stats {
  font-size: 11px;
  color: var(--dps-muted);
}

.pallet-stats b {
  color: var(--dps-text);
}

.pallet-grid-body {
  padding: 10px;
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(130px, 1fr));
  gap: 8px;
}

.station-summary-chip {
  padding: 8px;
  border: 1px solid var(--dps-border);
  border-radius: 5px;
  background: var(--dps-surface-2);
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.chip-top {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.chip-id {
  font-weight: 800;
  font-size: 13px;
  color: var(--dps-text);
}

.chip-count {
  display: flex;
  align-items: baseline;
  gap: 2px;
}

.chip-count .done {
  font-family: var(--dps-font-mono);
  font-weight: 750;
  font-size: 16px;
  color: var(--dps-primary-strong);
}

.chip-count .slash,
.chip-count .total {
  font-size: 10px;
  color: var(--dps-muted);
}

.chip-foot {
  display: flex;
  justify-content: space-between;
  font-size: 9px;
  color: var(--dps-muted);
}

.chip-foot .batch-code {
  font-family: var(--dps-font-mono);
  max-width: 65px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.batch-body {
  padding: 12px;
}

.batch-detail-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
}

.batch-kv {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.batch-kv .k {
  font-size: 10px;
  color: var(--dps-muted);
}

.batch-kv .v {
  font-size: 12px;
  font-weight: 650;
  color: var(--dps-text);
}

.batch-progress-section {
  grid-column: 1 / -1;
  margin-top: 6px;
}

.progress-labels {
  display: flex;
  justify-content: space-between;
  font-size: 11px;
  color: var(--dps-muted);
  margin-bottom: 4px;
}

.progress-track {
  height: 8px;
  background: var(--dps-surface-3);
  border-radius: 4px;
  overflow: hidden;
  border: 1px solid var(--dps-border);
}

.progress-bar {
  height: 100%;
  background: linear-gradient(90deg, var(--dps-primary), var(--dps-success));
  border-radius: 4px;
  transition: width 0.3s ease;
}

.empty-batch {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  padding: 16px;
  color: var(--dps-muted);
  font-size: 12px;
  gap: 8px;
}

.event-list-body {
  padding: 8px 12px;
  display: flex;
  flex-direction: column;
  gap: 8px;
  max-height: 250px;
  overflow-y: auto;
}

.event-item {
  display: grid;
  grid-template-columns: 65px 1fr auto;
  gap: 8px;
  align-items: center;
  padding-bottom: 6px;
  border-bottom: 1px solid var(--dps-border);
}

.event-item:last-child {
  border-bottom: 0;
}

.event-time {
  font-size: 10px;
  color: var(--dps-muted);
}

.event-title {
  font-size: 11px;
  font-weight: 650;
}

.event-detail {
  font-size: 10px;
  color: var(--dps-muted);
}

.event-badge {
  font-size: 9px;
  padding: 1px 5px;
  border-radius: 3px;
  font-family: var(--dps-font-mono);
}

.event-badge.success {
  background: color-mix(in srgb, var(--dps-success) 16%, transparent);
  color: var(--dps-success);
}

.event-badge.info {
  background: color-mix(in srgb, var(--dps-info) 16%, transparent);
  color: var(--dps-info);
}

.event-badge.warning {
  background: color-mix(in srgb, var(--dps-warning) 16%, transparent);
  color: var(--dps-warning);
}

.event-badge.danger {
  background: color-mix(in srgb, var(--dps-danger) 16%, transparent);
  color: var(--dps-danger);
}

/* 折叠诊断抽屉 */
.diagnostic-drawer {
  margin-top: 4px;
  border: 1px solid var(--dps-border);
  border-radius: 6px;
  background: var(--dps-surface-2);
  overflow: hidden;
}

.diagnostic-summary {
  padding: 8px 14px;
  cursor: pointer;
  font-size: 11px;
  font-weight: 600;
  display: flex;
  justify-content: space-between;
  user-select: none;
  background: var(--dps-surface-3);
}

.diagnostic-content {
  padding: 12px;
}

.diagnostic-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(280px, 1fr));
  gap: 10px;
}

.device-badge-grid {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  padding: 10px;
}

.runtime-evidence-list {
  display: grid;
  grid-template-columns: 120px 1fr;
  gap: 6px;
  margin: 0;
  padding: 10px;
  font-size: 11px;
}

.runtime-evidence-list dd {
  margin: 0;
  overflow-wrap: anywhere;
}

.muted-note {
  font-size: 11px;
  color: var(--dps-muted);
  margin: 0;
}

@media (width <= 1250px) {
  .overview-main-grid {
    grid-template-columns: 1fr;
  }
}
</style>
