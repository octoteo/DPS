import { describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import AuditView from '@/modules/audit/AuditView.vue'

describe('AuditView', () => {
  it('loads sanitized Server pages and navigates without client-side history accumulation', async () => {
    const commandAudit = vi
      .fn()
      .mockResolvedValueOnce({
        items: [item('command-1', 'Completed', 'correlation-1')],
        page: 1,
        pageSize: 50,
        total: 51,
      })
      .mockResolvedValueOnce({
        items: [item('command-21', 'Unknown', 'correlation-51')],
        page: 2,
        pageSize: 50,
        total: 51,
      })
    const services = {
      query: { commandAudit },
    } as unknown as AppServices
    const wrapper = mount(AuditView, {
      global: { provide: { [appServicesKey as symbol]: services } },
    })

    await flushPromises()
    expect(commandAudit).toHaveBeenNthCalledWith(1, { page: 1, pageSize: 20 })
    expect(wrapper.text()).toContain('command-1')
    expect(wrapper.text()).toContain('1–20 / 51')
    expect(wrapper.text()).not.toContain('payload')
    expect(wrapper.text()).not.toContain('raw-device-detail')

    const next = wrapper.findAll('button').find((button) => button.text().includes('下一页'))
    if (!next) throw new Error('Next page button was not rendered.')
    await next.trigger('click')
    await flushPromises()

    expect(commandAudit).toHaveBeenNthCalledWith(2, { page: 2, pageSize: 20 })
    expect(wrapper.text()).toContain('command-21')
    expect(wrapper.text()).not.toContain('command-1')
    expect(wrapper.text()).toContain('21–40 / 51')
    // 第2页共3页，尚未到尾页
  })
})

function item(commandId: string, state: 'Completed' | 'Unknown', correlationId: string) {
  return {
    commandId,
    commandType: 'System.Ping',
    state,
    actorUserId: 'user-1',
    reason: 'diagnostic reason',
    expectedVersion: null,
    version: 3,
    createdAt: '2026-08-11T00:00:00.000Z',
    updatedAt: '2026-08-11T00:00:01.000Z',
    correlationId,
    failureCode: state === 'Unknown' ? 'RequiresReconciliation' : null,
  }
}
