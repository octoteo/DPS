<script setup lang="ts">
import type { CommandProjection } from '@/contracts/runtime'
import StatusTag from './StatusTag.vue'

defineProps<{ commands: CommandProjection[] }>()

function tone(state: CommandProjection['state']): 'success' | 'warning' | 'danger' | 'info' | 'neutral' {
  if (state === 'Completed') return 'success'
  if (['Rejected', 'Failed', 'TimedOut', 'Unknown'].includes(state)) return 'danger'
  if (['Executing', 'Accepted'].includes(state)) return 'warning'
  return 'info'
}
</script>

<template>
  <div class="command-list">
    <article v-for="command in commands" :key="command.commandId" class="command-item">
      <div>
        <strong>{{ command.commandType }}</strong
        ><small>{{ command.commandId }} · v{{ command.version }}</small>
      </div>
      <div class="command-item__message">
        {{ command.failureDetail ?? command.correlationId }}
      </div>
      <StatusTag :tone="tone(command.state)" :label="command.state" />
    </article>
    <div v-if="commands.length === 0" class="muted">当前无活动命令</div>
  </div>
</template>

<style scoped>
.command-list {
  display: grid;
  gap: 7px;
}

.command-item {
  display: grid;
  grid-template-columns: minmax(170px, 0.65fr) 1fr auto;
  gap: 10px;
  align-items: center;
  padding: 9px 10px;
  background: var(--dps-surface-2);
  border: 1px solid var(--dps-border);
  border-left: 3px solid var(--dps-primary);
  border-radius: 4px;
}

.command-item strong,
.command-item small {
  display: block;
}

.command-item small {
  margin-top: 3px;
  color: var(--dps-muted);
  font: 9px var(--dps-font-mono);
}

.command-item__message {
  color: var(--dps-muted);
  font-size: 11px;
}
</style>
