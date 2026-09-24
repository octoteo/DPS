import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import MaterialsView from '@/modules/materials/MaterialsView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'

describe('MaterialsView', () => {
  let pinia: ReturnType<typeof createPinia>

  beforeEach(() => {
    vi.useFakeTimers()
    pinia = createPinia()
    setActivePinia(pinia)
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
    const submit = wrapper.findAll('button').find((button) => button.text().includes('提交 Command'))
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
      items: [],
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
    expect(wrapper.text()).toContain('生产批次引用')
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
