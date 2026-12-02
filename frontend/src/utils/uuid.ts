/**
 * 使用 `crypto.getRandomValues` 或 `Math.random` 生成符合 RFC 4122 v4 规范的 UUID。
 * 不依赖浏览器 Secure Context（HTTPS / localhost），可在工控现场 LAN HTTP 环境下安全执行。
 */
export function createFallbackUuid(): string {
  const cryptoObj = typeof globalThis !== 'undefined' ? globalThis.crypto : undefined

  if (cryptoObj && typeof cryptoObj.getRandomValues === 'function') {
    const bytes = new Uint8Array(16)
    cryptoObj.getRandomValues(bytes)
    // 设置 RFC 4122 v4 版本位与变体位
    bytes[6] = (bytes[6]! & 0x0f) | 0x40
    bytes[8] = (bytes[8]! & 0x3f) | 0x80
    return formatUuidBytes(bytes)
  }

  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, (char) => {
    const r = Math.floor(Math.random() * 16)
    const v = char === 'x' ? r : (r & 0x3) | 0x8
    return v.toString(16)
  })
}

/**
 * 生成符合 RFC 4122 v4 规范的 UUID。
 * 优先使用原生 `crypto.randomUUID()`，非安全上下文下自动回退至 `createFallbackUuid()`。
 */
export function createUuid(): string {
  const cryptoObj = typeof globalThis !== 'undefined' ? globalThis.crypto : undefined

  if (cryptoObj && typeof cryptoObj.randomUUID === 'function') {
    return cryptoObj.randomUUID()
  }

  return createFallbackUuid()
}

/**
 * 在非安全上下文（如 LAN HTTP）启动时尝试为 `globalThis.crypto` 兜底挂载 `randomUUID`，
 * 防止第三方库或未迁移的调用点直接触发 `crypto.randomUUID is not a function`。
 */
export function installCryptoRandomUuidPolyfill(): void {
  const cryptoObj = typeof globalThis !== 'undefined' ? globalThis.crypto : undefined
  if (!cryptoObj || typeof cryptoObj.randomUUID === 'function') {
    return
  }

  try {
    Object.defineProperty(cryptoObj, 'randomUUID', {
      value: () => createFallbackUuid(),
      configurable: true,
      writable: true,
    })
  } catch {
    // 某些宿主将 crypto 实例属性锁定为不可配置时静默忽略，业务层已统一使用 createUuid()
  }
}

function formatUuidBytes(bytes: Uint8Array): string {
  let hex = ''
  for (let i = 0; i < bytes.length; i += 1) {
    hex += bytes[i]!.toString(16).padStart(2, '0')
  }
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`
}
