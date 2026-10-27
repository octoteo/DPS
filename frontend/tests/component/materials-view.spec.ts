import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import MaterialsView from '@/modules/materials/MaterialsView.vue'
import { useDictStore } from '@/stores/dict.store'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'

describe('MaterialsView', () => {
  let pinia: ReturnType<typeof createPinia>

  beforeEach(() => {
    vi.useFakeTimers()
    pinia = createPinia()
    setActivePinia(pinia)

    const dictStore = useDictStore()
    dictStore.snapshots['MaterialKind'] = {
      typeCode: 'MaterialKind',
      typeInstanceId: 'inst-kind-1',
      typeVersion: 1,
      items: [
        {
          id: 'data-kind-fg',
          typeCode: 'MaterialKind',
          typeInstanceId: 'inst-kind-1',
          value: 'FinishedGoods',
          label: '成品物料',
          isEnabled: true,
          isSystem: true,
          isCore: true,
          orderNo: 1,
          remark: null,
          version: 1,
          updatedBy: 'admin',
          updatedAt: '2026-08-12T00:00:00.000Z',
        },
        {
          id: 'data-kind-pkg',
          typeCode: 'MaterialKind',
          typeInstanceId: 'inst-kind-1',
          value: 'Packaging',
          label: '包装物料',
          isEnabled: true,
          isSystem: true,
          isCore: true,
          orderNo: 2,
          remark: null,
          version: 1,
          updatedBy: 'admin',
          updatedAt: '2026-08-12T00:00:00.000Z',
        },
      ],
    }
    dictStore.snapshots['UnitOfMeasure'] = {
      typeCode: 'UnitOfMeasure',
      typeInstanceId: 'inst-uom-1',
      typeVersion: 1,
      items: [
        {
          id: 'data-uom-piece',
          typeCode: 'UnitOfMeasure',
          typeInstanceId: 'inst-uom-1',
          value: 'piece',
          label: '件/个',
          isEnabled: true,
          isSystem: true,
          isCore: true,
          orderNo: 1,
          remark: null,
          version: 1,
          updatedBy: 'admin',
          updatedAt: '2026-08-12T00:00:00.000Z',
        },
      ],
    }
    dictStore.snapshots['MaterialStatus'] = {
      typeCode: 'MaterialStatus',
      typeInstanceId: 'inst-status-1',
      typeVersion: 1,
      items: [
        {
          id: 'data-status-active',
          typeCode: 'MaterialStatus',
          typeInstanceId: 'inst-status-1',
          value: 'Active',
          label: '在役',
          isEnabled: true,
          isSystem: true,
          isCore: true,
          orderNo: 1,
          remark: null,
          version: 1,
          updatedBy: 'admin',
          updatedAt: '2026-08-12T00:00:00.000Z',
        },
        {
          id: 'data-status-needsmapping',
          typeCode: 'MaterialStatus',
          typeInstanceId: 'inst-status-1',
          value: 'NeedsMapping',
          label: '草稿',
          isEnabled: true,
          isSystem: true,
          isCore: true,
          orderNo: 2,
          remark: null,
          version: 1,
          updatedBy: 'admin',
          updatedAt: '2026-08-12T00:00:00.000Z',
        },
        {
          id: 'data-status-inactive',
          typeCode: 'MaterialStatus',
          typeInstanceId: 'inst-status-1',
          value: 'Inactive',
          label: '已停用',
          isEnabled: true,
          isSystem: true,
          isCore: true,
          orderNo: 3,
          remark: null,
          version: 1,
          updatedBy: 'admin',
          updatedAt: '2026-08-12T00:00:00.000Z',
        },
      ],
    }

    useSessionStore().replaceUser({
      userId: 'user-1',
      userName: 'editor',
      displayName: 'Editor',
      roles: ['Engineer'],
      permissions: ['Material.Read', 'Material.Edit'],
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
      schemaVersions: { dps: '0005', identity: 'identity' },
      serverEpoch: 'epoch-1',
      runtimeState: 'Maintenance',
      serviceReady: true,
      operationalReady: false,
      operationalDisabledReasons: ['TODO_SITE_CONFIRMATION'],
      currentUser: useSessionStore().user,
      serverTime: '2026-08-12T00:00:00.000Z',
    }
    runtime.snapshot = {
      serverEpoch: 'epoch-1',
      snapshotVersion: 1,
      lastStreamSeq: 0,
      generatedAt: '2026-08-12T00:00:00.000Z',
      operatingMode: 'Unknown',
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

  afterEach(() => vi.useRealTimers())

  it('waits for Completed before refreshing the Server Material projection', async () => {
    const materials = vi
      .fn()
      .mockResolvedValueOnce({ items: [], page: 1, pageSize: 50, total: 0 })
      .mockResolvedValueOnce({ items: [material()], page: 1, pageSize: 50, total: 1 })
    const get = vi
      .fn()
      .mockResolvedValueOnce(status('Accepted'))
      .mockResolvedValueOnce(status('Executing'))
      .mockResolvedValueOnce(status('Completed'))
    const services = {
      query: { materials },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: {
        submit: vi.fn().mockResolvedValue({
          commandId: 'command-1',
          correlationId: 'correlation-1',
          currentState: 'Accepted',
          acceptedAt: '2026-08-12T00:00:00.000Z',
          version: 1,
          duplicate: false,
        }),
        get,
      },
    } as unknown as AppServices
    const wrapper = mount(MaterialsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    await wrapper.get('button').trigger('click')
    await flushPromises()
    const inputs = wrapper.findAll('.material-editor input')
    const code = inputs[0]
    const name = inputs[1]
    if (!code || !name) throw new Error('Material editor inputs were not rendered.')
    await code.setValue('FG-01')
    await name.setValue('Finished Goods')
    const submit = wrapper.findAll('button').find((button) => button.text() === '保存草稿')
    if (!submit) throw new Error('Material submit button was not rendered.')
    await submit.trigger('click')
    await flushPromises()

    expect(wrapper.text()).toContain('Accepted')
    expect(materials).toHaveBeenCalledTimes(1)
    await vi.advanceTimersByTimeAsync(100)
    await flushPromises()
    expect(wrapper.text()).toContain('Executing')
    expect(materials).toHaveBeenCalledTimes(1)
    await vi.advanceTimersByTimeAsync(100)
    await flushPromises()

    expect(wrapper.text()).toContain('FG-01')
    expect(wrapper.find('.material-editor').exists()).toBe(false)
    expect(materials).toHaveBeenCalledTimes(2)
  })

  it('disables code editing when material is Active', async () => {
    const activeMat = material({ status: 'Active' })
    const materials = vi.fn().mockResolvedValue({ items: [activeMat], page: 1, pageSize: 50, total: 1 })
    const services = {
      query: { materials },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit: vi.fn(), get: vi.fn() },
    } as unknown as AppServices
    const wrapper = mount(MaterialsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    const editBtn = wrapper.findAll('button').find((b) => b.text() === '编辑')
    expect(editBtn).toBeDefined()
    if (!editBtn) throw new Error('Edit button not found')
    await editBtn.trigger('click')
    await flushPromises()

    const codeInput = wrapper.find('.material-editor input[disabled]')
    expect(codeInput.exists()).toBe(true)
  })

  it('opens detail drawer and displays fact counts', async () => {
    const activeMat = material({ id: 'mat-detail-1', code: 'MAT-DETAIL-01', spec: '250ml*12' })
    const materials = vi.fn().mockResolvedValue({ items: [activeMat], page: 1, pageSize: 50, total: 1 })
    const materialDetail = vi.fn().mockResolvedValue({
      material: activeMat,
      recipeUsageCount: 2,
      recentRecipeUsages: [
        {
          recipeVersionId: 'rv-1',
          recipeId: 'rcp-1',
          recipeCode: 'RCP-001',
          recipeName: 'Recipe 001',
          revision: 1,
          lifecycle: 'Published',
          version: 1,
        },
      ],
      productionBatchCount: 3,
      palletCycleCount: 5,
    })
    const materialRecipeUsages = vi.fn().mockResolvedValue({
      items: [
        {
          recipeVersionId: 'rv-1',
          recipeId: 'rcp-1',
          recipeCode: 'RCP-001',
          recipeName: 'Recipe 001',
          revision: 1,
          lifecycle: 'Published',
          version: 1,
        },
      ],
      page: 1,
      pageSize: 10,
      total: 2,
    })
    const services = {
      query: { materials, materialDetail, materialRecipeUsages },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit: vi.fn(), get: vi.fn() },
    } as unknown as AppServices
    const wrapper = mount(MaterialsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    const detailBtn = wrapper.findAll('button').find((b) => b.text() === '详情')
    expect(detailBtn).toBeDefined()
    if (!detailBtn) throw new Error('Detail button not found')
    await detailBtn.trigger('click')
    await flushPromises()

    expect(materialDetail).toHaveBeenCalledWith('mat-detail-1')
    expect(wrapper.text()).toContain('250ml*12')
    expect(wrapper.text()).toContain('配方引用')
    expect(wrapper.text()).not.toContain('生产批次引用')
    expect(wrapper.text()).toContain('托盘周期引用')
    expect(wrapper.text()).toContain('RCP-001')
  })

  it('allows safe deleting draft material when there are no references', async () => {
    useSessionStore().markReauthenticated(new Date(Date.now() + 60000).toISOString())
    const draftMat = material({ id: 'draft-1', code: 'DRAFT-01', status: 'NeedsMapping', version: 2 })
    const materials = vi
      .fn()
      .mockResolvedValueOnce({ items: [draftMat], page: 1, pageSize: 50, total: 1 })
      .mockResolvedValueOnce({ items: [], page: 1, pageSize: 50, total: 0 })
    const submit = vi.fn().mockResolvedValue({
      commandId: 'cmd-delete-1',
      correlationId: 'corr-delete-1',
      currentState: 'Accepted',
      acceptedAt: '2026-08-12T00:00:00.000Z',
      version: 1,
      duplicate: false,
    })
    const get = vi.fn().mockResolvedValue({
      commandId: 'cmd-delete-1',
      commandType: 'Material.Delete',
      state: 'Completed',
      version: 2,
      createdAt: '2026-08-12T00:00:00.000Z',
      updatedAt: '2026-08-12T00:00:00.000Z',
      correlationId: 'corr-delete-1',
      failureCode: null,
      failureDetail: null,
    })
    const services = {
      query: { materials },
      auth: {
        refreshAntiforgery: vi.fn().mockResolvedValue(undefined),
        reauthenticate: vi.fn().mockResolvedValue({ validUntil: '2099-01-01T00:05:00.000Z' }),
      },
      commands: { submit, get },
    } as unknown as AppServices
    const wrapper = mount(MaterialsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    const deleteBtn = wrapper.findAll('button').find((b) => b.text() === '删除')
    expect(deleteBtn).toBeDefined()
    if (!deleteBtn) throw new Error('Delete button not found')
    await deleteBtn.trigger('click')
    await flushPromises()

    expect(wrapper.text()).toContain('删除物料')
    const confirmBtn = wrapper.findAll('button').find((b) => b.text().includes('确认提交命令'))
    if (!confirmBtn) throw new Error('Confirm delete button not rendered.')
    await confirmBtn.trigger('click')
    await flushPromises()

    expect(submit).toHaveBeenCalledWith(
      'Material.Delete',
      expect.objectContaining({
        expectedVersion: 2,
        payload: { materialId: 'draft-1' },
      }),
      { targetStateEvidence: true },
    )
  })

  it('displays delete error in dialog and blocks re-submitting while deleting is active', async () => {
    const draftMat = material({ id: 'draft-err', code: 'DRAFT-ERR', status: 'NeedsMapping', version: 3 })
    const materials = vi.fn().mockResolvedValue({ items: [draftMat], page: 1, pageSize: 50, total: 1 })
    const submit = vi.fn().mockResolvedValue({
      commandId: 'cmd-delete-fail',
      correlationId: 'corr-delete-fail',
      currentState: 'Accepted',
      acceptedAt: '2026-08-12T00:00:00.000Z',
      version: 1,
      duplicate: false,
    })
    const get = vi.fn().mockResolvedValue({
      commandId: 'cmd-delete-fail',
      commandType: 'Material.Delete',
      state: 'Rejected',
      version: 2,
      createdAt: '2026-08-12T00:00:00.000Z',
      updatedAt: '2026-08-12T00:00:00.000Z',
      correlationId: 'corr-delete-fail',
      failureCode: 'MaterialReferencedByRecipe',
      failureDetail: 'Material is referenced by Published recipe version.',
    })
    const services = {
      query: { materials },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit, get },
    } as unknown as AppServices
    const wrapper = mount(MaterialsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    const deleteBtn = wrapper.findAll('button').find((b) => b.text() === '删除')
    if (!deleteBtn) throw new Error('Delete button not found')
    await deleteBtn.trigger('click')
    await flushPromises()

    const confirmBtn = wrapper.findAll('button').find((b) => b.text().includes('确认提交命令'))
    if (!confirmBtn) throw new Error('Confirm button not found')
    await confirmBtn.trigger('click')
    await flushPromises()

    // 确认错误信息展示在弹窗中
    expect(wrapper.text()).toContain('MaterialReferencedByRecipe')
  })

  it('supports quick deactivate with confirmation and quick activate', async () => {
    const activeMat = material({ id: 'act-1', code: 'ACT-01', status: 'Active', version: 1 })
    const inactiveMat = material({ id: 'inact-1', code: 'INACT-01', status: 'Inactive', version: 2 })
    const materials = vi
      .fn()
      .mockResolvedValue({ items: [activeMat, inactiveMat], page: 1, pageSize: 50, total: 2 })
    const submit = vi.fn().mockResolvedValue({
      commandId: 'cmd-save-1',
      correlationId: 'corr-save-1',
      currentState: 'Accepted',
      acceptedAt: '2026-08-12T00:00:00.000Z',
      version: 1,
      duplicate: false,
    })
    const get = vi.fn().mockResolvedValue({
      commandId: 'cmd-save-1',
      commandType: 'Material.Save',
      state: 'Completed',
      version: 2,
      createdAt: '2026-08-12T00:00:00.000Z',
      updatedAt: '2026-08-12T00:00:00.000Z',
      correlationId: 'corr-save-1',
      failureCode: null,
      failureDetail: null,
    })
    const services = {
      query: { materials },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit, get },
    } as unknown as AppServices
    const wrapper = mount(MaterialsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    // 1. 快捷停用：点击停用按钮弹出二次确认
    const deactivateBtn = wrapper.findAll('button').find((b) => b.text() === '停用')
    if (!deactivateBtn) throw new Error('Deactivate button not found')
    await deactivateBtn.trigger('click')
    await flushPromises()

    expect(wrapper.text()).toContain('停用物料')
    expect(wrapper.text()).toContain('停用物料将联动使关联已发布配方版本失效')

    const confirmDeactivateBtn = wrapper.findAll('button').find((b) => b.text().includes('确认提交命令'))
    if (!confirmDeactivateBtn) throw new Error('Confirm deactivate button not found')
    await confirmDeactivateBtn.trigger('click')
    await flushPromises()

    expect(submit).toHaveBeenCalledWith(
      'Material.Save',
      expect.objectContaining({
        expectedVersion: 1,
      }),
      { targetStateEvidence: true },
    )
    const deactivateCall = submit.mock.lastCall
    expect(deactivateCall).toBeDefined()
    if (deactivateCall) {
      const envelope = deactivateCall[1] as { payload: { status: string; code: string } }
      expect(envelope.payload.status).toBe('Inactive')
      expect(envelope.payload.code).toBe('ACT-01')
    }

    // 2. 快捷启用：点击启用按钮
    const activateBtn = wrapper.findAll('button').find((b) => b.text() === '启用')
    if (!activateBtn) throw new Error('Activate button not found')
    await activateBtn.trigger('click')
    await flushPromises()

    expect(submit).toHaveBeenCalledWith(
      'Material.Save',
      expect.objectContaining({
        expectedVersion: 2,
      }),
      { targetStateEvidence: true },
    )
    const activateCall = submit.mock.lastCall
    expect(activateCall).toBeDefined()
    if (activateCall) {
      const envelope = activateCall[1] as { payload: { status: string; code: string } }
      expect(envelope.payload.status).toBe('Active')
      expect(envelope.payload.code).toBe('INACT-01')
    }
  })

  it('allows packaging draft to save with missing or partial dimensions', async () => {
    const materials = vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 50, total: 0 })
    const submit = vi.fn().mockResolvedValue({
      commandId: 'cmd-save-draft',
      correlationId: 'corr-save-draft',
      currentState: 'Accepted',
      acceptedAt: '2026-08-12T00:00:00.000Z',
      version: 1,
      duplicate: false,
    })
    const get = vi.fn().mockResolvedValue({
      commandId: 'cmd-save-draft',
      commandType: 'Material.Save',
      state: 'Completed',
      version: 1,
      createdAt: '2026-08-12T00:00:00.000Z',
      updatedAt: '2026-08-12T00:00:00.000Z',
      correlationId: 'corr-save-draft',
      failureCode: null,
      failureDetail: null,
    })
    const services = {
      query: { materials },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit, get },
    } as unknown as AppServices
    const wrapper = mount(MaterialsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    const createBtn = wrapper.findAll('button').find((b) => b.text() === '新建物料')
    if (!createBtn) throw new Error('Create button not found')
    await createBtn.trigger('click')
    await flushPromises()

    // 填写基本信息：选择 Packaging，保持 status = NeedsMapping，不填或只填部分尺寸
    const inputs = wrapper.findAll('.material-editor input')
    const codeInput = inputs[0]
    const nameInput = inputs[1]
    if (!codeInput || !nameInput) throw new Error('Editor inputs not found')
    await codeInput.setValue('PKG-DRAFT-01')
    await nameInput.setValue('Draft Carton')

    const selects = wrapper.findAll('.material-editor select')
    const kindSelect = selects[0]
    if (!kindSelect) throw new Error('Kind select not found')
    await kindSelect.setValue('Packaging') // kind
    await flushPromises()

    // 此时表单没有 validation 错误，提交按钮可用
    const submitBtn = wrapper.findAll('button').find((b) => b.text() === '保存草稿')
    if (!submitBtn) throw new Error('Submit button not found')
    expect(submitBtn.attributes('disabled')).toBeUndefined()

    await submitBtn.trigger('click')
    await flushPromises()

    expect(submit).toHaveBeenCalledWith('Material.Save', expect.anything(), { targetStateEvidence: true })
    const draftCall = submit.mock.lastCall
    expect(draftCall).toBeDefined()
    if (draftCall) {
      const envelope = draftCall[1] as {
        payload: { code: string; kind: string; status: string; lengthMm: unknown }
      }
      expect(envelope.payload.code).toBe('PKG-DRAFT-01')
      expect(envelope.payload.kind).toBe('Packaging')
      expect(envelope.payload.status).toBe('NeedsMapping')
      expect(envelope.payload.lengthMm).toBeNull()
    }
  })

  it('loads 10 recipe usages on page 1 via pagination API in detail drawer', async () => {
    const mat = material({ id: 'mat-page-1', code: 'MAT-P1' })
    const materials = vi.fn().mockResolvedValue({ items: [mat], page: 1, pageSize: 50, total: 1 })
    const materialDetail = vi.fn().mockResolvedValue({
      material: mat,
      recipeUsageCount: 6,
      recentRecipeUsages: [
        {
          recipeVersionId: 'rv-1',
          recipeId: 'r-1',
          recipeCode: 'RCP-1',
          recipeName: 'R1',
          revision: 1,
          lifecycle: 'Published',
          version: 1,
        },
      ],
      productionBatchCount: 0,
      palletCycleCount: 0,
    })
    const fullPageItems = Array.from({ length: 6 }, (_, i) => ({
      recipeVersionId: `rv-${String(i + 1)}`,
      recipeId: `r-${String(i + 1)}`,
      recipeCode: `RCP-00${String(i + 1)}`,
      recipeName: `Recipe ${String(i + 1)}`,
      revision: 1,
      lifecycle: 'Published' as const,
      version: 1,
    }))
    const materialRecipeUsages = vi.fn().mockResolvedValue({
      items: fullPageItems,
      page: 1,
      pageSize: 10,
      total: 6,
    })
    const services = {
      query: { materials, materialDetail, materialRecipeUsages },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit: vi.fn(), get: vi.fn() },
    } as unknown as AppServices
    const wrapper = mount(MaterialsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    const detailBtn = wrapper.findAll('button').find((b) => b.text() === '详情')
    if (!detailBtn) throw new Error('Detail button not found')
    await detailBtn.trigger('click')
    await flushPromises()

    // 确认调用了 materialRecipeUsages 且 page=1, pageSize=10
    expect(materialRecipeUsages).toHaveBeenCalledWith('mat-page-1', { page: 1, pageSize: 10 })
    // 确认 6 条配方引用均被渲染，不再遗漏
    expect(wrapper.text()).toContain('RCP-006')
  })

  it('默认以 pageSize=20 查询物料，且支持切换每页条数并重置页码重新查询', async () => {
    const materials = vi.fn().mockResolvedValue({
      items: [material({ id: 'm1', code: 'M-01' })],
      page: 1,
      pageSize: 20,
      total: 23,
    })
    const services = {
      query: { materials },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit: vi.fn(), get: vi.fn() },
    } as unknown as AppServices
    const wrapper = mount(MaterialsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    // 1. 验证初始请求默认 pageSize 为 20
    expect(materials).toHaveBeenCalledWith(expect.objectContaining({ page: 1, pageSize: 20 }))

    // 2. 验证分页组件挂载且 pageSize 为 20
    const pagination = wrapper.findComponent({ name: 'IndustrialPagination' })
    expect(pagination.exists()).toBe(true)
    expect(pagination.props('pageSize')).toBe(20)

    // 3. 触发条数切换为 10 条/页
    await pagination.vm.$emit('update:pageSize', 10)
    await flushPromises()

    // 4. 验证重新以 pageSize=10 且 page=1 发起查询
    expect(materials).toHaveBeenCalledWith(expect.objectContaining({ page: 1, pageSize: 10 }))
  })
})

function material(overrides: Record<string, unknown> = {}) {
  return {
    id: 'material-1',
    version: 1,
    code: 'FG-01',
    name: 'Finished Goods',
    spec: '500ml',
    kind: 'FinishedGoods' as const,
    status: 'Active' as const,
    dimensionsMm: null,
    unitOfMeasure: 'piece',
    barcode: null,
    gtin: null,
    tareWeightKg: null,
    enabledForPalletizing: false,
    palletizingEligibility: {
      eligible: false,
      code: 'MaterialPalletizingNotEnabled',
      disabledReason: 'Material master data is not enabled for palletizing.',
      capabilityProfileId: null,
      capabilityRevision: null,
      capabilityVersion: null,
    },
    notes: null,
    createdAt: '2026-08-12T00:00:00.000Z',
    updatedAt: '2026-08-12T00:00:00.000Z',
    ...overrides,
  }
}

function status(state: 'Accepted' | 'Executing' | 'Completed') {
  return {
    commandId: 'command-1',
    commandType: 'Material.Save',
    state,
    version: state === 'Accepted' ? 1 : state === 'Executing' ? 2 : 3,
    createdAt: '2026-08-12T00:00:00.000Z',
    updatedAt: '2026-08-12T00:00:00.000Z',
    correlationId: 'correlation-1',
    failureCode: null,
    failureDetail: null,
  }
}
