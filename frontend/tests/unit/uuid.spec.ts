import { afterEach, describe, expect, it, vi } from 'vitest'
import { createUuid, installCryptoRandomUuidPolyfill } from '@/utils/uuid'

const UUID_V4_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i

describe('uuid 工具兼容测试', () => {
  const originalCrypto = globalThis.crypto

  afterEach(() => {
    vi.restoreAllMocks()
    Object.defineProperty(globalThis, 'crypto', {
      value: originalCrypto,
      configurable: true,
    })
  })

  it('在 LAN HTTP 非安全上下文（缺失 crypto.randomUUID）下应回退生成合法 UUID v4', () => {
    Object.defineProperty(globalThis, 'crypto', {
      value: {
        getRandomValues: originalCrypto.getRandomValues.bind(originalCrypto),
      },
      configurable: true,
    })

    const first = createUuid()
    const second = createUuid()

    expect(first).toMatch(UUID_V4_PATTERN)
    expect(second).toMatch(UUID_V4_PATTERN)
    expect(first).not.toBe(second)
  })

  it('installCryptoRandomUuidPolyfill 应为缺失 randomUUID 的 crypto 实例挂载兜底函数', () => {
    const fakeCrypto: Partial<Crypto> = {
      getRandomValues: originalCrypto.getRandomValues.bind(originalCrypto),
    }
    Object.defineProperty(globalThis, 'crypto', {
      value: fakeCrypto,
      configurable: true,
    })

    installCryptoRandomUuidPolyfill()

    expect(typeof globalThis.crypto.randomUUID).toBe('function')
    expect(globalThis.crypto.randomUUID()).toMatch(UUID_V4_PATTERN)
  })
})
