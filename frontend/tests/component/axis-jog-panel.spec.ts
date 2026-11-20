import { mount } from '@vue/test-utils'
import { describe, expect, it, vi } from 'vitest'
import AxisJogPanel from '@/modules/manual/AxisJogPanel.vue'

describe('AxisJogPanel Component Safety & Jog Mode Interlocks (F-08)', () => {
  const defaultProps = {
    selectedRobotId: 'Robot1',
    emergencyStopActive: false,
    safetyDoorOpen: false,
    servoEnabled: true,
    isManualMode: true,
  }

  it('连续点动模式：按住正转按钮触发 start-jog，松开触发 stop-jog', async () => {
    const wrapper = mount(AxisJogPanel, {
      props: defaultProps,
    })

    const positiveBtn = wrapper.find('.jog-btn--positive')
    expect(positiveBtn.exists()).toBe(true)

    // 1. 模拟按住 (mousedown)
    await positiveBtn.trigger('mousedown')
    const startEvents = wrapper.emitted('start-jog')
    expect(startEvents).toBeTruthy()
    const startPayload = ((startEvents ?? [])[0] as any[])[0] as any
    expect(startPayload.axis).toBe('X1')
    expect(startPayload.direction).toBe('Positive')
    expect(startPayload.isStepJog).toBe(false)

    // 2. 模拟松开 (mouseup)
    await positiveBtn.trigger('mouseup')
    const stopEvents = wrapper.emitted('stop-jog')
    expect(stopEvents).toBeTruthy()
    const stopPayload = ((stopEvents ?? [])[0] as any[])[0] as any
    expect(stopPayload.axis).toBe('X1')
  })

  it('寸动模式：按住触发 start-jog (isStepJog=true)，松开或失焦拦截 stop-jog 以保护 PLC 步进插补', async () => {
    const wrapper = mount(AxisJogPanel, {
      props: defaultProps,
    })

    // 切换到寸动模式
    const stepModeBtn = wrapper.findAll('.seg-pill-btn')[1]
    expect(stepModeBtn).toBeDefined()
    expect(stepModeBtn?.text()).toContain('寸动步进')
    await stepModeBtn?.trigger('click')

    const positiveBtn = wrapper.find('.jog-btn--positive')

    // 1. 触发按住
    await positiveBtn.trigger('mousedown')
    const startEvents = wrapper.emitted('start-jog')
    expect(startEvents).toBeTruthy()
    const startPayload = ((startEvents ?? [])[0] as any[])[0] as any
    expect(startPayload.axis).toBe('X1')
    expect(startPayload.isStepJog).toBe(true)

    // 2. 触发松开：实证验证不发送 stop-jog
    await positiveBtn.trigger('mouseup')
    expect(wrapper.emitted('stop-jog')).toBeUndefined()

    // 3. 模拟全局 mouseup 抬起或失焦，同样不发送 stop-jog
    window.dispatchEvent(new MouseEvent('mouseup'))
    expect(wrapper.emitted('stop-jog')).toBeUndefined()
  })

  it('文案纯正中文化：按钮文本不夹带 JOG+/JOG- 英文字符标签，符合 AGENTS.md 规则 9 和 10', () => {
    const wrapper = mount(AxisJogPanel, {
      props: defaultProps,
    })

    const positiveBtn = wrapper.find('.jog-btn--positive')
    const negativeBtn = wrapper.find('.jog-btn--negative')

    expect(positiveBtn.text()).toContain('长按正向点动')
    expect(negativeBtn.text()).toContain('长按反向点动')

    expect(positiveBtn.text()).not.toContain('(JOG+)')
    expect(negativeBtn.text()).not.toContain('(JOG−)')
  })

  it('连续点动长按期间周期性触发 renew-lease 租约心跳，松开后停止心跳', async () => {
    vi.useFakeTimers()
    try {
      const wrapper = mount(AxisJogPanel, {
        props: defaultProps,
      })

      const positiveBtn = wrapper.find('.jog-btn--positive')
      await positiveBtn.trigger('mousedown')

      // 前进 1000ms
      vi.advanceTimersByTime(1000)
      expect(wrapper.emitted('renew-lease')).toBeTruthy()
      expect(wrapper.emitted('renew-lease')?.length).toBe(1)

      // 再前进 1000ms
      vi.advanceTimersByTime(1000)
      expect(wrapper.emitted('renew-lease')?.length).toBe(2)

      // 松开后停止
      await positiveBtn.trigger('mouseup')
      vi.advanceTimersByTime(2000)
      expect(wrapper.emitted('renew-lease')?.length).toBe(2)
    } finally {
      vi.useRealTimers()
    }
  })
})
