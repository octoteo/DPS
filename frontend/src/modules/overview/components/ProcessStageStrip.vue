<script setup lang="ts">
export interface StageItem {
  key: string
  title: string
  code: string
  detail: string
  statusClass: 'active' | 'ok' | 'warn' | 'danger' | ''
}

defineProps<{
  stages: StageItem[]
}>()
</script>

<template>
  <section class="rc2-stage-strip" aria-label="入箱4阶段分流状态">
    <article v-for="stage in stages" :key="stage.key" :class="['rc2-stage', stage.statusClass]">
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
</template>

<style scoped>
.rc2-stage-strip {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 10px;
}

.rc2-stage {
  padding: 10px 12px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  display: flex;
  flex-direction: column;
  gap: 4px;
  transition: all 0.2s;
}

.rc2-stage.ok {
  border-color: #86efac;
  background: #f0fdf4;
}

.rc2-stage.active {
  border-color: #93c5fd;
  background: #eff6ff;
}

.rc2-stage.danger {
  border-color: #fca5a5;
  background: #fef2f2;
}

.rc2-stage-head {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 13px;
  font-weight: 700;
}

.rc2-stage-head b {
  flex: 1;
}

.rc2-stage-head .mono {
  font-family: var(--dps-font-mono, monospace);
  font-size: 11px;
  padding: 1px 5px;
  background: var(--dps-surface-3);
  border-radius: 3px;
  color: var(--dps-muted);
}

.rc2-stage small {
  font-size: 11px;
  color: var(--dps-muted);
  line-height: 1.3;
}

.led {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  background: #cbd5e1;
  display: inline-block;
}

.led.success {
  background: #22c55e;
}

.led.danger {
  background: #ef4444;
}

.led.live {
  box-shadow: 0 0 6px currentcolor;
}
</style>
