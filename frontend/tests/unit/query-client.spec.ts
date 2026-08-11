import { describe, expect, it } from 'vitest'
import type { ZodType } from 'zod'
import type { HttpPort } from '@/api/http-client'
import { QueryClient } from '@/api/query-client'

class RecordingHttp implements HttpPort {
  readonly paths: string[] = []

  request<T>(path: `/${string}`, schema: ZodType<T>): Promise<T> {
    this.paths.push(path)
    return Promise.resolve(
      schema.parse({
        apiContractVersion: __CONTRACT_VERSION__,
        realtimeContractVersion: __CONTRACT_VERSION__,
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
      }),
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

  it('does not request Server endpoints whose Contract is still planned', async () => {
    const http = new RecordingHttp()
    const client = new QueryClient(http)

    await expect(client.materials()).rejects.toMatchObject({
      code: 'QueryContractNotImplemented',
      queryType: 'MaterialList',
    })
    await expect(client.recipes()).rejects.toMatchObject({
      code: 'QueryContractNotImplemented',
      queryType: 'RecipeList',
    })
    expect(http.paths).toEqual([])
  })
})
