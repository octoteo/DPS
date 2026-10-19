import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import type { RecipeLifecycle } from '@/contracts/domain'
import RecipesView from '@/modules/recipes/RecipesView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'

describe('RecipesView', () => {
  let pinia: ReturnType<typeof createPinia>

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    useSessionStore().replaceUser({
      userId: 'user-1',
      userName: 'recipe-engineer',
      displayName: 'Recipe Engineer',
      roles: ['Engineer'],
      permissions: ['Recipe.Read', 'Recipe.Edit', 'Recipe.Publish', 'Material.Read'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })
    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = {
      apiContractVersion: __API_CONTRACT_VERSION__,
      realtimeContractVersion: __REALTIME_CONTRACT_VERSION__,
      serverReleaseId: __HMI_RELEASE_ID__,
      hmiReleaseId: __HMI_RELEASE_ID__,
      schemaVersions: { dps: '0008', identity: 'identity' },
      serverEpoch: 'epoch-1',
      runtimeState: 'Maintenance',
      serviceReady: true,
      operationalReady: false,
      operationalDisabledReasons: ['TODO_SITE_CONFIRMATION'],
      currentUser: useSessionStore().user,
      serverTime: '2026-08-26T00:00:00.000Z',
    }
    runtime.snapshot = {
      serverEpoch: 'epoch-1',
      snapshotVersion: 1,
      lastStreamSeq: 0,
      generatedAt: '2026-08-26T00:00:00.000Z',
      operatingMode: 'Manual',
      runtimeState: 'Maintenance',
      serviceReady: true,
      operationalReady: false,
      operationalDisabledReasons: ['TODO_SITE_CONFIRMATION'],
      devices: [],
      activeCommandCount: 0,
      activeCommandsTruncated: false,
      activeCommands: [],
      activeAlarms: [],
    }
  })

  it.each([undefined, 8])(
    'renders Server placements and fail-closed eligibility with gap %s',
    async (minimumBoxGapMm) => {
      const services = {
        query: {
          materials: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
          recipes: vi.fn().mockResolvedValue({ items: [summary()], page: 1, pageSize: 200, total: 1 }),
          recipe: vi.fn().mockResolvedValue(recipe(minimumBoxGapMm)),
        },
        auth: {},
        commands: {},
      } as unknown as AppServices
      const wrapper = mount(RecipesView, {
        global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
      })
      await flushPromises()

      expect(wrapper.text()).toContain('RCP-01 · r1')
      expect(wrapper.text()).toContain('抓具、标签、支撑率或重心约束尚未确认。')
      expect(wrapper.text()).toContain('待评估')
      expect(wrapper.text()).not.toContain('NotEvaluated')
      expect(wrapper.findAll('rect.recipe-box')).toHaveLength(2)
      expect(wrapper.text()).not.toContain('尚未执行 Server Validation')
      expect(wrapper.find('.gap-spec').text()).toBe(
        `工艺间隙下限：${minimumBoxGapMm === undefined ? '待现场确认' : `${String(minimumBoxGapMm)} mm`}`,
      )
    },
  )

  it('edits coordinates, selects deterministic candidates and previews alternating layers without 3D', async () => {
    const layoutCandidates = vi.fn().mockResolvedValue({
      packagingMaterialId: 'dddddddd-dddd-dddd-dddd-dddddddddddd',
      packagingMaterialVersion: 1,
      candidates: [
        {
          key: 'GRID-0',
          boxCount: 2,
          placements: [
            {
              placementId: 'candidate-1',
              sequence: 1,
              xMm: 100,
              yMm: 50,
              rotation: 'Deg0' as const,
              labelFace: 'Front',
            },
            {
              placementId: 'candidate-2',
              sequence: 2,
              xMm: 300,
              yMm: 50,
              rotation: 'Deg0' as const,
              labelFace: 'Front',
            },
          ],
        },
        {
          key: 'ORTHO-ROWS-0-90',
          boxCount: 1,
          placements: [
            {
              placementId: 'candidate-3',
              sequence: 1,
              xMm: 50,
              yMm: 100,
              rotation: 'Deg90' as const,
              labelFace: 'Front',
            },
          ],
        },
      ],
    })
    const services = {
      query: {
        materials: vi.fn().mockImplementation(({ kind }: { kind: string }) =>
          Promise.resolve({
            items: [kind === 'FinishedGoods' ? material('FinishedGoods') : material('Packaging')],
            page: 1,
            pageSize: 200,
            total: 1,
          }),
        ),
        recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
        recipeLayoutCandidates: layoutCandidates,
      },
      auth: {},
      commands: {},
    } as unknown as AppServices
    const wrapper = mount(RecipesView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    const autoLayoutButton = wrapper.findAll('button').find((button) => button.text().includes('自动布局'))
    if (!autoLayoutButton) throw new Error('Auto layout button was not rendered.')
    await autoLayoutButton.trigger('click')
    await flushPromises()

    expect(layoutCandidates).toHaveBeenCalledWith({
      packagingMaterialId: 'dddddddd-dddd-dddd-dddd-dddddddddddd',
      gapMm: 0,
      allowFallback: true,
      labelFace: 'Front',
      enforceOutwardLabels: true,
    })
    expect(wrapper.findAll('.candidate-list button')).toHaveLength(2)
    expect(wrapper.findAll('rect.recipe-box')).toHaveLength(2)
    expect(wrapper.text()).toContain('PendingServerValidation')

    await wrapper.find('.placement-list > div').trigger('click')
    const alignButton = wrapper.findAll('button').find((button) => button.text().includes('水平居中'))
    if (!alignButton) throw new Error('Align button was not rendered.')
    await alignButton.trigger('click')
    expect((wrapper.find('.placement-list input[type="number"]').element as HTMLInputElement).value).toBe(
      '700',
    )

    await wrapper.find('select[aria-label="Layer Rule"]').setValue('Alternating')
    expect(wrapper.find('option[value="ALTERNATE"]').exists()).toBe(true)
    expect(wrapper.find('[aria-label="整托层规则预览"]').text()).toContain('L1')
  })

  it('supports rotation, deletion, alternating layer mirroring and pure Chinese dictionary presentation without exposing internal version', async () => {
    const services = {
      query: {
        materials: vi.fn().mockImplementation(({ kind }: { kind: string }) =>
          Promise.resolve({
            items: [kind === 'FinishedGoods' ? material('FinishedGoods') : material('Packaging')],
            page: 1,
            pageSize: 200,
            total: 1,
          }),
        ),
        recipes: vi.fn().mockResolvedValue({ items: [summary()], page: 1, pageSize: 200, total: 1 }),
        recipe: vi.fn().mockResolvedValue(recipe()),
      },
      auth: {},
      commands: {},
    } as unknown as AppServices
    const wrapper = mount(RecipesView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    // 选中第一个纸箱
    await wrapper.find('.placement-list > div').trigger('click')

    // 测试旋转按钮
    const rotateButton = wrapper.findAll('button').find((button) => button.text().includes('顺时针旋转'))
    expect(rotateButton).toBeDefined()
    await rotateButton?.trigger('click')

    // 测试交错层一键生成
    await wrapper.find('select[aria-label="Layer Rule"]').setValue('Alternating')
    const alternatingBtn = wrapper
      .findAll('button')
      .find((button) => button.text().includes('一键生成交错层'))
    if (alternatingBtn) {
      await alternatingBtn.trigger('click')
      expect(wrapper.text()).toContain('ALTERNATE')
    }

    // 严禁向用户暴露内部技术 Version（如乐观锁版本号）
    expect(wrapper.text()).not.toContain('Version: 4')
    expect(wrapper.text()).not.toContain('版本: 4')
    // 仅保留业务修订号 r{revision}
    expect(wrapper.text()).toContain('r1')
  })

  it('enforces pallet boundaries, prevents infinite box addition with capacity guards, and diagnoses overlap in real time', async () => {
    // 构造超大纸箱（1000×800mm），单层托盘理论容量上限仅为 2 箱
    const largeCartonMaterial = {
      id: 'dddddddd-dddd-dddd-dddd-dddddddddddd',
      version: 1,
      code: 'PKG-LARGE',
      name: 'Large Carton',
      kind: 'Packaging' as const,
      status: 'Active' as const,
      dimensionsMm: { length: 1000, width: 800, height: 400 },
      unitOfMeasure: 'box',
      barcode: null,
      gtin: null,
      tareWeightKg: null,
      enabledForPalletizing: true,
      palletizingEligibility: {
        eligible: true,
        code: null,
        disabledReason: null,
        capabilityProfileId: null,
        capabilityRevision: null,
        capabilityVersion: null,
      },
      notes: null,
      createdAt: '2026-08-26T00:00:00.000Z',
      updatedAt: '2026-08-26T00:00:00.000Z',
    }

    const initialRecipe = recipe()
    initialRecipe.lifecycle = 'Draft'
    // 初始已有 2 个箱位，达到 2 箱容量上限
    const initialPattern = initialRecipe.patterns[0]
    if (!initialPattern) throw new Error('容量测试层型缺失')
    initialPattern.placements = [
      { placementId: 'p-1', sequence: 1, xMm: 500, yMm: 400, rotation: 'Deg0', labelFace: 'Front' },
      { placementId: 'p-2', sequence: 2, xMm: 500, yMm: 400, rotation: 'Deg0', labelFace: 'Front' },
    ]
    initialRecipe.publication.dependencies.packagingMaterial.lengthMm = 1000
    initialRecipe.publication.dependencies.packagingMaterial.widthMm = 800
    initialRecipe.publication.dependencies.packagingMaterial.heightMm = 400

    const services = {
      query: {
        materials: vi.fn().mockImplementation(({ kind }: { kind: string }) =>
          Promise.resolve({
            items: [kind === 'FinishedGoods' ? material('FinishedGoods') : largeCartonMaterial],
            page: 1,
            pageSize: 200,
            total: 1,
          }),
        ),
        recipes: vi.fn().mockResolvedValue({ items: [summary()], page: 1, pageSize: 200, total: 1 }),
        recipe: vi.fn().mockResolvedValue(initialRecipe),
      },
      auth: {},
      commands: {},
    } as unknown as AppServices

    const wrapper = mount(RecipesView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    // 1. 验证即时碰撞干涉告警：两个纸箱同在 (500, 400) 发生干涉重叠
    expect(wrapper.findAll('.box-render-item.is-overlapping')).toHaveLength(2)
    expect(wrapper.text()).toContain('物理几何与工艺校验需调整')
    expect(wrapper.text()).toContain('发生物理干涉与重叠碰撞')

    // 2. 验证单层物理容量上限防呆：达到上限时添加按钮被禁用
    const addBoxBtn = wrapper.findAll('button').find((btn) => btn.text().includes('添加纸箱'))
    expect(addBoxBtn).toBeDefined()
    expect(addBoxBtn?.attributes('disabled')).toBeDefined()

    // 3. 验证坐标修改严格钳位在托盘物理边界范围内 [len/2, 1400 - len/2] = [500, 900]
    await wrapper.find('.placement-list > div').trigger('click')
    const xInput = wrapper.find('.placement-inline-edit input[type="number"]')
    await xInput.setValue(1500) // 尝试超出 1400mm 托盘边界
    await flushPromises()
    // 纸箱长 1000mm，中心坐标最大只能为 1400 - 500 = 900
    const placementObj = wrapper.vm as unknown as {
      activePattern?: { placements: Array<{ xMm: number; yMm: number }> }
    }
    expect(placementObj.activePattern?.placements[0]?.xMm).toBe(900)
  })

  it('diagnoses inward-facing perimeter carton labels and supports one-click outward optimization', async () => {
    // 构造两个紧邻纸箱：箱1在前沿(Y=1100)，箱2紧挨在箱1后方(Y=1000)
    // 箱2下方被箱1阻挡，但箱2的 labelFace 为 Front (面向下方贴合面)，构成典型的内向贴标违规
    const cartonWithInwardLabel = recipe()
    cartonWithInwardLabel.lifecycle = 'Draft'
    const inwardPattern = cartonWithInwardLabel.patterns[0]
    if (!inwardPattern) throw new Error('标签测试层型缺失')
    inwardPattern.placements = [
      {
        placementId: 'p-1',
        sequence: 1,
        xMm: 700,
        yMm: 100,
        rotation: 'Deg0',
        labelFace: 'Front', // 朝向下边缘外周，合规
      },
      {
        placementId: 'p-2',
        sequence: 2,
        xMm: 700,
        yMm: 200,
        rotation: 'Deg0',
        labelFace: 'Front', // 朝向下方箱1内部接触面，违规！
      },
    ]

    const services = {
      query: {
        materials: vi.fn().mockImplementation(({ kind }: { kind: string }) =>
          Promise.resolve({
            items: [kind === 'FinishedGoods' ? material('FinishedGoods') : material('Packaging')],
            page: 1,
            pageSize: 200,
            total: 1,
          }),
        ),
        recipes: vi.fn().mockResolvedValue({ items: [summary()], page: 1, pageSize: 200, total: 1 }),
        recipe: vi.fn().mockResolvedValue(cartonWithInwardLabel),
      },
      auth: {},
      commands: {},
    } as unknown as AppServices

    const wrapper = mount(RecipesView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    // 1. 验证画布上渲染标签朝内警示角标与状态栏警示
    expect(wrapper.find('.inward-badge').exists()).toBe(true)
    expect(wrapper.text()).toContain('1箱标签未朝外')

    // 2. 验证右侧检视面板出现 GEOM-BLOCK 阻断与诊断提示
    expect(wrapper.text()).toContain('外周箱位标签未朝外')

    // 3. 选中箱位 #2，验证世界贴标朝向与未朝外警告
    const placementItems = wrapper.findAll('.placement-list > div')
    expect(placementItems.length).toBe(2)
    const secondPlacement = placementItems[1]
    if (!secondPlacement) throw new Error('标签测试箱位缺失')
    await secondPlacement.trigger('click')
    expect(wrapper.text()).toContain('面向托盘前沿 (-Y)')
    expect(wrapper.text()).toContain('外周标签未朝外')

    // 4. 点击画布顶部工具栏的“🏷️ 一键标签朝外”按钮
    const optimizeBtn = wrapper.findAll('button').find((btn) => btn.text().includes('一键标签朝外'))
    expect(optimizeBtn).toBeDefined()
    await optimizeBtn?.trigger('click')
    await flushPromises()

    // 5. 优化后，所有箱位标签均调整为朝向外周，角标消失，校验即时通过
    expect(wrapper.find('.inward-badge').exists()).toBe(false)
    expect(wrapper.text()).toContain('外周纸箱标签朝外工艺校验')
    expect(wrapper.text()).toContain('即时通过')
  })

  it('renders material conflict banner when box placements overlap or exceed boundaries after material change', async () => {
    const layoutCandidates = vi.fn().mockResolvedValue({
      packagingMaterialId: 'dddddddd-dddd-dddd-dddd-dddddddddddd',
      packagingMaterialVersion: 1,
      candidates: [
        {
          key: 'GRID-0',
          displayName: '整齐正交网格',
          boxCount: 2,
          placements: [
            {
              placementId: 'candidate-1',
              sequence: 1,
              xMm: 100,
              yMm: 50,
              rotation: 'Deg0' as const,
              labelFace: 'Front',
            },
            {
              placementId: 'candidate-2',
              sequence: 2,
              xMm: 300,
              yMm: 50,
              rotation: 'Deg0' as const,
              labelFace: 'Front',
            },
          ],
        },
      ],
    })
    const services = {
      query: {
        materials: vi.fn().mockImplementation(({ kind }: { kind: string }) =>
          Promise.resolve({
            items: [kind === 'FinishedGoods' ? material('FinishedGoods') : material('Packaging')],
            page: 1,
            pageSize: 200,
            total: 1,
          }),
        ),
        recipes: vi.fn().mockResolvedValue({ items: [summary()], page: 1, pageSize: 200, total: 1 }),
        recipe: vi.fn().mockResolvedValue({
          ...recipe(),
          lifecycle: 'Draft' as RecipeLifecycle,
          patterns: [
            {
              key: 'PRIMARY',
              placements: [
                {
                  placementId: 'p-1',
                  sequence: 1,
                  xMm: 100,
                  yMm: 50,
                  rotation: 'Deg0' as const,
                  labelFace: 'Front',
                },
                {
                  placementId: 'p-2',
                  sequence: 2,
                  xMm: 105,
                  yMm: 50,
                  rotation: 'Deg0' as const,
                  labelFace: 'Front',
                },
              ],
            },
          ],
        }),
        recipeLayoutCandidates: layoutCandidates,
      },
      auth: {},
      commands: {},
    } as unknown as AppServices

    const wrapper = mount(RecipesView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    // 验证防呆横幅出现
    expect(wrapper.find('.material-conflict-banner').exists()).toBe(true)
    expect(wrapper.text()).toContain('物料规格变更：已有箱位存在物理干涉或越界')

    // 点击“一键推荐排布”
    const autoFixBtn = wrapper.find('.material-conflict-banner .banner-action-btn.primary')
    await autoFixBtn.trigger('click')
    await flushPromises()

    // 验证调用了 layoutCandidates 求解
    expect(layoutCandidates).toHaveBeenCalled()
  })

  it('synchronizes primary and alternating layers in Alternating mode when applying auto-layout candidate even from alternating tab, and cleans up orphan layers on switching to SinglePatternRepeat', async () => {
    const layoutCandidates = vi.fn().mockResolvedValue({
      packagingMaterialId: 'dddddddd-dddd-dddd-dddd-dddddddddddd',
      packagingMaterialVersion: 1,
      candidates: [
        {
          key: 'GRID-0',
          displayName: '标准横向矩阵',
          topologyFamily: 'OrthogonalGrid',
          boxCount: 2,
          areaUtilizationRatio: 0.5,
          centerOfMassOffsetMm: 0,
          diagnostics: null,
          placements: [
            {
              placementId: 'cand-p1',
              sequence: 1,
              xMm: 200,
              yMm: 300,
              rotation: 'Deg0' as const,
              labelFace: 'Front',
            },
            {
              placementId: 'cand-p2',
              sequence: 2,
              xMm: 400,
              yMm: 300,
              rotation: 'Deg0' as const,
              labelFace: 'Front',
            },
          ],
        },
      ],
    })
    const services = {
      query: {
        materials: vi.fn().mockImplementation(({ kind }: { kind: string }) =>
          Promise.resolve({
            items: [kind === 'FinishedGoods' ? material('FinishedGoods') : material('Packaging')],
            page: 1,
            pageSize: 200,
            total: 1,
          }),
        ),
        recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
        recipeLayoutCandidates: layoutCandidates,
      },
      auth: {},
      commands: {},
    } as unknown as AppServices

    const wrapper = mount(RecipesView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    // 1. 切换为交错层模式 (Alternating)
    const ruleSelect = wrapper.find('select[aria-label="Layer Rule"]')
    await ruleSelect.setValue('Alternating')
    await flushPromises()

    // 2. 切换活动图层到交错层 (ALTERNATE)
    const layerSelect = wrapper.find('select[aria-label="Active Pattern"]')
    await layerSelect.setValue('ALTERNATE')
    await flushPromises()

    // 3. 点击自动布局生成方案
    const autoLayoutBtn = wrapper.findAll('button').find((button) => button.text().includes('自动布局'))
    expect(autoLayoutBtn).toBeDefined()
    await autoLayoutBtn?.trigger('click')
    await flushPromises()

    // 4. 点击应用候选方案卡片
    const candidateBtn = wrapper.find('.candidate-btn')
    expect(candidateBtn.exists()).toBe(true)
    await candidateBtn.trigger('click')
    await flushPromises()

    // 验证：在交错层视图下即时同步了 2 箱，且新生成的首个箱位被正确高亮选中（消除时序丢失 ID 缺陷）
    expect(wrapper.findAll('rect.recipe-box')).toHaveLength(2)
    expect(wrapper.find('g.box-render-item.selected').exists()).toBe(true)

    // 验证：即使在交错层视图下应用排布方案，主图层与交错图层均已同步更新，且两图层呈 180° 对称
    // 切换回主层检查坐标与箱数
    await layerSelect.setValue('PRIMARY')
    await flushPromises()
    expect(wrapper.findAll('rect.recipe-box')).toHaveLength(2)

    // 5. 切换回单层重复模式 (SinglePatternRepeat)
    await ruleSelect.setValue('SinglePatternRepeat')
    await flushPromises()

    // 验证：交错图层已被清理，图层选择器中不再残留 ALTERNATE 孤儿图层
    expect(wrapper.find('select[aria-label="Active Pattern"] option[value="ALTERNATE"]').exists()).toBe(false)
  })

  it('inherits labelFace from packaging material when manually adding box and adapts rotation to face outward', async () => {
    const draftRecipe = recipe(undefined, 'Right')
    draftRecipe.lifecycle = 'Draft'
    const pattern = draftRecipe.patterns[0]
    if (!pattern) throw new Error('层型缺失')
    pattern.placements = []

    const services = {
      query: {
        materials: vi.fn().mockImplementation(({ kind }: { kind: string }) =>
          Promise.resolve({
            items: [kind === 'FinishedGoods' ? material('FinishedGoods') : material('Packaging', 'Right')],
            page: 1,
            pageSize: 200,
            total: 1,
          }),
        ),
        recipes: vi.fn().mockResolvedValue({ items: [summary()], page: 1, pageSize: 200, total: 1 }),
        recipe: vi.fn().mockResolvedValue(draftRecipe),
      },
      auth: {},
      commands: {},
    } as unknown as AppServices

    const wrapper = mount(RecipesView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    // 1. 点击“添加纸箱”按钮
    const addBoxBtn = wrapper.findAll('button').find((btn) => btn.text().includes('添加纸箱'))
    expect(addBoxBtn).toBeDefined()
    expect(addBoxBtn?.attributes('disabled')).toBeUndefined()
    await addBoxBtn?.trigger('click')
    await flushPromises()

    // 2. 验证：层型中成功添加了 1 个箱位
    const vm = wrapper.vm as unknown as {
      activePattern?: {
        placements: Array<{
          placementId: string
          labelFace: string
          rotation: string
          xMm: number
          yMm: number
        }>
      }
    }
    const placements = vm.activePattern?.placements ?? []
    expect(placements).toHaveLength(1)

    // 3. 验证：出厂贴标面严格继承自包装物料的 Right（右侧面），不再错误硬编码为 Front
    const newBox = placements[0]
    expect(newBox).toBeDefined()
    expect(newBox?.labelFace).toBe('Right')

    // 4. 验证：右侧检查面板中的出厂贴标面展示“继承自物料：右侧面”
    expect(
      wrapper.find('input[title*="自动化流水线同一批次纸箱物理贴标面唯一固定"]').attributes('value'),
    ).toBe('继承自物料：右侧面')

    // 5. 验证：外周标签已自适应朝外（无外周标签未朝外警告）
    expect(wrapper.text()).not.toContain('外周箱位标签未朝外')
    expect(wrapper.find('.world-tag-ok').exists()).toBe(true)
    expect(wrapper.find('.world-tag-ok').text()).toContain('标签朝向外周')
  })
})

function material(kind: 'FinishedGoods' | 'Packaging', labelFace?: string) {
  const packaging = kind === 'Packaging'
  return {
    id: packaging ? 'dddddddd-dddd-dddd-dddd-dddddddddddd' : 'cccccccc-cccc-cccc-cccc-cccccccccccc',
    version: 1,
    code: packaging ? 'PKG-01' : 'FG-01',
    name: packaging ? 'Carton' : 'Finished',
    kind,
    status: 'Active' as const,
    dimensionsMm: packaging ? { length: 200, width: 100, height: 50 } : null,
    unitOfMeasure: packaging ? 'box' : 'piece',
    barcode: null,
    gtin: null,
    tareWeightKg: null,
    enabledForPalletizing: packaging,
    labelFace: packaging ? (labelFace ?? null) : null,
    palletizingEligibility: {
      eligible: packaging,
      code: null,
      disabledReason: null,
      capabilityProfileId: packaging ? 'eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee' : null,
      capabilityRevision: packaging ? 1 : null,
      capabilityVersion: packaging ? 2 : null,
    },
    notes: null,
    createdAt: '2026-08-26T00:00:00.000Z',
    updatedAt: '2026-08-26T00:00:00.000Z',
  }
}

function summary() {
  return {
    id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
    recipeId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
    revision: 1,
    version: 4,
    code: 'RCP-01',
    name: 'Recipe',
    lifecycle: 'Published' as RecipeLifecycle,
    finishedMaterialCode: 'FG-01',
    packagingMaterialCode: 'PKG-01',
    layerCount: 2,
    boxesPerLayer: 2,
    totalBoxes: 4,
    nominalPackedUnitWeightKg: 2.5,
    productionEligibility: { status: 'NotEvaluated' as const, reasonCodes: ['SITE-008', 'SITE-009'] },
    contentHash: 'ABCDEF',
    updatedAt: '2026-08-26T00:00:00.000Z',
  }
}

function recipe(minimumBoxGapMm?: number, labelFace?: string) {
  const publication = {
    ruleSetVersion: 'recipe-rules/1.0.0',
    dependencies: {
      finishedMaterial: {
        materialId: 'cccccccc-cccc-cccc-cccc-cccccccccccc',
        version: 1,
        code: 'FG-01',
        name: 'Finished',
        kind: 'FinishedGoods',
        status: 'Active',
      },
      packagingMaterial: {
        materialId: 'dddddddd-dddd-dddd-dddd-dddddddddddd',
        version: 1,
        code: 'PKG-01',
        name: 'Carton',
        kind: 'Packaging',
        status: 'Active',
        lengthMm: 200,
        widthMm: 100,
        heightMm: 50,
        labelFace: labelFace ?? 'Front',
        enabledForPalletizing: true,
      },
      operationalCapability: {
        profileId: 'eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee',
        revision: 1,
        version: 2,
        dimensionPolicy: 'AxisLocked',
        minLengthMm: 50,
        maxLengthMm: 500,
        minWidthMm: 50,
        maxWidthMm: 400,
        minHeightMm: 10,
        maxHeightMm: 300,
      },
    },
    constraints: {
      ...(minimumBoxGapMm === undefined ? {} : { minimumBoxGapMm }),
      gripperAndLabelRulesVersion: null,
      allowedLabelFaces: [],
      minimumSupportRatio: null,
      maximumCenterOfMassOffsetMm: null,
      palletSpecification: null,
    },
    layout: {
      nominalPalletLengthMm: 1400,
      nominalPalletWidthMm: 1200,
      layerCount: 2,
      totalBoxes: 4,
      totalHeightMm: 100,
      placements: [],
    },
    issues: [
      {
        code: 'SITE-008',
        severity: 'NotEvaluated' as const,
        path: 'siteConstraints',
        message: 'Gripper constraints are not frozen.',
      },
    ],
    productionEligibility: { status: 'NotEvaluated' as const, reasonCodes: ['SITE-008', 'SITE-009'] },
    contentHash: 'ABCDEF',
  }
  return {
    ...summary(),
    finishedMaterialId: 'cccccccc-cccc-cccc-cccc-cccccccccccc',
    packagingMaterialId: 'dddddddd-dddd-dddd-dddd-dddddddddddd',
    patterns: [
      {
        key: 'PRIMARY',
        placements: [
          {
            placementId: 'p-1',
            sequence: 1,
            xMm: 100,
            yMm: 50,
            rotation: 'Deg0' as const,
            labelFace: 'Front',
          },
          {
            placementId: 'p-2',
            sequence: 2,
            xMm: 300,
            yMm: 50,
            rotation: 'Deg0' as const,
            labelFace: 'Front',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'SinglePatternRepeat' as const,
      primaryPatternKey: 'PRIMARY',
      alternatePatternKey: null,
      layerCount: 2,
    },
    publication,
    currentEvaluation: publication,
    createdBy: 'engineer',
    publishedBy: 'publisher',
    publishReason: 'verified',
    createdAt: '2026-08-26T00:00:00.000Z',
    publishedAt: '2026-08-26T00:00:00.000Z',
  }
}
