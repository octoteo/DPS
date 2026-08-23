import { describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import ObservabilityView from '@/modules/devices/ObservabilityView.vue'

describe('ObservabilityView', () => {
  it('renders distinct HMI, Runtime, Delivery, Database and Process states', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const runtimeObservability = vi.fn().mockResolvedValue({
      serverEpoch: 'epoch-observability-1',
      snapshotVersion: 11,
      lastStreamSeq: 10,
      generatedAt: '2026-08-12T00:00:00.000Z',
      operatingMode: 'Automatic',
      runtimeState: 'Maintenance',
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
        ready: false,
        lastSuccessfulCycleAt: null,
        lastAttemptAt: '2026-08-12T00:00:00.000Z',
        consecutiveFailures: 2,
        lastBatchSize: 128,
        lastBatchSaturated: true,
        disabledReason: 'RealtimeDeliveryPublishFailed',
      },
      process: {
        startedAt: '2026-08-11T23:00:00.000Z',
        uptime: '01:00:00',
        workingSetBytes: 104857600,
        managedHeapBytes: 10485760,
        threadCount: 24,
      },
    })
    const wrapper = mount(ObservabilityView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: { query: { runtimeObservability } } as unknown as AppServices,
        },
      },
    })

    await flushPromises()

    expect(runtimeObservability).toHaveBeenCalledOnce()
    expect(wrapper.text()).toContain('epoch-observability-1')
    expect(wrapper.text()).toContain('RealtimeDeliveryPublishFailed')
    expect(wrapper.text()).toContain('production.db')
    expect(wrapper.text()).toContain('identity.db')
    expect(wrapper.text()).toContain('100.0 MiB')
    expect(wrapper.text()).toContain('TODO_SITE_CONFIRMATION')
    expect(wrapper.text()).not.toContain('connectionString')
    expect(wrapper.text()).not.toContain('databasePath')
  })
})
