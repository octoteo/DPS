import { beforeEach, describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import type { CommandAuditItem } from '@/contracts/audit'
import type { RuntimeObservability } from '@/contracts/observability'
import type { PagedResult } from '@/contracts/common'
import type { Material, RecipeSummary } from '@/contracts/domain'
import { RealtimeEnvelopeSchema } from '@/contracts/schemas'
import type { BootstrapResponse, RuntimeSnapshot } from '@/contracts/runtime'
import { RealtimeCoordinator, type RuntimeQueryPort } from '@/realtime/realtime-coordinator'
import type { RealtimeHandlers, RealtimePort } from '@/realtime/realtime-port'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

class FakeQuery implements RuntimeQueryPort {
  bootstrapValue: BootstrapResponse = makeBootstrap()
  snapshotValue: RuntimeSnapshot = makeSnapshot()
  bootstrapCalls = 0
  snapshotCalls = 0

  bootstrap(): Promise<BootstrapResponse> {
    this.bootstrapCalls += 1
    return Promise.resolve(structuredClone(this.bootstrapValue))
  }

  runtimeSnapshot(): Promise<RuntimeSnapshot> {
    this.snapshotCalls += 1
    return Promise.resolve(structuredClone(this.snapshotValue))
  }

  materials(): Promise<PagedResult<Material>> {
    return Promise.resolve({ items: [], page: 1, pageSize: 50, total: 0 })
  }

  recipes(): Promise<PagedResult<RecipeSummary>> {
    return Promise.resolve({ items: [], page: 1, pageSize: 50, total: 0 })
  }

  commandAudit(): Promise<PagedResult<CommandAuditItem>> {
    return Promise.resolve({ items: [], page: 1, pageSize: 50, total: 0 })
  }

  runtimeObservability(): Promise<RuntimeObservability> {
    return Promise.reject(new Error('Not used by RealtimeCoordinator tests.'))
  }
}

class FakeRealtime implements RealtimePort {
  handlers: RealtimeHandlers | null = null
  stateAtConnect: string | null = null
  connectError: Error | null = null
  onConnect: ((handlers: RealtimeHandlers) => void) | null = null

  connect(handlers: RealtimeHandlers): Promise<void> {
    this.handlers = handlers
    this.stateAtConnect = useRuntimeStore().clientState
    if (this.connectError) return Promise.reject(this.connectError)
    this.onConnect?.(handlers)
    return Promise.resolve()
  }

  disconnect(): Promise<void> {
    this.handlers = null
    return Promise.resolve()
  }
}

class DeferredSnapshotQuery extends FakeQuery {
  private resolveRequested!: () => void
  private resolveSnapshot!: (snapshot: RuntimeSnapshot) => void
  readonly snapshotRequested = new Promise<void>((resolve) => {
    this.resolveRequested = resolve
  })
  private readonly deferredSnapshot = new Promise<RuntimeSnapshot>((resolve) => {
    this.resolveSnapshot = resolve
  })

  override runtimeSnapshot(): Promise<RuntimeSnapshot> {
    this.snapshotCalls += 1
    this.resolveRequested()
    return this.deferredSnapshot
  }

  completeSnapshot(): void {
    this.resolveSnapshot(structuredClone(this.snapshotValue))
  }
}

class ReconnectDuringSnapshotQuery extends FakeQuery {
  private resolveFirstRequested!: () => void
  private resolveFirstSnapshot!: (snapshot: RuntimeSnapshot) => void
  readonly firstSnapshotRequested = new Promise<void>((resolve) => {
    this.resolveFirstRequested = resolve
  })
  private readonly firstSnapshot = new Promise<RuntimeSnapshot>((resolve) => {
    this.resolveFirstSnapshot = resolve
  })

  override runtimeSnapshot(): Promise<RuntimeSnapshot> {
    this.snapshotCalls += 1
    if (this.snapshotCalls === 1) {
      this.resolveFirstRequested()
      return this.firstSnapshot
    }
    return Promise.resolve(makeSnapshot({ snapshotVersion: 20, lastStreamSeq: 20 }))
  }

  completeFirstSnapshot(): void {
    this.resolveFirstSnapshot(structuredClone(this.snapshotValue))
  }
}

class RecoveringServiceQuery extends FakeQuery {
  override bootstrap(): Promise<BootstrapResponse> {
    this.bootstrapCalls += 1
    const ready = this.bootstrapCalls > 1
    return Promise.resolve({
      ...structuredClone(this.bootstrapValue),
      serviceReady: ready,
      operationalReady: ready,
      operationalDisabledReasons: ready ? [] : ['RealtimeDeliveryReadFailed'],
    })
  }
}

class TransientServiceFailureQuery extends FakeQuery {
  override bootstrap(): Promise<BootstrapResponse> {
    this.bootstrapCalls += 1
    const ready = this.bootstrapCalls !== 2
    return Promise.resolve({
      ...structuredClone(this.bootstrapValue),
      serviceReady: ready,
      operationalReady: ready,
      operationalDisabledReasons: ready ? [] : ['RealtimeDeliveryPublishFailed'],
    })
  }
}

describe('Realtime Coordinator integration', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('enters Live only after SignalR connects', async () => {
    const realtime = new FakeRealtime()
    const coordinator = new RealtimeCoordinator(new FakeQuery(), realtime)

    await coordinator.start()
    expect(realtime.stateAtConnect).toBe('Resyncing')
    expect(useRuntimeStore().clientState).toBe('Live')
    await coordinator.stop()
  })

  it('clears Session and Runtime when an unexpected Hub close reveals a revoked Session', async () => {
    const query = new FakeQuery()
    const realtime = new FakeRealtime()
    let invalidations = 0
    const coordinator = new RealtimeCoordinator(query, realtime, [], () => {
      invalidations += 1
    })

    await coordinator.start()
    expect(useSessionStore().authenticated).toBe(true)
    query.bootstrapValue = { ...makeBootstrap(), currentUser: null }
    realtime.handlers?.onClosed()

    await vi.waitFor(() => {
      expect(useSessionStore().status).toBe('Anonymous')
    })
    expect(invalidations).toBe(1)
    expect(useRuntimeStore().snapshot).toBeNull()
    expect(useRuntimeStore().bootstrap).toBeNull()
    await coordinator.stop()
  })

  it('drops the Runtime projection when Hub authorization is downgraded', async () => {
    const query = new FakeQuery()
    const realtime = new FakeRealtime()
    let invalidations = 0
    const coordinator = new RealtimeCoordinator(query, realtime, [], () => {
      invalidations += 1
    })

    await coordinator.start()
    const currentUser = makeBootstrap().currentUser
    if (!currentUser) throw new Error('Test Bootstrap must have a user.')
    query.bootstrapValue = {
      ...makeBootstrap(),
      currentUser: {
        ...currentUser,
        permissions: currentUser.permissions.filter((permission) => permission !== 'Production.Read'),
      },
    }
    realtime.handlers?.onClosed()

    await vi.waitFor(() => {
      expect(useSessionStore().hasPermission('Production.Read')).toBe(false)
    })
    expect(invalidations).toBe(0)
    expect(useSessionStore().authenticated).toBe(true)
    expect(useRuntimeStore().snapshot).toBeNull()
    expect(useRuntimeStore().clientState).toBe('Stale')
    await coordinator.stop()
  })

  it('does not connect the Runtime Hub without Production.Read', async () => {
    const query = new FakeQuery()
    const currentUser = query.bootstrapValue.currentUser
    if (!currentUser) throw new Error('Test Bootstrap must have a user.')
    query.bootstrapValue = {
      ...query.bootstrapValue,
      currentUser: { ...currentUser, permissions: ['System.Read'] },
    }
    const realtime = new FakeRealtime()
    const coordinator = new RealtimeCoordinator(query, realtime, [])

    await coordinator.start()

    expect(realtime.handlers).toBeNull()
    expect(query.snapshotCalls).toBe(0)
    expect(useRuntimeStore().snapshot).toBeNull()
    expect(useRuntimeStore().clientState).toBe('Stale')
  })

  it('keeps the projection Stale and performs a bounded Bootstrap retry until ServiceReady', async () => {
    vi.useFakeTimers()
    const query = new RecoveringServiceQuery()
    const realtime = new FakeRealtime()
    const coordinator = new RealtimeCoordinator(query, realtime, [])
    try {
      await coordinator.start()

      expect(query.bootstrapCalls).toBe(1)
      expect(query.snapshotCalls).toBe(0)
      expect(realtime.handlers).toBeNull()
      expect(useRuntimeStore().clientState).toBe('Stale')

      await vi.advanceTimersByTimeAsync(5_000)
      await Promise.resolve()
      await Promise.resolve()

      expect(query.bootstrapCalls).toBe(2)
      expect(query.snapshotCalls).toBe(1)
      expect(useRuntimeStore().clientState).toBe('Live')
    } finally {
      await coordinator.stop()
      vi.useRealTimers()
    }
  })

  it('recovers when ServiceReady becomes false during an already-connected resync', async () => {
    vi.useFakeTimers()
    const query = new TransientServiceFailureQuery()
    const realtime = new FakeRealtime()
    const coordinator = new RealtimeCoordinator(query, realtime, [])
    try {
      await coordinator.start()
      expect(useRuntimeStore().clientState).toBe('Live')

      await expect(coordinator.resync('delivery health probe')).resolves.toBe(false)
      expect(query.bootstrapCalls).toBe(2)
      expect(useRuntimeStore().clientState).toBe('Stale')
      expect(realtime.handlers).toBeNull()

      await vi.advanceTimersByTimeAsync(5_000)
      await Promise.resolve()
      await Promise.resolve()

      expect(query.bootstrapCalls).toBe(3)
      expect(useRuntimeStore().clientState).toBe('Live')
    } finally {
      await coordinator.stop()
      vi.useRealTimers()
    }
  })

  it('replays an event emitted after Hub subscription but before Snapshot completes', async () => {
    const query = new DeferredSnapshotQuery()
    const realtime = new FakeRealtime()
    const coordinator = new RealtimeCoordinator(query, realtime)

    const start = coordinator.start()
    await query.snapshotRequested
    expect(realtime.handlers).not.toBeNull()
    expect(useRuntimeStore().snapshot).toBeNull()
    realtime.handlers?.onEnvelope(
      RealtimeEnvelopeSchema.parse({
        serverEpoch: 'EPOCH-TEST-1',
        snapshotVersion: 11,
        streamSeq: 11,
        occurredAt: '2026-08-11T00:00:01.000Z',
        type: 'CommandStateChanged',
        data: {
          commandId: 'CMD-DURING-SNAPSHOT',
          commandType: 'System.Ping',
          state: 'Executing',
          version: 2,
          correlationId: 'CORR-DURING-SNAPSHOT',
          failureCode: null,
          failureDetail: null,
        },
      }),
    )
    query.completeSnapshot()
    await start

    expect(query.bootstrapCalls).toBe(1)
    expect(query.snapshotCalls).toBe(1)
    expect(useRuntimeStore().clientState).toBe('Live')
    expect(useRuntimeStore().snapshot?.lastStreamSeq).toBe(11)
    expect(useRuntimeStore().snapshot?.activeCommands[0]?.commandId).toBe('CMD-DURING-SNAPSHOT')
    await coordinator.stop()
  })

  it('performs a complete Bootstrap and Snapshot resync after a live stream sequence gap', async () => {
    const query = new FakeQuery()
    const realtime = new FakeRealtime()
    const coordinator = new RealtimeCoordinator(query, realtime)
    await coordinator.start()

    realtime.handlers?.onEnvelope(
      RealtimeEnvelopeSchema.parse({
        serverEpoch: 'EPOCH-TEST-1',
        snapshotVersion: 12,
        streamSeq: 12,
        occurredAt: '2026-08-11T00:00:02.000Z',
        type: 'CommandStateChanged',
        data: {
          commandId: 'CMD-AFTER-GAP',
          commandType: 'Test.Command',
          state: 'Executing',
          version: 1,
          correlationId: 'CORR-AFTER-GAP',
          failureCode: null,
          failureDetail: null,
        },
      }),
    )
    expect(useRuntimeStore().clientState).toBe('Stale')

    query.snapshotValue = makeSnapshot({ snapshotVersion: 12, lastStreamSeq: 12 })
    await vi.waitFor(() => {
      expect(useRuntimeStore().clientState).toBe('Live')
    })

    expect(query.bootstrapCalls).toBe(2)
    expect(query.snapshotCalls).toBe(2)
    expect(useRuntimeStore().snapshot?.lastStreamSeq).toBe(12)
    await coordinator.stop()
  })

  it('clears an old projection when the initial Hub connection fails', async () => {
    const runtime = useRuntimeStore()
    runtime.markResyncing('old projection')
    runtime.acceptBootstrap(makeBootstrap())
    runtime.replaceSnapshot(makeSnapshot())
    runtime.markLive()
    const query = new FakeQuery()
    const realtime = new FakeRealtime()
    realtime.connectError = new Error('Hub unavailable')
    const coordinator = new RealtimeCoordinator(query, realtime)

    await coordinator.start()

    expect(query.bootstrapCalls).toBe(1)
    expect(query.snapshotCalls).toBe(0)
    expect(runtime.snapshot).toBeNull()
    expect(runtime.clientState).toBe('Offline')
  })

  it('cannot become Live from a Snapshot interrupted by transport reconnecting', async () => {
    const query = new ReconnectDuringSnapshotQuery()
    const realtime = new FakeRealtime()
    const coordinator = new RealtimeCoordinator(query, realtime)

    const start = coordinator.start()
    await query.firstSnapshotRequested
    realtime.handlers?.onReconnecting()
    expect(useRuntimeStore().clientState).toBe('Reconnecting')
    realtime.handlers?.onReconnected()
    query.completeFirstSnapshot()
    await start

    await vi.waitFor(() => {
      expect(useRuntimeStore().clientState).toBe('Live')
    })
    expect(query.bootstrapCalls).toBe(2)
    expect(query.snapshotCalls).toBe(2)
    expect(useRuntimeStore().snapshot?.lastStreamSeq).toBe(20)
    await coordinator.stop()
  })

  it('ignores an at-least-once duplicate sequence while Live', async () => {
    const query = new FakeQuery()
    const realtime = new FakeRealtime()
    const coordinator = new RealtimeCoordinator(query, realtime)
    await coordinator.start()

    realtime.handlers?.onEnvelope(
      RealtimeEnvelopeSchema.parse({
        serverEpoch: 'EPOCH-TEST-1',
        snapshotVersion: 10,
        streamSeq: 10,
        occurredAt: '2026-08-11T00:00:01.000Z',
        type: 'CommandStateChanged',
        data: {
          commandId: 'CMD-DUPLICATE',
          commandType: 'System.Ping',
          state: 'Completed',
          version: 3,
          correlationId: 'CORR-DUPLICATE',
          failureCode: null,
          failureDetail: null,
        },
      }),
    )
    await Promise.resolve()

    expect(useRuntimeStore().clientState).toBe('Live')
    expect(useRuntimeStore().snapshot?.lastStreamSeq).toBe(10)
    expect(useRuntimeStore().snapshot?.activeCommands).toHaveLength(0)
    expect(query.bootstrapCalls).toBe(1)
    await coordinator.stop()
  })

  it('does not apply an old buffered stream to the replacement Snapshot', async () => {
    const query = new FakeQuery()
    const realtime = new FakeRealtime()
    const coordinator = new RealtimeCoordinator(query, realtime)
    await coordinator.start()

    realtime.handlers?.onReconnecting()
    realtime.handlers?.onEnvelope(
      RealtimeEnvelopeSchema.parse({
        serverEpoch: 'EPOCH-TEST-1',
        snapshotVersion: 11,
        streamSeq: 11,
        occurredAt: '2026-08-11T00:00:01.000Z',
        type: 'CommandStateChanged',
        data: {
          commandId: 'CMD-OLD',
          commandType: 'Test.Command',
          state: 'Executing',
          version: 1,
          correlationId: 'CORR-OLD',
          failureCode: null,
          failureDetail: null,
        },
      }),
    )

    query.snapshotValue = makeSnapshot({ snapshotVersion: 20, lastStreamSeq: 20 })
    realtime.handlers?.onReconnected()
    await coordinator.resync('test wait')

    expect(useRuntimeStore().clientState).toBe('Live')
    expect(useRuntimeStore().snapshot?.lastStreamSeq).toBe(20)
    expect(useRuntimeStore().snapshot?.activeCommands).toHaveLength(0)
    await coordinator.stop()
  })

  it('does not request Snapshot or connect SignalR before the required password change', async () => {
    const query = new FakeQuery()
    const currentUser = query.bootstrapValue.currentUser
    if (!currentUser) throw new Error('Test Bootstrap must have a user.')
    query.bootstrapValue = makeBootstrap({
      currentUser: { ...currentUser, requiresPasswordChange: true },
    })
    const realtime = new FakeRealtime()
    const coordinator = new RealtimeCoordinator(query, realtime)

    await coordinator.start()

    expect(query.snapshotCalls).toBe(0)
    expect(realtime.handlers).toBeNull()
    expect(useRuntimeStore().clientState).toBe('Stale')
    expect(useRuntimeStore().resyncReason).toContain('首次密码修改')
  })

  it('does not request Snapshot or connect SignalR for a Server-locked Session', async () => {
    const query = new FakeQuery()
    const currentUser = query.bootstrapValue.currentUser
    if (!currentUser) throw new Error('Test Bootstrap must have a user.')
    query.bootstrapValue = makeBootstrap({
      currentUser: { ...currentUser, sessionLocked: true },
    })
    const realtime = new FakeRealtime()
    const coordinator = new RealtimeCoordinator(query, realtime)

    await coordinator.start()

    expect(query.bootstrapCalls).toBe(1)
    expect(query.snapshotCalls).toBe(0)
    expect(realtime.handlers).toBeNull()
    expect(useSessionStore().locked).toBe(true)
    expect(useRuntimeStore().clientState).toBe('Stale')
    expect(useRuntimeStore().resyncReason).toContain('Server 锁定')
  })
})
