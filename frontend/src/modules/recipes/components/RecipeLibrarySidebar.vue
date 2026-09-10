<script setup lang="ts">
import StatusTag from '@/components/StatusTag.vue'
import type { RecipeSummary } from '@/contracts/domain'

defineProps<{
  recipes: RecipeSummary[]
  selectedId: string | null
  loading: boolean
}>()

const emit = defineEmits<{
  select: [id: string]
}>()

function eligibilityTone(
  status: RecipeSummary['productionEligibility']['status'],
): 'success' | 'danger' | 'warning' {
  return status === 'Eligible' ? 'success' : status === 'Ineligible' ? 'danger' : 'warning'
}
</script>

<template>
  <aside class="recipe-library">
    <div class="panel-title">Recipe Library</div>
    <div v-if="loading" class="empty-state">正在加载 Recipe Projection…</div>
    <button
      v-for="recipe in recipes"
      :key="recipe.id"
      type="button"
      :class="{ active: selectedId === recipe.id }"
      @click="emit('select', recipe.id)"
    >
      <b>{{ recipe.code }} · r{{ recipe.revision }}</b
      ><span>{{ recipe.name }}</span>
      <StatusTag
        :tone="recipe.lifecycle === 'Published' ? 'success' : 'warning'"
        :label="recipe.lifecycle"
      />
      <StatusTag
        :tone="eligibilityTone(recipe.productionEligibility.status)"
        :label="recipe.productionEligibility.status"
      />
    </button>
  </aside>
</template>

<style scoped>
.recipe-library {
  overflow: auto;
  border-right: 1px solid var(--dps-border);
}

.panel-title {
  min-height: 43px;
  display: flex;
  align-items: center;
  padding: 0 12px;
  background: var(--dps-surface-3);
  border-bottom: 1px solid var(--dps-border);
  font-weight: 750;
}

.empty-state {
  padding: 16px;
  color: var(--dps-muted);
  font-size: 13px;
}

button {
  width: 100%;
  display: grid;
  grid-template-columns: 1fr auto;
  gap: 5px;
  padding: 11px;
  text-align: left;
  background: transparent;
  border: 0;
  border-bottom: 1px solid var(--dps-border);
  cursor: pointer;
}

button:hover {
  background: var(--dps-surface-2);
}

button.active {
  background: #fff7df;
  box-shadow: inset 3px 0 var(--dps-primary);
}

button > span:nth-child(2) {
  grid-column: 1;
  color: var(--dps-muted);
  font-size: 10px;
}

.status-tag {
  grid-column: 2;
}
</style>
