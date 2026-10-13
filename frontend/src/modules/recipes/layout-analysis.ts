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
    const signature = (key: string) =>
      (footprints.get(key) ?? [])
        .map((b) => [b.left, b.right, b.bottom, b.top].join(','))
        .sort()
        .join(';')
    if (signature(form.layerRule.primaryPatternKey) === signature(form.layerRule.alternatePatternKey ?? ''))
      statistics.push('主层与交替层布局相同，没有形成错缝搭接。')
    else statistics.push('主层与交替层布局不同；互锁效果还需验证错缝搭接、承托与现场工艺。')
  }
  if (minimumSupport == null || maximumOffset == null || benchmark.boxGapMm == null)
    statistics.push('现场间隙、支撑率或重心阈值尚未全部确认，设计预览不代表具备生产资格。')
  return { warnings: [...new Set(warnings)], statistics }
}
