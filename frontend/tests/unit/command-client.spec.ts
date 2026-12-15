import { describe, expect, it } from 'vitest'
import type { ZodType } from 'zod'
import { CommandClient } from '@/api/command-client'
import type { HttpPort } from '@/api/http-client'
import type { RuntimeCommandGateContext } from '@/security/command-gates'

class FakeHttp implements HttpPort {
  calls = 0
  failuresRemaining = 0

  request<T>(_path: `/${string}`, schema: ZodType<T>): Promise<T> {
    this.calls += 1
    if (this.failuresRemaining > 0) {
      this.failuresRemaining -= 1
      return Promise.reject(new Error('Ambiguous transport failure'))
    }
    return Promise.resolve(
      schema.parse({
        commandId: 'CMD-TEST-1',
        currentState: 'Requested',
        acceptedAt: '2026-08-11T00:00:00.000Z',
        correlationId: 'CORR-TEST-1',
        version: 1,
        duplicate: false,
      }),
    )
  }
}

describe('Command Client idempotency', () => {
  it('returns the original lifecycle operation for repeated CommandId', async () => {
    const http = new FakeHttp()
    const client = createClient(http)
    const request = {
      commandId: 'CMD-TEST-1',
      clientTimestamp: '2026-08-11T00:00:00.000Z',
      payload: { target: 'P01' },
    }

    const first = await client.submit('System.Ping', request)
    const second = await client.submit('System.Ping', request)
    expect(second).toEqual(first)
    expect(http.calls).toBe(1)
  })

  it('rejects reuse of a CommandId for a different intent', async () => {
    const client = createClient(new FakeHttp())
    await client.submit('System.Ping', {
      commandId: 'CMD-TEST-1',
      clientTimestamp: '2026-08-11T00:00:00.000Z',
      payload: { target: 'P01' },
    })
    await expect(
      client.submit('System.Ping', {
        commandId: 'CMD-TEST-1',
        clientTimestamp: '2026-08-11T00:00:00.000Z',
        payload: { target: 'P02' },
      }),
    ).rejects.toThrow('cannot be reused')
  })

  it('allows the same CommandId and intent to be retried after an ambiguous rejection', async () => {
    const http = new FakeHttp()
    http.failuresRemaining = 1
    const client = createClient(http)
    const request = {
      commandId: 'CMD-RETRY-1',
      clientTimestamp: '2026-08-11T00:00:00.000Z',
      payload: { target: 'P01' },
    }

    await expect(client.submit('System.Ping', request)).rejects.toThrow('Ambiguous transport failure')
    await expect(client.submit('System.Ping', request)).resolves.toMatchObject({
      commandId: 'CMD-TEST-1',
    })
    expect(http.calls).toBe(2)
  })

  it('does not send a planned Command to the network', async () => {
    const http = new FakeHttp()
    const client = createClient(http)

    await expect(
      client.submit('Device.ControlledWrite', {
        commandId: 'CMD-WRITE-1',
        clientTimestamp: '2026-08-11T00:00:00.000Z',
        payload: { deviceId: 'Robot1', pointName: 'TargetCoordX', value: 100 },
      }),
    ).rejects.toMatchObject({
      problem: { code: 'CommandNotImplemented' },
    })
    expect(http.calls).toBe(0)
  })

  it('does not send an active Command while the HMI projection is Stale', async () => {
    const http = new FakeHttp()
    const client = new CommandClient(http, () => ({ ...allowedGateContext(), clientState: 'Stale' }))

    await expect(
      client.submit('System.Ping', {
        commandId: 'CMD-STALE-1',
        clientTimestamp: '2026-08-11T00:00:00.000Z',
        payload: { probe: true },
      }),
    ).rejects.toMatchObject({
      problem: { code: 'RealtimeProjectionNotLive' },
    })
    expect(http.calls).toBe(0)
  })

  it('requires explicit target-state evidence for production order edit and delete commands', async () => {
    const http = new FakeHttp()
    const client = new CommandClient(http, () => ({
      ...allowedGateContext(),
      permissions: ['Pallet.Change'],
      operatingMode: 'Manual',
      runtimeState: 'Maintenance',
      recentReauthenticationSatisfied: true,
    }))

    const updateRequest = {
      commandId: 'CMD-ORDER-UPDATE-1',
      clientTimestamp: '2026-08-11T00:00:00.000Z',
      expectedVersion: 1,
      payload: { palletCycleId: 'cycle-1', remark: '更正备注' },
    }
    await expect(client.submit('Pallet.UpdateOrder', updateRequest)).rejects.toMatchObject({
      problem: { code: 'TargetStateGateNotSatisfied' },
    })
    expect(http.calls).toBe(0)
    await client.submit('Pallet.UpdateOrder', updateRequest, { targetStateEvidence: true })
    expect(http.calls).toBe(1)

    const deleteRequest = {
      commandId: 'CMD-ORDER-DELETE-1',
      clientTimestamp: '2026-08-11T00:00:00.000Z',
      expectedVersion: 1,
      reason: '删除测试单据',
      payload: { palletCycleId: 'cycle-1', physicalDelete: false, reason: '删除测试单据' },
    }
    await expect(client.submit('Pallet.DeleteOrder', deleteRequest)).rejects.toMatchObject({
      problem: { code: 'TargetStateGateNotSatisfied' },
    })
    expect(http.calls).toBe(1)
    await client.submit('Pallet.DeleteOrder', deleteRequest, { targetStateEvidence: true })
    expect(http.calls).toBe(2)
  })

  it('accepts batch deletion with per-entry versions without a top-level expectedVersion', async () => {
    const http = new FakeHttp()
    const client = new CommandClient(http, () => ({
      ...allowedGateContext(),
      permissions: ['Pallet.Change'],
      operatingMode: 'Manual',
      runtimeState: 'Maintenance',
      recentReauthenticationSatisfied: true,
    }))
    const batchRequest = {
      commandId: 'CMD-ORDER-BATCH-DELETE-1',
      clientTimestamp: '2026-08-11T00:00:00.000Z',
      reason: '批量清理测试单据',
      payload: {
        orders: [
          { palletCycleId: 'cycle-1', expectedVersion: 3 },
          { palletCycleId: 'cycle-2', expectedVersion: 5 },
        ],
        physicalDelete: false,
        reason: '批量清理测试单据',
      },
    }
    await expect(client.submit('Pallet.BatchDeleteOrders', batchRequest)).rejects.toMatchObject({
      problem: { code: 'TargetStateGateNotSatisfied' },
    })
    expect(http.calls).toBe(0)
    await client.submit('Pallet.BatchDeleteOrders', batchRequest, { targetStateEvidence: true })
    expect(http.calls).toBe(1)

    await expect(
      client.submit('Pallet.BatchDeleteOrders', {
        ...batchRequest,
        commandId: 'CMD-ORDER-BATCH-DELETE-2',
      }),
    ).rejects.toMatchObject({ problem: { code: 'TargetStateGateNotSatisfied' } })
  })
})

function createClient(http: HttpPort): CommandClient {
  return new CommandClient(http, allowedGateContext)
}

function allowedGateContext(): RuntimeCommandGateContext {
  return {
    permissions: ['System.Read'],
    clientState: 'Live',
    recentReauthenticationSatisfied: false,
    serviceReady: true,
    operationalReady: false,
    operationalDisabledReasons: ['TODO_SITE_CONFIRMATION'],
    operatingMode: 'Unknown',
    runtimeState: 'Maintenance',
  }
}
