<script setup lang="ts">
import StatusTag from '@/components/StatusTag.vue'
import type { PalletStation } from '@/contracts/production'

defineProps<{
  activePalletsCount: number
  fullPalletsCount: number
  stationsSummary: PalletStation[]
}>()
</script>

<template>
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
      <div v-for="st in stationsSummary" :key="st.palletStationId" class="station-summary-chip">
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
      <p v-if="stationsSummary.length === 0" class="muted-note">
        当前暂无正在码垛或满垛工位，全线处于就绪待命状态。
      </p>
    </div>
  </article>
</template>

<style scoped>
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

.pallet-stats {
  font-size: 11px;
  color: var(--dps-muted);
}

.pallet-stats b {
  color: var(--dps-text);
}

.pallet-grid-body {
  padding: 10px 12px;
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(130px, 1fr));
  gap: 8px;
}

.station-summary-chip {
  padding: 8px 10px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.chip-top {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.chip-id {
  font-family: var(--dps-font-mono, monospace);
  font-weight: 800;
  font-size: 13px;
  color: var(--dps-text);
}

.chip-count {
  font-family: var(--dps-font-display, sans-serif);
  display: flex;
  align-items: baseline;
  gap: 2px;
}

.chip-count .done {
  font-size: 18px;
  font-weight: 800;
  color: var(--dps-primary-strong, #0284c7);
}

.chip-count .slash {
  color: var(--dps-muted);
  font-size: 12px;
}

.chip-count .total {
  font-size: 11px;
  color: var(--dps-muted);
}

.chip-foot {
  display: flex;
  justify-content: space-between;
  font-size: 10px;
  color: var(--dps-muted);
}

.batch-code {
  max-width: 60px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.muted-note {
  grid-column: 1 / -1;
  padding: 16px;
  text-align: center;
  color: var(--dps-muted);
  font-size: 12px;
  margin: 0;
}
</style>
