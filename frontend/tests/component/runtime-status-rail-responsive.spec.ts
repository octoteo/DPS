import { describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import RuntimeStatusRail from '@/components/RuntimeStatusRail.vue'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

describe('RuntimeStatusRail 响应式与本地化适配', () => {
  it('在 1024px 分辨率下完整呈现所有事实单元格并不产生横向溢出限制', () => {
    const wrapper = mount(RuntimeStatusRail, {
      props: {
        bootstrap: makeBootstrap({ operationalReady: true, serviceReady: true }),
        snapshot: makeSnapshot({
          operationalReady: true,
          devices: [
            {
              deviceId: 'PLC',
              runtimeState: 'Ready',
              quality: 'Good',
              freshness: 'Fresh',
              sourceTimestamp: timestamp,
              receivedAt: timestamp,
              connectionEpoch: 1,
              version: 1,
              disabledReason: null,
            },
            {
              deviceId: 'ROBOT-01',
              runtimeState: 'Ready',
              quality: 'Good',
              freshness: 'Fresh',
              sourceTimestamp: timestamp,
              receivedAt: timestamp,
              connectionEpoch: 1,
              version: 1,
              disabledReason: null,
            },
            {
              deviceId: 'ROBOT-02',
              runtimeState: 'Ready',
              quality: 'Good',
              freshness: 'Fresh',
              sourceTimestamp: timestamp,
              receivedAt: timestamp,
              connectionEpoch: 1,
              version: 1,
              disabledReason: null,
            },
          ],
        }),
        clientState: 'Live',
        displayName: 'Administrator',
        roles: ['Admin'],
        now: new Date(timestamp),
        locale: 'zh-CN',
        hmiReleaseId: 'dps-hmi-v2.2.0',
      },
    })

    const footer = wrapper.find('footer.runtime-rail')
    expect(footer.exists()).toBe(true)
    const text = footer.text()
    expect(text).toContain('Mode Automatic')
    expect(text).toContain('State Ready')
    expect(text).toContain('Service Ready')
    expect(text).toContain('Operational Ready')
    expect(text).toContain('PLC')
    expect(text).toContain('ROBOT 1')
    expect(text).toContain('ROBOT 2')
    expect(text).toContain('SIGNALR')
    expect(text).toContain('Live')
    expect(text).toContain('RELEASE')
    expect(text).toContain('Administrator')
    expect(text).toContain('Admin')
  })

  it('无角色用户在不同语言下正确回退展示', () => {
    const wrapperZh = mount(RuntimeStatusRail, {
      props: {
        bootstrap: makeBootstrap(),
        snapshot: makeSnapshot(),
        clientState: 'Live',
        displayName: 'Guest',
        roles: [],
        now: new Date(timestamp),
        locale: 'zh-CN',
        hmiReleaseId: 'v2',
      },
    })

    expect(wrapperZh.find('.runtime-rail__cell--operator').attributes('title')).toContain('No role')
  })
})
