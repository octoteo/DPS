<script setup lang="ts">
import type { BatchSummary } from '@/contracts/production'

defineProps<{
  activeBatch: BatchSummary | null
  batchProgressPercent: number
}>()
</script>

<template>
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
            <div class="progress-bar" :style="{ width: `${String(batchProgressPercent)}%` }"></div>
          </div>
        </div>
      </div>
      <div v-else class="empty-batch">
        <p>当前未下发活动生产批次</p>
        <RouterLink class="action-btn sm" to="/batches">开班 / 导入批次</RouterLink>
      </div>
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

.batch-body {
  padding: 12px;
}

.batch-detail-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 10px 16px;
}

.batch-kv {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.batch-kv .k {
  font-size: 11px;
  color: var(--dps-muted);
}

.batch-kv .v {
  font-size: 13px;
  font-weight: 600;
  color: var(--dps-text);
}

.mono {
  font-family: var(--dps-font-mono, monospace);
}

.batch-progress-section {
  grid-column: 1 / -1;
  display: flex;
  flex-direction: column;
  gap: 6px;
  margin-top: 4px;
}

.progress-labels {
  display: flex;
  justify-content: space-between;
  font-size: 11px;
  color: var(--dps-muted);
}

.progress-track {
  height: 8px;
  background: var(--dps-surface-3);
  border-radius: 4px;
  overflow: hidden;
}

.progress-bar {
  height: 100%;
  background: var(--dps-primary);
  border-radius: 4px;
  transition: width 0.3s;
}

.empty-batch {
  padding: 20px;
  text-align: center;
  color: var(--dps-muted);
  font-size: 12px;
}

.empty-batch p {
  margin: 0 0 10px;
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
</style>
