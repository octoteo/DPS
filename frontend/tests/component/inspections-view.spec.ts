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

  it('shows Chinese verdicts and the original judgment basis in read-only details', async () => {
    const flows = [
      boxFlowWeighted({ lineStage: 'Weighed', verdict: 'Continue' }),
      boxFlowWeighted({
        barcode: 'BOX-0002',
        lineStage: 'Judged',
        verdict: 'Ng',
        weightKg: 12,
        deviationKg: 2,
        deviationPercent: 20,
        judgmentReason: 'Weight 12 kg deviates 20% from nominal 10 kg and exceeds ±5% per policy test.',
      }),
      boxFlow({ barcode: 'BOX-0003', lineStage: 'Blocked', blockedReason: 'WeightPolicyUnconfigured' }),
      boxFlow({ barcode: 'BOX-0004', lineStage: 'RejectedNg', status: 'Voided', verdict: 'Ng' }),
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
    expect(wrapper.text()).toContain('称重合格')
    expect(wrapper.text()).toContain('称重不合格')
    expect(wrapper.text()).toContain('称重无法判定')
    expect(wrapper.text()).toContain('未配置称重规则')
    expect(wrapper.text()).toContain('已作废')
    expect(wrapper.text()).not.toContain('WeightPolicy-V1')
    expect(wrapper.text()).not.toContain('RejectedNg')

    const details = wrapper.get('button[aria-label="称重不合格，查看称重详情"]')
    await details.trigger('click')
    await flushPromises()
    const dialog = document.querySelector<HTMLDialogElement>('dialog')
    expect(dialog?.textContent).toContain('实测重量12 kg')
    expect(dialog?.textContent).toContain('判定基准10 kg')
    expect(dialog?.textContent).toContain('+2 kg（+20%）')
    expect(dialog?.textContent).toContain('超出允许偏差 ±5%')
    wrapper.unmount()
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
    expect(wrapper.text()).toContain('纸箱过站记录')
  })
})

function boxFlow(overrides: Partial<BarcodeLabel>): BarcodeLabel {
  return {
    barcode: 'BOX-0001',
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
    reservedPalletStationId: null,
    targetBoxSequence: null,
    pickStationBlockDetail: null,
    pickStationBlockReason: null,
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
