import { describe, expect, it, vi, beforeEach, afterEach } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { useDeviceHealthStore } from '@/stores/device-health.store'
import type { QueryPort } from '@/api/query-client'
import type { RuntimeObservability } from '@/contracts/observability'

const mockObservability: RuntimeObservability = {
  serverEpoch: 'epoch-health-1',
  snapshotVersion: 1,
  lastStreamSeq: 10,
  generatedAt: '2026-09-29T12:00:00.000Z',
  operatingMode: 'Automatic',
  runtimeState: 'Ready',
  serviceReady: true,
  operationalReady: true,
  disabledReasons: [],
  dpsDatabase: { schemaVersion: '0024', writable: true, disabledReason: null },
  identityDatabase: { schemaVersion: 'identity-01', writable: true, disabledReason: null },
  realtimeDelivery: {
    ready: true,
    lastSuccessfulCycleAt: '2026-09-29T12:00:00.000Z',
    lastAttemptAt: '2026-09-29T12:00:00.000Z',
    consecutiveFailures: 0,
    lastBatchSize: 10,
    lastBatchSaturated: false,
    disabledReason: null,
  },
  process: {
    startedAt: '2026-09-29T10:00:00.000Z',
    uptime: '02:00:00',
    workingSetBytes: 1024 * 1024 * 50,
    managedHeapBytes: 1024 * 1024 * 10,
    threadCount: 16,
  },
}

describe('useDeviceHealthStore', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.useFakeTimers()
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  it('deduplicates concurrent poll calls using Single Flight pattern', async () => {
    const store = useDeviceHealthStore()
    let calls = 0

    const mockQueryPort = {
      runtimeObservability: vi.fn().mockImplementation(async () => {
        calls++
        await new Promise((r) => setTimeout(r, 50))
        return mockObservability
      }),
    } as unknown as QueryPort

    const p1 = store.poll(mockQueryPort)
    const p2 = store.poll(mockQueryPort)

    vi.advanceTimersByTime(50)
    const [r1, r2] = await Promise.all([p1, p2])

    expect(calls).toBe(1)
    expect(r1).toEqual(mockObservability)
    expect(r2).toEqual(mockObservability)
    expect(store.isStale).toBe(false)
    expect(store.serverEpoch).toBe('epoch-health-1')
  })

  it('marks store as stale after 15 seconds', async () => {
    const store = useDeviceHealthStore()
    const mockQueryPort = {
      runtimeObservability: vi.fn().mockResolvedValue(mockObservability),
    } as unknown as QueryPort

    await store.poll(mockQueryPort)
    expect(store.isStale).toBe(false)

    // 前进 14.9 秒仍有效
    vi.advanceTimersByTime(14900)
    expect(store.isStale).toBe(false)

    // 前进到 15 秒失鲜
    vi.advanceTimersByTime(200)
    expect(store.isStale).toBe(true)
  })

  it('resets state and cancels staleness timer upon session exit', async () => {
    const store = useDeviceHealthStore()
    const mockQueryPort = {
      runtimeObservability: vi.fn().mockResolvedValue(mockObservability),
    } as unknown as QueryPort

    await store.poll(mockQueryPort)
    expect(store.hasData).toBe(true)
    expect(store.isStale).toBe(false)

    store.reset()

    expect(store.summary).toBeNull()
    expect(store.hasData).toBe(false)
    expect(store.isStale).toBe(true)
    expect(store.serverEpoch).toBeNull()
  })

  it('detects serverEpoch drift and refreshes cursor', async () => {
    const store = useDeviceHealthStore()
    const mockQueryPort = {
      runtimeObservability: vi
        .fn()
        .mockResolvedValueOnce(mockObservability)
        .mockResolvedValueOnce({
          ...mockObservability,
          serverEpoch: 'epoch-health-2',
        }),
    } as unknown as QueryPort

    await store.poll(mockQueryPort)
    expect(store.serverEpoch).toBe('epoch-health-1')

    await store.poll(mockQueryPort)
    expect(store.serverEpoch).toBe('epoch-health-2')
  })
})
