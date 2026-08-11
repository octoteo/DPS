import { describe, expect, it } from 'vitest'
import type { ZodType } from 'zod'
import { CommandClient } from '@/api/command-client'
import type { HttpPort } from '@/api/http-client'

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
    const client = new CommandClient(http)
    const request = {
      commandId: 'CMD-TEST-1',
      clientTimestamp: '2026-08-11T00:00:00.000Z',
      payload: { target: 'P01' },
    }

    const first = await client.submit('PreparePalletChange', request)
    const second = await client.submit('PreparePalletChange', request)
    expect(second).toEqual(first)
    expect(http.calls).toBe(1)
  })

  it('rejects reuse of a CommandId for a different intent', async () => {
    const client = new CommandClient(new FakeHttp())
    await client.submit('PreparePalletChange', {
      commandId: 'CMD-TEST-1',
      clientTimestamp: '2026-08-11T00:00:00.000Z',
      payload: { target: 'P01' },
    })
    await expect(
      client.submit('PreparePalletChange', {
        commandId: 'CMD-TEST-1',
        clientTimestamp: '2026-08-11T00:00:00.000Z',
        payload: { target: 'P02' },
      }),
    ).rejects.toThrow('cannot be reused')
  })

  it('allows the same CommandId and intent to be retried after an ambiguous rejection', async () => {
    const http = new FakeHttp()
    http.failuresRemaining = 1
    const client = new CommandClient(http)
    const request = {
      commandId: 'CMD-RETRY-1',
      clientTimestamp: '2026-08-11T00:00:00.000Z',
      payload: { target: 'P01' },
    }

    await expect(client.submit('PreparePalletChange', request)).rejects.toThrow('Ambiguous transport failure')
    await expect(client.submit('PreparePalletChange', request)).resolves.toMatchObject({
      commandId: 'CMD-TEST-1',
    })
    expect(http.calls).toBe(2)
  })
})
