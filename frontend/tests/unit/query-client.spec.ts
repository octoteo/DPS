import { describe, expect, it } from 'vitest'
import type { ZodType } from 'zod'
import type { HttpPort } from '@/api/http-client'
import { QueryClient } from '@/api/query-client'

class RecordingHttp implements HttpPort {
  readonly paths: string[] = []

  constructor(private readonly response?: unknown) {}

  request<T>(path: `/${string}`, schema: ZodType<T>): Promise<T> {
    this.paths.push(path)
    return Promise.resolve(
      schema.parse(
        this.response ?? {
          apiContractVersion: __API_CONTRACT_VERSION__,
          realtimeContractVersion: __REALTIME_CONTRACT_VERSION__,
          serverReleaseId: __HMI_RELEASE_ID__,
          hmiReleaseId: __HMI_RELEASE_ID__,
          schemaVersions: { dps: '1', identity: '1' },
          serverEpoch: 'EPOCH-QUERY-1',
          runtimeState: 'Maintenance',
          serviceReady: true,
          operationalReady: false,
          operationalDisabledReasons: ['TODO_SITE_CONFIRMATION'],
          currentUser: null,
          serverTime: '2026-08-11T00:00:00.000Z',
        },
      ),
    )
  }
}

describe('Query Client contract gates', () => {
  it('allows an active Query', async () => {
    const http = new RecordingHttp()
    const client = new QueryClient(http)

    await expect(client.bootstrap()).resolves.toMatchObject({ serverEpoch: 'EPOCH-QUERY-1' })
    expect(http.paths).toEqual(['/api/v1/bootstrap'])
  })

  it('requests the active Recipe page Contract', async () => {
    const http = new RecordingHttp({
      items: [
        {
          id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          recipeId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
          revision: 1,
          version: 4,
          code: 'RCP-01',
          name: 'Recipe',
          lifecycle: 'Published',
          finishedMaterialCode: 'FG-01',
          packagingMaterialCode: 'PKG-01',
          layerCount: 2,
          boxesPerLayer: 2,
          totalBoxes: 4,
          nominalPackedUnitWeightKg: 2.5,
          productionEligibility: { status: 'NotEvaluated', reasonCodes: ['SITE-008', 'SITE-009'] },
          contentHash: 'ABCDEF',
          updatedAt: '2026-08-26T00:00:00.000Z',
        },
      ],
      page: 1,
      pageSize: 50,
      total: 1,
    })
    const client = new QueryClient(http)

    await expect(client.recipes({ lifecycle: 'Published', search: ' RCP ' })).resolves.toMatchObject({
      total: 1,
    })
    expect(http.paths).toEqual(['/api/v1/recipes?page=1&pageSize=50&lifecycle=Published&search=RCP'])
  })

  it('requests active Material pages with bounded filters', async () => {
    const http = new RecordingHttp({
      items: [
        {
          id: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          version: 2,
          code: 'PKG-01',
          name: 'Carton',
          kind: 'Packaging',
          status: 'Active',
          dimensionsMm: { length: 100, width: 200, height: 300 },
          unitOfMeasure: 'box',
          barcode: 'BAR-01',
          gtin: null,
          tareWeightKg: null,
          enabledForPalletizing: false,
          palletizingEligibility: {
            eligible: false,
            code: 'MaterialPalletizingNotEnabled',
            disabledReason: 'Material master data is not enabled for palletizing.',
            capabilityProfileId: null,
            capabilityRevision: null,
            capabilityVersion: null,
          },
          notes: null,
          createdAt: '2026-08-12T00:00:00.000Z',
          updatedAt: '2026-08-12T00:01:00.000Z',
          labelFace: 'Right',
        },
      ],
      page: 2,
      pageSize: 200,
      total: 201,
    })
    const client = new QueryClient(http)

    await expect(
      client.materials({ page: 2.9, pageSize: 999, kind: 'Packaging', status: 'Active', search: ' PKG ' }),
    ).resolves.toMatchObject({ page: 2, total: 201 })
    expect(http.paths).toEqual([
      '/api/v1/materials?page=2&pageSize=200&kind=Packaging&status=Active&search=PKG',
    ])
  })

  it('requests Batch and PalletStation production projections through canonical paths', async () => {
    const batchHttp = new RecordingHttp({
      items: [
        {
          batchId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          code: 'BATCH-01',
          recipe: productionSnapshot(),
          plannedQuantity: 20,
          actualQuantity: 0,
          source: 'HMI',
          status: 'Active',
          version: 2,
          createdAt: '2026-08-28T00:00:00.000Z',
          updatedAt: '2026-08-28T00:00:01.000Z',
          startedAt: '2026-08-28T00:00:01.000Z',
          completedAt: null,
        },
      ],
      page: 1,
      pageSize: 200,
      total: 1,
    })
    const batchClient = new QueryClient(batchHttp)
    await expect(batchClient.batches({ status: 'Active', search: ' BATCH ' })).resolves.toMatchObject({
      total: 1,
    })
    expect(batchHttp.paths).toEqual(['/api/v1/batches?page=1&pageSize=50&status=Active&search=BATCH'])

    const palletHttp = new RecordingHttp({
      items: [
        {
          palletStationId: 'P01',
          state: 'Empty',
          stateVersion: 1,
          currentCycle: null,
          blockedReason: null,
          createdAt: '2026-08-28T00:00:00.000Z',
          updatedAt: '2026-08-28T00:00:00.000Z',
        },
      ],
    })
    const palletClient = new QueryClient(palletHttp)
    await expect(palletClient.palletStations()).resolves.toHaveLength(1)
    expect(palletHttp.paths).toEqual(['/api/v1/pallet-stations'])
  })

  it('requests sanitized Command audit history with bounded Server pagination', async () => {
    const http = new RecordingHttp({
      items: [
        {
          commandId: 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
          commandType: 'System.Ping',
          state: 'Completed',
          actorUserId: 'user-1',
          reason: 'diagnostic reason',
          expectedVersion: null,
          version: 3,
          createdAt: '2026-08-11T00:00:00.000Z',
          updatedAt: '2026-08-11T00:00:01.000Z',
          correlationId: 'correlation-1',
          failureCode: null,
        },
      ],
      page: 2,
      pageSize: 200,
      total: 201,
    })
    const client = new QueryClient(http)

    await expect(client.commandAudit({ page: 2.9, pageSize: 999 })).resolves.toMatchObject({
      page: 2,
      total: 201,
    })
    expect(http.paths).toEqual(['/api/v1/audit/commands?page=2&pageSize=200'])
  })

  it('requests MaterialDetail and MaterialRecipeUsages through canonical paths', async () => {
    const detailHttp = new RecordingHttp({
      material: {
        id: '11111111-1111-1111-1111-111111111111',
        version: 1,
        code: 'MAT-01',
        name: 'Material 01',
        spec: '500ml',
        kind: 'FinishedGoods',
        status: 'NeedsMapping',
        dimensionsMm: null,
        lengthMm: null,
        widthMm: null,
        heightMm: null,
        unitOfMeasure: 'piece',
        barcode: null,
        gtin: null,
        tareWeightKg: null,
        enabledForPalletizing: false,
        palletizingEligibility: {
          eligible: false,
          code: 'MaterialPalletizingNotEnabled',
          disabledReason: 'Material master data is not enabled for palletizing.',
          capabilityProfileId: null,
          capabilityRevision: null,
          capabilityVersion: null,
        },
        notes: null,
        createdAt: '2026-08-12T00:00:00.000Z',
        updatedAt: '2026-08-12T00:01:00.000Z',
      },
      recipeUsageCount: 1,
      recentRecipeUsages: [
        {
          recipeVersionId: '22222222-2222-2222-2222-222222222222',
          recipeId: '33333333-3333-3333-3333-333333333333',
          recipeCode: 'RCP-01',
          recipeName: 'Recipe 01',
          revision: 1,
          lifecycle: 'Published',
          version: 1,
        },
      ],
      productionBatchCount: 0,
      palletCycleCount: 0,
    })
    const detailClient = new QueryClient(detailHttp)
    const detail = await detailClient.materialDetail('11111111-1111-1111-1111-111111111111')
    expect(detail.material.spec).toBe('500ml')
    expect(detail.recipeUsageCount).toBe(1)
    expect(detailHttp.paths).toEqual(['/api/v1/materials/11111111-1111-1111-1111-111111111111'])

    const usagesHttp = new RecordingHttp({
      items: [
        {
          recipeVersionId: '22222222-2222-2222-2222-222222222222',
          recipeId: '33333333-3333-3333-3333-333333333333',
          recipeCode: 'RCP-01',
          recipeName: 'Recipe 01',
          revision: 1,
          lifecycle: 'Published',
          version: 1,
        },
      ],
      page: 1,
      pageSize: 20,
      total: 1,
    })
    const usagesClient = new QueryClient(usagesHttp)
    const page = await usagesClient.materialRecipeUsages('11111111-1111-1111-1111-111111111111', {
      page: 1,
      pageSize: 20,
    })
    expect(page.items).toHaveLength(1)
    expect(usagesHttp.paths).toEqual([
      '/api/v1/materials/11111111-1111-1111-1111-111111111111/recipe-usages?page=1&pageSize=20',
    ])
  })

  it('requests the active Runtime Observability Contract', async () => {
    const http = new RecordingHttp({
      serverEpoch: 'epoch-observability-1',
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
        lastSuccessfulCycleAt: '2026-08-12T00:00:00.000Z',
        lastAttemptAt: '2026-08-12T00:00:00.000Z',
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
    })
    const client = new QueryClient(http)

    await expect(client.runtimeObservability()).resolves.toMatchObject({
      serverEpoch: 'epoch-observability-1',
      dpsDatabase: { schemaVersion: '0004' },
    })
    expect(http.paths).toEqual(['/api/v1/observability/runtime'])
  })
})

function productionSnapshot() {
  return {
    recipeVersionId: 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb',
    recipeId: 'cccccccc-cccc-cccc-cccc-cccccccccccc',
    recipeRevision: 1,
    recipeVersion: 4,
    recipeCode: 'RCP-01',
    recipeName: 'Recipe',
    finishedMaterialId: 'dddddddd-dddd-dddd-dddd-dddddddddddd',
    finishedMaterialVersion: 2,
    finishedMaterialCode: 'FG-01',
    packagingMaterialId: 'eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee',
    packagingMaterialVersion: 3,
    packagingMaterialCode: 'PKG-01',
    layerCount: 1,
    totalBoxes: 1,
    nominalPackedUnitWeightKg: 1,
    contentHash: 'ABCDEF',
    ruleSetVersion: 'DPS-RECIPE-RULES-1',
    positions: [
      {
        globalSequence: 1,
        layerNumber: 1,
        placementId: 'ffffffff-ffff-ffff-ffff-ffffffffffff',
        layerSequence: 1,
        xMm: 100,
        yMm: 100,
        zMm: 0,
        rotation: 'Deg0',
        labelFace: 'Front',
      },
    ],
  }
}
