import { describe, expect, it } from 'vitest'
import { PalletSchema } from '@/contracts/schemas'

/**
 * 托盘主数据契约回归测试。
 *
 * 背景（Why）：`PalletSchema` 使用 `.strict()`，后端 `PalletResponse` 每新增一个字段，
 * 若前端 Schema 未同步，整个托盘列表/详情都会解析失败——表现为「托盘管理打不开、
 * 生产页托盘筛选为空」，而不是某个字段显示异常。这类断裂必须在单元测试层拦住，
 * 不能依赖人工点界面才发现。
 *
 * 本测试用后端真实返回结构（含 maxStackHeightMm）直接喂给 Schema，
 * 断言解析成功且字段值被正确保留。
 */
describe('PalletSchema 与后端 PalletResponse 的字段对齐', () => {
  /** 后端 GET /api/v1/pallets 返回的完整字段集合（与 PalletResponse record 一一对应）。 */
  const backendResponse = {
    id: '01920000-0000-7000-8000-000000000101',
    version: 3,
    code: 'A01',
    name: 'A区1号托盘',
    area: 'A',
    status: 'Active',
    dimensionsMm: { length: 1400, width: 1200, height: 150 },
    lengthMm: 1400,
    widthMm: 1200,
    heightMm: 150,
    maxStackHeightMm: 2000,
    maxLoadKg: 3000,
    notes: null,
    createdAt: '2026-12-13T00:00:00Z',
    updatedAt: '2026-12-13T00:00:00Z',
  }

  it('接受包含 maxStackHeightMm 的完整后端响应', () => {
    const parsed = PalletSchema.safeParse(backendResponse)
    expect(parsed.success, parsed.success ? '' : JSON.stringify(parsed.error.issues)).toBe(true)
  })

  it('保留 maxStackHeightMm 的真实值', () => {
    const parsed = PalletSchema.parse(backendResponse)
    expect(parsed.maxStackHeightMm).toBe(2000)
    // 与 heightMm（托盘本体厚度）语义不同，不得混淆
    expect(parsed.heightMm).toBe(150)
  })

  it('允许 maxStackHeightMm 为 null（停用托盘可暂缺）', () => {
    const parsed = PalletSchema.safeParse({
      ...backendResponse,
      status: 'Inactive',
      maxStackHeightMm: null,
    })
    expect(parsed.success, parsed.success ? '' : JSON.stringify(parsed.error.issues)).toBe(true)
  })

  it('拒绝缺失 maxStackHeightMm 的响应（防止后端新增字段后前端静默漏更新）', () => {
    // 用 delete 而非解构取余：解构出的 _omitted 变量不参与断言，会触发 no-unused-vars。
    const withoutField: Record<string, unknown> = { ...backendResponse }
    delete withoutField.maxStackHeightMm
    expect(PalletSchema.safeParse(withoutField).success).toBe(false)
  })
})
