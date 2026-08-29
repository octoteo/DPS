import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import ControlAuthorityView from '@/modules/control/ControlAuthorityView.vue'
import type { ControlLeaseState } from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

function leaseState(overrides: Partial<ControlLeaseState> = {}): ControlLeaseState {
  return {
    lease: {
      leaseId: 'dddddddd-dddd-dddd-dddd-dddddddddddd',
      target: 'production-control',
      ownerUserId: 'owner-1',
      status: 'Held',
      lastHeartbeatAt: '2026-08-30T00:00:02.000Z',
      endedAt: null,
      version: 1,
    },
    remoteControlEnabled: true,
    heartbeatTimeoutSeconds: 15,
    generatedAt: '2026-08-30T00:00:03.000Z',
    ...overrides,
  }
}

describe('Control authority view (R10 HMI convergence)', () => {
  let pinia: ReturnType<typeof createPinia>

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    const session = useSessionStore()
    session.replaceUser({
      userId: 'owner-1',
      userName: 'owner',
      displayName: 'Owner',
      roles: ['Operator'],
      permissions: ['Production.Control'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })
    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = makeBootstrap({ currentUser: session.user })
    runtime.snapshot = makeSnapshot({ operatingMode: 'Manual' })
  })

  it('renders the control authority projection via the Query port', async () => {
    const query = { controlLease: vi.fn().mockResolvedValue(leaseState()) }
    const wrapper = mount(ControlAuthorityView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: servicesWith(query) } },
    })
    await flushPromises()

    expect(query.controlLease).toHaveBeenCalled()
    expect(wrapper.text()).toContain('owner-1')
    expect(wrapper.text()).toContain('Held')
    expect(wrapper.text()).toContain('Enabled')
    // 展示用到期时间来自 Server 投影（lastHeartbeat + heartbeatTimeout），Dead-man 判定权在 Server。
    expect(wrapper.text()).toContain('2026-08-30T00:00:17.000Z')
  })

  it('shows an empty projection with no lease and disabled policy', async () => {
    const query = {
      controlLease: vi.fn().mockResolvedValue(leaseState({ lease: null, remoteControlEnabled: false })),
    }
    const wrapper = mount(ControlAuthorityView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: servicesWith(query) } },
    })
    await flushPromises()

    expect(wrapper.text()).toContain('无有效 Lease')
    expect(wrapper.text()).toContain('Disabled')
  })

  it('does not put a client terminal id into any command payload (SEC-017)', async () => {
    const submit = vi.fn().mockResolvedValue({
      commandId: 'cmd-1',
      correlationId: 'corr-1',
      currentState: 'Completed',
      version: 1,
      acceptedAt: '2026-08-30T00:00:04.000Z',
    })
    const get = vi.fn().mockResolvedValue({
      commandId: 'cmd-1',
      commandType: 'ControlLease.Heartbeat',
      state: 'Completed',
      version: 1,
      createdAt: '2026-08-30T00:00:04.000Z',
      updatedAt: '2026-08-30T00:00:04.000Z',
      correlationId: 'corr-1',
      failureCode: null,
      failureDetail: null,
    })
    const services = {
      query: { controlLease: vi.fn().mockResolvedValue(leaseState()) },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit, get },
      realtime: {},
      coordinator: {},
    } as unknown as AppServices
    const wrapper = mount(ControlAuthorityView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    const heartbeatButton = wrapper.findAll('button').find((button) => button.text().includes('心跳续约'))
    if (!heartbeatButton) throw new Error('heartbeat button not rendered')
    await heartbeatButton.trigger('click')
    await flushPromises()

    expect(submit).toHaveBeenCalledTimes(1)
    const [commandType, request] = submit.mock.calls[0] as [string, { payload: unknown }]
    expect(commandType).toBe('ControlLease.Heartbeat')
    expect(JSON.stringify(request.payload)).not.toContain('terminalId')
    expect(JSON.stringify(request.payload)).not.toContain('clientTerminalId')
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
