<script setup lang="ts">
import { computed, ref } from 'vue'

interface SuctionCupState {
  id: number
  mask: number
  name: string
  address: string
  pressureKpa: number
  vacuumReached: boolean
  isVacuumActive: boolean
  isBlowing: boolean
}

const props = withDefaults(
  defineProps<{
    zone?: 'A' | 'B'
    disabled?: boolean
    disabledReason?: string | null
  }>(),
  {
    zone: 'A',
    disabled: false,
    disabledReason: null,
  },
)

const emit = defineEmits<{
  'set-suction': [payload: { suctionCups: number; action: 'Vacuum' | 'Release' }]
}>()

// 3 组吸盘状态（吸盘1、吸盘2、吸盘3）
const cups = ref<SuctionCupState[]>([
  {
    id: 1,
    mask: 1, // 1
    name: '吸盘1',
    address: props.zone === 'A' ? '%Q6.0/%Q6.1' : '%Q16.0/%Q16.1',
    pressureKpa: -2,
    vacuumReached: false,
    isVacuumActive: false,
    isBlowing: false,
  },
  {
    id: 2,
    mask: 2, // 2
    name: '吸盘2',
    address: props.zone === 'A' ? '%Q6.2/%Q6.3' : '%Q16.2/%Q16.3',
    pressureKpa: -2,
    vacuumReached: false,
    isVacuumActive: false,
    isBlowing: false,
  },
  {
    id: 3,
    mask: 4, // 4
    name: '吸盘3',
    address: props.zone === 'A' ? '%Q6.4/%Q6.5' : '%Q16.4/%Q16.5',
    pressureKpa: -2,
    vacuumReached: false,
    isVacuumActive: false,
    isBlowing: false,
  },
])

// 动作触发
function triggerVacuum(cup: SuctionCupState): void {
  if (props.disabled) return
  cup.isVacuumActive = true
  cup.isBlowing = false
  cup.pressureKpa = -82.5
  cup.vacuumReached = true
  emit('set-suction', { suctionCups: cup.mask, action: 'Vacuum' })
}

function triggerRelease(cup: SuctionCupState): void {
  if (props.disabled) return
  cup.isVacuumActive = false
  cup.isBlowing = true
  cup.pressureKpa = 5.0
  cup.vacuumReached = false
  emit('set-suction', { suctionCups: cup.mask, action: 'Release' })

  // 吹气 600ms 后自动关闭复位为常压
  setTimeout(() => {
    cup.isBlowing = false
    cup.pressureKpa = -2.0
  }, 600)
}

function triggerCombo(mask: number, action: 'Vacuum' | 'Release'): void {
  if (props.disabled) return
  cups.value.forEach((c) => {
    if ((c.mask & mask) > 0) {
      if (action === 'Vacuum') {
        c.isVacuumActive = true
        c.isBlowing = false
        c.pressureKpa = -84.0
        c.vacuumReached = true
      } else {
        c.isVacuumActive = false
        c.isBlowing = true
        c.pressureKpa = 5.0
        c.vacuumReached = false
        setTimeout(() => {
          c.isBlowing = false
          c.pressureKpa = -2.0
        }, 600)
      }
    }
  })
  emit('set-suction', { suctionCups: mask, action })
}

const allActive = computed(() => cups.value.every((c) => c.isVacuumActive))
</script>

<template>
  <div class="suction-panel-wrapper">
    <div class="card suction-card">
      <div class="card-head">
        <div class="card-head-title">
          <span class="head-badge">气动夹爪</span>
          <h3>三组真空吸盘独立分控面板</h3>
        </div>
        <div class="combo-actions">
          <button
            type="button"
            class="combo-btn"
            :disabled="disabled"
            :title="disabledReason ?? '仅开启吸盘1 (掩码 1)'"
            @click="triggerCombo(1, 'Vacuum')"
          >
            单吸盘 1
          </button>
          <button
            type="button"
            class="combo-btn"
            :disabled="disabled"
            :title="disabledReason ?? '开启吸盘1与吸盘2组合 (掩码 3)'"
            @click="triggerCombo(3, 'Vacuum')"
          >
            双吸盘 1+2
          </button>
          <button
            type="button"
            class="combo-btn"
            :class="{ 'combo-btn--active': allActive }"
            :disabled="disabled"
            :title="disabledReason ?? '开启全部三组吸盘 (掩码 7)'"
            @click="triggerCombo(7, 'Vacuum')"
          >
            三吸盘全开
          </button>
          <button
            type="button"
            class="combo-btn combo-btn--release"
            :disabled="disabled"
            :title="disabledReason ?? '全部破空释放吹气 (掩码 7)'"
            @click="triggerCombo(7, 'Release')"
          >
            全组破空释放
          </button>
        </div>
      </div>

      <!-- 3 组吸盘独立卡片网格 -->
      <div class="cups-grid">
        <div v-for="cup in cups" :key="cup.id" class="cup-item-card">
          <div class="cup-head">
            <span class="cup-title">{{ cup.name }}</span>
            <span class="cup-addr mono">{{ cup.address }}</span>
          </div>

          <!-- 负压仪表与真空到达指示 -->
          <div class="gauge-box">
            <div class="pressure-display">
              <span class="pressure-num mono" :class="{ 'pressure-num--vacuum': cup.vacuumReached }">
                {{ cup.pressureKpa.toFixed(1) }}
              </span>
              <span class="pressure-unit">kPa</span>
            </div>

            <div class="gauge-status">
              <span
                class="vacuum-led"
                :class="{
                  'vacuum-led--active': cup.vacuumReached,
                  'vacuum-led--blowing': cup.isBlowing,
                }"
              />
              <span class="gauge-status-text">
                {{ cup.isBlowing ? '正压吹气破空' : cup.vacuumReached ? '真空到达 (保压中)' : '常压空闲' }}
              </span>
            </div>
          </div>

          <!-- 控制操作按键 (46px 触控阶梯) -->
          <div class="cup-actions">
            <button
              type="button"
              class="suction-btn suction-btn--vacuum"
              :class="{ 'suction-btn--active': cup.isVacuumActive }"
              :disabled="disabled"
              :title="disabledReason ?? '开启真空吸附电磁阀'"
              @click="triggerVacuum(cup)"
            >
              开启真空
            </button>
            <button
              type="button"
              class="suction-btn suction-btn--blow"
              :class="{ 'suction-btn--active': cup.isBlowing }"
              :disabled="disabled"
              :title="disabledReason ?? '关闭真空并瞬间开启正压吹气（500ms后自动复位）'"
              @click="triggerRelease(cup)"
            >
              破空吹气
            </button>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.suction-panel-wrapper {
  width: 100%;
  min-width: 0;
  box-sizing: border-box;
}

.suction-card {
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
  flex-wrap: wrap;
  gap: 12px;
  padding-bottom: 10px;
  border-bottom: 1px solid var(--dps-border);
}

.card-head-title {
  display: flex;
  align-items: center;
  gap: 8px;
}

.head-badge {
  padding: 2px 8px;
  background: color-mix(in srgb, var(--dps-info) 14%, var(--dps-surface));
  border: 1px solid var(--dps-info);
  color: var(--dps-info);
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

.combo-actions {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}

.combo-btn {
  height: 32px;
  padding: 0 10px;
  font-size: 12px;
  font-weight: 600;
  border: 1px solid var(--dps-border-strong);
  background: var(--dps-surface-2);
  color: var(--dps-text);
  border-radius: 4px;
  cursor: pointer;
  transition: all 120ms ease;
}

.combo-btn:hover:not(:disabled) {
  border-color: var(--dps-primary);
  background: color-mix(in srgb, var(--dps-primary) 8%, var(--dps-surface));
}

.combo-btn--active {
  background: var(--dps-primary);
  border-color: var(--dps-primary);
  color: #fff;
}

.combo-btn--release {
  background: color-mix(in srgb, var(--dps-warning) 12%, var(--dps-surface));
  border-color: var(--dps-warning);
  color: var(--dps-warning);
}

.combo-btn--release:hover:not(:disabled) {
  background: var(--dps-warning);
  color: #fff;
}

/* 3 吸盘网格 */
.cups-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(240px, 1fr));
  gap: 12px;
  width: 100%;
  box-sizing: border-box;
}

.cup-item-card {
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  padding: 12px;
  display: flex;
  flex-direction: column;
  gap: 10px;
  box-sizing: border-box;
  min-width: 0;
}

.cup-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.cup-title {
  font-size: 13px;
  font-weight: 750;
  color: var(--dps-text);
}

.cup-addr {
  font-size: 11px;
  color: var(--dps-muted);
}

.gauge-box {
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border-strong);
  border-radius: var(--dps-radius, 4px);
  padding: 8px 12px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  box-sizing: border-box;
  box-shadow: inset 0 1px 3px rgb(0 0 0 / 8%);
  transition:
    background-color 150ms ease,
    border-color 150ms ease;
}

.pressure-display {
  display: flex;
  align-items: baseline;
  gap: 4px;
}

.pressure-num {
  font-size: 20px;
  font-weight: 800;
  color: var(--dps-muted);
  font-family: var(--dps-font-mono);
}

.pressure-num--vacuum {
  color: var(--dps-success);
}

html[data-theme='dark'] .pressure-num--vacuum {
  text-shadow: 0 0 8px color-mix(in srgb, var(--dps-success) 45%, transparent);
}

.pressure-unit {
  font-size: 12px;
  color: var(--dps-muted);
  font-family: var(--dps-font-mono);
}

.gauge-status {
  display: flex;
  align-items: center;
  gap: 6px;
}

.vacuum-led {
  width: 9px;
  height: 9px;
  border-radius: 50%;
  background: var(--dps-border-strong);
  border: 1px solid var(--dps-border);
}

.vacuum-led--active {
  background: var(--dps-success);
  border-color: var(--dps-success);
  box-shadow: 0 0 6px var(--dps-success);
}

.vacuum-led--blowing {
  background: var(--dps-warning);
  border-color: var(--dps-warning);
  box-shadow: 0 0 6px var(--dps-warning);
  animation: blink-blow 300ms infinite;
}

@keyframes blink-blow {
  0%,
  100% {
    opacity: 1;
  }

  50% {
    opacity: 0.2;
  }
}

.gauge-status-text {
  font-size: 11px;
  font-weight: 600;
  color: var(--dps-text);
}

/* 46px 触控阶梯按钮 */
.cup-actions {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
}

.suction-btn {
  min-height: var(--dps-touch, 46px);
  height: var(--dps-touch, 46px);
  padding: 0 8px;
  font-size: 12px;
  font-weight: 700;
  border: 1px solid var(--dps-border-strong);
  border-radius: 4px;
  background: var(--dps-surface);
  color: var(--dps-text);
  cursor: pointer;
  transition: all 120ms ease;
  box-shadow: 0 2px 0 var(--dps-border-strong);
}

.suction-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
  box-shadow: none;
}

.suction-btn:hover:not(:disabled) {
  border-color: var(--dps-primary);
}

.suction-btn--vacuum.suction-btn--active {
  background: color-mix(in srgb, var(--dps-success) 16%, var(--dps-surface));
  border-color: var(--dps-success);
  color: var(--dps-success);
  box-shadow: 0 0 6px color-mix(in srgb, var(--dps-success) 35%, transparent);
}

.suction-btn--blow.suction-btn--active {
  background: color-mix(in srgb, var(--dps-warning) 16%, var(--dps-surface));
  border-color: var(--dps-warning);
  color: var(--dps-warning);
  box-shadow: 0 0 6px color-mix(in srgb, var(--dps-warning) 35%, transparent);
}

.mono {
  font-family: var(--dps-font-mono);
}
</style>
