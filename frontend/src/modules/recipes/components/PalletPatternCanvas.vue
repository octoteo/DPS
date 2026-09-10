<script setup lang="ts">
import { computed, onBeforeUnmount } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import type { LayerPattern, RecipeSaveDraftPayload } from '@/contracts/domain'

export interface VisualPlacement {
  placementId: string
  sequence: number
  xMm: number
  yMm: number
  rotation: string
  labelFace: string
  x: number
  y: number
  width: number
  height: number
}

export interface LayerPreviewItem {
  layerNumber: number
  patternKey: string
  boxCount: number
}

const props = defineProps<{
  form: RecipeSaveDraftPayload
  activePatternKey: string
  editable: boolean
  hasPackagingMaterial: boolean
  selectedPlacementId: string | null
  visualPlacements: VisualPlacement[]
  layerPreview: LayerPreviewItem[]
  packagingDimensions: { length: number; width: number } | null
}>()

const emit = defineEmits<{
  'add-box': []
  'auto-layout': []
  'align-selected': [axis: 'x' | 'y']
  'update:activePatternKey': [key: string]
  'select-placement': [id: string | null]
  'update-box-position': [payload: { placementId: string; xMm: number; yMm: number }]
}>()

const activePattern = computed(() =>
  props.form.patterns.find((pattern: LayerPattern) => pattern.key === props.activePatternKey),
)

let dragging: { placementId: string; svg: SVGSVGElement } | null = null

function beginDrag(event: PointerEvent, placementId: string): void {
  if (!props.editable) return
  const element = event.currentTarget as SVGGElement
  const svg = element.ownerSVGElement
  if (!svg) return
  emit('select-placement', placementId)
  dragging = { placementId, svg }
  window.addEventListener('pointermove', dragBox)
  window.addEventListener('pointerup', stopDrag, { once: true })
  event.preventDefault()
}

function dragBox(event: PointerEvent): void {
  if (!dragging) return
  const pattern = activePattern.value
  const placement = pattern?.placements.find((item) => item.placementId === dragging?.placementId)
  const dimensions = props.packagingDimensions
  if (!placement || !dimensions) return
  const bounds = dragging.svg.getBoundingClientRect()
  if (bounds.width <= 0 || bounds.height <= 0) return
  const svgX = ((event.clientX - bounds.left) * 760) / bounds.width
  const svgY = ((event.clientY - bounds.top) * 480) / bounds.height
  const rotated = placement.rotation === 'Deg90' || placement.rotation === 'Deg270'
  const footprintLength = rotated ? dimensions.width : dimensions.length
  const footprintWidth = rotated ? dimensions.length : dimensions.width
  const xMm = ((svgX - 95) * 1400) / 570
  const yMm = ((svgY - 55) * 1200) / 370
  const clampedX =
    Math.round(Math.min(1400 - footprintLength / 2, Math.max(footprintLength / 2, xMm)) * 10) / 10
  const clampedY =
    Math.round(Math.min(1200 - footprintWidth / 2, Math.max(footprintWidth / 2, yMm)) * 10) / 10

  emit('update-box-position', {
    placementId: placement.placementId,
    xMm: clampedX,
    yMm: clampedY,
  })
}

function stopDrag(): void {
  window.removeEventListener('pointermove', dragBox)
  dragging = null
}

onBeforeUnmount(() => {
  stopDrag()
})
</script>

<template>
  <main class="recipe-canvas">
    <div class="recipe-toolbar">
      <IndustrialButton
        variant="ghost"
        :disabled="!editable"
        disabled-reason="Published Recipe 不可编辑。"
        @click="emit('add-box')"
        >添加纸箱</IndustrialButton
      >
      <IndustrialButton
        variant="ghost"
        :disabled="!editable || !hasPackagingMaterial"
        disabled-reason="选择 Eligible Packaging Material 后才能自动布局。"
        @click="emit('auto-layout')"
        >自动布局</IndustrialButton
      >
      <IndustrialButton
        variant="ghost"
        :disabled="!editable || !selectedPlacementId"
        disabled-reason="先选择一个箱位。"
        @click="emit('align-selected', 'x')"
        >水平居中</IndustrialButton
      >
      <IndustrialButton
        variant="ghost"
        :disabled="!editable || !selectedPlacementId"
        disabled-reason="先选择一个箱位。"
        @click="emit('align-selected', 'y')"
        >垂直居中</IndustrialButton
      >
      <select
        :value="activePatternKey"
        aria-label="当前 LayerPattern"
        @change="emit('update:activePatternKey', ($event.target as HTMLSelectElement).value)"
      >
        <option v-for="pattern in form.patterns" :key="pattern.key" :value="pattern.key">
          {{ pattern.key }}
        </option>
      </select>
      <span class="grow" /><span class="mono">{{ activePatternKey }} · 1400×1200 nominal</span>
    </div>
    <svg viewBox="0 0 760 480" aria-label="配方二维编辑器">
      <rect x="95" y="55" width="570" height="370" class="pallet-board" />
      <g
        v-for="box in visualPlacements"
        :key="box.placementId"
        :class="{ selected: selectedPlacementId === box.placementId }"
        @pointerdown="beginDrag($event, box.placementId)"
      >
        <rect :x="box.x" :y="box.y" :width="box.width" :height="box.height" rx="3" class="recipe-box" />
        <text :x="box.x + box.width / 2" :y="box.y + box.height / 2">#{{ box.sequence }}</text>
      </g>
    </svg>
    <div class="canvas-hint">
      坐标为 Pallet 2D 中心点；机器人 XYZR 必须由后续 Calibration/Planning 转换，不能直接复用。
    </div>
    <div class="layer-preview" aria-label="整托层规则预览">
      <button
        v-for="layer in layerPreview"
        :key="layer.layerNumber"
        type="button"
        :class="{ active: activePatternKey === layer.patternKey }"
        @click="emit('update:activePatternKey', layer.patternKey)"
      >
        <b>L{{ layer.layerNumber }}</b
        ><span class="layer-meta">{{ layer.patternKey }} · {{ layer.boxCount }} 箱</span>
      </button>
    </div>
  </main>
</template>

<style scoped>
.recipe-canvas {
  min-width: 0;
  display: grid;
  grid-template-rows: auto 1fr auto auto;
  border-right: 1px solid var(--dps-border);
  background: var(--dps-surface);
}

.recipe-toolbar {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 8px 12px;
  border-bottom: 1px solid var(--dps-border);
  background: var(--dps-surface-2);
}

.recipe-toolbar select {
  padding: 5px 8px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface);
  font-size: 13px;
}

.grow {
  flex: 1;
}

.mono {
  font-family: var(--dps-font-mono, monospace);
  font-size: 12px;
  color: var(--dps-muted);
}

svg {
  width: 100%;
  height: 100%;
  min-height: 280px;
  background: #f8fafc;
}

.pallet-board {
  fill: #e2e8f0;
  stroke: #94a3b8;
  stroke-dasharray: 4 4;
}

.recipe-box {
  fill: #38bdf8;
  stroke: #0284c7;
  stroke-width: 1.5;
  cursor: grab;
  transition: fill 0.15s;
}

g.selected .recipe-box {
  fill: #f59e0b;
  stroke: #b45309;
}

g text {
  fill: #0f172a;
  font-size: 12px;
  font-weight: 700;
  text-anchor: middle;
  dominant-baseline: central;
  pointer-events: none;
}

.canvas-hint {
  padding: 6px 12px;
  font-size: 11px;
  color: var(--dps-muted);
  background: var(--dps-surface-2);
  border-top: 1px solid var(--dps-border);
}

.layer-preview {
  display: flex;
  gap: 6px;
  padding: 8px 12px;
  overflow-x: auto;
  background: var(--dps-surface);
  border-top: 1px solid var(--dps-border);
}

.layer-preview button {
  padding: 6px 10px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface-2);
  cursor: pointer;
  white-space: nowrap;
  text-align: left;
}

.layer-preview button.active {
  border-color: var(--dps-primary);
  background: #fff7df;
}

.layer-meta {
  display: block;
  font-size: 10px;
  color: var(--dps-muted);
}
</style>
