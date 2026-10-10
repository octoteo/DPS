<script setup lang="ts">
import StatusTag from '@/components/StatusTag.vue'
import type { PalletStation } from '@/contracts/production'

defineProps<{
  activePalletsCount: number
  fullPalletsCount: number
  stationsSummary: PalletStation[]
}>()

function getPalletInfo(stationId: string): { code: string; area: string } {
  const norm = (stationId || '').trim().toUpperCase()
  // 若已是标准编码 A01..A10 或 B01..B10
  if (/^A(0[1-9]|10)$/.test(norm)) {
    return { code: norm, area: 'A区' }
  }
  if (/^B(0[1-9]|10)$/.test(norm)) {
    return { code: norm, area: 'B区' }
  }
  // 物理工位 P01..P20 映射 (A区对应P01~P05与P11~P15，B区对应P06~P10与P16~P20)
  const pMatch = /^P(\d+)$/.exec(norm)
  if (pMatch && pMatch[1]) {
    const num = Number(pMatch[1])
    if (num >= 1 && num <= 5) return { code: `A${String(num).padStart(2, '0')}`, area: 'A区' }
    if (num >= 6 && num <= 10) return { code: `B${String(num - 5).padStart(2, '0')}`, area: 'B区' }
    if (num >= 11 && num <= 15) return { code: `A${String(num - 5).padStart(2, '0')}`, area: 'A区' }
    if (num >= 16 && num <= 20) return { code: `B${String(num - 10).padStart(2, '0')}`, area: 'B区' }
  }
  // 兼容测试中的历史 ID (L01..L10 / R01..R10)
  const lMatch = /^L(\d+)$/.exec(norm)
  if (lMatch && lMatch[1]) {
    const num = Number(lMatch[1])
    if (num <= 5) return { code: `A${String(num).padStart(2, '0')}`, area: 'A区' }
    return { code: `B${String(num - 5).padStart(2, '0')}`, area: 'B区' }
  }
  const rMatch = /^R(\d+)$/.exec(norm)
  if (rMatch && rMatch[1]) {
    const num = Number(rMatch[1])
    if (num <= 5) return { code: `A${String(num + 5).padStart(2, '0')}`, area: 'A区' }
    return { code: `B${String(num).padStart(2, '0')}`, area: 'B区' }
  }
  return { code: stationId, area: '托盘' }
}
</script>

<template>
  <article class="card active-pallets-card">
    <header class="card__head">
      <span class="card__title">正在码垛与待取托盘</span>
      <span class="head-grow"></span>
      <span class="pallet-stats">
        在码 <b>{{ activePalletsCount }}</b> · 满托 <b>{{ fullPalletsCount }}</b> / 20 托盘
      </span>
      <RouterLink class="head-link" to="/pallets">托盘管理 ↗</RouterLink>
    </header>
    <div class="card__body pallet-grid-body">
      <div v-for="st in stationsSummary" :key="st.palletStationId" class="station-summary-chip">
        <div class="chip-top">
          <span class="chip-id">托盘 {{ getPalletInfo(st.palletStationId).code }}</span>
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
          <span
            >第 {{ st.currentCycle?.currentLayer ?? 1 }} 层 ·
            {{ getPalletInfo(st.palletStationId).area }}</span
          >
          <span v-if="st.currentCycle?.batchId" class="batch-code" :title="st.currentCycle.batchId">
            · 批次
            {{
              st.currentCycle.batchId.length > 8
                ? st.currentCycle.batchId.slice(0, 8) + '…'
                : st.currentCycle.batchId
            }}
          </span>
        </div>
      </div>
      <p v-if="stationsSummary.length === 0" class="muted-note">
        当前暂无正在码垛或满垛托盘，全线处于就绪待命状态。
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
