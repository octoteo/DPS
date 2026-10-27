<script setup lang="ts">
import { computed, ref } from 'vue'
import DictTag from '@/components/DictTag.vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import IndustrialPagination from '@/components/IndustrialPagination.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { RecipeSummary } from '@/contracts/domain'

const props = defineProps<{
  recipes: RecipeSummary[]
  selectedId: string | null
  loading: boolean
}>()

const emit = defineEmits<{
  select: [id: string]
  create: []
}>()

const searchKeyword = ref('')
const lifecycleFilter = ref<'ALL' | 'Draft' | 'Published'>('ALL')

const recipePage = ref(1)
const recipePageSize = ref(10)
const pagedRecipes = computed(() => {
  const start = (recipePage.value - 1) * recipePageSize.value
  return filteredRecipes.value.slice(start, start + recipePageSize.value)
})

const filteredRecipes = computed(() => {
  const query = searchKeyword.value.trim().toLowerCase()
  return props.recipes.filter((item) => {
    // 搜索过滤
    const matchesQuery =
      !query ||
      item.code.toLowerCase().includes(query) ||
      item.name.toLowerCase().includes(query) ||
      (item.finishedMaterialCode && item.finishedMaterialCode.toLowerCase().includes(query)) ||
      (item.packagingMaterialCode && item.packagingMaterialCode.toLowerCase().includes(query))

    // 状态过滤
    const matchesLifecycle =
      lifecycleFilter.value === 'ALL' ||
      (lifecycleFilter.value === 'Draft' && item.lifecycle !== 'Published') ||
      (lifecycleFilter.value === 'Published' && item.lifecycle === 'Published')

    return matchesQuery && matchesLifecycle
  })
})

function eligibilityTone(
  status: RecipeSummary['productionEligibility']['status'],
): 'success' | 'danger' | 'warning' {
  return status === 'Eligible' ? 'success' : status === 'Ineligible' ? 'danger' : 'warning'
}

function eligibilityLabel(status: RecipeSummary['productionEligibility']['status']): string {
  switch (status) {
    case 'Eligible':
      return '可投产'
    case 'Ineligible':
      return '不可投产'
    case 'NotEvaluated':
    default:
      return '待评估'
  }
}
</script>

<template>
  <aside class="recipe-library">
    <!-- 1. 顶栏标题与统计 -->
    <div class="panel-header">
      <div class="header-title">
        <span class="title-text">配方库</span>
        <span class="count-badge">{{ filteredRecipes.length }} / {{ recipes.length }}</span>
      </div>
      <div class="header-actions">
        <IndustrialButton variant="ghost" size="small" @click="emit('create')"> + 新建 </IndustrialButton>
      </div>
    </div>

    <!-- 2. 搜索与筛选控制 -->
    <div class="filter-section">
      <div class="search-box">
        <input
          v-model="searchKeyword"
          type="text"
          placeholder="搜索编码、名称、物料…"
          aria-label="搜索配方"
        />
        <button
          v-if="searchKeyword"
          type="button"
          class="clear-search-btn"
          title="清空搜索"
          @click="searchKeyword = ''"
        >
          ×
        </button>
      </div>
      <div class="tabs-group" role="tablist" aria-label="状态快速筛选">
        <button type="button" :class="{ active: lifecycleFilter === 'ALL' }" @click="lifecycleFilter = 'ALL'">
          全部
        </button>
        <button
          type="button"
          :class="{ active: lifecycleFilter === 'Published' }"
          @click="lifecycleFilter = 'Published'"
        >
          已发布
        </button>
        <button
          type="button"
          :class="{ active: lifecycleFilter === 'Draft' }"
          @click="lifecycleFilter = 'Draft'"
        >
          草稿/审核
        </button>
      </div>
    </div>

    <!-- 3. 配方列表 -->
    <div class="list-container">
      <div v-if="loading" class="empty-state">正在加载配方数据…</div>
      <div v-else-if="filteredRecipes.length === 0" class="empty-state">
        {{ searchKeyword ? '未找到匹配的配方' : '暂无配方数据，点击上方“+ 新建”创建' }}
      </div>
      <button
        v-for="recipe in pagedRecipes"
        :key="recipe.id"
        type="button"
        class="recipe-card"
        :class="{ active: selectedId === recipe.id }"
        @click="emit('select', recipe.id)"
      >
        <div class="card-main">
          <div class="card-title-row">
            <span class="card-name" :title="recipe.name">{{ recipe.name }}</span>
            <DictTag type-code="RecipeLifecycle" :value="recipe.lifecycle" />
          </div>
          <div class="card-code-row">
            <span class="recipe-code">{{ recipe.code }} · r{{ recipe.revision }}</span>
            <span v-if="recipe.packagingMaterialCode" class="revision-tag">{{
              recipe.packagingMaterialCode
            }}</span>
          </div>
          <div class="card-metrics-row">
            <span class="metrics-text">{{ recipe.layerCount }} 层 · {{ recipe.totalBoxes }} 箱</span>
            <StatusTag
              :tone="eligibilityTone(recipe.productionEligibility.status)"
              :label="eligibilityLabel(recipe.productionEligibility.status)"
            />
          </div>
        </div>
      </button>
      <div class="sidebar-pager">
        <IndustrialPagination
          :page="recipePage"
          :page-size="recipePageSize"
          :total="filteredRecipes.length"
          size="dense"
          layout="simple"
          @update:page="(p) => (recipePage = p)"
        />
      </div>
    </div>
  </aside>
</template>

<style scoped>
.recipe-library {
  display: flex;
  flex-direction: column;
  height: 100%;
  background: var(--dps-surface);
  border-right: 1px solid var(--dps-border);
  overflow: hidden;
}

.panel-header {
  min-height: 44px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 0 12px;
  background: var(--dps-surface-3);
  border-bottom: 1px solid var(--dps-border);
}

.header-title {
  display: flex;
  align-items: center;
  gap: 8px;
}

.title-text {
  font-size: 14px;
  font-weight: 700;
  color: var(--dps-text);
}

.count-badge {
  font-size: 11px;
  padding: 1px 6px;
  border-radius: 10px;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  color: var(--dps-muted);
}

.filter-section {
  padding: 8px 10px;
  border-bottom: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.search-box {
  position: relative;
  display: flex;
  align-items: center;
}

.search-box input {
  width: 100%;
  padding: 5px 24px 5px 8px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface);
  font-size: 12px;
  outline: none;
  transition: border-color 0.15s;
}

.search-box input:focus {
  border-color: var(--dps-primary);
}

.clear-search-btn {
  position: absolute;
  right: 6px;
  background: transparent;
  border: 0;
  color: var(--dps-muted);
  font-size: 14px;
  cursor: pointer;
  padding: 0;
  line-height: 1;
}

.tabs-group {
  display: grid;
  grid-template-columns: 1fr 1fr 1fr;
  gap: 4px;
  background: var(--dps-surface);
  padding: 2px;
  border-radius: 4px;
  border: 1px solid var(--dps-border);
}

.tabs-group button {
  padding: 3px 0;
  font-size: 11px;
  border: 0;
  background: transparent;
  color: var(--dps-muted);
  border-radius: 3px;
  cursor: pointer;
  transition: all 0.15s;
}

.tabs-group button.active {
  background: var(--dps-primary);
  color: #fff;
  font-weight: 600;
}

.list-container {
  flex: 1;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
}

.empty-state {
  padding: 24px 12px;
  color: var(--dps-muted);
  font-size: 12px;
  text-align: center;
  line-height: 1.6;
}

.recipe-card {
  width: 100%;
  text-align: left;
  background: transparent;
  border: 0;
  border-bottom: 1px solid var(--dps-border);
  padding: 10px 12px;
  cursor: pointer;
  transition: background 0.15s;
  display: block;
}

.recipe-card:hover {
  background: var(--dps-surface-2);
}

.recipe-card.active {
  background: #fff8e6;
  border-left: 3px solid #d97706;
}

.card-main {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.card-title-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
}

.card-name {
  font-size: 13px;
  font-weight: 700;
  color: var(--dps-text);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  flex: 1;
}

.card-code-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  font-size: 11px;
}

.recipe-code {
  font-family: var(--dps-font-mono, monospace);
  color: var(--dps-muted);
  font-weight: 500;
}

.revision-tag {
  font-size: 10px;
  padding: 1px 4px;
  background: var(--dps-surface-2);
  border-radius: 3px;
  color: var(--dps-text-secondary);
}

.card-metrics-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  font-size: 11px;
  margin-top: 2px;
}

.metrics-text {
  color: var(--dps-muted);
}

.sidebar-pager {
  padding: 6px 8px;
  border-top: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}
</style>
