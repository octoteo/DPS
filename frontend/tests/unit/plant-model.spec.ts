import { describe, expect, it } from 'vitest'
import {
  calculatePalletSpatialLayout,
  formatPalletDetailPayload,
  PLANT_CAD_CONFIG,
  type DynamicPalletItem,
} from '@/modules/plant-layout/plant-model'

describe('plant-model (产线数字化模型与几何变换纯函数)', () => {
  it('1. 解决问题 6: 不同扩展区域的托盘基于全局索引独立排布，绝对不重叠', () => {
    // 模拟来自不同扩展区域的托盘（如 C01, D01）
    // 过去如果仅按每个区域各自从 0 开始且使用相同公式，会导致 C01 与 D01 坐标完全重合 (1570, 120)
    const palletC01 = calculatePalletSpatialLayout('C01', 'C区', 0, 0)
    const palletD01 = calculatePalletSpatialLayout('D01', 'D区', 0, 1)
    const palletD02 = calculatePalletSpatialLayout('D02', 'D区', 1, 2)

    // 2D 坐标验证：C01 在第一列，D01 在第二列
    expect(palletC01.geom2d.x).toBe(1570)
    expect(palletC01.geom2d.y).toBe(120)

    expect(palletD01.geom2d.x).toBe(1570 + 95) // 1665
    expect(palletD01.geom2d.y).toBe(120)

    expect(palletD02.geom2d.x).toBe(1570 + 2 * 95) // 1760
    expect(palletD02.geom2d.y).toBe(120)

    // 3D 坐标验证：Z 轴依次平移，绝不穿模重合
    expect(palletC01.world3d.z).toBe(-16)
    expect(palletD01.world3d.z).toBe(-16 + 4.2)
    expect(palletD02.world3d.z).toBe(-16 + 2 * 4.2)

    // 坐标完全互异
    expect(palletC01.geom2d.x).not.toBe(palletD01.geom2d.x)
    expect(palletC01.world3d.z).not.toBe(palletD01.world3d.z)
  })

  it('2. 解决问题 1: 标准工位与非标准工位编码区分，A区(1~5列上下两排)与B区(6~10列上下两排)精准定位', () => {
    // 标准 A01: 属于 A 区标准第 1 列上排 (x = 754, y = 151)
    const a01 = calculatePalletSpatialLayout('A01', 'A区', 0, 0)
    expect(a01.geom2d.x).toBe(PLANT_CAD_CONFIG.pallet.startX)
    expect(a01.geom2d.y).toBe(PLANT_CAD_CONFIG.pallet.topY)
    expect(a01.world3d.x).toBe(-6.4)

    // 标准 A06: 属于 A 区标准第 1 列下排 (x = 754, y = 288)
    const a06 = calculatePalletSpatialLayout('A06', 'A区', 5, 0)
    expect(a06.geom2d.x).toBe(PLANT_CAD_CONFIG.pallet.startX)
    expect(a06.geom2d.y).toBe(PLANT_CAD_CONFIG.pallet.bottomY)
    expect(a06.world3d.x).toBe(6.4)

    // 标准 B01: 属于 B 区标准第 6 列上排 (x = 754 + 5 * 74.5 = 1126.5, y = 151)
    const b01 = calculatePalletSpatialLayout('B01', 'B区', 0, 0)
    expect(b01.geom2d.x).toBe(PLANT_CAD_CONFIG.pallet.startX + 5 * PLANT_CAD_CONFIG.pallet.pitchX)
    expect(b01.geom2d.y).toBe(PLANT_CAD_CONFIG.pallet.topY)
    expect(b01.world3d.x).toBe(-6.4)

    // 标准 B06: 属于 B 区标准第 6 列下排 (x = 1126.5, y = 288)
    const b06 = calculatePalletSpatialLayout('B06', 'B区', 5, 0)
    expect(b06.geom2d.x).toBe(PLANT_CAD_CONFIG.pallet.startX + 5 * PLANT_CAD_CONFIG.pallet.pitchX)
    expect(b06.geom2d.y).toBe(PLANT_CAD_CONFIG.pallet.bottomY)
    expect(b06.world3d.x).toBe(6.4)

    // 非标准前缀如 A_01，不被判定为标准 A区前缀，而是作为扩展区域独立排布
    const aUnderScore = calculatePalletSpatialLayout('A_01', '', 0, 0)
    expect(aUnderScore.geom2d.x).toBe(1570)
    expect(aUnderScore.world3d.x).toBe(11.8)
  })

  it('3. 解决问题 3: formatPalletDetailPayload 输出统一详情载荷，字段完整且不暴露内部版本', () => {
    const mockItem: DynamicPalletItem = {
      id: 'A01',
      code: 'A01',
      name: '1号标准托盘',
      area: 'A区',
      status: 'Active',
      lengthMm: 1200,
      widthMm: 1000,
      heightMm: 150,
      maxLoadKg: 1500,
      notes: '测试备注',
      stationId: 'P01',
      state: 'Active',
      placedCount: 16,
      targetCount: 24,
      layer: 2,
      recipeCode: 'RCP-001',
      recipeName: '标准饮料箱配方',
      finishedMaterial: '成品一 · FG-001',
      geom2d: { x: 754, y: 151, w: 60, h: 72 },
      world3d: { x: -6.4, y: 0.05, z: -18 },
    }

    const payload = formatPalletDetailPayload(mockItem)

    // 检查面板要求的关键字段全部就绪
    expect(payload.id).toBe('A01')
    expect(payload.kind).toBe('station')
    expect(payload.label).toBe('托盘 A01 (1号标准托盘)')
    expect(payload.label).not.toContain('托盘工位')
    expect(payload.stateTone).toBe('warning') // 码垛中为 warning
    expect(payload.stateText).toBe('码垛中')

    const data = payload.data as Record<string, unknown>
    expect(data.code).toBe('A01')
    expect(data.dimensions).toBe('1200 × 1000 × 150 mm')
    expect(data.maxLoad).toBe('1500 kg')
    expect(data.zone).toContain('A区 (第1~5列 · 1号机械手负责二层)')
    expect(data.placedCount).toBe(16)
    expect(data.targetCount).toBe(24)
    expect(data.layer).toBe(2)
    expect(data.recipeCode).toBe('RCP-001')
    expect(data.recipeName).toBe('标准饮料箱配方')
    expect(data.finishedMaterial).toBe('成品一 · FG-001')

    // 严格检查规则第 9 条：payload 中不得含有内部技术版本号
    expect(JSON.stringify(payload)).not.toContain('stateVersion')
    expect(JSON.stringify(payload)).not.toContain('RecipeVersion')
  })

  it('4. 未分配工位的托盘正确呈现“未分配工位”与未配置规格状态', () => {
    const unassignedItem: DynamicPalletItem = {
      id: 'A11',
      code: 'A11',
      name: '新增机动托盘',
      area: 'A区',
      status: 'Active',
      lengthMm: null,
      widthMm: null,
      heightMm: null,
      maxLoadKg: null,
      notes: null,
      stationId: null, // 未分配工位
      state: 'Unconfigured',
      placedCount: 0,
      targetCount: 0,
      layer: 0,
      recipeCode: null,
      recipeName: null,
      finishedMaterial: null,
      geom2d: { x: 1570, y: 120, w: 60, h: 72 },
      world3d: { x: 11.8, y: 0.05, z: -16 },
    }

    const payload = formatPalletDetailPayload(unassignedItem)
    expect(payload.label).toBe('托盘 A11 (新增机动托盘)')
    expect(payload.stateText).toBe('未分配工位')
    const data = payload.data as Record<string, unknown>
    expect(data.dimensions).toBe('未配置规格')
    expect(data.maxLoad).toBe('未配置载重')
    expect(data.placedCount).toBe(0)
  })
})
