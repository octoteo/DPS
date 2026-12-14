import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import type { PalletStation, PalletCycle } from '@/contracts/production'
import type { Pallet } from '@/contracts/domain'
import PlantLayoutView from '@/modules/plant-layout/PlantLayoutView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

const mockPush = vi.fn()
vi.mock('vue-router', () => ({
  useRouter: () => ({
    push: mockPush,
  }),
}))

function createMockPallets(count = 20): Pallet[] {
  const result: Pallet[] = []
  for (let i = 1; i <= count; i++) {
    const isA = i <= 10
    const code = isA ? `A${String(i).padStart(2, '0')}` : `B${String(i - 10).padStart(2, '0')}`
    result.push({
      id: `pal-${String(i)}`,
      version: 1,
      code,
      name: `${code}号标准托盘`,
      area: isA ? 'A区' : 'B区',
      status: 'Active',
      dimensionsMm: { length: 1200, width: 1000, height: 150 },
      lengthMm: 1200,
      widthMm: 1000,
      heightMm: 150,
      maxStackHeightMm: 2000,
      maxLoadKg: 1500,
      notes: null,
      createdAt: '2026-10-05T00:00:00Z',
      updatedAt: '2026-10-05T08:00:00Z',
    })
  }
  return result
}

function createMockStations(): PalletStation[] {
  const result: PalletStation[] = []
  for (let i = 1; i <= 20; i++) {
    const id = `P${String(i).padStart(2, '0')}`
    result.push({
      palletStationId: id,
      routeDomain: 'Upper',
      zoneName: 'A区',
      displayOrder: 1,
      plcIndex: 1,
      isEnabled: true,
      isPalletPresent: false,
      dispatchMode: 'Auto',
      lockedMaterialCode: null,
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
  let mockPalletsQuery: ReturnType<typeof vi.fn>

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = makeBootstrap()
    runtime.snapshot = makeSnapshot()

    mockPalletStationsQuery = vi.fn().mockResolvedValue(createMockStations())
    mockPalletsQuery = vi.fn().mockResolvedValue({
      items: createMockPallets(20),
      page: 1,
      pageSize: 100,
      total: 20,
    })
  })

  function createWrapper(serviceOverrides: Partial<AppServices['query']> = {}) {
    return mount(PlantLayoutView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: {
            query: {
              palletStations: mockPalletStationsQuery,
              pallets: mockPalletsQuery,
              ...serviceOverrides,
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

    // 验证 A 区红框与 B 区外框均被成功渲染
    expect(wrapper.find('.zone-frame-a').exists()).toBe(true)
    expect(wrapper.find('.zone-frame-b').exists()).toBe(true)
    const zoneFrameA = wrapper.find('.zone-frame-a')
    expect(zoneFrameA.attributes('x')).toBe('742')
    expect(zoneFrameA.attributes('width')).toBe('376')

    // 验证 20 个托盘工位节点被完整渲染
    const palletNodes = wrapper.findAll('.pallet-station-node')
    expect(palletNodes.length).toBe(20)

    // 验证 A01 (第1列上排) 与 A06 (第1列下排) 严格位于红框内符合 CAD 锚点规范
    const a01Rect = palletNodes[0]?.find('.station-rect')
    expect(a01Rect?.attributes('x')).toBe('754')
    expect(a01Rect?.attributes('y')).toBe('151')
    expect(a01Rect?.attributes('width')).toBe('60')
    expect(a01Rect?.attributes('height')).toBe('72')

    const a06Rect = palletNodes[5]?.find('.station-rect')
    expect(a06Rect?.attributes('x')).toBe('754')
    expect(a06Rect?.attributes('y')).toBe('288')

    // 验证 A02 间距 (754 + 74.5 = 828.5)
    const a02Rect = palletNodes[1]?.find('.station-rect')
    expect(a02Rect?.attributes('x')).toBe('828.5')

    // 验证 B01 (第6列上排) 坐标位于右侧 (754 + 5 * 74.5 = 1126.5)
    const b01Rect = palletNodes[10]?.find('.station-rect')
    expect(b01Rect?.attributes('x')).toBe('1126.5')
    expect(b01Rect?.attributes('y')).toBe('151')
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
    expect(detailPanel.text()).toContain('托盘 A01')
    expect(detailPanel.text()).not.toContain('托盘工位 P01')
    expect(detailPanel.text()).not.toContain('物理工位')
    expect(detailPanel.text()).toContain('12 箱')
    expect(detailPanel.text()).toContain('第 2 层')
    expect(detailPanel.text()).toContain('标准饮料箱配方')

    // 验证空格键交互触发 (无障碍键盘支持)
    const p02Node = wrapper.findAll('.pallet-station-node')[1]
    await p02Node?.trigger('keydown', { key: ' ' })
    expect(detailPanel.text()).toContain('托盘 A02')
    expect(detailPanel.text()).not.toContain('托盘工位 P02')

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

  it('6. 解决问题 1: 新增托盘 A11 / A_01 严禁推算串用 P11 运行态，未分配时明确呈现为未分配工位', async () => {
    // 构造包含 A11 的主数据：A11 属于新增托盘，未绑定任何物理工位
    const customPallets = createMockPallets(10) // A01..A10
    customPallets.push({
      id: 'pal-a11',
      version: 1,
      code: 'A11',
      name: '机动测试托盘A11',
      area: 'A区',
      status: 'Active',
      dimensionsMm: { length: 1200, width: 1000, height: 150 },
      lengthMm: 1200,
      widthMm: 1000,
      heightMm: 150,
      maxStackHeightMm: 2000,
      maxLoadKg: 1500,
      notes: null,
      createdAt: '2026-10-05T00:00:00Z',
      updatedAt: '2026-10-05T08:00:00Z',
    })

    mockPalletsQuery.mockResolvedValueOnce({
      items: customPallets,
      page: 1,
      pageSize: 100,
      total: 11,
    })

    const wrapper = createWrapper()
    await flushPromises()

    // 查找 A11 节点
    const palletNodes = wrapper.findAll('.pallet-station-node')
    expect(palletNodes.length).toBe(11)

    const a11Node = palletNodes[10]
    expect(a11Node?.text()).toContain('A11')

    // 点击 A11 查看右侧详情面板
    await a11Node?.trigger('click')
    const detailPanel = wrapper.find('.layout-detail')

    // 严禁串用 P11 的配方或码垛计数
    expect(detailPanel.text()).toContain('未分配工位')
    expect(detailPanel.text()).toContain('0 箱')
    expect(detailPanel.text()).not.toContain('托盘工位 P11')
    expect(detailPanel.text()).not.toContain('标准饮料箱配方')
  })

  it('7. 解决问题 2: 工位查询失败时保留现有快照并呈现明确告警，绝不伪造空闲数据', async () => {
    const errorQuery = vi.fn().mockRejectedValue(new Error('网络超时或数据库断开'))
    const wrapper = createWrapper({ palletStations: errorQuery })
    await flushPromises()

    // 验证错误提示真实渲染
    const alertBox = wrapper.find('.legend-error')
    expect(alertBox.exists()).toBe(true)
    expect(alertBox.text()).toContain('工位实时状态查询失败，界面保留当前运行快照')

    // 绝不虚构 20 个空闲就绪数据，保留合法空或既有投影
    expect(wrapper.text()).not.toContain('自动填充 20 个模拟托盘')
  })

  it('8. 解决问题 7: 托盘主数据超过 100 条时自动循环分页获取，避免静默遗漏', async () => {
    // 模拟总数 105 条，需要两次分页获取
    const firstPageItems = createMockPallets(100)
    const secondPageItems: Pallet[] = [
      {
        id: 'pal-101',
        version: 1,
        code: 'C01',
        name: '扩展托盘C01',
        area: 'C区',
        status: 'Active',
        dimensionsMm: null,
        lengthMm: null,
        widthMm: null,
        heightMm: null,
        maxStackHeightMm: null,
        maxLoadKg: null,
        notes: null,
        createdAt: '2026-10-05T00:00:00Z',
        updatedAt: '2026-10-05T08:00:00Z',
      },
    ]

    mockPalletsQuery
      .mockResolvedValueOnce({
        items: firstPageItems,
        page: 1,
        pageSize: 100,
        total: 101,
      })
      .mockResolvedValueOnce({
        items: secondPageItems,
        page: 2,
        pageSize: 100,
        total: 101,
      })

    const wrapper = createWrapper()
    await flushPromises()

    // 验证发起了 2 次分页调用
    expect(mockPalletsQuery).toHaveBeenCalledTimes(2)
    expect(mockPalletsQuery).toHaveBeenNthCalledWith(1, { page: 1, pageSize: 100 })
    expect(mockPalletsQuery).toHaveBeenNthCalledWith(2, { page: 2, pageSize: 100 })

    // 验证第 101 个托盘 C01 成功加载并渲染
    const c01Node = wrapper.findAll('.pallet-station-node').find((node) => node.text().includes('C01'))
    expect(c01Node).toBeDefined()
  })

  it('9. 解决问题 3: 托盘详情面板完整包含规格、最大载重与区域字段，且统一直接使用托盘编码', async () => {
    const wrapper = createWrapper()
    await flushPromises()

    // 点击 A01 托盘
    const a01Node = wrapper.findAll('.pallet-station-node')[0]
    await a01Node?.trigger('click')

    const detailPanel = wrapper.find('.layout-detail')
    // 验证面板要求的所有字段全部就绪，且不暴露内部物理工位
    expect(detailPanel.text()).toContain('1200 × 1000 × 150 mm') // dimensions
    expect(detailPanel.text()).toContain('1500 kg') // maxLoad
    expect(detailPanel.text()).toContain('A01') // code
    expect(detailPanel.text()).toContain('A区') // zone
    expect(detailPanel.text()).not.toContain('物理工位')
    expect(detailPanel.text()).not.toContain('托盘工位 P')
  })

  it('10. 验证双抓取点重构：第1列抓取点1对应二层与1号机，第6列抓取点2对应一层与2号机', async () => {
    const wrapper = createWrapper()
    await flushPromises()

    // 验证 2D SVG 中存在两个独立的抓取点
    const pick1 = wrapper.find('.pick-box.pick-upper')
    const pick2 = wrapper.find('.pick-box.pick-lower')
    expect(pick1.exists()).toBe(true)
    expect(pick2.exists()).toBe(true)

    // 验证抓取点 1 在第 1 列 (x=758)，抓取点 2 在第 6 列 (x=1130)
    expect(pick1.attributes('x')).toBe('758')
    expect(pick2.attributes('x')).toBe('1130')

    // 点击抓取点 1，验证右侧面板呈现二层、1号机械手与 A 区全部托盘
    await pick1.trigger('click')
    const detailPanel = wrapper.find('.layout-detail')
    expect(detailPanel.text()).toContain('抓取点 1')
    expect(detailPanel.text()).toContain('二层')
    expect(detailPanel.text()).toContain('码垛机械手 1 号')
    expect(detailPanel.text()).toContain('A 区全部托盘 (A01~A10)')

    // 点击抓取点 2，验证右侧面板呈现在一层、2号机械手与 B 区全部托盘
    await pick2.trigger('click')
    expect(detailPanel.text()).toContain('抓取点 2')
    expect(detailPanel.text()).toContain('一层')
    expect(detailPanel.text()).toContain('码垛机械手 2 号')
    expect(detailPanel.text()).toContain('B 区全部托盘 (B01~B10)')
  })

  it('11. 验证双码垛机械手职责：1号机负责二层与A区，2号机负责一层与B区', async () => {
    const wrapper = createWrapper()
    await flushPromises()

    // 点击 1号机械手
    const robotA = wrapper.findAll('.clickable-element').find((el) => el.text().includes('1号机械手'))
    expect(robotA).toBeDefined()
    await robotA?.trigger('click')

    const detailPanel = wrapper.find('.layout-detail')
    expect(detailPanel.text()).toContain('码垛机械手 1 号')
    expect(detailPanel.text()).toContain('负责二层')
    expect(detailPanel.text()).toContain('服务 A 区全部托盘')
    expect(detailPanel.text()).toContain('抓取点 1')

    // 点击 2号机械手
    const robotB = wrapper.findAll('.clickable-element').find((el) => el.text().includes('2号机械手'))
    expect(robotB).toBeDefined()
    await robotB?.trigger('click')

    expect(detailPanel.text()).toContain('码垛机械手 2 号')
    expect(detailPanel.text()).toContain('负责一层')
    expect(detailPanel.text()).toContain('服务 B 区全部托盘')
    expect(detailPanel.text()).toContain('抓取点 2')
  })
})
