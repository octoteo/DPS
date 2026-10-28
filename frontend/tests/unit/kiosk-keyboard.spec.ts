import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useKioskKeyboard } from '@/app/use-kiosk-keyboard'

describe('useKioskKeyboard 工控一体机触摸键盘唤起 Hook', () => {
  beforeEach(() => {
    vi.useFakeTimers()
  })

  afterEach(() => {
    vi.restoreAllMocks()
    vi.useRealTimers()
  })

  it('初始状态未处于唤起中且无错误', () => {
    const { isOpening, keyboardError } = useKioskKeyboard()
    expect(isOpening.value).toBe(false)
    expect(keyboardError.value).toBeNull()
  })

  it('调用 openTouchKeyboard 正常向后端发送 POST 请求', async () => {
    const fetchMock = vi.fn().mockResolvedValue({
      ok: true,
      json: async () => ({ success: true, message: '已请求打开系统软键盘。' }),
    })
    vi.stubGlobal('fetch', fetchMock)

    const { isOpening, keyboardError, openTouchKeyboard } = useKioskKeyboard()

    const promise = openTouchKeyboard()
    expect(isOpening.value).toBe(true)

    await promise
    expect(isOpening.value).toBe(false)
    expect(keyboardError.value).toBeNull()
    expect(fetchMock).toHaveBeenCalledWith(
      '/api/v1/system/open-keyboard',
      expect.objectContaining({
        method: 'POST',
        credentials: 'same-origin',
      }),
    )
  })

  it('正在唤起中时防重入被忽略', async () => {
    let resolveFirst: (value: any) => void = () => {}
    const firstPromise = new Promise((resolve) => {
      resolveFirst = resolve
    })

    const fetchMock = vi.fn().mockImplementation(() => firstPromise)
    vi.stubGlobal('fetch', fetchMock)

    const { isOpening, openTouchKeyboard } = useKioskKeyboard()

    const p1 = openTouchKeyboard()
    expect(isOpening.value).toBe(true)
    expect(fetchMock).toHaveBeenCalledTimes(1)

    // 第二次调用应直接返回，不发起重复请求
    const p2 = openTouchKeyboard()
    expect(fetchMock).toHaveBeenCalledTimes(1)

    resolveFirst({ ok: true, json: async () => ({}) })
    await p1
    await p2
    expect(isOpening.value).toBe(false)
  })

  it('后端接口返回非 200 时安全捕获错误', async () => {
    const fetchMock = vi.fn().mockResolvedValue({
      ok: false,
      status: 500,
    })
    vi.stubGlobal('fetch', fetchMock)

    const { isOpening, keyboardError, openTouchKeyboard } = useKioskKeyboard()

    await openTouchKeyboard()
    expect(isOpening.value).toBe(false)
    expect(keyboardError.value).toBe('唤起键盘失败（HTTP 500）')
  })

  it('网络异常时安全捕获错误信息', async () => {
    const fetchMock = vi.fn().mockRejectedValue(new Error('Network connection refused'))
    vi.stubGlobal('fetch', fetchMock)

    const { isOpening, keyboardError, openTouchKeyboard } = useKioskKeyboard()

    await openTouchKeyboard()
    expect(isOpening.value).toBe(false)
    expect(keyboardError.value).toBe('Network connection refused')
  })
})
