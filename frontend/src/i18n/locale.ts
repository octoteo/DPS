/** 语言偏好的持久化存储键：locale 持久化的唯一事实源 */
export const LOCALE_STORAGE_KEY = 'dps.preference.locale'

/** 前端支持的语言集合：locale 领域契约的唯一事实源 */
export type SupportedLocale = 'zh-CN' | 'en-US'

export const DEFAULT_LOCALE: SupportedLocale = 'zh-CN'

/**
 * 将任意语言字符串安全规范化为支持的语言，未匹配时回退到默认语言 DEFAULT_LOCALE ('zh-CN')。
 * 纯函数、零外部依赖、不直接访问浏览器存储。
 */
export function toSupportedLocale(locale: string | null | undefined): SupportedLocale {
  return locale === 'en-US' ? 'en-US' : DEFAULT_LOCALE
}
