import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount, VueWrapper } from '@vue/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import { useToast } from '@/app/use-toast'
import type { BarcodeLabel, BarcodeLabelPage } from '@/contracts/production'
import LabelsView from '@/modules/labels/LabelsView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

describe('LabelsView - 条码标签管理重构组件测试', () => {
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
      permissions: ['Inspection.Read', 'Batch.Read', 'Batch.Edit', 'Material.Read'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })

    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = makeBootstrap({
      runtimeState: 'Ready',
      operationalReady: true,
      currentUser: session.user,
    })
    runtime.snapshot = makeSnapshot({
      operatingMode: 'Automatic',
      runtimeState: 'Ready',
      operationalReady: true,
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

  it('渲染条码标签台账，展示生产单号、物料、来源、状态、标称/实际重量，且不暴露内部版本或 BoxFlow 字样', async () => {
    const page: BarcodeLabelPage = {
      items: [
        makeBarcodeLabel({
          barcode: 'RF2666612381289',
          workOrderCode: 'WO-20261126-01',
          finishedMaterialCode: 'MAT-FG-001',
          finishedMaterialName: '测试成品A',
          source: 'ExcelImport',
          materialBindingStatus: 'Bound',
          status: 'Created',
          grossWeightKg: 12.5,
          netWeightKg: 12.0,
          weightKg: 12.48,
        }),
        makeBarcodeLabel({
          barcode: 'RF2666612381290',
          workOrderCode: 'WO-20261126-01',
          finishedMaterialCode: null,
          finishedMaterialName: null,
          source: 'LineScan',
          materialBindingStatus: 'Pending',
          status: 'InProgress',
        }),
      ],
      page: 1,
      pageSize: 20,
      total: 2,
      pendingBindingCount: 1,
      boundCount: 1,
      inProgressCount: 1,
      mesConnected: true,
    }

    const wrapper = mountLabelsView({
      labels: vi.fn().mockResolvedValue(page),
      materials: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
    })
    await flushPromises()

    const text = wrapper.text()
    expect(text).toContain('条码标签')
    expect(text).toContain('RF2666612381289')
    expect(text).toContain('WO-20261126-01')
    expect(text).toContain('MAT-FG-001')
    expect(text).toContain('Excel 导入')
    expect(text).toContain('待上机')
    expect(text).toContain('12.480 kg')
    expect(text).toContain('当前有 1 条标签待关联成品物料')
    expect(text).not.toContain('BoxFlow')
    expect(text).not.toContain('box_flow')
  })

  it('判定更新后显示称重不合格，实际剔除后才更新标签状态', async () => {
    const pending = makeBarcodeLabel({ barcode: 'BOX-NG-001', status: 'InProgress', lineStage: 'Weighing' })
    const judged: BarcodeLabel = {
      ...pending,
      lineStage: 'Judged',
      verdict: 'Ng',
      weightKg: 12,
      deviationKg: 2,
    }
    const rejected: BarcodeLabel = { ...judged, lineStage: 'RejectedNg', status: 'Ng' }
    const labels = vi
      .fn()
      .mockResolvedValueOnce({ items: [pending], page: 1, pageSize: 20, total: 1 })
      .mockResolvedValueOnce({ items: [judged], page: 1, pageSize: 20, total: 1 })
      .mockResolvedValue({ items: [rejected], page: 1, pageSize: 20, total: 1 })
    const wrapper = mountLabelsView({
      labels,
      materials: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
    })
    await flushPromises()
    expect(wrapper.get('tbody').text()).not.toContain('称重不合格')

    const runtime = useRuntimeStore()
    runtime.labelProjectionRevision += 1
    await flushPromises()
    await vi.advanceTimersByTimeAsync(250)
    await flushPromises()
    expect(wrapper.get('tbody').text()).toContain('称重不合格')
    expect(wrapper.get('tbody').text()).toContain('作业中')
    expect(wrapper.get('tbody').text()).not.toContain('异常剔除')

    runtime.labelProjectionRevision += 1
    await flushPromises()
    await vi.advanceTimersByTimeAsync(250)
    await flushPromises()
    expect(wrapper.get('tbody').text()).toContain('称重不合格')
    expect(wrapper.get('tbody').text()).toContain('异常剔除')
  })

  it('支持手动新增条码标签并提交 Label.Create 命令', async () => {
    const submitMock = vi.fn().mockResolvedValue({ commandId: 'cmd-1', state: 'Completed' })
    const wrapper = mountLabelsView(
      {
        labels: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 20, total: 0 }),
        materials: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
      },
      submitMock,
    )
    await flushPromises()

    const createBtn = wrapper.findAll('button').find((b) => b.text().includes('新增标签'))
    expect(createBtn).toBeDefined()
    await createBtn!.trigger('click')

    const inputs = wrapper.findAll('.modal-card input')
    await inputs[0]!.setValue('BAR-NEW-001')
    await inputs[1]!.setValue('WO-009')
    await inputs[2]!.setValue('MAT-FG-009')

    const confirmBtn = wrapper.findAll('.modal-footer button').find((b) => b.text().includes('确认新增'))
    await confirmBtn!.trigger('click')
    await flushPromises()

    expect(submitMock).toHaveBeenCalledWith(
      'Label.Create',
      expect.objectContaining({
        payload: expect.objectContaining({
          barcode: 'BAR-NEW-001',
          workOrderCode: 'WO-009',
          finishedMaterialCode: 'MAT-FG-009',
        }),
      }),
    )
  })

  it('支持从 MES 查询生产单条码标签并在离线时展示受控降级提示', async () => {
    const previewMock = vi.fn().mockResolvedValue({
      success: false,
      statusCode: 503,
      message: 'MES 集成未启用，请在系统配置中开启 Mes.Integration.Enabled。',
      items: [],
    })
    const wrapper = mountLabelsView({
      labels: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 20, total: 0 }),
      materials: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
      previewMesWorkOrderLabels: previewMock,
    })
    await flushPromises()

    const mesBtn = wrapper.findAll('button').find((b) => b.text().includes('从 MES 获取'))
    await mesBtn!.trigger('click')

    const woInput = wrapper.find('.mes-query-bar input')
    await woInput.setValue('WO-MES-001')
    const queryBtn = wrapper.find('.mes-query-bar button')
    await queryBtn.trigger('click')
    await flushPromises()

    expect(previewMock).toHaveBeenCalledWith('WO-MES-001')
    expect(wrapper.text()).toContain('MES 集成未启用')
  })

  it('支持在模态弹窗中关联成品物料并提交 Label.BindMaterial 命令', async () => {
    const submitMock = vi.fn().mockResolvedValue({ commandId: 'cmd-bind-1', state: 'Completed' })
    const pendingLabel = makeBarcodeLabel({
      barcode: 'BAR-PENDING-001',
      materialBindingStatus: 'Pending',
      status: 'Created',
    })
    const wrapper = mountLabelsView(
      {
        labels: vi.fn().mockResolvedValue({
          items: [pendingLabel],
          page: 1,
          pageSize: 20,
          total: 1,
          pendingBindingCount: 1,
          boundCount: 0,
          inProgressCount: 0,
          mesConnected: true,
        }),
        materials: vi.fn().mockResolvedValue({
          items: [
            {
              id: 'mat-1',
              code: 'MAT-FG-888',
              name: '测试成品物料',
              spec: '500g*24袋',
              kind: 'FinishedGoods',
              status: 'Active',
              dimensionsMm: { length: 400, width: 300, height: 200 },
              unitOfMeasure: '箱',
              barcode: null,
              gtin: null,
              tareWeightKg: 0.5,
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
              version: 1,
              createdAt: '2026-01-01T00:00:00Z',
              updatedAt: '2026-01-01T00:00:00Z',
            },
          ],
          page: 1,
          pageSize: 200,
          total: 1,
        }),
      },
      submitMock,
    )
    await flushPromises()

    const bindBtn = wrapper.findAll('.row-actions button').find((b) => b.text().includes('关联物料'))
    expect(bindBtn).toBeDefined()
    await bindBtn!.trigger('click')

    // 验证弹窗弹出，包含条码与上下文信息
    expect(wrapper.find('.modal-card--sm').exists()).toBe(true)
    expect(wrapper.text()).toContain('关联成品物料')
    expect(wrapper.text()).toContain('BAR-PENDING-001')

    // 选择物料
    const select = wrapper.find('.bind-select')
    await select.setValue('MAT-FG-888')
    await flushPromises()

    expect(wrapper.text()).toContain('已匹配物料')
    expect(wrapper.text()).toContain('测试成品物料')

    const confirmBtn = wrapper.findAll('.modal-footer button').find((b) => b.text().includes('确认关联'))
    expect(confirmBtn).toBeDefined()
    await confirmBtn!.trigger('click')
    await flushPromises()

    expect(submitMock).toHaveBeenCalledWith(
      'Label.BindMaterial',
      expect.objectContaining({
        payload: expect.objectContaining({
          barcode: 'BAR-PENDING-001',
          finishedMaterialCode: 'MAT-FG-888',
        }),
      }),
    )
  })

  it('点击「删除」按钮弹出模态弹窗，默认执行软删除（作废），提交 physicalDelete: false', async () => {
    const page: BarcodeLabelPage = {
      items: [
        makeBarcodeLabel({
          barcode: 'BAR-NORMAL-001',
          status: 'Created',
          lineStage: 'Idle',
        }),
      ],
      page: 1,
      pageSize: 20,
      total: 1,
      pendingBindingCount: 0,
      boundCount: 1,
      inProgressCount: 0,
      mesConnected: false,
    }

    const submitMock = vi.fn().mockResolvedValue({
      commandId: 'cmd-del-01',
      currentState: 'Completed',
      state: 'Completed',
    })

    const wrapper = mountLabelsView(
      {
        labels: vi.fn().mockResolvedValue(page),
      },
      submitMock,
    )
    await flushPromises()

    const deleteBtn = wrapper.findAll('.row-actions button').find((b) => b.text().includes('删除'))
    expect(deleteBtn).toBeDefined()
    await deleteBtn!.trigger('click')
    await flushPromises()

    expect(wrapper.text()).toContain('删除条码标签')
    expect(wrapper.text()).toContain('软删除（置为已作废，默认推荐）')
    expect(wrapper.text()).toContain('物理删除（彻底抹除）')

    // 默认软删除
    const confirmBtn = wrapper
      .findAll('.modal-footer button')
      .find((b) => b.text().includes('确认软删除（作废）'))
    expect(confirmBtn).toBeDefined()
    await confirmBtn!.trigger('click')
    await flushPromises()

    expect(submitMock).toHaveBeenCalledWith(
      'Label.Remove',
      expect.objectContaining({
        payload: expect.objectContaining({
          barcode: 'BAR-NORMAL-001',
          physicalDelete: false,
        }),
      }),
    )
  })

  it('在删除弹窗中切换为物理删除模式，展示高危警示横幅，提交 physicalDelete: true', async () => {
    const page: BarcodeLabelPage = {
      items: [
        makeBarcodeLabel({
          barcode: 'BAR-DELETE-002',
          status: 'Created',
          lineStage: 'Idle',
        }),
      ],
      page: 1,
      pageSize: 20,
      total: 1,
      pendingBindingCount: 0,
      boundCount: 1,
      inProgressCount: 0,
      mesConnected: false,
    }

    const submitMock = vi.fn().mockResolvedValue({
      commandId: 'cmd-del-02',
      currentState: 'Completed',
      state: 'Completed',
    })

    const wrapper = mountLabelsView(
      {
        labels: vi.fn().mockResolvedValue(page),
      },
      submitMock,
    )
    await flushPromises()

    const deleteBtn = wrapper.findAll('.row-actions button').find((b) => b.text().includes('删除'))
    await deleteBtn!.trigger('click')
    await flushPromises()

    // 切换到物理删除单选
    const physicalRadio = wrapper
      .findAll('input[type="radio"]')
      .find((r) => (r.element as HTMLInputElement).value === 'physical')
    expect(physicalRadio).toBeDefined()
    await physicalRadio!.setValue(true)
    await flushPromises()

    expect(wrapper.text()).toContain('高危操作警告：')
    expect(wrapper.text()).toContain('确认彻底物理删除')

    const confirmPhysicalBtn = wrapper
      .findAll('.modal-footer button')
      .find((b) => b.text().includes('确认彻底物理删除'))
    expect(confirmPhysicalBtn).toBeDefined()
    await confirmPhysicalBtn!.trigger('click')
    await flushPromises()

    expect(submitMock).toHaveBeenCalledWith(
      'Label.Remove',
      expect.objectContaining({
        payload: expect.objectContaining({
          barcode: 'BAR-DELETE-002',
          physicalDelete: true,
        }),
      }),
    )
  })

  it('对处于 Voided 已作废状态的标签，点击删除时弹窗智能默认选中物理删除模式', async () => {
    const page: BarcodeLabelPage = {
      items: [
        makeBarcodeLabel({
          barcode: 'BAR-VOIDED-003',
          status: 'Voided',
          lineStage: 'Idle',
        }),
      ],
      page: 1,
      pageSize: 20,
      total: 1,
      pendingBindingCount: 0,
      boundCount: 0,
      inProgressCount: 0,
      mesConnected: false,
    }

    const wrapper = mountLabelsView({
      labels: vi.fn().mockResolvedValue(page),
    })
    await flushPromises()

    const deleteBtn = wrapper.findAll('.row-actions button').find((b) => b.text().includes('删除'))
    expect(deleteBtn).toBeDefined()
    await deleteBtn!.trigger('click')
    await flushPromises()

    // 验证自动默认选中物理删除
    expect(wrapper.text()).toContain('高危操作警告：')
    const confirmBtn = wrapper
      .findAll('.modal-footer button')
      .find((b) => b.text().includes('确认彻底物理删除'))
    expect(confirmBtn).toBeDefined()
  })

  it('ExcelImportModal 在导入成功关闭并再次打开时，自动清空上一次的残留文件与预览数据', async () => {
    const submitMock = vi.fn().mockResolvedValue({
      commandId: 'cmd-imp-01',
      currentState: 'Completed',
      state: 'Completed',
    })
    const labelsMock = vi.fn().mockResolvedValue({
      items: [],
      page: 1,
      pageSize: 20,
      total: 0,
      pendingBindingCount: 0,
      boundCount: 0,
      inProgressCount: 0,
      mesConnected: false,
    })

    const wrapper = mountLabelsView({ labels: labelsMock }, submitMock)
    await flushPromises()

    const importBtn = wrapper.findAll('.page-actions button').find((b) => b.text().includes('导入 Excel'))
    expect(importBtn).toBeDefined()
    await importBtn!.trigger('click')
    await flushPromises()

    // 模拟通过 ExcelImportModal 确认导入
    const modal = wrapper.findComponent({ name: 'ExcelImportModal' })
    expect(modal.exists()).toBe(true)
    await modal.vm.$emit('confirm', [
      {
        barcode: 'BAR-IMP-999',
        finishedMaterialCode: 'MAT-FG-001',
        workOrderCode: 'WO-001',
        grossWeightKg: 10,
        netWeightKg: 9.5,
        measuredWeightKg: 10,
        remark: '测试导入',
      },
    ])
    await flushPromises()

    // 导入完成后应关闭弹窗并刷新列表
    expect(modal.props('open')).toBe(false)
    expect(labelsMock.mock.calls.length).toBeGreaterThanOrEqual(2)

    // 再次点击导入按钮打开，应无旧数据残留
    await importBtn!.trigger('click')
    await flushPromises()
    expect(modal.props('open')).toBe(true)
    expect(wrapper.text()).toContain('尚未选择文件')
    expect(wrapper.text()).toContain('确认导入 (0)')
  })

  it('支持表头全选当前页可删除条码（自动排除机械手搬运中行）并提交 Label.BatchRemove 批量软删除', async () => {
    const page: BarcodeLabelPage = {
      items: [
        makeBarcodeLabel({ barcode: 'BAR-B-01', status: 'Created', lineStage: 'Idle' }),
        makeBarcodeLabel({ barcode: 'BAR-B-02', status: 'Created', lineStage: 'Idle' }),
        makeBarcodeLabel({ barcode: 'BAR-B-ROBOT', status: 'InProgress', lineStage: 'HeldByRobot' }),
      ],
      page: 1,
      pageSize: 20,
      total: 3,
      pendingBindingCount: 0,
      boundCount: 3,
      inProgressCount: 1,
      mesConnected: false,
    }

    const submitMock = vi.fn().mockResolvedValue({
      commandId: 'cmd-batch-del-01',
      currentState: 'Completed',
      state: 'Completed',
    })

    const wrapper = mountLabelsView({ labels: vi.fn().mockResolvedValue(page) }, submitMock)
    await flushPromises()

    // 勾选表头全选复选框
    const headerCheckbox = wrapper.find('thead input[type="checkbox"]')
    expect(headerCheckbox.exists()).toBe(true)
    await headerCheckbox.setValue(true)
    await flushPromises()

    // 应仅选中 2 条允许删除的条码（自动跳过 HeldByRobot 行）
    expect(wrapper.text()).toContain('已选 2 项')
    const batchBtn = wrapper.findAll('.selection-bar button').find((b) => b.text().includes('批量删除 (2)'))
    expect(batchBtn).toBeDefined()
    await batchBtn!.trigger('click')
    await flushPromises()

    expect(wrapper.text()).toContain('批量删除条码标签 (2 条)')
    const confirmBtn = wrapper
      .findAll('.modal-footer button')
      .find((b) => b.text().includes('确认批量软删除 (2 条)'))
    expect(confirmBtn).toBeDefined()
    await confirmBtn!.trigger('click')
    await flushPromises()

    expect(submitMock).toHaveBeenCalledWith(
      'Label.BatchRemove',
      expect.objectContaining({
        payload: expect.objectContaining({
          barcodes: ['BAR-B-01', 'BAR-B-02'],
          physicalDelete: false,
        }),
      }),
    )
  })

  it('批量勾选均处于 Voided 已作废状态的条码时，弹窗智能默认选中物理删除模式并提交 physicalDelete: true', async () => {
    const page: BarcodeLabelPage = {
      items: [
        makeBarcodeLabel({ barcode: 'BAR-V-01', status: 'Voided', lineStage: 'Idle' }),
        makeBarcodeLabel({ barcode: 'BAR-V-02', status: 'Voided', lineStage: 'Idle' }),
      ],
      page: 1,
      pageSize: 20,
      total: 2,
      pendingBindingCount: 0,
      boundCount: 0,
      inProgressCount: 0,
      mesConnected: false,
    }

    const submitMock = vi.fn().mockResolvedValue({
      commandId: 'cmd-batch-del-02',
      currentState: 'Completed',
      state: 'Completed',
    })

    const wrapper = mountLabelsView({ labels: vi.fn().mockResolvedValue(page) }, submitMock)
    await flushPromises()

    await wrapper.find('thead input[type="checkbox"]').setValue(true)
    await flushPromises()

    const batchBtn = wrapper.findAll('.selection-bar button').find((b) => b.text().includes('批量删除 (2)'))
    await batchBtn!.trigger('click')
    await flushPromises()

    expect(wrapper.text()).toContain('高危操作警告：')
    const confirmPhysicalBtn = wrapper
      .findAll('.modal-footer button')
      .find((b) => b.text().includes('确认彻底物理删除 (2 条)'))
    expect(confirmPhysicalBtn).toBeDefined()
    await confirmPhysicalBtn!.trigger('click')
    await flushPromises()

    expect(submitMock).toHaveBeenCalledWith(
      'Label.BatchRemove',
      expect.objectContaining({
        payload: expect.objectContaining({
          barcodes: ['BAR-V-01', 'BAR-V-02'],
          physicalDelete: true,
        }),
      }),
    )
  })

  function mountLabelsView(
    queryOverrides: Record<string, unknown>,
    submitImpl: ReturnType<typeof vi.fn> = vi.fn().mockResolvedValue({}),
  ): VueWrapper {
    const services = {
      query: {
        labels:
          queryOverrides.labels ?? vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 20, total: 0 }),
        materials:
          queryOverrides.materials ??
          vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
        previewMesWorkOrderLabels: queryOverrides.previewMesWorkOrderLabels ?? vi.fn(),
      },
      auth: {
        refreshAntiforgery: vi.fn().mockResolvedValue({
          headerName: 'X-XSRF-TOKEN',
          requestToken: 'test-antiforgery-token',
        }),
      },
      commands: {
        submit: submitImpl,
      },
    } as unknown as AppServices

    activeWrapper = mount(LabelsView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: services,
        },
      },
    })
    return activeWrapper
  }
})

function makeBarcodeLabel(overrides: Partial<BarcodeLabel> = {}): BarcodeLabel {
  return {
    barcode: 'BAR-001',
    workOrderCode: null,
    finishedMaterialCode: null,
    finishedMaterialName: null,
    producedAt: null,
    grossWeightKg: null,
    netWeightKg: null,
    weightKg: null,
    remark: null,
    source: 'Manual',
    materialBindingStatus: 'Pending',
    status: 'Created',
    lineStage: 'Idle',
    mesSyncedAt: null,
    batchId: null,
    recipeVersionId: null,
    recipeCode: null,
    weightUnit: null,
    weightQuality: 'Unknown',
    weightFreshness: 'Unknown',
    weightStable: false,
    weightObservedAt: null,
    nominalPackedUnitWeightKg: null,
    deviationKg: null,
    deviationPercent: null,
    verdict: null,
    judgmentReason: null,
    policyVersion: null,
    route: null,
    routingPolicyVersion: null,
    routedAt: null,
    blockedReason: null,
    blockDetail: null,
    createdBy: null,
    createdAt: timestamp,
    identifiedAt: null,
    updatedAt: timestamp,
    endedAt: null,
    version: 1,
    ...overrides,
  }
}
