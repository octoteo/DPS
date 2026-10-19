<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import IndustrialButton from '@/components/IndustrialButton.vue'
import type { LayerPattern, RecipeSaveDraftPayload } from '@/contracts/domain'
import { getBoxLabelWorldDirection, getPalletViewport } from '../geometry-rules'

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
  contextRevision?: number
  editable: boolean
  hasPackagingMaterial: boolean
  selectedPlacementId: string | null
  visualPlacements: VisualPlacement[]
  layerPreview: LayerPreviewItem[]
  packagingDimensions: { length: number; width: number; height?: number } | null
  palletDimensions?: { length: number; width: number }
  minimumBoxGapMm?: number | null
  outOfBoundsIds?: Set<string>
  overlappingIds?: Set<string>
  inwardLabelIds?: Set<string>
  isAtCapacity?: boolean
  maxBoxesPerLayer?: number
}>()

const emit = defineEmits<{
  'add-box': []
  'remove-box': [id: string]
  'rotate-selected': []
  'align-selected': [mode: 'center-x' | 'center-y' | 'left' | 'top' | 'right' | 'bottom']
  'center-pattern': []
  'reorder-boxes': []
  'create-alternating-layer': []
  'auto-layout': []
  'optimize-labels-outward': []
  'update:activePatternKey': [key: string]
  'select-placement': [id: string | null]
  'update-box-position': [payload: { placementId: string; xMm: number; yMm: number }]
  'update-layer-count': [count: number]
}>()

// 网格吸附步长（毫米）
const snapGridMm = ref<number>(10)
const selectedLayerNumber = ref(1)
function selectLayer(item: LayerPreviewItem): void {
  selectedLayerNumber.value = item.layerNumber
  emit('update:activePatternKey', item.patternKey)
}

// 是否在 2D 布局箱体上展示长宽高尺寸
const showDimensions = ref<boolean>(true)

// 标称托盘规格（默认 1400×1200mm）
const nominalPallet = computed(() => ({
  length: props.palletDimensions?.length ?? 1400,
  width: props.palletDimensions?.width ?? 1200,
}))

// 画布视图范围常量
const CANVAS_VIEW_WIDTH = 800
const CANVAS_VIEW_HEIGHT = 500
const viewport = computed(() => getPalletViewport(nominalPallet.value))
const PALLET_ORIGIN_X = computed(() => viewport.value.originX)
const scale = computed(() => viewport.value.scale)
const PALLET_ORIGIN_Y = computed(() => viewport.value.originY)
const PALLET_RENDER_WIDTH = computed(() => viewport.value.width)
const PALLET_RENDER_HEIGHT = computed(() => viewport.value.height)

const activePattern = computed(() =>
  props.form.patterns.find((pattern: LayerPattern) => pattern.key === props.activePatternKey),
)

const selectedPlacement = computed(() =>
  activePattern.value?.placements.find((item) => item.placementId === props.selectedPlacementId),
)

// 拖拽状态
let dragging: {
  placementId: string
  svg: SVGSVGElement
  grabOffsetX: number
  grabOffsetY: number
} | null = null

function pointerInSvg(svg: SVGSVGElement, event: PointerEvent): DOMPoint {
  const matrix = svg.getScreenCTM()
  return matrix
    ? new DOMPoint(event.clientX, event.clientY).matrixTransform(matrix.inverse())
    : new DOMPoint()
}

watch(
  () => props.contextRevision,
  () => {
    selectedLayerNumber.value = 1
  },
)
watch(
  () => [props.activePatternKey, props.layerPreview.length],
  () => {
    if (
      props.layerPreview.find((layer) => layer.layerNumber === selectedLayerNumber.value)?.patternKey !==
      props.activePatternKey
    )
      selectedLayerNumber.value =
        props.layerPreview.find((layer) => layer.patternKey === props.activePatternKey)?.layerNumber ?? 1
  },
)

function beginDrag(event: PointerEvent, placementId: string): void {
  if (!props.editable) return
  const element = event.currentTarget as SVGGElement
  const svg = element.ownerSVGElement
  if (!svg) return

  emit('select-placement', placementId)

  const bounds = svg.getBoundingClientRect()
  if (bounds.width <= 0 || bounds.height <= 0) return

  // 计算当前鼠标在 SVG 虚拟坐标下的位置
  const { x: mouseSvgX, y: mouseSvgY } = pointerInSvg(svg, event)

  // 找到当前选中的 boxPlacement
  const targetVisual = props.visualPlacements.find((p) => p.placementId === placementId)
  const boxCenterSvgX = targetVisual ? targetVisual.x + targetVisual.width / 2 : mouseSvgX
  const boxCenterSvgY = targetVisual ? targetVisual.y + targetVisual.height / 2 : mouseSvgY

  // 记录点击点相对纸箱中心的偏移，防止突跳
  const grabOffsetX = mouseSvgX - boxCenterSvgX
  const grabOffsetY = mouseSvgY - boxCenterSvgY

  dragging = { placementId, svg, grabOffsetX, grabOffsetY }
  window.addEventListener('pointermove', handlePointerMove)
  window.addEventListener('pointerup', stopDrag, { once: true })
  event.preventDefault()
}

function handlePointerMove(event: PointerEvent): void {
  if (!dragging) return
  const placement = activePattern.value?.placements.find((item) => item.placementId === dragging?.placementId)
  const dimensions = props.packagingDimensions
  if (!placement || !dimensions) return

  const bounds = dragging.svg.getBoundingClientRect()
  if (bounds.width <= 0 || bounds.height <= 0) return

  const { x: mouseSvgX, y: mouseSvgY } = pointerInSvg(dragging.svg, event)

  // 减去抓取偏移，还原纸箱中心真实 SVG 目标点
  const targetCenterSvgX = mouseSvgX - dragging.grabOffsetX
  const targetCenterSvgY = mouseSvgY - dragging.grabOffsetY

  // SVG 坐标映射回毫米坐标
  let xMm = (targetCenterSvgX - PALLET_ORIGIN_X.value) / scale.value
  let yMm = (450 - targetCenterSvgY) / scale.value

  // 应用网格吸附
  if (snapGridMm.value > 0) {
    xMm = Math.round(xMm / snapGridMm.value) * snapGridMm.value
    yMm = Math.round(yMm / snapGridMm.value) * snapGridMm.value
  }

  // 计算箱体尺寸（考虑当前旋转角度）
  const rotated = placement.rotation === 'Deg90' || placement.rotation === 'Deg270'
  const footprintLength = rotated ? dimensions.width : dimensions.length
  const footprintWidth = rotated ? dimensions.length : dimensions.width

  // 边界约束在托盘物理范围内
  const minX = footprintLength / 2
  const maxX = nominalPallet.value.length - footprintLength / 2
  const minY = footprintWidth / 2
  const maxY = nominalPallet.value.width - footprintWidth / 2

  const clampedX = Math.round(Math.min(maxX, Math.max(minX, xMm)) * 10) / 10
  const clampedY = Math.round(Math.min(maxY, Math.max(minY, yMm)) * 10) / 10

  emit('update-box-position', {
    placementId: placement.placementId,
    xMm: clampedX,
    yMm: clampedY,
  })
}

function stopDrag(): void {
  window.removeEventListener('pointermove', handlePointerMove)
  dragging = null
}

onBeforeUnmount(() => {
  stopDrag()
})

// 根据旋转角和标签朝向计算指示箭头符号 (↑ / → / ↓ / ←)
function getLabelArrow(rotation: string, labelFace: string): string {
  // 基础方位：Front: 下, Back: 上, Left: 左, Right: 右 (面向托盘前沿)
  let baseAngle = 180 // Front 向下 (180°)
  if (labelFace === 'Back') baseAngle = 0
  else if (labelFace === 'Left') baseAngle = 270
  else if (labelFace === 'Right') baseAngle = 90

  let rotOffset = 0
  if (rotation === 'Deg90') rotOffset = 90
  else if (rotation === 'Deg180') rotOffset = 180
  else if (rotation === 'Deg270') rotOffset = 270

  const finalAngle = (baseAngle + rotOffset) % 360
  if (finalAngle >= 315 || finalAngle < 45) return '↑'
  if (finalAngle >= 45 && finalAngle < 135) return '→'
  if (finalAngle >= 135 && finalAngle < 225) return '↓'
  return '←'
}

function getRotationDegree(rotation: string): number {
  switch (rotation) {
    case 'Deg90':
      return 90
    case 'Deg180':
      return 180
    case 'Deg270':
      return 270
    case 'Deg0':
    default:
      return 0
  }
}

// 计算标签在纸箱外缘的物理贴纸 (Barcode Sticker) 几何信息
function getLabelSticker(box: VisualPlacement): {
  dir: 'Down' | 'Up' | 'Left' | 'Right'
  x: number
  y: number
  width: number
  height: number
  isVertical: boolean
} {
  const dir = getBoxLabelWorldDirection(box.rotation, box.labelFace)
  const stickerLen = Math.min(26, Math.max(16, (box.width || 40) * 0.45))
  const stickerThick = 7

  if (dir === 'Up') {
    return {
      dir,
      x: box.x + box.width / 2 - stickerLen / 2,
      y: box.y - stickerThick / 2,
      width: stickerLen,
      height: stickerThick,
      isVertical: false,
    }
  }
  if (dir === 'Left') {
    return {
      dir,
      x: box.x - stickerThick / 2,
      y: box.y + box.height / 2 - stickerLen / 2,
      width: stickerThick,
      height: stickerLen,
      isVertical: true,
    }
  }
  if (dir === 'Right') {
    return {
      dir,
      x: box.x + box.width - stickerThick / 2,
      y: box.y + box.height / 2 - stickerLen / 2,
      width: stickerThick,
      height: stickerLen,
      isVertical: true,
    }
  }
  // 默认 Down
  return {
    dir: 'Down',
    x: box.x + box.width / 2 - stickerLen / 2,
    y: box.y + box.height - stickerThick / 2,
    width: stickerLen,
    height: stickerThick,
    isVertical: false,
  }
}

// 精确计算标签贴面高亮边在 SVG 中的起止坐标（依据旋转角与标签面的复合世界朝向）
function getLabelHighlightLine(box: VisualPlacement): { x1: number; y1: number; x2: number; y2: number } {
  const dir = getBoxLabelWorldDirection(box.rotation, box.labelFace)
  if (dir === 'Up') {
    // 托盘后沿 (+Y, SVG 上方边)
    return { x1: box.x, y1: box.y, x2: box.x + box.width, y2: box.y }
  }
  if (dir === 'Left') {
    // 托盘左沿 (-X, SVG 左侧边)
    return { x1: box.x, y1: box.y, x2: box.x, y2: box.y + box.height }
  }
  if (dir === 'Right') {
    // 托盘右沿 (+X, SVG 右侧边)
    return { x1: box.x + box.width, y1: box.y, x2: box.x + box.width, y2: box.y + box.height }
  }
  // 默认 Down: 托盘前沿 (-Y, SVG 下方边)
  return { x1: box.x, y1: box.y + box.height, x2: box.x + box.width, y2: box.y + box.height }
}

// 键盘快捷键监听微调
function handleKeyDown(event: KeyboardEvent): void {
  if (!props.editable || !selectedPlacement.value) return
  const step = event.shiftKey ? 10 : snapGridMm.value > 0 ? snapGridMm.value : 1

  if (['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'].includes(event.key)) {
    event.preventDefault()
    let deltaX = 0
    let deltaY = 0
    if (event.key === 'ArrowUp') deltaY = step
    if (event.key === 'ArrowDown') deltaY = -step
    if (event.key === 'ArrowLeft') deltaX = -step
    if (event.key === 'ArrowRight') deltaX = step

    emit('update-box-position', {
      placementId: selectedPlacement.value.placementId,
      xMm: Math.round((selectedPlacement.value.xMm + deltaX) * 10) / 10,
      yMm: Math.round((selectedPlacement.value.yMm + deltaY) * 10) / 10,
    })
  } else if (event.key === 'r' || event.key === 'R') {
    event.preventDefault()
    emit('rotate-selected')
  } else if (event.key === 'Delete' || event.key === 'Backspace') {
    if ((event.target as HTMLElement | null)?.tagName !== 'INPUT') {
      event.preventDefault()
      emit('remove-box', selectedPlacement.value.placementId)
    }
  }
}
</script>

<template>
  <main class="pallet-canvas-workspace" tabindex="0" @keydown="handleKeyDown">
    <!-- 1. 顶部操作工具栏（借鉴 RC3 原型一流水准） -->
    <header class="canvas-toolbar">
      <div class="toolbar-left">
        <IndustrialButton
          variant="primary"
          size="small"
          :disabled="!editable || !hasPackagingMaterial || isAtCapacity"
          :disabled-reason="
            !hasPackagingMaterial
              ? '请先选择包装物料。'
              : !editable
                ? '当前配方不可编辑。'
                : isAtCapacity
                  ? `已达单层物理容量上限（${maxBoxesPerLayer ?? 0} 箱），禁止继续添加。`
                  : null
          "
          @click="emit('add-box')"
        >
          + 添加纸箱
        </IndustrialButton>

        <IndustrialButton
          variant="ghost"
          size="small"
          :disabled="!editable || !selectedPlacementId"
          :disabled-reason="!selectedPlacementId ? '请先在画布中选择一个箱位。' : null"
          @click="emit('rotate-selected')"
        >
          顺时针旋转 (R)
        </IndustrialButton>

        <IndustrialButton
          variant="ghost"
          size="small"
          :disabled="!editable || !selectedPlacementId"
          :disabled-reason="!selectedPlacementId ? '请先在画布中选择一个箱位。' : null"
          @click="selectedPlacementId && emit('remove-box', selectedPlacementId)"
        >
          删除箱位 (Del)
        </IndustrialButton>

        <div class="toolbar-divider" />

        <!-- 对齐与居中工具 -->
        <button
          type="button"
          class="tool-btn highlight-btn"
          title="整体平移至托盘中心，保留箱间间隙；承托与稳定性需另行校验"
          :disabled="!editable || (activePattern?.placements.length ?? 0) === 0"
          @click="emit('center-pattern')"
        >
          📐 整层居中
        </button>
        <button
          type="button"
          class="tool-btn"
          title="水平居中对齐"
          :disabled="!editable || !selectedPlacementId"
          @click="emit('align-selected', 'center-x')"
        >
          水平居中
        </button>
        <button
          type="button"
          class="tool-btn"
          title="垂直居中对齐"
          :disabled="!editable || !selectedPlacementId"
          @click="emit('align-selected', 'center-y')"
        >
          垂直居中
        </button>

        <div class="toolbar-divider" />

        <!-- 吸附网格选择 -->
        <label class="snap-label">
          <span>吸附</span>
          <select v-model.number="snapGridMm" aria-label="网格吸附步长">
            <option :value="0">无吸附</option>
            <option :value="5">5mm</option>
            <option :value="10">10mm</option>
            <option :value="20">20mm</option>
            <option :value="50">50mm</option>
          </select>
        </label>

        <div class="toolbar-divider" />

        <!-- 显示长宽高尺寸开关 -->
        <label class="toggle-label" title="在每个箱体上显示长宽高物理尺寸">
          <input v-model="showDimensions" type="checkbox" />
          <span>显示尺寸</span>
        </label>
      </div>

      <div class="toolbar-right">
        <IndustrialButton
          variant="ghost"
          size="small"
          :disabled="!editable || !hasPackagingMaterial"
          :disabled-reason="!hasPackagingMaterial ? '请先选择包装物料。' : null"
          @click="emit('auto-layout')"
        >
          智能自动布局
        </IndustrialButton>

        <IndustrialButton
          variant="ghost"
          size="small"
          :disabled="!editable || (activePattern?.placements.length ?? 0) === 0"
          :disabled-reason="!editable ? '当前配方不可编辑。' : '当前层暂无纸箱。'"
          title="自动将托盘外周纸箱的标签调整为正对托盘外侧"
          @click="emit('optimize-labels-outward')"
        >
          🏷️ 一键标签朝外
        </IndustrialButton>

        <IndustrialButton
          variant="ghost"
          size="small"
          :disabled="!editable || (activePattern?.placements.length ?? 0) <= 1"
          @click="emit('reorder-boxes')"
        >
          优化抓取顺序
        </IndustrialButton>
      </div>
    </header>

    <!-- 2. 层标签页导航（对标 RC3 原型 L1, L2, L3... + 层） -->
    <nav class="layer-tabs-strip" aria-label="整托层规则预览">
      <div class="tabs-scroll">
        <button
          v-for="item in layerPreview"
          :key="item.layerNumber"
          type="button"
          class="layer-tab"
          :class="{ active: selectedLayerNumber === item.layerNumber }"
          @click="selectLayer(item)"
        >
          <span class="tab-title">L{{ item.layerNumber }}</span>
          <span class="tab-meta"
            >{{ item.patternKey === form.layerRule.primaryPatternKey ? '主层' : '交替层' }} ({{
              item.patternKey
            }}) · {{ item.boxCount }} 箱</span
          >
        </button>

        <!-- 快速增加层 / 减少层 -->
        <button
          v-if="editable"
          type="button"
          class="layer-tab-action"
          title="增加一层码垛"
          @click="emit('update-layer-count', form.layerRule.layerCount + 1)"
        >
          + 增加层
        </button>
        <button
          v-if="editable && form.layerRule.layerCount > 1"
          type="button"
          class="layer-tab-action"
          title="减少一层码垛"
          @click="emit('update-layer-count', form.layerRule.layerCount - 1)"
        >
          - 减少层
        </button>
      </div>

      <div class="layer-helper-actions">
        <span
          class="shared-pattern-note"
          :title="`当前编辑共享层型，修改会影响第 ${layerPreview
            .filter((item) => item.patternKey === activePatternKey)
            .map((item) => item.layerNumber)
            .join('、')} 层。`"
        >
          当前层型影响第
          {{
            layerPreview
              .filter((item) => item.patternKey === activePatternKey)
              .map((item) => item.layerNumber)
              .join('、')
          }}
          层
        </span>
        <button
          v-if="editable && form.layerRule.kind === 'Alternating'"
          type="button"
          class="helper-link-btn"
          title="将当前层型旋转180度复制为交错层"
          @click="emit('create-alternating-layer')"
        >
          一键生成交错层 (180°镜像)
        </button>
      </div>
    </nav>

    <!-- 3. 木纹托盘与二维箱位核心 SVG 画布 -->
    <div class="canvas-viewport-container">
      <svg
        :viewBox="`0 0 ${CANVAS_VIEW_WIDTH} ${CANVAS_VIEW_HEIGHT}`"
        class="pallet-svg-canvas"
        aria-label="2D码垛布局画布"
        @click.self="emit('select-placement', null)"
      >
        <defs>
          <!-- 托盘木板条纹图案 -->
          <pattern id="palletWoodPlanks" width="62" height="40" patternUnits="userSpaceOnUse">
            <rect width="60" height="38" fill="#d4b483" stroke="#b8935c" stroke-width="1" />
            <line x1="0" y1="19" x2="60" y2="19" stroke="#c8a46e" stroke-width="0.5" stroke-dasharray="2 3" />
          </pattern>
          <!-- 纸箱标签外侧高亮渐变 -->
          <linearGradient id="labelEdgeHighlight" x1="0%" y1="0%" x2="100%" y2="0%">
            <stop offset="0%" stop-color="#38bdf8" />
            <stop offset="100%" stop-color="#0284c7" />
          </linearGradient>
        </defs>

        <!-- 坐标系背景网格线 -->
        <g class="grid-backdrop">
          <line
            v-for="x in 9"
            :key="`gx-${x}`"
            :x1="PALLET_ORIGIN_X + (x - 1) * (PALLET_RENDER_WIDTH / 8)"
            :y1="PALLET_ORIGIN_Y"
            :x2="PALLET_ORIGIN_X + (x - 1) * (PALLET_RENDER_WIDTH / 8)"
            :y2="PALLET_ORIGIN_Y + PALLET_RENDER_HEIGHT"
            stroke="#e2e8f0"
            stroke-width="1"
            stroke-dasharray="2 4"
          />
          <line
            v-for="y in 7"
            :key="`gy-${y}`"
            :x1="PALLET_ORIGIN_X"
            :y1="PALLET_ORIGIN_Y + (y - 1) * (PALLET_RENDER_HEIGHT / 6)"
            :x2="PALLET_ORIGIN_X + PALLET_RENDER_WIDTH"
            :y2="PALLET_ORIGIN_Y + (y - 1) * (PALLET_RENDER_HEIGHT / 6)"
            stroke="#e2e8f0"
            stroke-width="1"
            stroke-dasharray="2 4"
          />
        </g>

        <!-- 托盘本体底板 (木质纹理与阴影) -->
        <rect
          :x="PALLET_ORIGIN_X"
          :y="PALLET_ORIGIN_Y"
          :width="PALLET_RENDER_WIDTH"
          :height="PALLET_RENDER_HEIGHT"
          rx="6"
          class="pallet-board-wood"
          fill="url(#palletWoodPlanks)"
        />

        <!-- 托盘外框刻度与尺寸标注 -->
        <g class="pallet-rulers">
          <!-- 上方 X 轴尺寸标尺 -->
          <text :x="PALLET_ORIGIN_X + PALLET_RENDER_WIDTH / 2" :y="PALLET_ORIGIN_Y - 14" class="ruler-label">
            X 向 {{ nominalPallet.length }} mm
          </text>
          <!-- 左侧 Y 轴尺寸标尺 -->
          <text
            :x="PALLET_ORIGIN_X - 16"
            :y="PALLET_ORIGIN_Y + PALLET_RENDER_HEIGHT / 2"
            class="ruler-label vertical"
            :transform="`rotate(-90 ${PALLET_ORIGIN_X - 16} ${PALLET_ORIGIN_Y + PALLET_RENDER_HEIGHT / 2})`"
          >
            Y 向 {{ nominalPallet.width }} mm
          </text>
        </g>

        <!-- 空状态提示（未配置包装物料时展示友好引导） -->
        <g v-if="!hasPackagingMaterial" class="empty-guide-group">
          <rect
            :x="PALLET_ORIGIN_X + 100"
            :y="PALLET_ORIGIN_Y + 130"
            width="420"
            height="140"
            rx="8"
            fill="#ffffff"
            stroke="#cbd5e1"
            stroke-width="1.5"
            filter="drop-shadow(0 4px 6px rgba(0,0,0,0.05))"
          />
          <text :x="PALLET_ORIGIN_X + 310" :y="PALLET_ORIGIN_Y + 190" class="guide-title">
            请先在右侧选择成品物料与包装物料
          </text>
          <text :x="PALLET_ORIGIN_X + 310" :y="PALLET_ORIGIN_Y + 220" class="guide-sub">
            选择包装纸箱规格后，系统将自动加载尺寸并支持拖拽摆放
          </text>
        </g>

        <!-- 纸箱放置对象集合 -->
        <g
          v-for="box in visualPlacements"
          :key="box.placementId"
          class="box-render-item"
          :class="{
            selected: selectedPlacementId === box.placementId,
            'is-overlapping': overlappingIds?.has(box.placementId),
            'is-out-of-bounds': outOfBoundsIds?.has(box.placementId),
          }"
          @pointerdown="beginDrag($event, box.placementId)"
        >
          <!-- 悬浮完整信息提示 -->
          <title>
            箱位 B{{ String(box.sequence).padStart(2, '0') }} | 抓取序 #{{ box.sequence }} | 尺寸:
            {{ packagingDimensions?.length }}×{{ packagingDimensions?.width }}×{{
              packagingDimensions?.height ?? '—'
            }}
            mm | 坐标: ({{ box.xMm }}, {{ box.yMm }}) mm | 旋转: R{{ getRotationDegree(box.rotation) }}° |
            标签面: {{ box.labelFace }}
          </title>

          <!-- 箱体矩形底图 -->
          <rect
            :x="box.x"
            :y="box.y"
            :width="box.width"
            :height="box.height"
            rx="3"
            class="box-rect recipe-box"
          />

          <!-- 标签朝向指示高亮边（醒目发光边线） -->
          <line
            :x1="getLabelHighlightLine(box).x1"
            :y1="getLabelHighlightLine(box).y1"
            :x2="getLabelHighlightLine(box).x2"
            :y2="getLabelHighlightLine(box).y2"
            :stroke="inwardLabelIds?.has(box.placementId) ? '#eab308' : '#0284c7'"
            :stroke-width="inwardLabelIds?.has(box.placementId) ? 5 : 4"
            stroke-linecap="round"
          />

          <!-- 物理条码贴纸 (Barcode Sticker) 逼真标识 -->
          <g class="box-label-sticker-group" :class="{ 'is-inward': inwardLabelIds?.has(box.placementId) }">
            <rect
              :x="getLabelSticker(box).x"
              :y="getLabelSticker(box).y"
              :width="getLabelSticker(box).width"
              :height="getLabelSticker(box).height"
              rx="1.5"
              :fill="inwardLabelIds?.has(box.placementId) ? '#fef08a' : '#ffffff'"
              :stroke="inwardLabelIds?.has(box.placementId) ? '#ca8a04' : '#0284c7'"
              stroke-width="1.2"
            />
            <template v-if="!getLabelSticker(box).isVertical">
              <line
                :x1="getLabelSticker(box).x + 4"
                :y1="getLabelSticker(box).y + 2"
                :x2="getLabelSticker(box).x + 4"
                :y2="getLabelSticker(box).y + 6"
                stroke="#0f172a"
                stroke-width="0.9"
              />
              <line
                :x1="getLabelSticker(box).x + 8"
                :y1="getLabelSticker(box).y + 2"
                :x2="getLabelSticker(box).x + 8"
                :y2="getLabelSticker(box).y + 6"
                stroke="#0f172a"
                stroke-width="1.4"
              />
              <line
                :x1="getLabelSticker(box).x + 13"
                :y1="getLabelSticker(box).y + 2"
                :x2="getLabelSticker(box).x + 13"
                :y2="getLabelSticker(box).y + 6"
                stroke="#0f172a"
                stroke-width="0.9"
              />
              <line
                :x1="getLabelSticker(box).x + 17"
                :y1="getLabelSticker(box).y + 2"
                :x2="getLabelSticker(box).x + 17"
                :y2="getLabelSticker(box).y + 6"
                stroke="#0f172a"
                stroke-width="1.4"
              />
              <line
                :x1="getLabelSticker(box).x + 21"
                :y1="getLabelSticker(box).y + 2"
                :x2="getLabelSticker(box).x + 21"
                :y2="getLabelSticker(box).y + 6"
                stroke="#0f172a"
                stroke-width="0.9"
              />
            </template>
            <template v-else>
              <line
                :x1="getLabelSticker(box).x + 2"
                :y1="getLabelSticker(box).y + 4"
                :x2="getLabelSticker(box).x + 6"
                :y2="getLabelSticker(box).y + 4"
                stroke="#0f172a"
                stroke-width="0.9"
              />
              <line
                :x1="getLabelSticker(box).x + 2"
                :y1="getLabelSticker(box).y + 8"
                :x2="getLabelSticker(box).x + 6"
                :y2="getLabelSticker(box).y + 8"
                stroke="#0f172a"
                stroke-width="1.4"
              />
              <line
                :x1="getLabelSticker(box).x + 2"
                :y1="getLabelSticker(box).y + 13"
                :x2="getLabelSticker(box).x + 6"
                :y2="getLabelSticker(box).y + 13"
                stroke="#0f172a"
                stroke-width="0.9"
              />
              <line
                :x1="getLabelSticker(box).x + 2"
                :y1="getLabelSticker(box).y + 17"
                :x2="getLabelSticker(box).x + 6"
                :y2="getLabelSticker(box).y + 17"
                stroke="#0f172a"
                stroke-width="1.4"
              />
              <line
                :x1="getLabelSticker(box).x + 2"
                :y1="getLabelSticker(box).y + 21"
                :x2="getLabelSticker(box).x + 6"
                :y2="getLabelSticker(box).y + 21"
                stroke="#0f172a"
                stroke-width="0.9"
              />
            </template>
          </g>

          <!-- 箱体中心标注：代号 -->
          <text
            :x="box.x + box.width / 2"
            :y="box.y + box.height / 2 - (showDimensions && packagingDimensions && box.height >= 34 ? 12 : 8)"
            class="box-name-text"
          >
            B{{ String(box.sequence).padStart(2, '0') }}
          </text>

          <!-- 标签朝向动态指示箭头 (↑ / → / ↓ / ←) -->
          <text
            :x="box.x + box.width / 2"
            :y="box.y + box.height / 2 + (showDimensions && packagingDimensions && box.height >= 34 ? 0 : 8)"
            class="box-arrow-text"
          >
            {{ getLabelArrow(box.rotation, box.labelFace) }}
          </text>

          <!-- 箱体长宽高尺寸显示 (根据设置与空间自适应) -->
          <text
            v-if="showDimensions && packagingDimensions && box.width >= 35 && box.height >= 26"
            :x="box.x + box.width / 2"
            :y="box.y + box.height / 2 + (box.height >= 44 ? 12 : 10)"
            class="box-dim-text"
          >
            {{ packagingDimensions.length }}×{{ packagingDimensions.width }}
            <tspan v-if="packagingDimensions.height && box.height >= 48" :x="box.x + box.width / 2" dy="10">
              H{{ packagingDimensions.height }}
            </tspan>
          </text>

          <!-- 箱体角标：抓取序号与旋转角度 (如 #1 · R0°) -->
          <text :x="box.x + 6" :y="box.y + box.height - 6" class="box-meta-text">
            #{{ box.sequence }} · R{{ getRotationDegree(box.rotation) }}°
          </text>

          <!-- 碰撞干涉与边界越界警示角标 -->
          <g
            v-if="overlappingIds?.has(box.placementId) || outOfBoundsIds?.has(box.placementId)"
            class="warning-badge"
          >
            <circle :cx="box.x + box.width - 10" :cy="box.y + 10" r="7" fill="#dc2626" />
            <text :x="box.x + box.width - 10" :y="box.y + 13" class="warning-badge-text">!</text>
          </g>

          <!-- 标签朝内警示角标 -->
          <g v-else-if="inwardLabelIds?.has(box.placementId)" class="inward-badge" title="外周纸箱标签未朝外">
            <circle :cx="box.x + box.width - 10" :cy="box.y + 10" r="7" fill="#eab308" />
            <text :x="box.x + box.width - 10" :y="box.y + 13" class="warning-badge-text">⤿</text>
          </g>

          <!-- 选中状态中心红准星瞄准线（RC3 原型特征） -->
          <g v-if="selectedPlacementId === box.placementId" class="crosshair-marker">
            <line
              :x1="box.x + box.width / 2 - 12"
              :y1="box.y + box.height / 2"
              :x2="box.x + box.width / 2 + 12"
              :y2="box.y + box.height / 2"
              stroke="#ef4444"
              stroke-width="1.5"
            />
            <line
              :x1="box.x + box.width / 2"
              :y1="box.y + box.height / 2 - 12"
              :x2="box.x + box.width / 2"
              :y2="box.y + box.height / 2 + 12"
              stroke="#ef4444"
              stroke-width="1.5"
            />
            <circle
              :cx="box.x + box.width / 2"
              :cy="box.y + box.height / 2"
              r="6"
              fill="none"
              stroke="#ef4444"
              stroke-width="1"
            />
          </g>
        </g>
        <g class="coordinate-overlay" pointer-events="none">
          <circle :cx="PALLET_ORIGIN_X" cy="450" r="4" fill="#0284c7" />
          <text :x="PALLET_ORIGIN_X" y="478" class="origin-tag">原点 A（0，0）</text>
          <text :x="PALLET_ORIGIN_X + PALLET_RENDER_WIDTH" y="478" text-anchor="end" class="origin-tag">
            X → Y ↑
          </text>
        </g>
      </svg>
    </div>

    <!-- 4. 底部工程状态条（对标原型规格与提示） -->
    <footer class="canvas-status-rail">
      <div class="rail-left">
        <span class="spec-item">
          托盘：<b>{{ nominalPallet.length }}×{{ nominalPallet.width }} mm</b>
        </span>
        <span class="spec-divider">|</span>
        <span v-if="packagingDimensions" class="spec-item">
          纸箱：<b
            >{{ packagingDimensions.length }}×{{ packagingDimensions.width }}×{{
              packagingDimensions.height ?? '—'
            }}
            mm</b
          >
        </span>
        <span class="spec-divider">|</span>
        <span class="spec-item gap-spec">
          工艺间隙下限：<b>{{ minimumBoxGapMm == null ? '待现场确认' : `${String(minimumBoxGapMm)} mm` }}</b>
        </span>
        <span class="spec-divider">|</span>
        <span class="spec-item">
          当前层：<b
            >{{ activePatternKey === form.layerRule.primaryPatternKey ? '主层' : '交替层' }} ·
            {{ activePatternKey }}（{{ visualPlacements.length
            }}{{ maxBoxesPerLayer ? ` / ${maxBoxesPerLayer}` : '' }} 箱）</b
          >
        </span>
        <template
          v-if="(overlappingIds && overlappingIds.size > 0) || (outOfBoundsIds && outOfBoundsIds.size > 0)"
        >
          <span class="spec-divider">|</span>
          <span class="spec-item danger-indicator">
            <b
              >⚠ {{ overlappingIds?.size ? `${overlappingIds.size}箱重叠干涉` : ''
              }}{{ overlappingIds?.size && outOfBoundsIds?.size ? ' · ' : ''
              }}{{ outOfBoundsIds?.size ? `${outOfBoundsIds.size}箱越界` : '' }}</b
            >
          </span>
        </template>
        <template v-if="inwardLabelIds && inwardLabelIds.size > 0">
          <span class="spec-divider">|</span>
          <span class="spec-item warning-indicator">
            <b>⚠ {{ inwardLabelIds.size }}箱标签未朝外</b>
          </span>
        </template>
      </div>
      <div class="rail-right">
        <div class="canvas-legend-rail" title="条码标签与外周状态指示">
          <span class="legend-chip">
            <span class="legend-sticker-mini"></span>
            <span>条码贴标面</span>
          </span>
          <span class="legend-chip warning" title="外周纸箱标签未朝外（立体库读码盲区）">
            <span class="legend-inward-mini">⤿</span>
            <span>未朝外警示</span>
          </span>
        </div>
        <span class="spec-divider">|</span>
        <span class="key-tip">快捷键：R 旋转 · Del 删除 · 方向键微调 · Shift 加速</span>
        <span class="coord-mode-tag">托盘机械基准</span>
      </div>
    </footer>
  </main>
</template>

<style scoped>
.pallet-canvas-workspace {
  display: flex;
  flex-direction: column;
  height: 100%;
  background: var(--dps-surface);
  border-right: 1px solid var(--dps-border);
  outline: none;
  overflow: hidden;
}

/* 顶部工具栏 */
.canvas-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  height: 40px;
  min-height: 40px;
  max-height: 40px;
  padding: 0 12px;
  background: var(--dps-surface-2);
  border-bottom: 1px solid var(--dps-border);
  gap: 8px;
  flex-wrap: nowrap;
  overflow-x: auto;
  overflow-y: hidden;
  scrollbar-width: none;
  box-sizing: border-box;
}

.canvas-toolbar::-webkit-scrollbar {
  display: none;
}

.toolbar-left,
.toolbar-right {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: nowrap;
  flex-shrink: 0;
  min-width: 0;
}

.toolbar-divider {
  width: 1px;
  height: 18px;
  background: var(--dps-border);
  margin: 0 4px;
}

.tool-btn {
  padding: 4px 8px;
  font-size: 11px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface);
  color: var(--dps-text);
  cursor: pointer;
  transition: all 0.15s;
}

.tool-btn:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.tool-btn:hover:not(:disabled) {
  background: var(--dps-surface-3);
  border-color: #94a3b8;
}

.snap-label {
  display: flex;
  align-items: center;
  gap: 4px;
  font-size: 11px;
  color: var(--dps-muted);
}

.snap-label select {
  padding: 3px 6px;
  font-size: 11px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface);
  color: var(--dps-text);
}

/* 层标签导航 */
.layer-tabs-strip {
  display: flex;
  align-items: center;
  justify-content: space-between;
  height: 42px;
  min-height: 42px;
  max-height: 42px;
  padding: 0 12px;
  background: var(--dps-surface-3);
  border-bottom: 1px solid var(--dps-border);
  flex-wrap: nowrap;
  box-sizing: border-box;
}

.tabs-scroll {
  display: flex;
  align-items: center;
  gap: 6px;
  overflow-x: auto;
  scrollbar-width: none;
  flex: 1;
  min-width: 0;
}

.tabs-scroll::-webkit-scrollbar {
  display: none;
}

.layer-helper-actions {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-shrink: 0;
  margin-left: 12px;
}

.shared-pattern-note {
  font-size: 11px;
  color: var(--dps-muted);
  white-space: nowrap;
}

.layer-tab {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  padding: 4px 12px;
  border: 1px solid var(--dps-border);
  border-radius: 4px;
  background: var(--dps-surface);
  cursor: pointer;
  transition: all 0.15s;
}

.layer-tab:hover {
  background: var(--dps-surface-2);
}

.layer-tab.active {
  background: #fef3c7;
  border-color: #d97706;
  box-shadow: 0 1px 2px rgb(217 119 6 / 10%);
}

.layer-tab .tab-title {
  font-size: 12px;
  font-weight: 750;
  color: var(--dps-text);
}

.layer-tab.active .tab-title {
  color: #b45309;
}

.layer-tab .tab-meta {
  font-size: 10px;
  color: var(--dps-muted);
}

.layer-tab-action {
  padding: 5px 8px;
  font-size: 11px;
  border: 1px dashed var(--dps-border);
  border-radius: 4px;
  background: transparent;
  color: var(--dps-text-secondary);
  cursor: pointer;
}

.layer-tab-action:hover {
  border-color: var(--dps-primary);
  color: var(--dps-primary);
}

.helper-link-btn {
  font-size: 11px;
  color: #2563eb;
  background: transparent;
  border: 0;
  cursor: pointer;
  text-decoration: underline;
}

/* SVG 视口区域 */
.canvas-viewport-container {
  flex: 1;
  min-height: 320px;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 12px;
  background: #f1f5f9;
  overflow: hidden;
}

.pallet-svg-canvas {
  width: 100%;
  height: 100%;
  max-width: 960px;
  max-height: 600px;
  background: #fafaf9;
  border-radius: 6px;
  box-shadow: 0 4px 12px rgb(0 0 0 / 8%);
  border: 1px solid #cbd5e1;
}

/* 托盘样式 */
.pallet-board-wood {
  stroke: #a16207;
  stroke-width: 2.5;
  filter: drop-shadow(0 6px 8px rgb(0 0 0 / 12%));
}

.ruler-label {
  font-size: 12px;
  font-weight: 600;
  fill: #64748b;
  text-anchor: middle;
}

.origin-tag {
  font-size: 10px;
  fill: #0284c7;
  font-weight: 600;
}

/* 引导文本 */
.guide-title {
  font-size: 14px;
  font-weight: 700;
  fill: #334155;
  text-anchor: middle;
}

.guide-sub {
  font-size: 11px;
  fill: #64748b;
  text-anchor: middle;
}

/* 箱体样式（RC3 原型质感与动画） */
.box-render-item {
  cursor: grab;
  transition: transform 0.05s ease-out;
}

.box-render-item:active {
  cursor: grabbing;
}

.box-rect {
  fill: #e0be88;
  stroke: #854d0e;
  stroke-width: 1.5;
  filter: drop-shadow(0 2px 4px rgb(0 0 0 / 10%));
  transition:
    fill 0.15s,
    stroke 0.15s;
}

.box-render-item:hover .box-rect {
  fill: #f5d099;
}

.box-render-item.selected .box-rect {
  fill: #fcd34d;
  stroke: #dc2626;
  stroke-width: 2.5;
}

.box-name-text {
  font-size: 13px;
  font-weight: 800;
  fill: #451a03;
  text-anchor: middle;
  dominant-baseline: central;
  pointer-events: none;
}

.box-arrow-text {
  font-size: 16px;
  font-weight: 900;
  fill: #b45309;
  text-anchor: middle;
  dominant-baseline: central;
  pointer-events: none;
}

.box-meta-text {
  font-size: 9px;
  font-weight: 600;
  fill: #78350f;
  pointer-events: none;
}

.box-dim-text {
  font-size: 10px;
  font-weight: 750;
  fill: #592506;
  text-anchor: middle;
  dominant-baseline: central;
  font-family: var(--dps-font-mono, monospace);
  pointer-events: none;
}

.box-label-sticker-group {
  filter: drop-shadow(0 1px 2px rgb(0 0 0 / 25%));
  pointer-events: none;
}

.box-label-sticker-group.is-inward rect {
  filter: drop-shadow(0 0 4px #eab308);
}

.highlight-btn {
  background: #eff6ff !important;
  border-color: #93c5fd !important;
  color: #1d4ed8 !important;
  font-weight: 600 !important;
}

.highlight-btn:hover:not(:disabled) {
  background: #dbeafe !important;
  border-color: #60a5fa !important;
}

.toggle-label {
  display: flex;
  align-items: center;
  gap: 4px;
  font-size: 11px;
  color: var(--dps-muted);
  cursor: pointer;
  user-select: none;
}

.toggle-label input[type='checkbox'] {
  cursor: pointer;
  accent-color: var(--dps-primary);
}

/* 状态栏工程图例 */
.canvas-legend-rail {
  display: flex;
  align-items: center;
  gap: 8px;
}

.legend-chip {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  font-size: 11px;
  color: var(--dps-text-secondary, #475569);
  background: var(--dps-surface-3, #f1f5f9);
  border: 1px solid var(--dps-border);
  padding: 1px 7px;
  border-radius: 4px;
  line-height: 1.2;
}

.legend-sticker-mini {
  display: inline-block;
  width: 12px;
  height: 7px;
  background: #fff;
  border: 1px solid #0284c7;
  border-radius: 1px;
  position: relative;
}

.legend-sticker-mini::after {
  content: '';
  position: absolute;
  left: 2px;
  top: 1px;
  bottom: 1px;
  width: 4px;
  background: repeating-linear-gradient(90deg, #0f172a, #0f172a 1px, transparent 1px, transparent 2px);
}

.legend-chip.warning {
  color: #b45309;
  background: #fefce8;
  border-color: #fde047;
}

.legend-inward-mini {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 13px;
  height: 13px;
  background: #eab308;
  color: #fff;
  border-radius: 50%;
  font-size: 9px;
  font-weight: 900;
  line-height: 1;
}

/* 底部状态条 (单行绝对锁定，严禁任何内容溢出或换行挤压视口) */
.canvas-status-rail {
  display: flex;
  align-items: center;
  justify-content: space-between;
  height: 32px;
  min-height: 32px;
  max-height: 32px;
  padding: 0 12px;
  background: var(--dps-surface-2);
  border-top: 1px solid var(--dps-border);
  font-size: 11px;
  color: var(--dps-muted);
  flex-wrap: nowrap;
  overflow: hidden;
  white-space: nowrap;
  box-sizing: border-box;
  gap: 8px;
}

.rail-left {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: nowrap;
  overflow-x: auto;
  overflow-y: hidden;
  scrollbar-width: none;
  min-width: 0;
  flex-shrink: 1;
}

.rail-left::-webkit-scrollbar {
  display: none;
}

.rail-right {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: nowrap;
  flex-shrink: 0;
}

.spec-item {
  white-space: nowrap;
  flex-shrink: 0;
}

.spec-divider {
  color: var(--dps-border);
  flex-shrink: 0;
}

.spec-item b {
  color: var(--dps-text);
}

.key-tip {
  color: var(--dps-muted);
  white-space: nowrap;
}

@media (width < 1440px) {
  .key-tip {
    display: none;
  }
}

.coord-mode-tag {
  padding: 1px 6px;
  background: var(--dps-surface-3);
  border: 1px solid var(--dps-border);
  border-radius: 3px;
  font-family: var(--dps-font-mono, monospace);
  color: #0369a1;
  font-weight: 600;
  white-space: nowrap;
  flex-shrink: 0;
}

/* 几何干涉与碰撞防呆警示样式 */
.box-render-item.is-overlapping .box-rect {
  fill: #fee2e2 !important;
  stroke: #dc2626 !important;
  stroke-width: 2.5 !important;
  stroke-dasharray: 4 2;
}

.box-render-item.is-out-of-bounds .box-rect {
  fill: #fecaca !important;
  stroke: #b91c1c !important;
  stroke-width: 2.5 !important;
}

.warning-badge-text {
  font-size: 10px;
  font-weight: 900;
  fill: #fff;
  text-anchor: middle;
  pointer-events: none;
}

.danger-indicator {
  display: inline-flex;
  align-items: center;
  padding: 1px 6px;
  background: #fef2f2;
  border: 1px solid #fecaca;
  border-radius: 3px;
  color: #dc2626 !important;
  font-weight: 700;
  white-space: nowrap;
  flex-shrink: 0;
}

.warning-indicator {
  display: inline-flex;
  align-items: center;
  padding: 1px 6px;
  background: #fffbeb;
  border: 1px solid #fde68a;
  border-radius: 3px;
  color: #d97706 !important;
  font-weight: 700;
  white-space: nowrap;
  flex-shrink: 0;
}
</style>
