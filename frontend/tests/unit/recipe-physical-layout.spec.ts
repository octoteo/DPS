import { describe, expect, it } from 'vitest'

function required<T>(value: T | undefined | null): T {
  if (value == null) throw new Error('测试数据缺失')
  return value
}
import { RECIPE_TEMPLATES } from '@/modules/recipes/recipe-templates'
import { analyzeRecipeLayout, calculateInterlockingRatio } from '@/modules/recipes/layout-analysis'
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
    expect(pattern.placements.length).toBe(expected[template.code.charCodeAt(template.code.length - 1) - 65])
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

  it('calculateInterlockingRatio: 相同足印返回 0.0，50% 错位返回 0.5', () => {
    const aBoxes = [
      {
        placementId: '1',
        sequence: 1,
        xMm: 200,
        yMm: 150,
        rotation: 'Deg0',
        labelFace: 'Front',
        left: 0,
        right: 400,
        bottom: 0,
        top: 300,
        length: 400,
        width: 300,
      },
    ]
    const identical = [
      {
        placementId: '2',
        sequence: 1,
        xMm: 200,
        yMm: 150,
        rotation: 'Deg0',
        labelFace: 'Front',
        left: 0,
        right: 400,
        bottom: 0,
        top: 300,
        length: 400,
        width: 300,
      },
    ]
    expect(calculateInterlockingRatio(aBoxes, identical)).toBe(0)

    // 平移半个箱长 (200mm)，重叠宽度 200mm，高度 300mm -> 50% 重叠
    const shifted = [
      {
        placementId: '3',
        sequence: 1,
        xMm: 400,
        yMm: 150,
        rotation: 'Deg0',
        labelFace: 'Front',
        left: 200,
        right: 600,
        bottom: 0,
        top: 300,
        length: 400,
        width: 300,
      },
    ]
    expect(calculateInterlockingRatio(aBoxes, shifted)).toBe(0.5)
  })

  it('交替层形成有效错缝时输出咬合率统计', () => {
    const form = required(RECIPE_TEMPLATES[0]).buildPayload([])
    form.layerRule.kind = 'Alternating'
    form.layerRule.alternatePatternKey = 'B'
    // 构造一个平移错位的交替层
    const shiftedPlacements = structuredClone(required(form.patterns[0]).placements).map((p) => ({
      ...p,
      xMm: p.xMm + 100,
    }))
    form.patterns.push({ key: 'B', placements: shiftedPlacements })
    const stats = analyzeRecipeLayout(
      form,
      required(RECIPE_TEMPLATES[0]).cartonDimensions,
      DEFAULT_PROCESS_BENCHMARK,
    ).statistics
    expect(stats.some((s) => s.includes('错缝互锁搭接良好') || s.includes('当前错缝搭接率仅为'))).toBe(true)
  })

  it('微量平移（搭接率 < 30%）时准确输出弱咬合警示且不误判为0%通缝', () => {
    const form = required(RECIPE_TEMPLATES[0]).buildPayload([])
    form.layerRule.kind = 'Alternating'
    form.layerRule.alternatePatternKey = 'B'
    // 构造仅 20mm 微量平移（弱搭接）
    const slightShift = structuredClone(required(form.patterns[0]).placements).map((p) => ({
      ...p,
      xMm: p.xMm + 20,
    }))
    form.patterns.push({ key: 'B', placements: slightShift })
    const stats = analyzeRecipeLayout(
      form,
      required(RECIPE_TEMPLATES[0]).cartonDimensions,
      DEFAULT_PROCESS_BENCHMARK,
    ).statistics
    expect(stats.some((s) => s.includes('当前错缝搭接率仅为') && s.includes('咬合效果较弱'))).toBe(true)
    expect(stats.some((s) => s.includes('错缝搭接率 0.0%'))).toBe(false)
  })

  it('细长条包装长宽比 > 5:1 在交替错缝时正确计算搭接率', () => {
    const aBoxes = [
      {
        placementId: '1',
        sequence: 1,
        xMm: 500,
        yMm: 75,
        rotation: 'Deg0',
        labelFace: 'Front',
        left: 0,
        right: 1000,
        bottom: 0,
        top: 150,
        length: 1000,
        width: 150,
      },
    ]
    // 沿 Y 轴平移 30mm（20% 错位咬合）
    const bBoxes = [
      {
        placementId: '2',
        sequence: 1,
        xMm: 500,
        yMm: 105,
        rotation: 'Deg0',
        labelFace: 'Front',
        left: 0,
        right: 1000,
        bottom: 30,
        top: 180,
        length: 1000,
        width: 150,
      },
    ]
    const ratio = calculateInterlockingRatio(aBoxes, bBoxes)
    expect(ratio).toBe(0.2) // 30mm / 150mm = 20%
  })

  it('模板列表收敛为 12 套标准基线配方，并具备工艺特征命名与高支撑平齐规整', () => {
    expect(RECIPE_TEMPLATES.length).toBe(12)
    RECIPE_TEMPLATES.forEach((t) => {
      expect(t.category).toBe('baseline')
    })
    const expectedPrefixes = [
      '大件风车互锁',
      '标准九箱正交',
      '双列风车互锁',
      '七箱正交错缝',
      '高密七箱互锁',
      '超大五箱风车',
      '中载五箱风车',
      '长箱正交混排',
      '双列六箱错位',
      '九箱矩阵咬合',
      '重型五箱风车',
      '高容五箱风车',
    ]
    RECIPE_TEMPLATES.forEach((tpl, i) => {
      expect(tpl.name).toContain(expectedPrefixes[i])
    })

    // 重点验证 RCP-BASE-H 平齐规整交替层
    const rcpH = required(RECIPE_TEMPLATES.find((t) => t.code === 'RCP-BASE-H'))
    const payload = rcpH.buildPayload([])
    const analysis = analyzeRecipeLayout(
      payload,
      rcpH.cartonDimensions,
      DEFAULT_PROCESS_BENCHMARK,
      0.8, // 支撑率阈值 80%
      5, // 最大偏心 5mm
    )
    expect(analysis.warnings.length).toBe(0) // 0 警告
  })

  it('单箱交替层在排布分析中正确输出直立柱通缝诊断事实', () => {
    const singleBoxPayload = {
      ...required(RECIPE_TEMPLATES[0]).buildPayload([]),
      layerRule: {
        kind: 'Alternating' as const,
        primaryPatternKey: 'A',
        alternatePatternKey: 'B',
        layerCount: 2,
      },
      patterns: [
        {
          key: 'A',
          placements: [
            {
              placementId: 'P1',
              sequence: 1,
              xMm: 600,
              yMm: 500,
              rotation: 'Deg0' as const,
              labelFace: 'Front',
            },
          ],
        },
        {
          key: 'B',
          placements: [
            {
              placementId: 'P2',
              sequence: 1,
              xMm: 650,
              yMm: 500,
              rotation: 'Deg0' as const,
              labelFace: 'Front',
            },
          ],
        },
      ],
    }

    const analysis = analyzeRecipeLayout(
      singleBoxPayload,
      { length: 1100, width: 900, height: 500 },
      DEFAULT_PROCESS_BENCHMARK,
    )

    expect(
      analysis.statistics.some((s) =>
        s.includes('单箱排布物理上无法形成跨缝咬合，为直立柱通缝（错缝搭接率 0.0%）'),
      ),
    ).toBe(true)
  })
})
