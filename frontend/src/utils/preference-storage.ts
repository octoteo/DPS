/**
 * 轻量偏好存储模块：集中浏览器存储访问边界并实现故障隔离。
 * 保护 window.localStorage 属性访问、getItem、setItem 与 removeItem，
 * 防范 SecurityError、QuotaExceededError 等异常导致 HMI 启动中断或状态不同步。
 */

let _storageDegraded = false

/**
 * 获取当前存储降级诊断状态。
 * 当写入失败（如 QuotaExceededError / 禁用存储）时置为 true；写入成功后恢复为 false。
 */
export function isStorageDegraded(): boolean {
  return _storageDegraded
}

/**
 * 安全获取 localStorage 实例，防御 window 未定义或访问 getter 抛错（如 SecurityError）
 */
function getLocalStorage(): Storage | null {
  try {
    if (typeof window === 'undefined') {
      return null
    }
    return window.localStorage
  } catch {
    return null
  }
}

/**
 * 安全读取 localStorage 项，异常时不抛错并返回 null
 */
export function safeGetItem(key: string): string | null {
  try {
    const storage = getLocalStorage()
    return storage ? storage.getItem(key) : null
  } catch {
    return null
  }
}

/**
 * 安全写入 localStorage 项。
 * 写入失败记录最小诊断状态（storageDegraded = true），返回 false，不抛错；
 * 写入成功恢复状态（storageDegraded = false），返回 true。
 */
export function safeSetItem(key: string, value: string): boolean {
  try {
    const storage = getLocalStorage()
    if (!storage) {
      _storageDegraded = true
      return false
    }
    storage.setItem(key, value)
    _storageDegraded = false
    return true
  } catch {
    _storageDegraded = true
    return false
  }
}

/**
 * 安全删除 localStorage 项
 */
export function safeRemoveItem(key: string): boolean {
  try {
    const storage = getLocalStorage()
    if (!storage) return false
    storage.removeItem(key)
    return true
  } catch {
    return false
  }
}

/**
 * 安全读取偏好设置值，并进行候选合法值约束。
 * 读取异常、键不存在或值非法时安全返回 fallback 默认值。
 */
export function readSafePreference<T extends string>(
  key: string,
  fallback: T,
  allowedValues?: readonly T[],
): T {
  const raw = safeGetItem(key)
  if (!raw) return fallback
  if (allowedValues && !allowedValues.includes(raw as T)) {
    return fallback
  }
  return raw as T
}
