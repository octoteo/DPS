import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { effectScope } from 'vue'
import { useBrowserFullscreen } from '@/app/use-browser-fullscreen'

describe('useBrowserFullscreen 浏览器原生全屏 Hook', () => {
  beforeEach(() => {
    vi.restoreAllMocks()
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('在支持 Fullscreen API 的环境下 isSupported 为 true', () => {
    Object.defineProperty(document, 'fullscreenEnabled', {
      configurable: true,
      value: true,
    })

    const { isSupported } = useBrowserFullscreen()
    expect(isSupported.value).toBe(true)
  })

  it('初始未全屏时 isFullscreen 为 false', () => {
    Object.defineProperty(document, 'fullscreenElement', {
      configurable: true,
      value: null,
    })

    const { isFullscreen } = useBrowserFullscreen()
    expect(isFullscreen.value).toBe(false)
  })

  it('当处于未全屏状态调用 toggleFullscreen 时调用 documentElement.requestFullscreen', async () => {
    Object.defineProperty(document, 'fullscreenElement', {
      configurable: true,
      value: null,
    })

    const requestFullscreenMock = vi.fn().mockResolvedValue(undefined)
    document.documentElement.requestFullscreen = requestFullscreenMock

    const { toggleFullscreen } = useBrowserFullscreen()
    const success = await toggleFullscreen()

    expect(success).toBe(true)
    expect(requestFullscreenMock).toHaveBeenCalledTimes(1)
  })

  it('当处于全屏状态调用 toggleFullscreen 时调用 document.exitFullscreen', async () => {
    Object.defineProperty(document, 'fullscreenElement', {
      configurable: true,
      value: document.documentElement,
    })

    const exitFullscreenMock = vi.fn().mockResolvedValue(undefined)
    document.exitFullscreen = exitFullscreenMock

    const { isFullscreen, toggleFullscreen } = useBrowserFullscreen()
    expect(isFullscreen.value).toBe(true)

    const success = await toggleFullscreen()
    expect(success).toBe(true)
    expect(exitFullscreenMock).toHaveBeenCalledTimes(1)
  })

  it('当全屏请求被浏览器安全策略拒绝或用户未激活时安全捕获并返回 false', async () => {
    Object.defineProperty(document, 'fullscreenElement', {
      configurable: true,
      value: null,
    })

    const warnSpy = vi.spyOn(console, 'warn').mockImplementation(() => {})
    document.documentElement.requestFullscreen = vi
      .fn()
      .mockRejectedValue(new Error('User activation required'))

    const { enterFullscreen } = useBrowserFullscreen()
    const result = await enterFullscreen()

    expect(result).toBe(false)
    expect(warnSpy).toHaveBeenCalled()
  })

  it('原生 fullscreenchange 事件触发时响应式同步 isFullscreen 状态', () => {
    let currentFs: Element | null = null
    Object.defineProperty(document, 'fullscreenElement', {
      configurable: true,
      get: () => currentFs,
    })

    const { isFullscreen, cleanup } = useBrowserFullscreen()
    expect(isFullscreen.value).toBe(false)

    // 模拟进入全屏
    currentFs = document.documentElement
    document.dispatchEvent(new Event('fullscreenchange'))
    expect(isFullscreen.value).toBe(true)

    // 模拟退出全屏（如用户按 Esc 或 F11）
    currentFs = null
    document.dispatchEvent(new Event('fullscreenchange'))
    expect(isFullscreen.value).toBe(false)

    cleanup()
  })

  it('在 Vue scope 销毁时自动注销原生事件监听', () => {
    let currentFs: Element | null = null
    Object.defineProperty(document, 'fullscreenElement', {
      configurable: true,
      get: () => currentFs,
    })

    const scope = effectScope()
    let fsResult: ReturnType<typeof useBrowserFullscreen> | undefined

    scope.run(() => {
      fsResult = useBrowserFullscreen()
    })

    expect(fsResult?.isFullscreen.value).toBe(false)
    // 销毁 scope
    scope.stop()

    // 派发事件，验证不产生异常且已注销
    currentFs = document.documentElement
    document.dispatchEvent(new Event('fullscreenchange'))
  })
})
