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
      apiContractVersion: __CONTRACT_VERSION__,
      realtimeContractVersion: __CONTRACT_VERSION__,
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
})

function material() {
  return {
    id: 'material-1',
    version: 1,
    code: 'FG-01',
    name: 'Finished Goods',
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
