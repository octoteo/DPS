import { describe, expect, it } from 'vitest'

function required<T>(value: T | undefined | null): T {
  if (value == null) throw new Error('测试数据缺失')
  return value
}
import { RECIPE_TEMPLATES } from '@/modules/recipes/recipe-templates'
import { analyzeRecipeLayout } from '@/modules/recipes/layout-analysis'
import {
  calculateMaxBoxesPerLayer,
  DEFAULT_PROCESS_BENCHMARK,
  validateLayerGeometry,
} from '@/modules/recipes/geometry-rules'

describe('配方基线与物理布局', () => {
  const expected = [6, 9, 10, 7, 7, 5, 5, 12, 6, 9, 5, 5]
  it.each(RECIPE_TEMPLATES)('$code 保留基线、固有标签面与名义几何', (template) => {
    const form = template.buildPayload([])
    const pattern = required(form.patterns[0])
    if (template.category === 'baseline')
      expect(pattern.placements.length).toBe(
        expected[template.code.charCodeAt(template.code.length - 1) - 65],
      )
    const alternatePattern = form.patterns.find((p) => p.key === form.layerRule.alternatePatternKey)
    const totalExpectedBoxes =
      form.layerRule.kind === 'Alternating' && alternatePattern
        ? Math.ceil(form.layerRule.layerCount / 2) * pattern.placements.length +
          Math.floor(form.layerRule.layerCount / 2) * alternatePattern.placements.length
        : pattern.placements.length * form.layerRule.layerCount
    expect(template.totalBoxes).toBe(totalExpectedBoxes)
    expect(pattern.placements.every((p) => p.labelFace === 'Right')).toBe(true)
    const result = validateLayerGeometry(pattern, template.cartonDimensions)
    expect(result.outOfBoundsIds.size).toBe(0)
    expect(result.overlappingIds.size).toBe(0)
    if (['RCP-BASE-J'].includes(template.code)) expect(result.inwardLabelIds.size).toBeGreaterThan(0)
    else expect(result.inwardLabelIds.size).toBe(0)
    expect(form.layerRule.kind).toBe(template.layerRuleKind)

    if (alternatePattern) {
      expect(alternatePattern.placements.every((p) => p.labelFace === 'Right')).toBe(true)
      const altResult = validateLayerGeometry(alternatePattern, template.cartonDimensions)
      expect(altResult.outOfBoundsIds.size).toBe(0)
      expect(altResult.overlappingIds.size).toBe(0)
      if (['RCP-BASE-J'].includes(template.code)) expect(altResult.inwardLabelIds.size).toBeGreaterThan(0)
      else expect(altResult.inwardLabelIds.size).toBe(0)
    }
  })

  it('正间隙必须扩大干涉范围，面积上界不允许放大', () => {
    const form = required(RECIPE_TEMPLATES[0]).buildPayload([])
    const result = validateLayerGeometry(
      form.patterns[0],
      required(RECIPE_TEMPLATES[0]).cartonDimensions,
      1,
      null,
      { ...DEFAULT_PROCESS_BENCHMARK, boxGapMm: 10 },
    )
    expect(result.overlappingIds.size).toBeGreaterThan(0)
    expect(calculateMaxBoxesPerLayer({ length: 550, width: 410 })).toBe(7)
    expect(calculateMaxBoxesPerLayer({ length: 2000, width: 2000 })).toBe(0)
  })

  it('交替层按展开总数计算重量，并检查非当前层', () => {
    const form = required(RECIPE_TEMPLATES[0]).buildPayload([])
    form.layerRule = { kind: 'Alternating', primaryPatternKey: 'A', alternatePatternKey: 'B', layerCount: 3 }
    const source = required(required(form.patterns[0]).placements[0])
    form.patterns.push({ key: 'B', placements: [{ ...source, xMm: -100 }] })
    const analysis = analyzeRecipeLayout(
      form,
      required(RECIPE_TEMPLATES[0]).cartonDimensions,
      DEFAULT_PROCESS_BENCHMARK,
      0.8,
      50,
    )
    expect(analysis.warnings.some((s) => s.includes('层型 B') && s.includes('越界'))).toBe(true)
    expect(analysis.warnings.some((s) => s.includes('支撑率'))).toBe(true)
    const g = validateLayerGeometry(
      form.patterns[0],
      required(RECIPE_TEMPLATES[0]).cartonDimensions,
      3,
      10,
      DEFAULT_PROCESS_BENCHMARK,
      13,
    )
    expect(g.totalWeightKg).toBe(130)
  })

  it('相同足印的交替层明确报告布局相同', () => {
    const form = required(RECIPE_TEMPLATES[0]).buildPayload([])
    form.layerRule.kind = 'Alternating'
    form.layerRule.alternatePatternKey = 'B'
    form.patterns.push({ key: 'B', placements: structuredClone(required(form.patterns[0]).placements) })
    expect(
      analyzeRecipeLayout(form, required(RECIPE_TEMPLATES[0]).cartonDimensions, DEFAULT_PROCESS_BENCHMARK)
        .statistics,
    ).toContain('主层与交替层布局相同，没有形成错缝搭接。')
  })
})
