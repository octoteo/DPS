import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount, VueWrapper } from '@vue/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApplicationError } from '@/api/http-client'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import { useToast } from '@/app/use-toast'
import LabelsView from '@/modules/labels/LabelsView.vue'
import type { RecipeSummary } from '@/contracts/domain'
import type { BoxFlowStage, InFlightLabelsResponse, InFlightLabelSummary } from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

describe('LabelsView - 在途标签管理与物料绑定组件测试', () => {
  let pinia: ReturnType<typeof createPinia>
  let activeWrapper: VueWrapper | null = null

  beforeEach(() => {
    vi.useFakeTimers()
    useToast().clear()
    pinia = createPinia()
    setActivePinia(pinia)

    const session = useSessionStore()
    session.replaceUser({
      userId: 'operator-1',
      userName: 'operator',
      displayName: 'Operator',
      roles: ['Operator'],
      permissions: ['Inspection.Read', 'Batch.Read', 'Batch.Edit'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })

    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = makeBootstrap({
      runtimeState: 'Maintenance',
      operationalReady: false,
      operationalDisabledReasons: ['TODO_SITE_CONFIRMATION'],
      currentUser: session.user,
    })
    runtime.snapshot = makeSnapshot({
      operatingMode: 'Manual',
      runtimeState: 'Maintenance',
      operationalReady: false,
      operationalDisabledReasons: ['TODO_SITE_CONFIRMATION'],
    })
  })

  afterEach(() => {
    if (activeWrapper) {
      activeWrapper.unmount()
      activeWrapper = null
    }
    vi.clearAllTimers()
    vi.useRealTimers()
  })

  it('renders in-flight label list with complete box flows, weights and metrics without exposing internal versions', async () => {
    const items: InFlightLabelSummary[] = [
      makeLabelSummary({
        barcode: 'BOX-20261026-0001',
        recipeCode: 'RCP-MILK-01',
        grossWeightKg: 12.5,
        netWeightKg: 12.0,
        measuredWeightKg: 12.48,
        stage: 'Weighed',
        materialBindingStatus: 'Bound',
        route: 'Upper',
      }),
      makeLabelSummary({
        barcode: 'BOX-20261026-0002',
        recipeCode: null,
        grossWeightKg: 15.0,
        netWeightKg: null,
        measuredWeightKg: null,
        stage: 'Identified',
        materialBindingStatus: 'Pending',
        route: null,
      }),
    ]

    const labelsResponse: InFlightLabelsResponse = {
      items,
      totalCount: 2,
      total: 2,
      pendingCount: 1,
      mesConnected: true,
    }

    const services = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue(labelsResponse),
      recipes: vi.fn().mockResolvedValue({ items: [mockRecipeSummary()], page: 1, pageSize: 200, total: 1 }),
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    // 验证标题与副标题规范简体中文
    expect(wrapper.text()).toContain('标签管理')
    expect(wrapper.find('.subtitle').exists()).toBe(false)

    // 验证统计卡片
    expect(wrapper.text()).toContain('在途纸箱数')
    expect(wrapper.text()).toContain('2')
    expect(wrapper.text()).toContain('待补录标签数')
    expect(wrapper.text()).toContain('1')

    // 验证表格内容
    expect(wrapper.text()).toContain('BOX-20261026-0001')
    expect(wrapper.text()).toContain('12.50 kg')
    expect(wrapper.text()).toContain('12.00 kg')
    expect(wrapper.text()).toContain('12.48 kg')
    expect(wrapper.text()).toContain('已称重')
    expect(wrapper.text()).toContain('已关联')
    expect(wrapper.text()).toContain('RCP-MILK-01')
    expect(wrapper.text()).toContain('上位码垛区')

    // 验证第二个待补录纸箱
    expect(wrapper.text()).toContain('BOX-20261026-0002')
    expect(wrapper.text()).toContain('15.00 kg')
    expect(wrapper.text()).toContain('已识别')
    expect(wrapper.text()).toContain('待补录')
    expect(wrapper.text()).toContain('未关联')

    // 严格遵从 AGENTS.md 规则 9：严禁向操作员暴露内部技术 Version（如 v4, snapshotVersion 等）
    expect(wrapper.text()).not.toContain('snapshotVersion')
    expect(wrapper.text()).not.toContain('optimisticLock')
  })

  it('correctly renders all BoxFlowStage badges with standard Chinese labels and semantic tone classes', async () => {
    const stages: BoxFlowStage[] = [
      'Identified',
      'Weighing',
      'Judged',
      'Weighed',
      'RejectedNg',
      'Routing',
      'RouteCommitted',
      'Routed',
      'Picking',
      'HeldByRobot',
      'Placing',
      'Placed',
      'Blocked',
    ]

    const items: InFlightLabelSummary[] = stages.map((stage, idx) =>
      makeLabelSummary({
        barcode: `BOX-STAGE-${String(idx + 1).padStart(2, '0')}`,
        stage,
        route: idx % 3 === 0 ? 'Upper' : idx % 3 === 1 ? 'Lower' : 'Manual',
      }),
    )

    const services = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items,
        total: items.length,
        pendingCount: 0,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    // 验证全部 13 个阶段中文文案对应标准
    expect(wrapper.text()).toContain('已识别')
    expect(wrapper.text()).toContain('称重中')
    expect(wrapper.text()).toContain('已判定')
    expect(wrapper.text()).toContain('已称重')
    expect(wrapper.text()).toContain('已剔除(NG)')
    expect(wrapper.text()).toContain('分流中')
    expect(wrapper.text()).toContain('已决策分流')
    expect(wrapper.text()).toContain('已完成分流')
    expect(wrapper.text()).toContain('抓取中')
    expect(wrapper.text()).toContain('机械手持箱')
    expect(wrapper.text()).toContain('码放中')
    expect(wrapper.text()).toContain('码垛结案')
    expect(wrapper.text()).toContain('异常阻断')

    // 验证流向中文文案
    expect(wrapper.text()).toContain('上位码垛区')
    expect(wrapper.text()).toContain('下位码垛区')
    expect(wrapper.text()).toContain('人工码垛区域')
  })

  it('renders pending warning banner and highlights pending rows when pendingCount > 0, hides when 0', async () => {
    const pendingItem = makeLabelSummary({
      barcode: 'BOX-PENDING-01',
      materialBindingStatus: 'Pending',
    })

    const services = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items: [pendingItem],
        total: 1,
        pendingCount: 1,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    // 警告横幅存在，且内容包含待补录数量
    const banner = wrapper.find('.pending-warning-banner')
    expect(banner.exists()).toBe(true)
    expect(banner.text()).toContain(
      '当前有 1 个纸箱处于待关联物料状态，请尽快补齐关联配方以避免后续码垛停滞。',
    )

    // 表格中该行具备高亮类 .row-pending
    const pendingRow = wrapper.find('.row-pending')
    expect(pendingRow.exists()).toBe(true)
    expect(pendingRow.text()).toContain('BOX-PENDING-01')

    // 重新加载数据为 pendingCount = 0 时横幅消失
    services.query.inFlightLabels = vi.fn().mockResolvedValue({
      items: [makeLabelSummary({ barcode: 'BOX-PENDING-01', materialBindingStatus: 'Bound' })],
      total: 1,
      pendingCount: 0,
      mesConnected: true,
    })

    const refreshBtn = wrapper.findAll('button').find((btn) => btn.text().includes('刷新'))
    await refreshBtn?.trigger('click')
    await flushPromises()

    expect(wrapper.find('.pending-warning-banner').exists()).toBe(false)
  })

  it('renders MES connection status correctly for both online and offline autonomous mode', async () => {
    // 1. MES 在线模式
    const onlineServices = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items: [],
        total: 0,
        pendingCount: 0,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
    })

    const onlineWrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: onlineServices } },
    })
    await flushPromises()

    expect(onlineWrapper.text()).toContain('MES 服务已连接')
    expect(onlineWrapper.find('.indicator-online').exists()).toBe(true)
    expect(onlineWrapper.find('.indicator-offline').exists()).toBe(false)
    onlineWrapper.unmount()

    // 2. MES 离线自治模式（S2 旁路放行保底）
    const offlineServices = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items: [],
        total: 0,
        pendingCount: 0,
        mesConnected: false,
      }),
      recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
    })

    const offlineWrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: offlineServices } },
    })
    activeWrapper = offlineWrapper
    await flushPromises()

    expect(offlineWrapper.text()).toContain('MES 服务离线')
    expect(offlineWrapper.find('.indicator-offline').exists()).toBe(true)
    expect(offlineWrapper.find('.indicator-online').exists()).toBe(false)
  })

  it('handles realtime box flow projection updates when runtime.boxFlowProjectionRevision changes', async () => {
    let callCount = 0
    const queryFn = vi.fn().mockImplementation(() => {
      callCount++
      const stage: BoxFlowStage = callCount === 1 ? 'Identified' : 'Weighed'
      return Promise.resolve({
        items: [makeLabelSummary({ barcode: 'BOX-FLOW-01', stage })],
        total: 1,
        pendingCount: 0,
        mesConnected: true,
      })
    })

    const services = createMockServices({
      inFlightLabels: queryFn,
      recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    expect(wrapper.text()).toContain('已识别')
    expect(queryFn).toHaveBeenCalledTimes(1)

    // 模拟服务端通过 SignalR 广播流转事件，前端 runtime store 递增 revision
    const runtime = useRuntimeStore()
    runtime.boxFlowProjectionRevision = 1
    await flushPromises()

    expect(queryFn).toHaveBeenCalledTimes(2)
    expect(wrapper.text()).toContain('已称重')

    // 模拟快速高频事件推送（连续递增 revision）
    runtime.boxFlowProjectionRevision = 2
    runtime.boxFlowProjectionRevision = 3
    await flushPromises()
    expect(queryFn.mock.calls.length).toBeGreaterThanOrEqual(3)
  })

  it('enforces permission gate on "关联物料" button and handles manual recipe binding modal workflow', async () => {
    const pendingItem = makeLabelSummary({
      barcode: 'BOX-BIND-001',
      grossWeightKg: 10.5,
      materialBindingStatus: 'Pending',
      stage: 'Identified',
    })

    const recipeA = mockRecipeSummary({
      id: 'rec-v-001',
      code: 'RCP-A',
      name: '特级牛奶250ml',
      revision: 3,
      lifecycle: 'Published',
      productionEligibility: { status: 'Eligible', reasonCodes: [] },
    })
    const recipeB = mockRecipeSummary({
      id: 'rec-v-002',
      code: 'RCP-B',
      name: '有机纯牛奶250ml',
      revision: 1,
      lifecycle: 'Published',
      productionEligibility: { status: 'Eligible', reasonCodes: [] },
    })
    const draftRecipe = mockRecipeSummary({
      id: 'rec-v-draft',
      code: 'RCP-DRAFT',
      name: '试验草稿配方',
      revision: 1,
      lifecycle: 'Draft', // 不应出现在弹窗选项中
      productionEligibility: { status: 'NotEvaluated', reasonCodes: [] },
    })

    const submitMock = vi.fn().mockResolvedValue({
      commandId: 'cmd-bind-001',
      commandType: 'Label.BindMaterial',
      currentState: 'Accepted',
      acceptedAt: timestamp,
    })

    const services = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items: [pendingItem],
        total: 1,
        pendingCount: 1,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({
        items: [recipeA, recipeB, draftRecipe],
        page: 1,
        pageSize: 200,
        total: 3,
      }),
      commands: {
        submit: submitMock,
      },
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    // 1. 查找并点击“关联物料”按钮
    const bindBtn = wrapper.findAll('button').find((btn) => btn.text().trim() === '关联物料')
    expect(bindBtn).toBeDefined()
    expect(bindBtn?.attributes('disabled')).toBeUndefined()
    await bindBtn?.trigger('click')
    await flushPromises()

    // 2. 验证模态对话框正确弹出
    const modal = wrapper.find('[role="dialog"]')
    expect(modal.exists()).toBe(true)
    expect(modal.text()).toContain('关联物料')
    expect(modal.text()).toContain('BOX-BIND-001')
    expect(modal.text()).toContain('10.50 kg')

    // 3. 验证仅合规已发布配方出现在下拉列表中（草稿配方被排除）
    const options = modal.findAll('option')
    const optionTexts = options.map((opt) => opt.text())
    expect(optionTexts.some((t) => t.includes('RCP-A - 特级牛奶250ml (修订 3)'))).toBe(true)
    expect(optionTexts.some((t) => t.includes('RCP-B - 有机纯牛奶250ml (修订 1)'))).toBe(true)
    expect(optionTexts.some((t) => t.includes('RCP-DRAFT'))).toBe(false)

    // 4. 切换选中的配方为 recipeB 并点击确认提交
    const select = modal.find('#bind-recipe')
    await select.setValue('rec-v-002')
    await flushPromises()

    const confirmBtn = modal.findAll('button').find((b) => b.text().includes('确认'))
    expect(confirmBtn?.attributes('disabled')).toBeUndefined()
    await confirmBtn?.trigger('click')
    await flushPromises()

    // 5. 验证命令提交参数与结果
    expect(submitMock).toHaveBeenCalledTimes(1)
    const [commandType, commandPayload] = submitMock.mock.calls[0] as [string, { payload: unknown }]
    expect(commandType).toBe('Label.BindMaterial')
    expect(commandPayload.payload).toEqual({
      barcode: 'BOX-BIND-001',
      recipeVersionId: 'rec-v-002',
    })

    // 6. 验证成功提示与弹窗自动关闭
    const { toasts } = useToast()
    expect(toasts.value.some((item) => item.message.includes('配方关联成功（BOX-BIND-001）'))).toBe(true)
    expect(wrapper.find('[role="dialog"]').exists()).toBe(false)
  })

  it('disables "关联物料" button when user lacks Batch.Edit permission', async () => {
    const session = useSessionStore()
    // 移除编辑权限，只保留只读
    session.replaceUser({
      userId: 'operator-read-only',
      userName: 'readonly_user',
      displayName: 'Read Only User',
      roles: ['Auditor'],
      permissions: ['Inspection.Read', 'Batch.Read'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })

    const pendingItem = makeLabelSummary({
      barcode: 'BOX-READONLY-01',
      materialBindingStatus: 'Pending',
    })

    const services = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items: [pendingItem],
        total: 1,
        pendingCount: 1,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    const bindBtn = wrapper.findAll('button').find((btn) => btn.text().trim() === '关联物料')
    expect(bindBtn).toBeDefined()
    expect(bindBtn?.attributes('disabled')).toBeDefined()
  })

  it('displays error banner when query or bind command fails', async () => {
    // 1. 数据查询失败展示错误警示
    const services = createMockServices({
      inFlightLabels: vi.fn().mockRejectedValue(
        new ApplicationError({
          type: 'urn:problem-type:server-error',
          title: '服务器故障',
          status: 500,
          code: 'QueryFailed',
          detail: '活动池在途数据查询异常',
          correlationId: 'corr-err-1',
        }),
      ),
      recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    const alert = wrapper.find('.error-alert')
    expect(alert.exists()).toBe(true)
    expect(alert.text()).toContain('QueryFailed：活动池在途数据查询异常')
    wrapper.unmount()

    // 2. 模拟物料绑定命令失败
    const normalServices = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items: [makeLabelSummary({ barcode: 'BOX-FAIL-01', materialBindingStatus: 'Pending' })],
        total: 1,
        pendingCount: 1,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({
        items: [mockRecipeSummary({ id: 'rec-1', lifecycle: 'Published' })],
        page: 1,
        pageSize: 200,
        total: 1,
      }),
      commands: {
        submit: vi.fn().mockRejectedValue(
          new ApplicationError({
            type: 'urn:problem-type:validation',
            title: '绑定被拒绝',
            status: 400,
            code: 'InvalidRecipeBinding',
            detail: '该纸箱当前处于机械手持箱阶段，禁止篡改配方',
            correlationId: 'corr-err-2',
          }),
        ),
      },
    })

    const wrapper2 = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: normalServices } },
    })
    activeWrapper = wrapper2
    await flushPromises()

    const bindBtn = wrapper2.findAll('button').find((btn) => btn.text().trim() === '关联物料')
    await bindBtn?.trigger('click')
    await flushPromises()

    const modal = wrapper2.find('[role="dialog"]')
    const confirmBtn = modal.findAll('button').find((b) => b.text().includes('确认'))
    await confirmBtn?.trigger('click')
    await flushPromises()

    // 验证错误信息格式化展现
    expect(wrapper2.text()).toContain('InvalidRecipeBinding：该纸箱当前处于机械手持箱阶段，禁止篡改配方')
  })

  it('renders empty state when there are no in-flight boxes', async () => {
    const services = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items: [],
        total: 0,
        pendingCount: 0,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    expect(wrapper.text()).toContain('当前活动池无在途纸箱')
    expect(wrapper.find('.empty-state').exists()).toBe(true)
  })

  it('cleans up polling timer on unmount to prevent memory leaks', async () => {
    const clearIntervalSpy = vi.spyOn(window, 'clearInterval')
    const services = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items: [],
        total: 0,
        pendingCount: 0,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    wrapper.unmount()
    expect(clearIntervalSpy).toHaveBeenCalled()
  })

  it('opens create modal and submits Label.Create command successfully', async () => {
    const submitSpy = vi.fn().mockResolvedValue({})
    const services = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items: [],
        totalCount: 0,
        pendingCount: 0,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({ items: [mockRecipeSummary()], page: 1, pageSize: 200, total: 1 }),
      commands: { submit: submitSpy, get: vi.fn() },
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    // 点击手动录入标签按钮
    const createBtn = wrapper
      .findAllComponents({ name: 'IndustrialButton' })
      .find((b) => b.text().includes('手动录入标签'))
    expect(createBtn).toBeDefined()
    await createBtn!.trigger('click')
    await flushPromises()

    expect(wrapper.find('#create-modal-title').exists()).toBe(true)

    // 输入条码与重量
    const barcodeInput = wrapper.find('#create-barcode')
    await barcodeInput.setValue('BOX-MANUAL-99')
    const grossInput = wrapper.find('#create-gross')
    await grossInput.setValue(18.5)

    // 点击提交确认
    const confirmBtn = wrapper
      .findAllComponents({ name: 'IndustrialButton' })
      .find((b) => b.text().includes('确认'))
    await confirmBtn!.trigger('click')
    await flushPromises()

    expect(submitSpy).toHaveBeenCalledWith(
      'Label.Create',
      expect.objectContaining({
        payload: expect.objectContaining({
          barcode: 'BOX-MANUAL-99',
          grossWeightKg: 18.5,
        }),
      }),
    )
  })

  it('opens remove modal and submits Label.Remove command with reason', async () => {
    const submitSpy = vi.fn().mockResolvedValue({})
    const item = makeLabelSummary({ barcode: 'BOX-TO-REMOVE', stage: 'Identified' })
    const services = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items: [item],
        totalCount: 1,
        pendingCount: 0,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
      commands: { submit: submitSpy, get: vi.fn() },
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    // 点击作废移出
    const removeBtn = wrapper
      .findAllComponents({ name: 'IndustrialButton' })
      .find((b) => b.text().includes('作废移出'))
    expect(removeBtn).toBeDefined()
    await removeBtn!.trigger('click')
    await flushPromises()

    expect(wrapper.find('#remove-modal-title').exists()).toBe(true)
    expect(wrapper.text()).toContain('BOX-TO-REMOVE')

    // 填写原因并确认
    const reasonInput = wrapper.find('#remove-reason')
    await reasonInput.setValue('纸箱受潮破损')

    const confirmRemoveBtn = wrapper
      .findAll('.modal-footer button')
      .find((b) => b.text().includes('作废移出'))
    expect(confirmRemoveBtn).toBeDefined()
    await confirmRemoveBtn!.trigger('click')
    await flushPromises()

    expect(submitSpy).toHaveBeenCalledWith(
      'Label.Remove',
      expect.objectContaining({
        payload: expect.objectContaining({
          barcode: 'BOX-TO-REMOVE',
          reason: '纸箱受潮破损',
        }),
      }),
    )
  })

  it('disables remove and edit buttons when carton is in picking/heldByRobot/placing stages', async () => {
    const item = makeLabelSummary({ barcode: 'BOX-IN-ROBOT', stage: 'HeldByRobot' })
    const services = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items: [item],
        totalCount: 1,
        pendingCount: 0,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    const editBtn = wrapper
      .findAllComponents({ name: 'IndustrialButton' })
      .find((b) => b.text().includes('修改 / 换绑'))
    const removeBtn = wrapper
      .findAllComponents({ name: 'IndustrialButton' })
      .find((b) => b.text().includes('作废移出'))

    expect(editBtn?.props('disabled')).toBe(true)
    expect(removeBtn?.props('disabled')).toBe(true)
  })

  it('filters in-flight table rows by search keyword', async () => {
    const items = [
      makeLabelSummary({ barcode: 'BOX-AAA-11', materialCode: 'MAT-APPLE' }),
      makeLabelSummary({ barcode: 'BOX-BBB-22', materialCode: 'MAT-BANANA' }),
    ]
    const services = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items,
        totalCount: 2,
        pendingCount: 0,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    expect(wrapper.text()).toContain('BOX-AAA-11')
    expect(wrapper.text()).toContain('BOX-BBB-22')

    // 搜索关键字 AAA
    const searchInput = wrapper.find('.search-input')
    await searchInput.setValue('AAA')
    await flushPromises()

    expect(wrapper.text()).toContain('BOX-AAA-11')
    expect(wrapper.text()).not.toContain('BOX-BBB-22')
  })

  it('allows entering measured weight in create modal and submits with measuredWeightKg', async () => {
    const submitSpy = vi.fn().mockResolvedValue({})
    const services = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items: [],
        totalCount: 0,
        pendingCount: 0,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
      commands: { submit: submitSpy, get: vi.fn() },
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    const createBtn = wrapper
      .findAllComponents({ name: 'IndustrialButton' })
      .find((b) => b.text().includes('手动录入标签'))
    await createBtn!.trigger('click')
    await flushPromises()

    await wrapper.find('#create-barcode').setValue('BOX-MEASURED-01')
    await wrapper.find('#create-gross').setValue(15.5)
    await wrapper.find('#create-net').setValue(14.2)
    await wrapper.find('#create-measured').setValue(15.46)

    const confirmBtn = wrapper.findAll('.modal-footer button').find((b) => b.text().includes('确认'))
    await confirmBtn!.trigger('click')
    await flushPromises()

    expect(submitSpy).toHaveBeenCalledWith(
      'Label.Create',
      expect.objectContaining({
        payload: expect.objectContaining({
          barcode: 'BOX-MEASURED-01',
          grossWeightKg: 15.5,
          netWeightKg: 14.2,
          measuredWeightKg: 15.46,
        }),
      }),
    )
  })

  it('allows editing measured weight in edit modal and submits with measuredWeightKg', async () => {
    const submitSpy = vi.fn().mockResolvedValue({})
    const item = makeLabelSummary({ barcode: 'BOX-EDIT-WEIGHT', stage: 'Identified', measuredWeightKg: 9.8 })
    const services = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items: [item],
        totalCount: 1,
        pendingCount: 0,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
      commands: { submit: submitSpy, get: vi.fn() },
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    const editBtn = wrapper
      .findAllComponents({ name: 'IndustrialButton' })
      .find((b) => b.text().includes('修改 / 换绑'))
    await editBtn!.trigger('click')
    await flushPromises()

    const measuredInput = wrapper.find('#edit-measured')
    expect((measuredInput.element as HTMLInputElement).value).toBe('9.8')

    await measuredInput.setValue(10.12)

    const confirmBtn = wrapper.findAll('.modal-footer button').find((b) => b.text().includes('确认'))
    await confirmBtn!.trigger('click')
    await flushPromises()

    expect(submitSpy).toHaveBeenCalledWith(
      'Label.Update',
      expect.objectContaining({
        payload: expect.objectContaining({
          barcode: 'BOX-EDIT-WEIGHT',
          measuredWeightKg: 10.12,
        }),
      }),
    )
  })

  it('successfully resolves and auto-selects published recipe (like RCP-BASE-D) when material is selected, even with PendingEvaluation eligibility', async () => {
    const recipeD = mockRecipeSummary({
      id: 'rcp-ver-d-1',
      recipeId: 'rcp-d',
      code: 'RCP-BASE-D',
      name: '七箱正交错缝-540×360',
      lifecycle: 'Published',
      packagingMaterialCode: 'PACK-D',
      finishedMaterialCode: 'FG-LINE',
      nominalPackedUnitWeightKg: 19.825,
      productionEligibility: { status: 'PendingEvaluation' as any, reasonCodes: ['TODO_SITE_CONFIRMATION'] },
    })

    const packDMaterial = {
      id: 'mat-pack-d',
      code: 'PACK-D',
      name: '标准包装纸箱 D',
      spec: 'D',
      category: 'Packaging',
      status: 'Active',
      lengthMm: 540,
      widthMm: 360,
      heightMm: 465,
      tareWeightKg: 2.08,
    }

    const services = createMockServices({
      inFlightLabels: vi.fn().mockResolvedValue({
        items: [],
        totalCount: 0,
        pendingCount: 0,
        mesConnected: true,
      }),
      recipes: vi.fn().mockResolvedValue({ items: [recipeD], page: 1, pageSize: 200, total: 1 }),
      materials: vi.fn().mockResolvedValue({ items: [packDMaterial], page: 1, pageSize: 200, total: 1 }),
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    // 1. 打开新建弹窗
    const createBtn = wrapper
      .findAllComponents({ name: 'IndustrialButton' })
      .find((b) => b.text().includes('手动录入标签'))
    expect(createBtn).toBeDefined()
    await createBtn!.trigger('click')
    await flushPromises()

    const modal = wrapper.find('[role="dialog"]')
    expect(modal.exists()).toBe(true)

    // 2. 选择 PACK-D 物料
    const materialSelect = modal.find('#create-material')
    expect(materialSelect.exists()).toBe(true)
    await materialSelect.setValue('PACK-D')
    await materialSelect.trigger('change')
    await flushPromises()

    // 3. 验证配方下拉框自动命中 RCP-BASE-D，且点亮智能匹配提示
    const recipeSelect = modal.find('#create-recipe')
    expect((recipeSelect.element as HTMLSelectElement).value).toBe('rcp-ver-d-1')
    expect(modal.find('.badge-auto-select').exists()).toBe(true)
    expect(modal.find('.badge-auto-select').text()).toContain('已智能匹配推荐配方')
    expect(modal.find('.empty-candidate-alert').exists()).toBe(false)

    // 4. 验证重量也联动带出
    const grossInput = modal.find('#create-gross')
    expect((grossInput.element as HTMLInputElement).value).toBe('19.825')
  })
  it('displays terminal failure error and keeps create modal open when Label.Create fails on server', async () => {
    const submitSpy = vi.fn().mockResolvedValue({})
    const getSpy = vi.fn().mockResolvedValue({
      state: 'Failed',
      failureCode: 'BOX_ALREADY_EXISTS',
      failureDetail: '该条码已存在于在途队列或已绑定批次。',
    })
    const services = createMockServices({
      inFlightLabels: vi
        .fn()
        .mockResolvedValue({ items: [], totalCount: 0, total: 0, pendingCount: 0, mesConnected: true }),
      recipes: vi.fn().mockResolvedValue({ items: [mockRecipeSummary()], page: 1, pageSize: 200, total: 1 }),
      commands: { submit: submitSpy, get: getSpy },
    })

    const wrapper = mount(LabelsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    activeWrapper = wrapper
    await flushPromises()

    const createBtn = wrapper
      .findAllComponents({ name: 'IndustrialButton' })
      .find((b) => b.text().includes('手动录入标签'))
    expect(createBtn).toBeDefined()
    await createBtn!.trigger('click')
    await flushPromises()

    const barcodeInput = wrapper.find('#create-barcode')
    expect(barcodeInput.exists()).toBe(true)
    await barcodeInput.setValue('RF20261027150651')

    const confirmBtn = wrapper
      .findAllComponents({ name: 'IndustrialButton' })
      .find((b) => b.text().includes('确认'))
    expect(confirmBtn).toBeDefined()
    await confirmBtn!.trigger('click')
    await flushPromises()

    expect(submitSpy).toHaveBeenCalledTimes(1)
    expect(getSpy).toHaveBeenCalled()
    // 弹窗依然保持开启，且展示了具体错误
    expect(wrapper.find('.modal-backdrop').exists()).toBe(true)
    expect(wrapper.text()).toContain('该条码已存在于在途队列或已绑定批次。')
  })
})

function makeLabelSummary(overrides: Partial<InFlightLabelSummary> = {}): InFlightLabelSummary {
  return {
    barcode: 'BOX-20261026-0001',
    recipeCode: 'RCP-01',
    materialCode: 'MAT-01',
    grossWeightKg: 10.0,
    netWeightKg: 9.5,
    measuredWeightKg: 9.98,
    stage: 'Identified',
    materialBindingStatus: 'Bound',
    route: 'Upper',
    identifiedAt: '2026-10-26T18:00:00.000Z',
    updatedAt: '2026-10-26T18:00:05.000Z',
    ...overrides,
  }
}

function mockRecipeSummary(overrides: Partial<RecipeSummary> = {}): RecipeSummary {
  return {
    id: 'recipe-version-1',
    recipeId: 'recipe-1',
    revision: 1,
    version: 1,
    code: 'RCP-01',
    name: '特级牛奶250ml',
    lifecycle: 'Published',
    finishedMaterialCode: 'FG-01',
    packagingMaterialCode: 'PKG-01',
    layerCount: 5,
    boxesPerLayer: 8,
    totalBoxes: 40,
    nominalPackedUnitWeightKg: 10.0,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'hash-rcp-01',
    updatedAt: timestamp,
    ...overrides,
  }
}

function createMockServices(overrides: {
  inFlightLabels?: unknown
  recipes?: unknown
  materials?: unknown
  commands?: unknown
}): AppServices {
  return {
    query: {
      inFlightLabels: overrides.inFlightLabels ?? vi.fn(),
      recipes:
        overrides.recipes ?? vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
      materials:
        overrides.materials ?? vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
    },
    auth: {
      refreshAntiforgery: vi.fn().mockResolvedValue(undefined),
    },
    commands: {
      submit: vi.fn().mockResolvedValue({}),
      get: vi.fn().mockResolvedValue({ state: 'Completed' }),
      ...((overrides.commands ?? {}) as object),
    },
    realtime: {},
    coordinator: {},
  } as unknown as AppServices
}
