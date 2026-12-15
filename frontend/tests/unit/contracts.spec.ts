import { describe, expect, it } from 'vitest'
import {
  BootstrapResponseSchema,
  CommandAuditItemSchema,
  PalletCycleSchema,
  PalletCycleStatusSchema,
  RealtimeEnvelopeSchema,
  RuntimeSnapshotSchema,
  RuntimeObservabilitySchema,
} from '@/contracts/schemas'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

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

  it('accepts a strict PalletStationChanged envelope', () => {
    const metadata = {
      serverEpoch: 'EPOCH-TEST-1',
      snapshotVersion: 11,
      occurredAt: '2026-08-28T00:00:01.000Z',
    }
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
          isEnabled: true,
          isPalletPresent: true,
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

  it('accepts the Deleted PalletCycle status together with remark and deletion fields', () => {
    expect(PalletCycleStatusSchema.parse('Deleted')).toBe('Deleted')
    expect(PalletCycleStatusSchema.safeParse('Archived').success).toBe(false)

    const deletedCycle = {
      palletCycleId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
      palletStationId: 'A101',
      finishedMaterialCode: 'SIM-FG-001',
      finishedMaterialName: '模拟成品',
      recipeVersionId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
      recipe: {
        recipeVersionId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
        recipeId: 'cccccccc-cccc-cccc-cccc-cccccccccccc',
        recipeRevision: 1,
        recipeVersion: 1,
        recipeCode: 'SIM-RCP-001',
        recipeName: '模拟配方',
        finishedMaterialId: 'dddddddd-dddd-dddd-dddd-dddddddddddd',
        finishedMaterialVersion: 1,
        finishedMaterialCode: 'SIM-FG-001',
        packagingMaterialId: 'eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee',
        packagingMaterialVersion: 1,
        packagingMaterialCode: 'SIM-PKG-001',
        layerCount: 1,
        totalBoxes: 1,
        nominalPackedUnitWeightKg: 10,
        contentHash: 'a'.repeat(64),
        ruleSetVersion: 'recipe-rules/2.0.0',
        positions: [],
        packagingMaterialLengthMm: 400,
        packagingMaterialWidthMm: 300,
        packagingMaterialHeightMm: 250,
      },
      status: 'Deleted',
      totalPlacedCount: 0,
      currentLayer: 0,
      currentLayerCount: 1,
      placements: [],
      startedBy: 'operator',
      clearReason: null,
      clearedBy: null,
      clearDeviceResult: null,
      version: 2,
      startedAt: timestamp,
      updatedAt: timestamp,
      endedAt: null,
      clearedAt: null,
      documentNo: 'PO202612140001',
      businessDate: '2026-12-14',
      palletId: '00000000-0000-0000-0000-000000000299',
      palletCode: 'PLT-1210',
      palletName: '标准木托盘',
      palletLengthMm: 1200,
      palletWidthMm: 1000,
      palletHeightMm: 150,
      palletMaxLoadKg: 1500,
      remark: '操作员备注',
      deletedAt: timestamp,
      deletedBy: 'operator',
      deleteReason: '误开单',
    }

    const parsed = PalletCycleSchema.parse(deletedCycle)
    expect(parsed.status).toBe('Deleted')
    expect(parsed.remark).toBe('操作员备注')
    expect(parsed.deletedAt).toBe(timestamp)
    expect(parsed.deletedBy).toBe('operator')
    expect(parsed.deleteReason).toBe('误开单')
    expect(PalletCycleSchema.safeParse({ ...deletedCycle, status: 'Archived' }).success).toBe(false)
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
