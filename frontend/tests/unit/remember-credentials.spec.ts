import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import {
  clearSavedCredentials,
  CURRENT_CREDENTIALS_SCHEMA_VERSION,
  decodeSecret,
  encodeSecret,
  loadSavedCredentials,
  REMEMBER_CREDENTIALS_STORAGE_KEY,
  saveCredentials,
  updateSavedPasswordIfAccountMatches,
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

  it('saveCredentials 能正确持久化凭据信封（含 version 与混淆），loadSavedCredentials 能正确读取', () => {
    saveCredentials('operator-01', 'SecureP@ss123')

    const saved = loadSavedCredentials()
    expect(saved).not.toBeNull()
    expect(saved?.account).toBe('operator-01')
    expect(saved?.password).toBe('SecureP@ss123')

    const rawStored = window.localStorage.getItem(REMEMBER_CREDENTIALS_STORAGE_KEY)
    expect(rawStored).toBeTruthy()
    expect(rawStored).not.toContain('SecureP@ss123') // 确保存储层不裸露明文

    const parsed = JSON.parse(rawStored ?? '{}')
    expect(parsed.version).toBe(CURRENT_CREDENTIALS_SCHEMA_VERSION)
    expect(parsed.account).toBe('operator-01')
    expect(parsed.savedAt).toBeTruthy()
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

  it('当本地存储格式损坏或非法时，具备自愈机制并主动清理脏数据', () => {
    // 1. JSON 语法损坏 -> 自愈清理
    window.localStorage.setItem(REMEMBER_CREDENTIALS_STORAGE_KEY, 'invalid-json-string{')
    expect(loadSavedCredentials()).toBeNull()
    expect(window.localStorage.getItem(REMEMBER_CREDENTIALS_STORAGE_KEY)).toBeNull()

    // 2. 字段类型非法 -> 自愈清理
    window.localStorage.setItem(
      REMEMBER_CREDENTIALS_STORAGE_KEY,
      JSON.stringify({ account: 12345, passwordEncoded: false }),
    )
    expect(loadSavedCredentials()).toBeNull()
    expect(window.localStorage.getItem(REMEMBER_CREDENTIALS_STORAGE_KEY)).toBeNull()

    // 3. 不兼容的未来 Schema 版本 -> 自愈清理
    window.localStorage.setItem(
      REMEMBER_CREDENTIALS_STORAGE_KEY,
      JSON.stringify({ version: 999, account: 'future-user', passwordEncoded: 'xxx' }),
    )
    expect(loadSavedCredentials()).toBeNull()
    expect(window.localStorage.getItem(REMEMBER_CREDENTIALS_STORAGE_KEY)).toBeNull()
  })

  it('updateSavedPasswordIfAccountMatches: 仅在匹配当前账号时成功同步更新本地密码', () => {
    saveCredentials('shift-leader', 'OldSecret#01')

    // 不匹配的账号尝试更新 -> 失败且不覆盖
    const updatedMismatch = updateSavedPasswordIfAccountMatches('other-operator', 'NewSecret#02')
    expect(updatedMismatch).toBe(false)
    expect(loadSavedCredentials()?.password).toBe('OldSecret#01')

    // 匹配的账号（大小写不敏感）尝试更新 -> 成功更新
    const updatedMatch = updateSavedPasswordIfAccountMatches('SHIFT-LEADER', 'NewSecret#02')
    expect(updatedMatch).toBe(true)
    expect(loadSavedCredentials()?.password).toBe('NewSecret#02')

    // 空存储时尝试更新 -> 返回 false
    clearSavedCredentials()
    expect(updateSavedPasswordIfAccountMatches('shift-leader', 'NewSecret#03')).toBe(false)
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
