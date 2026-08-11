<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import NumericKeypadInput from '@/components/NumericKeypadInput.vue'
import StatusTag from '@/components/StatusTag.vue'
import type { RecipeSummary } from '@/contracts/domain'
import { useServices } from '@/app/use-services'
import { useCommandGate } from '@/security/use-command-gate'

const services = useServices()
const recipes = ref<RecipeSummary[]>([])
const selectedId = ref<string | null>(null)
const layerCount = ref<number | null>(5)
const error = ref<string | null>(null)
const revisionGate = useCommandGate('Recipe.CreateRevision')
const publishGate = useCommandGate('Recipe.Publish')
const draftGate = useCommandGate('Recipe.SaveDraft')
const selected = computed(
  () => recipes.value.find((recipe) => recipe.id === selectedId.value) ?? recipes.value[0] ?? null,
)
const total = computed(() => (layerCount.value ?? 0) * (selected.value?.boxesPerLayer ?? 0))
onMounted(async () => {
  try {
    recipes.value = (await services.query.recipes()).items
    selectedId.value = recipes.value[0]?.id ?? null
  } catch (cause) {
    error.value = cause instanceof Error ? cause.message : 'Recipe Query 失败'
  }
})
</script>

<template>
  <div class="recipe-page">
    <header class="page-head recipe-head">
      <div>
        <h1>码垛配方</h1>
        <p>Versioned Recipe · LayerPattern · LayerRule · 发布不可变</p>
      </div>
      <div class="page-actions">
        <IndustrialButton disabled :disabled-reason="revisionGate.disabledReason"> 创建修订 </IndustrialButton
        ><IndustrialButton variant="primary" disabled :disabled-reason="publishGate.disabledReason">
          发布配方
        </IndustrialButton>
      </div>
    </header>
    <div class="recipe-workspace">
      <aside class="recipe-library">
        <div class="panel-title">Recipe Library</div>
        <p v-if="error" class="card__body">
          {{ error }}
        </p>
        <button
          v-for="recipe in recipes"
          :key="recipe.id"
          type="button"
          :class="{ active: selected?.id === recipe.id }"
          @click="selectedId = recipe.id"
        >
          <b>{{ recipe.code }}</b
          ><span>{{ recipe.name }}</span
          ><StatusTag
            :tone="recipe.lifecycle === 'Published' ? 'success' : 'warning'"
            :label="recipe.lifecycle"
          />
        </button>
      </aside>
      <main class="recipe-canvas">
        <div class="recipe-toolbar">
          <IndustrialButton variant="ghost" disabled :disabled-reason="draftGate.disabledReason">
            适应画布 </IndustrialButton
          ><IndustrialButton variant="ghost" disabled :disabled-reason="draftGate.disabledReason">
            添加纸箱 </IndustrialButton
          ><IndustrialButton variant="ghost" disabled :disabled-reason="draftGate.disabledReason">
            自动布局 </IndustrialButton
          ><span class="grow" /><span class="mono">Pattern A · Layer 1</span>
        </div>
        <svg viewBox="0 0 760 480" aria-label="配方二维编辑器">
          <rect x="95" y="55" width="570" height="370" class="pallet-board" />
          <g
            v-for="box in 6"
            :key="box"
            :transform="`translate(${155 + ((box - 1) % 3) * 170}, ${105 + Math.floor((box - 1) / 3) * 180})`"
          >
            <rect width="145" height="145" rx="4" class="recipe-box" />
            <text x="72" y="70">#{{ box }}</text>
            <path d="M65 94h35l-9-8m9 8l-9 8" />
          </g>
        </svg>
        <div class="canvas-hint">包装尺寸来自 PackagingMaterial Snapshot · 画布坐标不等于机器人 XYZR</div>
      </main>
      <aside class="recipe-inspector">
        <div class="panel-title">Inspector / Validation</div>
        <template v-if="selected">
          <dl>
            <dt>Finished Material</dt>
            <dd>{{ selected.finishedMaterialCode }}</dd>
            <dt>Packaging</dt>
            <dd>{{ selected.packagingMaterialCode }}</dd>
            <dt>Layer Rule</dt>
            <dd>SinglePatternRepeat</dd>
            <dt>每层数量</dt>
            <dd>{{ selected.boxesPerLayer }}（系统派生）</dd>
            <dt>层数</dt>
            <dd>
              <NumericKeypadInput v-model="layerCount" :min="1" :max="20" unit="层" />
            </dd>
            <dt>总箱数</dt>
            <dd class="derived">{{ total }}（系统派生）</dd>
            <dt>标称单重</dt>
            <dd>{{ selected.nominalPackedUnitWeightKg }} kg</dd>
          </dl>
          <div class="validation-pending">
            尚未执行 Server Validation；几何、重心、支撑和 Capability 结果均为 Unknown。
          </div>
        </template>
      </aside>
    </div>
  </div>
</template>

<style scoped>
.recipe-page {
  height: 100%;
  display: grid;
  grid-template-rows: auto 1fr;
  padding: 12px;
}

.recipe-head {
  margin-bottom: 10px;
}

.recipe-workspace {
  min-height: 0;
  display: grid;
  grid-template-columns: 235px minmax(500px, 1fr) 315px;
  overflow: hidden;
  background: var(--dps-surface);
  border: 1px solid var(--dps-border);
  border-radius: 5px;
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

.recipe-library {
  overflow: auto;
  border-right: 1px solid var(--dps-border);
}

.recipe-library button {
  width: 100%;
  display: grid;
  grid-template-columns: 1fr auto;
  gap: 5px;
  padding: 11px;
  text-align: left;
  background: transparent;
  border: 0;
  border-bottom: 1px solid var(--dps-border);
}

.recipe-library button.active {
  background: #fff7df;
  box-shadow: inset 3px 0 var(--dps-primary);
}

.recipe-library b,
.recipe-library span {
  display: block;
}

.recipe-library > button > span:nth-child(2) {
  grid-column: 1;
  color: var(--dps-muted);
  font-size: 10px;
}

.recipe-library .status-tag {
  grid-column: 2;
  grid-row: 1 / 3;
}

.recipe-canvas {
  min-width: 0;
  display: grid;
  grid-template-rows: auto 1fr auto;
  background: #dedbd3;
}

.recipe-toolbar {
  display: flex;
  gap: 5px;
  align-items: center;
  padding: 6px;
  background: var(--dps-surface);
  border-bottom: 1px solid var(--dps-border);
}

.grow {
  flex: 1;
}

.recipe-canvas svg {
  width: 100%;
  height: 100%;
}

.pallet-board {
  fill: #b99a68;
  stroke: #6f5738;
  stroke-width: 5;
}

.recipe-box {
  fill: #d49b5b;
  stroke: #7f572f;
  stroke-width: 2;
}

.recipe-canvas text {
  text-anchor: middle;
  fill: #38281b;
  font: 800 17px var(--dps-font-mono);
}

.recipe-canvas path {
  fill: none;
  stroke: #704720;
  stroke-width: 4;
}

.canvas-hint {
  padding: 8px;
  background: var(--dps-surface);
  border-top: 1px solid var(--dps-border);
  color: var(--dps-muted);
  font-size: 10px;
  text-align: center;
}

.recipe-inspector {
  overflow-y: auto;
  border-left: 1px solid var(--dps-border);
}

.recipe-inspector dl {
  display: grid;
  grid-template-columns: 120px 1fr;
  margin: 0;
  padding: 10px;
}

.recipe-inspector dt,
.recipe-inspector dd {
  min-height: 42px;
  margin: 0;
  padding: 8px 0;
  border-bottom: 1px solid var(--dps-border);
}

.recipe-inspector dt {
  color: var(--dps-muted);
}

.recipe-inspector dd {
  text-align: right;
  font-weight: 650;
}

.derived {
  color: var(--dps-info);
}

.validation-pending {
  margin: 10px;
  padding: 10px;
  color: var(--dps-warning);
  background: color-mix(in srgb, var(--dps-warning) 8%, var(--dps-surface));
  border-left: 3px solid var(--dps-warning);
  line-height: 1.8;
}

@media (width <= 1250px) {
  .recipe-workspace {
    grid-template-columns: 190px minmax(480px, 1fr);
    overflow: auto;
  }

  .recipe-inspector {
    grid-column: 1 / -1;
    border-top: 1px solid var(--dps-border);
  }

  .recipe-inspector dl {
    grid-template-columns: repeat(4, 1fr);
  }
}
</style>
