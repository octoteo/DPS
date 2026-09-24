import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import CapabilitiesView from '@/modules/system/CapabilitiesView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'

describe('CapabilitiesView', () => {
  let pinia: ReturnType<typeof createPinia>

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    useSessionStore().replaceUser({
      userId: 'user-1',
      userName: 'engineer',
      displayName: 'Engineer',
      roles: ['Engineer'],
      permissions: ['System.Read', 'System.Configure', 'Capability.Activate'],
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
      serverTime: '2026-08-13T00:00:00.000Z',
    }
    runtime.snapshot = {
      serverEpoch: 'epoch-1',
      snapshotVersion: 1,
      lastStreamSeq: 0,
      generatedAt: '2026-08-13T00:00:00.000Z',
      operatingMode: 'Automatic',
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

  it('keeps unsigned dimensions unconfigured and exposes disabledReason', async () => {
    const services = servicesWith({
      activeMechanical: null,
      activeOperational: null,
      profiles: [],
      impact: {
        affectedPackagingMaterialCount: 0,
        affectedPublishedRecipeCount: 0,
        recipeEligibilityIntegrationAvailable: false,
        disabledReasons: ['ACTIVE_OPERATIONAL_CAPABILITY_NOT_CONFIGURED'],
      },
    })
    const wrapper = mount(CapabilitiesView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    expect(wrapper.text()).toContain('Unconfigured')
    expect(wrapper.text()).toContain('ACTIVE_OPERATIONAL_CAPABILITY_NOT_CONFIGURED')
    const save = wrapper.findAll('button').find((button) => button.text().includes('保存 Draft'))
    expect(save?.attributes('disabled')).toBeDefined()
    expect(save?.attributes('data-disabled-reason')).toContain('尺寸尚未配置')
  })

  it('shows Server impact and blocks activation outside Manual mode', async () => {
    const draft = {
      id: 'cap-1',
      version: 1,
      scope: 'Mechanical' as const,
      revision: 1,
      dimensionPolicy: 'AxisLocked' as const,
      lengthMm: { minimum: 100, maximum: 500 },
      widthMm: { minimum: 80, maximum: 400 },
      heightMm: { minimum: 50, maximum: 300 },
      lifecycle: 'Draft' as const,
      basedOnProfileId: null,
      basedOnVersion: null,
      reason: 'test only',
      createdBy: 'engineer',
      activatedBy: null,
      createdAt: '2026-08-13T00:00:00.000Z',
      updatedAt: '2026-08-13T00:00:00.000Z',
      activatedAt: null,
      supersededAt: null,
    }
    const services = servicesWith({
      activeMechanical: null,
      activeOperational: null,
      profiles: [draft],
      impact: {
        affectedPackagingMaterialCount: 4,
        affectedPublishedRecipeCount: 0,
        recipeEligibilityIntegrationAvailable: false,
        disabledReasons: ['RECIPE_CAPABILITY_REVALIDATION_NOT_IMPLEMENTED'],
      },
    })
    const wrapper = mount(CapabilitiesView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    expect(wrapper.text()).toContain('RECIPE_CAPABILITY_REVALIDATION_NOT_IMPLEMENTED')
    expect(wrapper.text()).toContain('4')
    const activate = wrapper.findAll('button').find((button) => button.text().includes('激活'))
    expect(activate?.attributes('disabled')).toBeDefined()
    expect(activate?.attributes('data-disabled-reason')).toContain('OperatingMode=Automatic')
  })
})

function servicesWith(
  overview: Awaited<ReturnType<AppServices['query']['capabilityOverview']>>,
): AppServices {
  return {
    query: { capabilityOverview: vi.fn().mockResolvedValue(overview) },
    auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
    commands: { submit: vi.fn(), get: vi.fn() },
  } as unknown as AppServices
}
