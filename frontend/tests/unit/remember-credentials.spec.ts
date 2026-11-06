import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import {
  clearSavedCredentials,
  decodeSecret,
  encodeSecret,
  loadSavedCredentials,
  REMEMBER_CREDENTIALS_STORAGE_KEY,
  saveCredentials,
} from '@/modules/auth/remember-credentials'

describe('记住密码与凭据本地存储单元测试 (remember-credentials)', () => {
  beforeEach(() => {
    window.localStorage.clear()
    vi.restoreAllMocks()
  })

  afterEach(() => {
    window.localStorage.clear()
  })

  it('能够正确对凭据进行 Base64 混淆编码与双向解码还原', () => {
    const raw = 'Admin@2026#工控'
    const encoded = encodeSecret(raw)
    expect(encoded).not.toBe(raw)
    const decoded = decodeSecret(encoded)
    expect(decoded).toBe(raw)
  })

  it('saveCredentials 能正确持久化凭据，loadSavedCredentials 能正确读取', () => {
    saveCredentials('operator-01', 'SecureP@ss123')

    const saved = loadSavedCredentials()
    expect(saved).not.toBeNull()
    expect(saved?.account).toBe('operator-01')
    expect(saved?.password).toBe('SecureP@ss123')

    const rawStored = window.localStorage.getItem(REMEMBER_CREDENTIALS_STORAGE_KEY)
    expect(rawStored).toBeTruthy()
    expect(rawStored).not.toContain('SecureP@ss123') // 确保存储层不裸露明文
  })

  it('clearSavedCredentials 能安全彻底删除本地已存凭据', () => {
    saveCredentials('operator-02', 'Password456')
    expect(loadSavedCredentials()).not.toBeNull()

    clearSavedCredentials()
    expect(loadSavedCredentials()).toBeNull()
    expect(window.localStorage.getItem(REMEMBER_CREDENTIALS_STORAGE_KEY)).toBeNull()
  })

  it('当本地存储为空时，loadSavedCredentials 返回 null', () => {
    expect(loadSavedCredentials()).toBeNull()
  })

  it('当本地存储格式损坏或非法时，具备防御性容错并安全返回 null', () => {
    window.localStorage.setItem(REMEMBER_CREDENTIALS_STORAGE_KEY, 'invalid-json-string{')
    expect(loadSavedCredentials()).toBeNull()

    window.localStorage.setItem(
      REMEMBER_CREDENTIALS_STORAGE_KEY,
      JSON.stringify({ account: 12345, passwordEncoded: false }),
    )
    expect(loadSavedCredentials()).toBeNull()
  })

  it('在 localStorage 抛出异常时（如配额超限或无痕沙箱阻断），静默容灾不抛出崩溃', () => {
    vi.spyOn(window.localStorage, 'setItem').mockImplementation(() => {
      throw new Error('QuotaExceededError')
    })
    expect(() => saveCredentials('operator', 'pwd')).not.toThrow()

    vi.spyOn(window.localStorage, 'getItem').mockImplementation(() => {
      throw new Error('SecurityError')
    })
    expect(() => loadSavedCredentials()).not.toThrow()
    expect(loadSavedCredentials()).toBeNull()

    vi.spyOn(window.localStorage, 'removeItem').mockImplementation(() => {
      throw new Error('SecurityError')
    })
    expect(() => clearSavedCredentials()).not.toThrow()
  })
})
