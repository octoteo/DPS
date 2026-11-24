import { describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import RuntimeStatusRail from '@/components/RuntimeStatusRail.vue'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

describe('RuntimeStatusRail', () => {
  it('keeps required runtime facts visible and renders absent device contracts as Unknown', () => {
    const wrapper = mount(RuntimeStatusRail, {
      props: {
        bootstrap: makeBootstrap({ operationalReady: false }),
        snapshot: makeSnapshot({
          operationalReady: false,
          operationalDisabledReasons: ['PLC quality is Stale'],
          devices: [
            {
              deviceId: 'ROBOT-01',
              runtimeState: 'Ready',
              quality: 'Good',
              freshness: 'Fresh',
              sourceTimestamp: timestamp,
              receivedAt: timestamp,
              connectionEpoch: 2,
              version: 3,
              disabledReason: null,
            },
          ],
        }),
        clientState: 'Stale',
        displayName: 'Line Operator',
        roles: ['Operator'],
        now: new Date(timestamp),
        locale: 'zh-CN',
        hmiReleaseId: 'test-release',
      },
    })

    const text = wrapper.text()
    expect(text).toContain('模式 / 状态')
    expect(text).toContain('模式 自动')
    expect(text).toContain('状态 就绪')
    const modeStateCell = wrapper.find('.runtime-rail__cell--mode')
    expect(modeStateCell.attributes('title')).toBe('模式: 自动 (Automatic) · 状态: 就绪 (Ready)')
    expect(text).toContain('服务 就绪')
    expect(text).toContain('运行 阻断')
    expect(text).toContain('机器人 1')
    expect(text).toContain('就绪 · 优良/实时')
    expect(text).toContain('机器人 2')
    expect(text).toContain('主输送线')
    expect(text).toContain('读码器 1')
    expect(text).toContain('读码器 2')
    expect(text).toContain('称重机')
    expect(text).toContain('未知 · 未知')
    expect(text).toContain('通信链路')
    expect(text).toContain('数据滞后')
    expect(text).toContain('Vtest-release')
    expect(wrapper.find('.runtime-rail__cell--release').attributes('title')).toBe(
      'Server test-release; HMI test-release',
    )
    expect(text).toContain('Line Operator')
    expect(text).toContain('Operator')
    expect(wrapper.get('time').attributes('datetime')).toBe(new Date(timestamp).toISOString())
  })

  it('does not infer a device state from an unrelated logical device', () => {
    const wrapper = mount(RuntimeStatusRail, {
      props: {
        bootstrap: makeBootstrap(),
        snapshot: makeSnapshot({
          devices: [
            {
              deviceId: 'CONVEYOR-01',
              runtimeState: 'Connected',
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
        displayName: 'Engineer',
        roles: ['Engineer'],
        now: new Date(timestamp),
        locale: 'en-US',
        hmiReleaseId: 'test-release',
      },
    })

    const robot1Cell = wrapper.findAll('.runtime-rail__cell--device')[0]
    expect(robot1Cell?.text()).toContain('ROBOT 1')
    expect(robot1Cell?.text()).toContain('Unknown · Unknown')
    expect(robot1Cell?.text()).not.toContain('Connected')

    const conveyorCell = wrapper.findAll('.runtime-rail__cell--device')[2]
    expect(conveyorCell?.text()).toContain('CONVEYOR')
    expect(conveyorCell?.text()).toContain('Connected')
  })

  it('emits toggle-diagnostics when clicking interactive cells like readiness, device, or comm', async () => {
    const wrapper = mount(RuntimeStatusRail, {
      props: {
        bootstrap: makeBootstrap(),
        snapshot: makeSnapshot(),
        clientState: 'Live',
        displayName: 'Operator',
        roles: ['Operator'],
        now: new Date(timestamp),
        locale: 'zh-CN',
        hmiReleaseId: 'test-release',
      },
    })

    const readinessCell = wrapper.find('.runtime-rail__cell--readiness')
    await readinessCell.trigger('click')
    expect(wrapper.emitted('toggle-diagnostics')).toHaveLength(1)

    const commCell = wrapper.find('.runtime-rail__cell--comm')
    await commCell.trigger('click')
    expect(wrapper.emitted('toggle-diagnostics')).toHaveLength(2)

    const deviceCell = wrapper.findAll('.runtime-rail__cell--device')[0]
    await deviceCell?.trigger('click')
    expect(wrapper.emitted('toggle-diagnostics')).toHaveLength(3)
  })
})
