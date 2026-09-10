<script setup lang="ts">
export interface FactEvent {
  id: string
  time: string
  title: string
  detail: string
  level: 'info' | 'success' | 'warning' | 'danger'
}

defineProps<{
  events: FactEvent[]
}>()
</script>

<template>
  <article class="card events-card">
    <header class="card__head">
      <span class="card__title">实时生产事实事件流</span>
      <span class="head-grow"></span>
      <RouterLink class="head-link" to="/traceability">追溯查询 ↗</RouterLink>
    </header>
    <div class="card__body event-list-body">
      <div v-for="evt in events" :key="evt.id" class="event-item">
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

.event-list-body {
  padding: 8px 12px;
  display: flex;
  flex-direction: column;
  gap: 8px;
  max-height: 280px;
  overflow-y: auto;
}

.event-item {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 6px 8px;
  border-radius: 4px;
  background: var(--dps-surface-2);
  font-size: 12px;
}

.event-time {
  font-size: 11px;
  color: var(--dps-muted);
  white-space: nowrap;
}

.mono {
  font-family: var(--dps-font-mono, monospace);
}

.event-content {
  flex: 1;
  min-width: 0;
}

.event-title {
  font-weight: 600;
  color: var(--dps-text);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.event-detail {
  font-size: 11px;
  color: var(--dps-muted);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.event-badge {
  font-size: 10px;
  padding: 2px 6px;
  border-radius: 3px;
  font-weight: 600;
  white-space: nowrap;
}

.event-badge.success {
  background: #dcfce7;
  color: #15803d;
}

.event-badge.info {
  background: #e0f2fe;
  color: #0369a1;
}

.event-badge.warning {
  background: #fef3c7;
  color: #b45309;
}

.event-badge.danger {
  background: #fee2e2;
  color: #b91c1c;
}
</style>
