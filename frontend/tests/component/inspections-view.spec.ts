import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import InspectionsView from '@/modules/inspection/InspectionsView.vue'
import type { BarcodeLabel } from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

describe('S1 inspection BarcodeLabel projection', () => {
  let pinia: ReturnType<typeof createPinia>

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    const session = useSessionStore()
    session.replaceUser({
      userId: 'operator-1',
      userName: 'operator',
      displayName: 'Operator',
      roles: ['Operator'],
      permissions: ['Inspection.Read'],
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

  it('renders weight, deviation, policy version and judgment basis per box (INS-011)', async () => {
    const flows = [
      boxFlowWeighted({ lineStage: 'Weighed', verdict: 'Continue' }),
      boxFlowWeighted({ lineStage: 'RejectedNg', verdict: 'Ng' }),
      boxFlow({ lineStage: 'Blocked', blockedReason: 'WeightPolicyUnconfigured' }),
    ]
    const services = servicesWith({
      labels: vi.fn().mockResolvedValue({ items: flows, page: 1, pageSize: 200, total: 3 }),
    })
    const wrapper = mount(InspectionsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    expect(wrapper.text()).toContain('BOX-0001')
    expect(wrapper.text()).toContain('1.05 kg')
    expect(wrapper.text()).toContain('+2.4%')
    expect(wrapper.text()).toContain('WeightPolicy-V1')
    expect(wrapper.text()).toContain('Weighed')
    expect(wrapper.text()).toContain('RejectedNg')
    expect(wrapper.text()).toContain('WeightPolicyUnconfigured')
    expect(wrapper.text()).toContain('S1 检测')
  })

  it('keeps the view read-only: no command buttons are offered on the S1 page', async () => {
    const services = servicesWith({
      labels: vi
        .fn()
        .mockResolvedValue({ items: [boxFlow({ lineStage: 'Blocked' })], page: 1, pageSize: 200, total: 1 }),
    })
    const wrapper = mount(InspectionsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    const buttons = wrapper.findAll('button').filter((button) => button.attributes('disabled') === undefined)
    expect(wrapper.findComponent({ name: 'IndustrialPagination' }).exists()).toBe(true)
    expect(buttons).toHaveLength(0)
    expect(wrapper.text()).toContain('fail-closed')
  })
})

function boxFlow(overrides: Partial<BarcodeLabel>): BarcodeLabel {
  return {
    barcode: 'BOX-0001',
    batchId: 'batch-1',
    workOrderCode: 'WO-001',
    finishedMaterialCode: 'MAT-001',
    finishedMaterialName: '测试成品',
    producedAt: null,
    remark: null,
    source: 'LineScan',
    status: 'InProgress',
    mesSyncedAt: null,
    recipeVersionId: '01950000-0000-7000-8000-000000000001',
    recipeCode: 'RCP-001',
    createdBy: null,
    createdAt: timestamp,
    grossWeightKg: null,
    netWeightKg: null,
    materialBindingStatus: 'Bound',
    lineStage: 'Identified',
    version: 1,
    route: null,
    routingPolicyVersion: null,
    
    routedAt: null,
    weightKg: null,
    weightUnit: null,
    weightQuality: 'Unknown',
    weightFreshness: 'Unknown',
    weightStable: false,
    weightObservedAt: null,
    nominalPackedUnitWeightKg: 1.025,
    deviationKg: null,
    deviationPercent: null,
    verdict: null,
    judgmentReason: null,
    policyVersion: null,
    blockedReason: null,
    blockDetail: null,
    identifiedAt: timestamp,
    updatedAt: timestamp,
    endedAt: null,
    ...overrides,
  }
}

function boxFlowWeighted(overrides: Partial<BarcodeLabel>): BarcodeLabel {
  return boxFlow({
    lineStage: 'Weighing',
    weightKg: 1.05,
    weightUnit: 'kg',
    weightQuality: 'Good',
    weightFreshness: 'Fresh',
    weightStable: true,
    weightObservedAt: timestamp,
    policyVersion: 'WeightPolicy-V1',
    deviationKg: 0.025,
    deviationPercent: 2.4,
    ...overrides,
  })
}

function servicesWith(query: Record<string, unknown>): AppServices {
  return {
    query,
    auth: {},
    commands: {},
    realtime: {},
    coordinator: {},
  } as unknown as AppServices
}
