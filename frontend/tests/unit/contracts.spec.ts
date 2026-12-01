import { describe, expect, it } from 'vitest'
import {
  BootstrapResponseSchema,
  CommandAuditItemSchema,
  RealtimeEnvelopeSchema,
  RuntimeSnapshotSchema,
  RuntimeObservabilitySchema,
} from '@/contracts/schemas'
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

  it('accepts the strict RecipeVersionChanged envelope', () => {
    expect(
      RealtimeEnvelopeSchema.safeParse({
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
      }).success,
    ).toBe(true)
  })

  it('accepts strict BatchChanged and PalletStationChanged envelopes', () => {
    const metadata = {
      serverEpoch: 'EPOCH-TEST-1',
      snapshotVersion: 11,
      occurredAt: '2026-08-28T00:00:01.000Z',
    }
    expect(
      RealtimeEnvelopeSchema.safeParse({
        ...metadata,
        streamSeq: 11,
        type: 'BatchChanged',
        data: {
          batchId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          version: 2,
          status: 'Active',
          actualQuantity: 0,
          changedAt: metadata.occurredAt,
        },
      }).success,
    ).toBe(true)
    expect(
      RealtimeEnvelopeSchema.safeParse({
        ...metadata,
        streamSeq: 12,
        type: 'PalletStationChanged',
        data: {
          palletStationId: 'P01',
          stateVersion: 2,
          state: 'Active',
          palletCycleId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
          totalPlacedCount: 0,
          changedAt: metadata.occurredAt,
        },
      }).success,
    ).toBe(true)
  })

  it('accepts the strict BarcodeLabelChanged envelope and rejects unknown stage', () => {
    const metadata = {
      serverEpoch: 'EPOCH-TEST-1',
      snapshotVersion: 13,
      occurredAt: '2026-08-29T00:00:01.000Z',
    }
    expect(
      RealtimeEnvelopeSchema.safeParse({
        ...metadata,
        streamSeq: 14,
        type: 'BarcodeLabelChanged',
        data: {
          barcode: 'BOX-0001',
          version: 3,
          status: 'InProgress',
          lineStage: 'Weighed',
          verdict: 'Continue',
          route: 'Upper',
          blockedReason: null,
          changedAt: metadata.occurredAt,
        },
      }).success,
    ).toBe(true)
    expect(
      RealtimeEnvelopeSchema.safeParse({
        ...metadata,
        streamSeq: 15,
        type: 'BarcodeLabelChanged',
        data: {
          barcode: 'BOX-0002',
          version: 1,
          status: 'InProgress',
          lineStage: 'Exploded',
          verdict: null,
          route: null,
          blockedReason: null,
          changedAt: metadata.occurredAt,
        },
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

  it('rejects sensitive fields from the Command audit list Contract', () => {
    const item = {
      commandId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      commandType: 'System.Ping',
      state: 'Completed',
      actorUserId: 'user-1',
      reason: null,
      expectedVersion: null,
      version: 3,
      createdAt: '2026-08-11T00:00:00.000Z',
      updatedAt: '2026-08-11T00:00:01.000Z',
      correlationId: 'correlation-1',
      failureCode: null,
    }
    expect(CommandAuditItemSchema.safeParse(item).success).toBe(true)
    expect(CommandAuditItemSchema.safeParse({ ...item, payloadJson: '{"secret":true}' }).success).toBe(false)
    expect(CommandAuditItemSchema.safeParse({ ...item, failureDetail: 'raw device response' }).success).toBe(
      false,
    )
  })

  it('rejects transport secrets from Runtime Observability', () => {
    const model = {
      serverEpoch: 'epoch-1',
      snapshotVersion: 4,
      lastStreamSeq: 3,
      generatedAt: '2026-08-12T00:00:00.000Z',
      operatingMode: 'Automatic',
      runtimeState: 'Ready',
      serviceReady: true,
      operationalReady: false,
      disabledReasons: ['TODO_SITE_CONFIRMATION'],
      dpsDatabase: { schemaVersion: '0004', writable: true, disabledReason: null },
      identityDatabase: {
        schemaVersion: '20260811021020_PersistedSessions',
        writable: true,
        disabledReason: null,
      },
      realtimeDelivery: {
        ready: true,
        lastSuccessfulCycleAt: null,
        lastAttemptAt: null,
        consecutiveFailures: 0,
        lastBatchSize: 0,
        lastBatchSaturated: false,
        disabledReason: null,
      },
      process: {
        startedAt: '2026-08-12T00:00:00.000Z',
        uptime: '00:05:00',
        workingSetBytes: 1024,
        managedHeapBytes: 512,
        threadCount: 8,
      },
    }
    expect(RuntimeObservabilitySchema.safeParse(model).success).toBe(true)
    expect(RuntimeObservabilitySchema.safeParse({ ...model, databasePath: 'C:/secret/dps.db' }).success).toBe(
      false,
    )
  })
})
