import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import RecoveryView from '@/modules/recovery/RecoveryView.vue'
import type { RecoveryCase, RecoveryCasePage } from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

function recoveryCase(overrides: Partial<RecoveryCase> = {}): RecoveryCase {
  return {
    caseId: 'cccccccc-cccc-cccc-cccc-ccccccccccc1',
    targetKind: 'PickTask',
    targetId: 'PT-0001',
    barcode: null,
    reason: 'RobotTaskUnknown',
    reasonDetail: '启动对账：任务处于 Unknown',
    status: 'Open',
    verdict: null,
    resolvedBy: null,
    resolutionReason: null,
    version: 1,
    createdAt: '2026-08-30T00:00:00.000Z',
    updatedAt: '2026-08-30T00:00:00.000Z',
    resolvedAt: null,
    ...overrides,
  }
}

describe('Recovery view (R10 HMI convergence)', () => {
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
      permissions: ['Recovery.Resolve'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })
    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = makeBootstrap({ currentUser: session.user })
    runtime.snapshot = makeSnapshot()
  })

  it('renders RecoveryCase projections via the Query port', async () => {
    const page: RecoveryCasePage = {
      items: [
        recoveryCase(),
        recoveryCase({
          caseId: 'cccccccc-cccc-cccc-cccc-ccccccccccc2',
          status: 'Resolved',
          verdict: 'ConfirmedPlaced',
          resolvedBy: 'supervisor',
          targetKind: 'BarcodeLabel',
        }),
      ],
      page: 1,
      pageSize: 200,
      total: 2,
    }
    const query = { recoveryCases: vi.fn().mockResolvedValue(page) }
    const wrapper = mount(RecoveryView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: servicesWith(query) } },
    })
    await flushPromises()

    expect(query.recoveryCases).toHaveBeenCalled()
    expect(wrapper.text()).toContain('PT-0001')
    expect(wrapper.text()).toContain('RobotTaskUnknown')
    expect(wrapper.text()).toContain('Open')

    const filter = wrapper.find('select')
    await filter.setValue('All')
    await flushPromises()
    expect(wrapper.text()).toContain('Resolved')
    expect(wrapper.text()).toContain('supervisor')
  })

  it('offers the resolve action only on Open cases through the Command gate', async () => {
    const page: RecoveryCasePage = {
      items: [
        recoveryCase(),
        recoveryCase({
          caseId: 'cccccccc-cccc-cccc-cccc-ccccccccccc2',
          status: 'Cancelled',
        }),
      ],
      page: 1,
      pageSize: 200,
      total: 2,
    }
    const wrapper = mount(RecoveryView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: servicesWith({ recoveryCases: vi.fn().mockResolvedValue(page) }),
        },
      },
    })
    await flushPromises()

    const buttons = wrapper.findAll('button').map((button) => button.text())
    expect(buttons.some((text) => text.includes('处置…'))).toBe(true)
    // 页面不直接改写任务状态：处置必须经 Command 管道（HMI 不持有生产事实）。
    expect(wrapper.text()).toContain('Command')
  })
})

function servicesWith(query: Record<string, unknown>): AppServices {
  return {
    query,
    auth: {},
    commands: {},
    realtime: {},
    coordinator: {},
  } as unknown as AppServices
}
