import type { RecipeSaveDraftPayload } from '@/contracts/domain'
import {
  calculateBoxFootprint,
  validateLayerGeometry,
  type BoxDimensions,
  type BoxFootprint,
  type ProcessBenchmarkConfig,
} from './geometry-rules'

function supportedArea(box: BoxFootprint, below: BoxFootprint[]): number {
  const clips = below
    .map((b) => ({
      left: Math.max(box.left, b.left),
      right: Math.min(box.right, b.right),
      bottom: Math.max(box.bottom, b.bottom),
      top: Math.min(box.top, b.top),
    }))
    .filter((b) => b.right > b.left && b.top > b.bottom)
  const xs = [...new Set(clips.flatMap((b) => [b.left, b.right]))].sort((a, b) => a - b)
  let area = 0
  for (let i = 1; i < xs.length; i++) {
    const intervals = clips
      .filter((b) => b.left < (xs[i] ?? 0) && b.right > (xs[i - 1] ?? 0))
      .sort((a, b) => a.bottom - b.bottom)
    let covered = 0,
      end = -Infinity
    for (const b of intervals) {
      covered += Math.max(0, b.top - Math.max(end, b.bottom))
      end = Math.max(end, b.top)
    }
    area += ((xs[i] ?? 0) - (xs[i - 1] ?? 0)) * covered
  }
  return area
}

export function analyzeRecipeLayout(
  form: RecipeSaveDraftPayload,
  dimensions: BoxDimensions | null,
  benchmark: ProcessBenchmarkConfig,
  minimumSupport?: number | null,
  maximumOffset?: number | null,
) {
  const warnings: string[] = []
  const statistics: string[] = []
  if (!dimensions) return { warnings, statistics }
  const maxCartonWeightKg = benchmark.maxCartonWeightKg ?? 29
  if (form.nominalPackedUnitWeightKg !== null && form.nominalPackedUnitWeightKg > maxCartonWeightKg) {
    warnings.push(
      `单箱标称毛重 ${String(form.nominalPackedUnitWeightKg)} kg 超过现场确认的单箱最大重量 ${String(maxCartonWeightKg)} kg。`,
    )
  }
  const footprints = new Map(
    form.patterns.map((pattern) => [
      pattern.key,
      pattern.placements.map((p) => calculateBoxFootprint(p, dimensions)),
    ]),
  )
  for (const pattern of form.patterns) {
    const g = validateLayerGeometry(pattern, dimensions, 1, null, benchmark)
    if (g.outOfBoundsIds.size) warnings.push(`层型 ${pattern.key}：存在越界箱位。`)
    warnings.push(
      ...g.overlapDescriptions.map((s) => `层型 ${pattern.key}：${s}或间隙不足。`),
      ...g.inwardLabelDescriptions.map((s) => `层型 ${pattern.key}：${s}`),
    )
    const boxes = footprints.get(pattern.key) ?? []
    if (!boxes.length) continue
    const left = Math.min(...boxes.map((b) => b.left)),
      right = Math.max(...boxes.map((b) => b.right))
    const bottom = Math.min(...boxes.map((b) => b.bottom)),
      top = Math.max(...boxes.map((b) => b.top))
    const blank = (right - left) * (top - bottom) - boxes.length * dimensions.length * dimensions.width
    const gaps: number[] = []
    for (let i = 0; i < boxes.length; i++)
      for (let j = i + 1; j < boxes.length; j++) {
        const a = boxes[i],
          b = boxes[j]
        if (!a || !b) continue
        if (a.top > b.bottom && a.bottom < b.top) gaps.push(Math.max(a.left - b.right, b.left - a.right))
        if (a.right > b.left && a.left < b.right) gaps.push(Math.max(a.bottom - b.top, b.bottom - a.top))
      }
    statistics.push(
      `层型 ${pattern.key}：边缘余量左 ${left.toFixed(1)}、右 ${(benchmark.pallet.length - right).toFixed(1)}、下 ${bottom.toFixed(1)}、上 ${(benchmark.pallet.width - top).toFixed(1)} 毫米；最小箱间距离 ${gaps.length ? Math.min(...gaps).toFixed(1) : '无相邻箱'}；包围范围内空白 ${(Math.max(0, blank) / 1000000).toFixed(3)} 平方米（含通道与箱间间隙）。`,
    )
  }
  let below: BoxFootprint[] | undefined
  for (let layer = 1; layer <= form.layerRule.layerCount; layer++) {
    const key =
      form.layerRule.kind === 'Alternating' && layer % 2 === 0
        ? form.layerRule.alternatePatternKey
        : form.layerRule.primaryPatternKey
    const boxes = footprints.get(key ?? '') ?? []
    if (below && minimumSupport != null)
      for (const box of boxes) {
        const ratio = supportedArea(box, below) / (box.length * box.width)
        if (ratio < minimumSupport)
          warnings.push(
            `第 ${String(layer)} 层箱位 ${String(box.sequence)}：支撑率 ${(ratio * 100).toFixed(1)}%，低于已确认阈值。`,
          )
      }
    if (maximumOffset != null && boxes.length) {
      const dx = boxes.reduce((s, b) => s + b.xMm, 0) / boxes.length - benchmark.pallet.length / 2
      const dy = boxes.reduce((s, b) => s + b.yMm, 0) / boxes.length - benchmark.pallet.width / 2
      if (dx * dx + dy * dy > maximumOffset * maximumOffset)
        warnings.push(`第 ${String(layer)} 层：按同规格箱标称重量计算的重心偏移超限。`)
    }
    below = boxes
  }
  if (form.layerRule.kind === 'Alternating') {
    const primaryBoxes = footprints.get(form.layerRule.primaryPatternKey) ?? []
    const altKey = form.layerRule.alternatePatternKey ?? ''
    const altBoxes = footprints.get(altKey) ?? []
    const signature = (key: string) =>
      (footprints.get(key) ?? [])
        .map((b) => [b.left, b.right, b.bottom, b.top].join(','))
        .sort()
        .join(';')
    const isIdentical = signature(form.layerRule.primaryPatternKey) === signature(altKey)
    if (isIdentical) {
      statistics.push('主层与交替层布局相同，没有形成错缝搭接。')
    } else if (primaryBoxes.length && altBoxes.length) {
      if (primaryBoxes.length <= 1 || altBoxes.length <= 1) {
        statistics.push('单箱排布物理上无法形成跨缝咬合，为直立柱通缝（错缝搭接率 0.0%）。')
      } else {
        const ratio = calculateInterlockingRatio(primaryBoxes, altBoxes)
        const ratioPercent = (ratio * 100).toFixed(1)
        if (ratio <= 0) {
          statistics.push('主层与交替层未形成有效错缝咬合（错缝搭接率 0.0%）。')
        } else if (ratio < 0.3) {
          statistics.push(`主层与交替层布局不同；当前错缝搭接率仅为 ${ratioPercent}%，咬合效果较弱。`)
        } else {
          statistics.push(`主层与交替层布局不同；错缝互锁搭接良好，咬合率达到 ${ratioPercent}%。`)
        }
      }
    } else {
      statistics.push('主层与交替层布局不同；互锁效果还需验证错缝搭接、承托与现场工艺。')
    }
  }
  if (minimumSupport == null || maximumOffset == null || benchmark.boxGapMm == null)
    statistics.push('现场间隙、支撑率或重心阈值尚未全部确认，设计预览不代表具备生产资格。')
  return { warnings: [...new Set(warnings)], statistics }
}

/**
 * 计算两个箱位包围盒之间的相交投影面积 (mm²)。
 */
export function boxOverlapArea(a: BoxFootprint, b: BoxFootprint): number {
  const left = Math.max(a.left, b.left)
  const right = Math.min(a.right, b.right)
  const bottom = Math.max(a.bottom, b.bottom)
  const top = Math.min(a.top, b.top)
  if (right <= left || top <= bottom) return 0
  return (right - left) * (top - bottom)
}

/**
 * 计算层间错缝搭接率（ASTM D4169 / ISO 2234 标准）。
 * 公式：InterlockingRatio = 1.0 - (1/N) * sum_{i=1}^N S(A_i)，其中 S(A_i) = max_j Overlap(A_i, B_j) / Area(A_i)。
 * 若两层箱位投影完全重叠，则返回 0.0（直立通缝无咬合）；有效错缝咬合率在 0.0 ~ 1.0 之间。
 */
export function calculateInterlockingRatio(aBoxes: BoxFootprint[], bBoxes: BoxFootprint[]): number {
  if (aBoxes.length === 0 || bBoxes.length === 0) return 0
  let totalMaxOverlapRatio = 0
  for (const a of aBoxes) {
    const aArea = a.length * a.width
    if (aArea <= 0) continue
    let maxOverlap = 0
    for (const b of bBoxes) {
      const overlap = boxOverlapArea(a, b)
      if (overlap > maxOverlap) maxOverlap = overlap
    }
    totalMaxOverlapRatio += maxOverlap / aArea
  }
  const avg = totalMaxOverlapRatio / aBoxes.length
  const ratio = 1.0 - avg
  return Math.max(0, Math.min(1, Math.round(ratio * 10000) / 10000))
}
