import { describe, expect, it } from 'vitest'
import {
  calculateBoxFootprint,
  getBoxLabelWorldDirection,
  getExposedPerimeterDirections,
  optimizeLabelsOutward,
  validateLayerGeometry,
} from '@/modules/recipes/geometry-rules'
import type { BoxPlacement, LayerPattern } from '@/contracts/domain'

describe('geometry-rules (码垛物理几何与标签朝向规则)', () => {
  const boxDims = { length: 500, width: 300, height: 250 }
  const palletDims = { length: 1400, width: 1200 }

  it('correctly maps box label world direction with clockwise rotation', () => {
    // Front: 未旋转朝下 (Down, 屏幕下方 / 托盘前沿)
    expect(getBoxLabelWorldDirection('Deg0', 'Front')).toBe('Down')
    expect(getBoxLabelWorldDirection('Deg90', 'Front')).toBe('Left')
    expect(getBoxLabelWorldDirection('Deg180', 'Front')).toBe('Up')
    expect(getBoxLabelWorldDirection('Deg270', 'Front')).toBe('Right')

    // Back: 未旋转朝上 (Up, 屏幕上方 / 托盘后沿)
    expect(getBoxLabelWorldDirection('Deg0', 'Back')).toBe('Up')
    expect(getBoxLabelWorldDirection('Deg90', 'Back')).toBe('Right')
    expect(getBoxLabelWorldDirection('Deg180', 'Back')).toBe('Down')
    expect(getBoxLabelWorldDirection('Deg270', 'Back')).toBe('Left')

    // Left: 未旋转朝左 (Left)
    expect(getBoxLabelWorldDirection('Deg0', 'Left')).toBe('Left')
    expect(getBoxLabelWorldDirection('Deg90', 'Left')).toBe('Up')
    expect(getBoxLabelWorldDirection('Deg180', 'Left')).toBe('Right')
    expect(getBoxLabelWorldDirection('Deg270', 'Left')).toBe('Down')

    // Right: 未旋转朝右 (Right)
    expect(getBoxLabelWorldDirection('Deg0', 'Right')).toBe('Right')
    expect(getBoxLabelWorldDirection('Deg90', 'Right')).toBe('Down')
    expect(getBoxLabelWorldDirection('Deg180', 'Right')).toBe('Left')
    expect(getBoxLabelWorldDirection('Deg270', 'Right')).toBe('Up')
  })

  it('accurately detects perimeter exposure and eliminates internal joint faces', () => {
    // 上下两排箱子紧贴布局
    const placements: BoxPlacement[] = [
      // 下排（Y=300，范围 150～450）
      { placementId: 'top-1', sequence: 1, xMm: 450, yMm: 300, rotation: 'Deg0', labelFace: 'Back' },
      { placementId: 'top-2', sequence: 2, xMm: 950, yMm: 300, rotation: 'Deg0', labelFace: 'Back' },
      // 上排（Y=600，范围 450～750，与下排在 Y=450 贴合）
      { placementId: 'bot-1', sequence: 3, xMm: 450, yMm: 600, rotation: 'Deg0', labelFace: 'Front' },
      { placementId: 'bot-2', sequence: 4, xMm: 950, yMm: 600, rotation: 'Deg0', labelFace: 'Front' },
    ]

    const footprints = placements.map((p) => calculateBoxFootprint(p, boxDims))

    const topFp = footprints.find((f) => f.placementId === 'top-1')
    if (!topFp) throw new Error('下排测试箱位缺失')
    const topExposed = getExposedPerimeterDirections(topFp, footprints)
    // 较小 Y 的下排向 -Y 和左侧暴露，+Y 被相邻箱遮挡
    expect(topExposed).toContain('Down')
    expect(topExposed).toContain('Left')
    expect(topExposed).not.toContain('Up')

    const botFp = footprints.find((f) => f.placementId === 'bot-1')
    if (!botFp) throw new Error('上排测试箱位缺失')
    const botExposed = getExposedPerimeterDirections(botFp, footprints)
    // 较大 Y 的上排向 +Y 和左侧暴露，-Y 被相邻箱遮挡
    expect(botExposed).toContain('Up')
    expect(botExposed).toContain('Left')
    expect(botExposed).not.toContain('Down')
  })

  it('optimizes all perimeter placements to face outward with 0 inward defects', () => {
    // 初始错误配置：故意将上排标签朝向 Down (夹缝)，下排朝向 Up (夹缝)
    const rawPlacements: BoxPlacement[] = [
      { placementId: 'p1', sequence: 1, xMm: 450, yMm: 300, rotation: 'Deg0', labelFace: 'Back' }, // 朝下 (夹缝缺陷)
      { placementId: 'p2', sequence: 2, xMm: 950, yMm: 300, rotation: 'Deg0', labelFace: 'Back' }, // 朝下 (夹缝缺陷)
      { placementId: 'p3', sequence: 3, xMm: 450, yMm: 600, rotation: 'Deg0', labelFace: 'Front' }, // 朝上 (夹缝缺陷)
      { placementId: 'p4', sequence: 4, xMm: 950, yMm: 600, rotation: 'Deg0', labelFace: 'Front' }, // 朝上 (夹缝缺陷)
    ]

    const patternBefore: LayerPattern = { key: 'PRIMARY', placements: rawPlacements }
    const resBefore = validateLayerGeometry(patternBefore, boxDims)
    expect(resBefore.inwardLabelIds.size).toBe(4) // 初始 4 箱全部未朝外

    // 执行一键优化
    const optimized = optimizeLabelsOutward(rawPlacements, boxDims, palletDims)
    const patternAfter: LayerPattern = { key: 'PRIMARY', placements: optimized }
    const resAfter = validateLayerGeometry(patternAfter, boxDims)

    expect(resAfter.inwardLabelIds.size).toBe(0) // 优化后 0 缺陷
  })

  it('preserves aspect ratio for rectangular boxes and prevents 90-deg rotation overlap', () => {
    // 3x3 紧密矩阵 (纸箱 450x320，贴标面在短边 Right)
    const rectBoxDims = { length: 450, width: 320, height: 260 }
    const rawPlacements: BoxPlacement[] = []
    let seq = 1
    for (let r = 0; r < 3; r++) {
      for (let c = 0; c < 3; c++) {
        rawPlacements.push({
          placementId: `b-${String(seq)}`,
          sequence: seq++,
          xMm: 250 + c * 450,
          yMm: 280 + r * 320,
          rotation: 'Deg0',
          labelFace: 'Right',
        })
      }
    }

    const optimized = optimizeLabelsOutward(rawPlacements, rectBoxDims, palletDims)

    // 中间一列的箱子 (b-2, b-5, b-8) 左右均被邻居包围，唯二暴露方向为 Up/Down
    // 由于短边横放时无法朝向 Up/Down，算法严禁将其 90° 旋转导致变竖自撞，必须保持 Deg0
    const b2 = optimized.find((p) => p.placementId === 'b-2')
    const b8 = optimized.find((p) => p.placementId === 'b-8')
    expect(b2?.rotation).toBe('Deg0')
    expect(b8?.rotation).toBe('Deg0')

    // 验证几何防碰撞：优化后全层 0 重叠干涉，0 越界
    const pattern: LayerPattern = { key: 'PRIMARY', placements: optimized }
    const res = validateLayerGeometry(pattern, rectBoxDims, 1, 10, { pallet: palletDims })
    expect(res.overlappingIds.size).toBe(0)
    expect(res.outOfBoundsIds.size).toBe(0)
  })
})
