import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import IndustrialToastHost from '@/components/IndustrialToastHost.vue'
import { useToast } from '@/app/use-toast'

describe('IndustrialToastHost 工控视口浮动宿主组件', () => {
  beforeEach(() => {
    vi.useFakeTimers()
    const { clear } = useToast()
    clear()
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('初始状态无 Toast 时不渲染任何卡片', () => {
    const wrapper = mount(IndustrialToastHost)
    expect(wrapper.find('.industrial-toast-host').exists()).toBe(false)
  })

  it('渲染 Toast 卡片，绑定正确的色彩类名与 ARIA 语义', async () => {
    const { success, danger } = useToast()
    const wrapper = mount(IndustrialToastHost)

    success('回待料位指令已下发')
    danger('伺服使能闭锁')
    await flushPromises()

    const cards = wrapper.findAll('.toast-card')
    expect(cards.length).toBe(2)

    // 成功卡片
    expect(cards[0]?.classes()).toContain('toast-card--success')
    expect(cards[0]?.attributes('role')).toBe('status')
    expect(cards[0]?.text()).toContain('回待料位指令已下发')

    // 危险/警报卡片
    expect(cards[1]?.classes()).toContain('toast-card--danger')
    expect(cards[1]?.attributes('role')).toBe('alert')
    expect(cards[1]?.text()).toContain('伺服使能闭锁')
  })

  it('点击关闭按钮可主动移除目标 Toast', async () => {
    const { success } = useToast()
    const wrapper = mount(IndustrialToastHost)

    success('可关闭测试')
    await flushPromises()

    const closeBtn = wrapper.find('.toast-close-btn')
    expect(closeBtn.exists()).toBe(true)

    await closeBtn.trigger('click')
    await flushPromises()

    expect(wrapper.findAll('.toast-card').length).toBe(0)
  })

  it('合并相同消息时正确展示计数徽章 ×2', async () => {
    const { danger } = useToast()
    const wrapper = mount(IndustrialToastHost)

    danger('通信丢包')
    danger('通信丢包')
    await flushPromises()

    const cards = wrapper.findAll('.toast-card')
    expect(cards.length).toBe(1)
    expect(cards[0]?.find('.toast-badge').text()).toBe('×2')
  })
})
