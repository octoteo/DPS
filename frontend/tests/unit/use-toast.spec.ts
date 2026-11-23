import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useToast } from '@/app/use-toast'

describe('useToast 单例状态与工控高可用机制', () => {
  beforeEach(() => {
    vi.useFakeTimers()
    const { clear } = useToast()
    clear()
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('正确添加 Toast 并支持 success / warning / danger / info 快捷方法', () => {
    const { toasts, success, warning, danger, info } = useToast()

    success('操作成功')
    expect(toasts.value.length).toBe(1)
    expect(toasts.value[0]?.message).toBe('操作成功')
    expect(toasts.value[0]?.tone).toBe('success')

    warning('注意限位')
    expect(toasts.value.length).toBe(2)
    expect(toasts.value[1]?.tone).toBe('warning')

    danger('急停触发')
    expect(toasts.value.length).toBe(3)
    expect(toasts.value[2]?.tone).toBe('danger')

    info('设备在线')
    // 由于最大 3 条熔断，第 1 条被顶出，此时最新条目为 info
    expect(toasts.value.length).toBe(3)
    expect(toasts.value[2]?.tone).toBe('info')
  })

  it('默认 4000ms 后自动消退并清理队列', () => {
    const { toasts, show } = useToast()

    show('自动消退测试', { durationMs: 2000 })
    expect(toasts.value.length).toBe(1)

    // 前进 1999ms，依然存在
    vi.advanceTimersByTime(1999)
    expect(toasts.value.length).toBe(1)

    // 前进 1ms 到达 2000ms，自动移除
    vi.advanceTimersByTime(1)
    expect(toasts.value.length).toBe(0)
  })

  it('手动 dismiss 立即移除 Toast 并清理计时器', () => {
    const { toasts, show, dismiss } = useToast()

    const id = show('手动关闭测试', { durationMs: 5000 })
    expect(toasts.value.length).toBe(1)

    dismiss(id)
    expect(toasts.value.length).toBe(0)

    // 即使定时器走完也不会引发异常
    vi.advanceTimersByTime(5000)
    expect(toasts.value.length).toBe(0)
  })

  it('同质消息突发洪峰防爆合并 (Coalescing)：连续触发相同消息时 count 自增且队列不膨胀', () => {
    const { toasts, show } = useToast()

    show('点位写入超时', { tone: 'danger' })
    show('点位写入超时', { tone: 'danger' })
    show('点位写入超时', { tone: 'danger' })

    // 队列长度严格保持为 1，count 累加至 3
    expect(toasts.value.length).toBe(1)
    expect(toasts.value[0]?.count).toBe(3)
    expect(toasts.value[0]?.message).toBe('点位写入超时')
  })

  it('容量熔断 (Capacity Hard Cap)：超过 3 条时自动以 FIFO 挤出最早一条', () => {
    const { toasts, show } = useToast()

    show('消息 1', { durationMs: 0 })
    show('消息 2', { durationMs: 0 })
    show('消息 3', { durationMs: 0 })
    expect(toasts.value.length).toBe(3)
    expect(toasts.value.map((t) => t.message)).toEqual(['消息 1', '消息 2', '消息 3'])

    // 插入第 4 条，消息 1 被顶掉
    show('消息 4', { durationMs: 0 })
    expect(toasts.value.length).toBe(3)
    expect(toasts.value.map((t) => t.message)).toEqual(['消息 2', '消息 3', '消息 4'])
  })

  it('悬停与保活机制：pauseTimer 与 resumeTimer 正确顺延倒计时', () => {
    const { toasts, show, pauseTimer, resumeTimer } = useToast()

    const id = show('保活测试', { durationMs: 2000 })

    // 前进 1000ms 后暂停 (剩余 1000ms)
    vi.advanceTimersByTime(1000)
    pauseTimer(id)

    // 暂停期间时间流逝 3000ms，Toast 绝不自动消失
    vi.advanceTimersByTime(3000)
    expect(toasts.value.length).toBe(1)

    // 恢复计时器
    resumeTimer(id)

    // 再流逝 999ms，依然存活
    vi.advanceTimersByTime(999)
    expect(toasts.value.length).toBe(1)

    // 流逝最后 1ms，准时销毁
    vi.advanceTimersByTime(1)
    expect(toasts.value.length).toBe(0)
  })
})
