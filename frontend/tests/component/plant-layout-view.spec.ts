import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import type { PalletStation, PalletCycle } from '@/contracts/production'
import PlantLayoutView from '@/modules/plant-layout/PlantLayoutView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

const mockPush = vi.fn()
vi.mock('vue-router', () => ({
  useRouter: () => ({
    push: mockPush,
  }),
}))

function createMockStations(): PalletStation[] {
  const result: PalletStation[] = []
  for (let i = 1; i <= 20; i++) {
    const id = `P${String(i).padStart(2, '0')}`
    result.push({
      palletStationId: id,
      state: i === 1 ? 'Active' : i === 2 ? 'Full' : i === 3 ? 'Blocked' : 'Empty',
      stateVersion: 100 + i,
      currentCycle:
        i === 1
          ? ({
              palletCycleId: `cycle-${id}`,
              status: 'Active',
              totalPlacedCount: 12,
              currentLayer: 2,
              startedAt: '2026-10-05T08:00:00Z',
              recipe: {
                recipeVersionId: 'rv-001',
                recipeId: 'rcp-001',
                recipeRevision: 3,
                recipeVersion: 3,
                recipeCode: 'RCP-PROD-A',
                recipeName: '标准饮料箱配方',
                finishedMaterialId: 'm-01',
                finishedMaterialVersion: 1,
                finishedMaterialCode: 'MAT-01',
                packagingMaterialId: 'p-01',
                packagingMaterialVersion: 1,
                packagingMaterialCode: 'PKG-01',
                layerCount: 4,
                totalBoxes: 24,
                nominalPackedUnitWeightKg: 15,
                contentHash: 'hash-abc',
                ruleSetVersion: 'v1',
                positions: [],
              },
            } as unknown as PalletCycle)
          : null,
      blockedReason: i === 3 ? '安全光栅触发' : null,
      createdAt: '2026-10-05T00:00:00Z',
      updatedAt: '2026-10-05T08:30:00Z',
    })
  }
  return result
}

describe('PlantLayoutView (产线 2D/3D 在线监控重构规范)', () => {
  let pinia: ReturnType<typeof createPinia>
  let mockPalletStationsQuery: ReturnType<typeof vi.fn>

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = makeBootstrap()
    runtime.snapshot = makeSnapshot()

    mockPalletStationsQuery = vi.fn().mockResolvedValue(createMockStations())
  })

  function createWrapper() {
    return mount(PlantLayoutView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: {
            query: {
              palletStations: mockPalletStationsQuery,
            },
          } as unknown as AppServices,
        },
      },
    })
  }

  it('1. 默认渲染 2D 生产布局，viewBox 严格为 0 0 1973 532，托盘坐标精准对齐 CAD 锚点', async () => {
    const wrapper = createWrapper()
    await flushPromises()

    const svg = wrapper.find('svg.plant-svg')
    expect(svg.exists()).toBe(true)
    expect(svg.attributes('viewBox')).toBe('0 0 1973 532')

    // 验证 20 个托盘工位节点被完整渲染
    const palletNodes = wrapper.findAll('.pallet-station-node')
    expect(palletNodes.length).toBe(20)

    // 验证 P01 与 P11 坐标符合 CAD 锚点规范
    const p01Rect = palletNodes[0]?.find('.station-rect')
    expect(p01Rect?.attributes('x')).toBe('754')
    expect(p01Rect?.attributes('y')).toBe('151')
    expect(p01Rect?.attributes('width')).toBe('60')
    expect(p01Rect?.attributes('height')).toBe('72')

    const p11Rect = palletNodes[10]?.find('.station-rect')
    expect(p11Rect?.attributes('x')).toBe('754')
    expect(p11Rect?.attributes('y')).toBe('288')

    // 验证 P02 间距 (754 + 74.5 = 828.5)
    const p02Rect = palletNodes[1]?.find('.station-rect')
    expect(p02Rect?.attributes('x')).toBe('828.5')
  })

  it('2. 支持 2D 视口平滑聚焦切换 (全线 / S1 / S2 / 码垛核心)', async () => {
    const wrapper = createWrapper()
    await flushPromises()

    const focusButtons = wrapper.findAll('.segmented button')
    const s1Btn = focusButtons.find((btn) => btn.text().includes('S1检测/NG'))
    const s2Btn = focusButtons.find((btn) => btn.text().includes('S2分流'))
    const coreBtn = focusButtons.find((btn) => btn.text().includes('码垛核心'))
    const allBtn = focusButtons.find((btn) => btn.text() === '全线')

    expect(s1Btn).toBeDefined()
    expect(s2Btn).toBeDefined()
    expect(coreBtn).toBeDefined()

    // 切换至 S1
    await s1Btn?.trigger('click')
    expect(wrapper.find('svg.plant-svg').attributes('viewBox')).toBe('78 28 650 430')

    // 切换至 S2
    await s2Btn?.trigger('click')
    expect(wrapper.find('svg.plant-svg').attributes('viewBox')).toBe('540 170 310 230')

    // 切换至 码垛核心
    await coreBtn?.trigger('click')
    expect(wrapper.find('svg.plant-svg').attributes('viewBox')).toBe('690 72 1283 330')

    // 切换回 全线
    await allBtn?.trigger('click')
    expect(wrapper.find('svg.plant-svg').attributes('viewBox')).toBe('0 0 1973 532')
  })

  it('3. 图纸对照模式支持一键切换并呈现同源参考底图', async () => {
    const wrapper = createWrapper()
    await flushPromises()

    expect(wrapper.find('.cad-reference-image').exists()).toBe(false)

    // 点击开启图纸对照
    const overlayBtn = wrapper.findAll('button').find((btn) => btn.text().includes('图纸对照'))
    expect(overlayBtn).toBeDefined()
    await overlayBtn?.trigger('click')

    const cadImg = wrapper.find('.cad-reference-image')
    expect(cadImg.exists()).toBe(true)
    expect(cadImg.attributes('src')).toBe('/assets/plant-layout-reference.png')
    expect(overlayBtn?.text()).toContain('已开启图纸对照')

    // 再次点击关闭
    await overlayBtn?.trigger('click')
    expect(wrapper.find('.cad-reference-image').exists()).toBe(false)
  })

  it('4. 点击托盘工位与设备联动更新右侧详情面板，且绝不暴露内部版本号', async () => {
    const wrapper = createWrapper()
    await flushPromises()

    // 初始状态显示全景总览
    expect(wrapper.find('.layout-detail h2').text()).toContain('产线全景监控')

    // 点击 P01 工位
    const p01Node = wrapper.findAll('.pallet-station-node')[0]
    await p01Node?.trigger('click')

    const detailPanel = wrapper.find('.layout-detail')
    expect(detailPanel.text()).toContain('托盘工位 P01')
    expect(detailPanel.text()).toContain('12 箱')
    expect(detailPanel.text()).toContain('第 2 层')
    expect(detailPanel.text()).toContain('标准饮料箱配方')

    // 验证空格键交互触发 (无障碍键盘支持)
    const p02Node = wrapper.findAll('.pallet-station-node')[1]
    await p02Node?.trigger('keydown', { key: ' ' })
    expect(detailPanel.text()).toContain('托盘工位 P02')

    // 严格检查规则第 9 条：不得向操作员暴露 stateVersion (101) 等内部版本号
    expect(detailPanel.text()).not.toContain('101')
    expect(detailPanel.text()).not.toContain('RecipeVersion')
    expect(detailPanel.text()).not.toContain('rv-001')

    // 点击 S1 设备工位
    const s1Element = wrapper.findAll('.clickable-element').find((el) => el.text().includes('S1'))
    await s1Element?.trigger('click')

    expect(detailPanel.text()).toContain('S1')
    expect(detailPanel.text()).toContain('自动称重/扫码/NG质检门禁')
    expect(detailPanel.text()).toContain('21.42 kg')

    // 点击返回全线总览
    const backBtn = wrapper.find('.back-overview-btn')
    await backBtn.trigger('click')
    expect(wrapper.find('.layout-detail h2').text()).toContain('产线全景监控')
  })

  it('5. 2D/3D 模式切换正常，无 WebGL 硬件加速环境安全呈现优雅降级', async () => {
    const wrapper = createWrapper()
    await flushPromises()

    const modeButtons = wrapper.findAll('.segmented')[0]?.findAll('button')
    const btn3d = modeButtons?.find((btn) => btn.text().includes('3D 空间'))
    expect(btn3d).toBeDefined()

    await btn3d?.trigger('click')

    // 在无 WebGL 的测试环境中，应友好展示降级引导与返回按钮
    const fallback = wrapper.find('.webgl-fallback')
    expect(fallback.exists()).toBe(true)
    expect(fallback.text()).toContain('3D 硬件加速不可用')

    // 点击返回 2D
    const return2dBtn = fallback.find('button')
    await return2dBtn.trigger('click')

    expect(wrapper.find('svg.plant-svg').exists()).toBe(true)
  })
})
