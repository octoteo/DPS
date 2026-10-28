import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useKioskExit } from '@/app/use-kiosk-exit'

describe('useKioskExit 工控一体机退出全屏 Hook', () => {
  beforeEach(() => {
    vi.useFakeTimers()
  })

  afterEach(() => {
    vi.restoreAllMocks()
    vi.useRealTimers()
  })

  it('初始状态计数器为 0 且未处于退出中', () => {
    const { clickCount, isExiting, exitError } = useKioskExit()
    expect(clickCount.value).toBe(0)
    expect(isExiting.value).toBe(false)
    expect(exitError.value).toBeNull()
  })

  it('点击次数累加并在 1500ms 超时后自动重置为 0', () => {
    const { clickCount, handleLogoClick } = useKioskExit()

    handleLogoClick()
    expect(clickCount.value).toBe(1)

    handleLogoClick()
    expect(clickCount.value).toBe(2)

    // 推进 1400ms，计数器保持
    vi.advanceTimersByTime(1400)
    expect(clickCount.value).toBe(2)

    // 推进剩余 100ms（总计 1500ms），计数器超时清零
    vi.advanceTimersByTime(100)
    expect(clickCount.value).toBe(0)
  })

  it('1.5 秒内连续点击达到 5 次时触发退出全屏并调用系统接口', async () => {
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      json: async () => ({ success: true, message: '正在退出触控全屏...' }),
    })
    vi.stubGlobal('fetch', fetchMock)

    const exitFullscreenMock = vi.fn().mockResolvedValue(undefined)
    Object.defineProperty(document, 'fullscreenElement', {
      configurable: true,
      value: document.documentElement,
    })
    document.exitFullscreen = exitFullscreenMock

    const { clickCount, isExiting, handleLogoClick } = useKioskExit()

    // 连续点击 4 次
    for (let i = 0; i < 4; i++) {
      handleLogoClick()
      vi.advanceTimersByTime(200)
    }
    expect(clickCount.value).toBe(4)
    expect(isExiting.value).toBe(false)
    expect(fetchMock).not.toHaveBeenCalled()

    // 第 5 次点击
    handleLogoClick()
    expect(clickCount.value).toBe(0)
    expect(isExiting.value).toBe(true)

    // 等待 microtask / 异步调用执行完成
    await vi.advanceTimersByTimeAsync(0)
    await Promise.resolve()

    expect(exitFullscreenMock).toHaveBeenCalled()
    expect(fetchMock).toHaveBeenCalledWith(
      '/api/v1/system/exit-kiosk',
      expect.objectContaining({
        method: 'POST',
        credentials: 'same-origin',
      }),
    )
  })

  it('后端接口返回非 200 时安全捕获错误并复位退出状态', async () => {
    const fetchMock = vi.fn().mockResolvedValue({
      ok: false,
      status: 500,
    })
    vi.stubGlobal('fetch', fetchMock)

    const { isExiting, exitError, performExit } = useKioskExit()

    await performExit()

    expect(isExiting.value).toBe(false)
    expect(exitError.value).toBe('退出全屏失败（HTTP 500）')
  })
})
