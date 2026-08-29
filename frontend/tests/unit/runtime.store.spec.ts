import { beforeEach, describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { RealtimeEnvelopeSchema } from '@/contracts/schemas'
import { useRuntimeStore } from '@/stores/runtime.store'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

function makeCommandEnvelope(streamSeq = 11, snapshotVersion = 11) {
  return RealtimeEnvelopeSchema.parse({
    serverEpoch: 'EPOCH-TEST-1',
    snapshotVersion,
    streamSeq,
    occurredAt: '2026-08-11T00:00:01.000Z',
    type: 'CommandStateChanged',
    data: {
      commandId: 'CMD-TEST-1',
      commandType: 'Test.Command',
      state: 'Executing',
      version: 2,
      correlationId: 'CORR-TEST-1',
      failureCode: null,
      failureDetail: null,
    },
  })
}

describe('Runtime Projection state machine', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('does not become Live until the coordinator activates the stream', () => {
    const runtime = useRuntimeStore()
    runtime.markResyncing('test')
    expect(runtime.acceptBootstrap(makeBootstrap())).toBe(true)
    runtime.replaceSnapshot(makeSnapshot())
    expect(runtime.clientState).toBe('Resyncing')
    expect(runtime.markLive()).toBe(true)
    expect(runtime.clientState).toBe('Live')
  })

  it('rejects envelopes while resyncing and applies only the next sequence while Live', () => {
    const runtime = useRuntimeStore()
    runtime.markResyncing('test')
    runtime.acceptBootstrap(makeBootstrap())
    runtime.replaceSnapshot(makeSnapshot())
    const envelope = makeCommandEnvelope()

    expect(runtime.applyEnvelope(envelope)).toBe(false)
    runtime.markLive()
    expect(runtime.applyEnvelope(envelope)).toBe(true)
    expect(runtime.snapshot?.activeCommands[0]?.state).toBe('Executing')
    expect(runtime.snapshot?.lastStreamSeq).toBe(11)

    const gap = makeCommandEnvelope(13, 13)
    expect(runtime.applyEnvelope(gap)).toBe(false)
    expect(runtime.snapshot?.lastStreamSeq).toBe(11)
  })

  it('advances the durable cursor and invalidates Recipe projections for Recipe events', () => {
    const runtime = useRuntimeStore()
    runtime.markResyncing('test')
    runtime.acceptBootstrap(makeBootstrap())
    runtime.replaceSnapshot(makeSnapshot())
    runtime.markLive()
    const envelope = RealtimeEnvelopeSchema.parse({
      serverEpoch: 'EPOCH-TEST-1',
      snapshotVersion: 11,
      streamSeq: 11,
      occurredAt: '2026-08-26T00:00:01.000Z',
      type: 'RecipeVersionChanged',
      data: {
        recipeVersionId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        recipeId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
        revision: 2,
        version: 4,
        lifecycle: 'Published',
        productionEligibility: 'NotEvaluated',
        contentHash: 'ABCDEF',
        updatedAt: '2026-08-26T00:00:01.000Z',
      },
    })

    expect(runtime.applyEnvelope(envelope)).toBe(true)
    expect(runtime.recipeProjectionRevision).toBe(1)
    expect(runtime.snapshot?.lastStreamSeq).toBe(11)
    expect(runtime.snapshot?.activeCommands).toEqual([])
  })

  it('invalidates Batch and Pallet projections without embedding business state in the RuntimeSnapshot', () => {
    const runtime = useRuntimeStore()
    runtime.markResyncing('test')
    runtime.acceptBootstrap(makeBootstrap())
    runtime.replaceSnapshot(makeSnapshot())
    runtime.markLive()

    const batch = RealtimeEnvelopeSchema.parse({
      serverEpoch: 'EPOCH-TEST-1',
      snapshotVersion: 11,
      streamSeq: 11,
      occurredAt: '2026-08-28T00:00:01.000Z',
      type: 'BatchChanged',
      data: {
        batchId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
        version: 2,
        status: 'Active',
        actualQuantity: 0,
        changedAt: '2026-08-28T00:00:01.000Z',
      },
    })
    const pallet = RealtimeEnvelopeSchema.parse({
      serverEpoch: 'EPOCH-TEST-1',
      snapshotVersion: 12,
      streamSeq: 12,
      occurredAt: '2026-08-28T00:00:02.000Z',
      type: 'PalletStationChanged',
      data: {
        palletStationId: 'P01',
        stateVersion: 2,
        state: 'Active',
        palletCycleId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
        totalPlacedCount: 0,
        changedAt: '2026-08-28T00:00:02.000Z',
      },
    })

    expect(runtime.applyEnvelope(batch)).toBe(true)
    expect(runtime.applyEnvelope(pallet)).toBe(true)
    expect(runtime.batchProjectionRevision).toBe(1)
    expect(runtime.palletProjectionRevision).toBe(1)
    expect(runtime.snapshot?.lastStreamSeq).toBe(12)
  })

  it('advances Recovery and Control-Authority projection revisions for their events', () => {
    const runtime = useRuntimeStore()
    runtime.markResyncing('test')
    runtime.acceptBootstrap(makeBootstrap())
    runtime.replaceSnapshot(makeSnapshot())
    runtime.markLive()

    const recovery = RealtimeEnvelopeSchema.parse({
      serverEpoch: 'EPOCH-TEST-1',
      snapshotVersion: 11,
      streamSeq: 11,
      occurredAt: '2026-08-30T00:00:01.000Z',
      type: 'RecoveryCaseChanged',
      data: {
        caseId: 'cccccccc-cccc-cccc-cccc-cccccccccccc',
        targetKind: 'PickTask',
        targetId: 'T-001',
        status: 'Open',
        verdict: null,
        changedAt: '2026-08-30T00:00:01.000Z',
      },
    })
    const controlLease = RealtimeEnvelopeSchema.parse({
      serverEpoch: 'EPOCH-TEST-1',
      snapshotVersion: 12,
      streamSeq: 12,
      occurredAt: '2026-08-30T00:00:02.000Z',
      type: 'ControlLeaseChanged',
      data: {
        lease: {
          leaseId: 'dddddddd-dddd-dddd-dddd-dddddddddddd',
          target: 'production-control',
          ownerUserId: 'owner-1',
          status: 'Held',
          lastHeartbeatAt: '2026-08-30T00:00:02.000Z',
          endedAt: null,
          version: 1,
        },
        remoteControlEnabled: null,
        heartbeatTimeoutSeconds: 15,
        changedAt: '2026-08-30T00:00:02.000Z',
      },
    })

    expect(runtime.applyEnvelope(recovery)).toBe(true)
    expect(runtime.recoveryProjectionRevision).toBe(1)
    expect(runtime.applyEnvelope(controlLease)).toBe(true)
    expect(runtime.controlLeaseProjectionRevision).toBe(1)
    expect(runtime.palletProjectionRevision).toBe(0)
    expect(runtime.snapshot?.lastStreamSeq).toBe(12)
  })
})
