import { describe, expect, it } from 'vitest'
import { BootstrapResponseSchema, RealtimeEnvelopeSchema, RuntimeSnapshotSchema } from '@/contracts/schemas'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

describe('runtime Contract validation', () => {
  it('accepts the current Draft Bootstrap and Snapshot shapes', () => {
    expect(BootstrapResponseSchema.parse(makeBootstrap()).currentUser?.userName).toBe('test-user')
    expect(RuntimeSnapshotSchema.parse(makeSnapshot()).lastStreamSeq).toBe(10)
  })

  it('rejects malformed runtime data and unknown event types', () => {
    const malformedDevice = {
      deviceId: 'PLC-TEST',
      runtimeState: 'Ready',
      quality: 'NOT_A_QUALITY',
      freshness: 'Fresh',
      sourceTimestamp: null,
      receivedAt: null,
      connectionEpoch: 1,
      version: 1,
      disabledReason: null,
    }
    expect(RuntimeSnapshotSchema.safeParse({ ...makeSnapshot(), devices: [malformedDevice] }).success).toBe(
      false,
    )
    expect(
      RealtimeEnvelopeSchema.safeParse({
        serverEpoch: 'EPOCH-TEST-1',
        snapshotVersion: 11,
        streamSeq: 11,
        occurredAt: '2026-08-11T00:00:01.000Z',
        type: 'UnfrozenEvent',
        data: {},
      }).success,
    ).toBe(false)
  })

  it('requires active command truncation metadata to match the projected array', () => {
    expect(
      RuntimeSnapshotSchema.safeParse(makeSnapshot({ activeCommandCount: 1, activeCommandsTruncated: false }))
        .success,
    ).toBe(false)
    expect(
      RuntimeSnapshotSchema.safeParse(makeSnapshot({ activeCommandCount: 1, activeCommandsTruncated: true }))
        .success,
    ).toBe(true)
  })
})
