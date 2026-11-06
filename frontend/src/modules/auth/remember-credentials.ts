/**
 * 工业工控工作站登录凭据持久化与读取服务
 * 提供基于 safeStorage 的安全混淆存储，用于工控现场触控屏减少重复按键输入。
 * 具备信封协议版本化 (Envelope Pattern)、损坏数据自愈恢复 (Self-Healing) 与改密生命周期闭环能力。
 */

import { safeGetItem, safeRemoveItem, safeSetItem } from '@/utils/preference-storage'

export interface SavedCredentials {
  account: string
  password: string
}

/**
 * 凭据存储信封数据结构，为未来多用户选择器、硬件生物识别或加密演进预留版本空间。
 */
export interface StoredCredentialsEnvelope {
  version: 1
  account: string
  passwordEncoded: string
  savedAt: string
}

export const REMEMBER_CREDENTIALS_STORAGE_KEY = 'dps:auth:remembered_credentials'
export const CURRENT_CREDENTIALS_SCHEMA_VERSION = 1

/**
 * 将原始凭据进行 UTF-8 安全 Base64 编码，避免在本地存储中直接裸露明文字符。
 */
export function encodeSecret(raw: string): string {
  try {
    if (typeof window !== 'undefined' && typeof window.btoa === 'function') {
      return window.btoa(encodeURIComponent(raw))
    }
    if (typeof Buffer !== 'undefined') {
      return Buffer.from(raw, 'utf-8').toString('base64')
    }
    return raw
  } catch {
    return raw
  }
}

/**
 * 将编码后的凭据还原为原始明文字符串。
 */
export function decodeSecret(encoded: string): string {
  try {
    if (typeof window !== 'undefined' && typeof window.atob === 'function') {
      return decodeURIComponent(window.atob(encoded))
    }
    if (typeof Buffer !== 'undefined') {
      return Buffer.from(encoded, 'base64').toString('utf-8')
    }
    return encoded
  } catch {
    return encoded
  }
}

/**
 * 从本地存储中加载保存的登录凭据。
 * 具备完备的类型防御与自愈机制：若检测到数据损坏或格式非法，主动清除脏数据进行自愈，返回 null。
 */
export function loadSavedCredentials(): SavedCredentials | null {
  try {
    const raw = safeGetItem(REMEMBER_CREDENTIALS_STORAGE_KEY)
    if (!raw) return null

    let parsed: unknown
    try {
      parsed = JSON.parse(raw)
    } catch {
      // 存储内容存在 JSON 语法截断或损坏，触发自愈清理
      clearSavedCredentials()
      return null
    }

    if (
      typeof parsed === 'object' &&
      parsed !== null &&
      'account' in parsed &&
      'passwordEncoded' in parsed &&
      typeof (parsed as { account: unknown }).account === 'string' &&
      typeof (parsed as { passwordEncoded: unknown }).passwordEncoded === 'string'
    ) {
      const typed = parsed as { account: string; passwordEncoded: string; version?: unknown }
      // 验证 Schema 版本兼容性（无版本字段兼容早期数据，有版本字段匹配当前版本）
      if (typed.version !== undefined && typed.version !== CURRENT_CREDENTIALS_SCHEMA_VERSION) {
        clearSavedCredentials()
        return null
      }

      return {
        account: typed.account,
        password: decodeSecret(typed.passwordEncoded),
      }
    }

    // 格式不匹配（非法对象结构），自愈清除
    clearSavedCredentials()
    return null
  } catch {
    return null
  }
}

/**
 * 将成功的登录凭据混淆后包装为信封格式持久化至本地存储。
 */
export function saveCredentials(account: string, password: string): void {
  try {
    const envelope: StoredCredentialsEnvelope = {
      version: CURRENT_CREDENTIALS_SCHEMA_VERSION,
      account: account.trim(),
      passwordEncoded: encodeSecret(password),
      savedAt: new Date().toISOString(),
    }
    safeSetItem(REMEMBER_CREDENTIALS_STORAGE_KEY, JSON.stringify(envelope))
  } catch {
    // 降级保护：在 Storage 配额耗尽或受限环境中静默失败，不阻断业务
  }
}

/**
 * 清除本地保存的凭据。
 */
export function clearSavedCredentials(): void {
  try {
    safeRemoveItem(REMEMBER_CREDENTIALS_STORAGE_KEY)
  } catch {
    // 降级保护
  }
}

/**
 * 当用户在系统中修改密码成功时，若本地已记住当前账号的凭据，自动同步更新为新密码。
 * 彻底消除改密后再次回到登录界面回填已失效旧密码的断层缺陷。
 */
export function updateSavedPasswordIfAccountMatches(account: string, newPassword: string): boolean {
  try {
    const current = loadSavedCredentials()
    if (!current) return false

    if (current.account.trim().toLowerCase() === account.trim().toLowerCase()) {
      saveCredentials(current.account, newPassword)
      return true
    }
    return false
  } catch {
    return false
  }
}
