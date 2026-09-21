/** 语言偏好的持久化存储键：locale 持久化的唯一事实源 */
export const LOCALE_STORAGE_KEY = 'dps.preference.locale'

/** 前端支持的语言常量元组：所有语言名单由此推导 */
export const SUPPORTED_LOCALES = ['zh-CN', 'en-US'] as const

/** 前端支持的语言集合：由 SUPPORTED_LOCALES 派生的强类型 */
export type SupportedLocale = (typeof SUPPORTED_LOCALES)[number]

export const DEFAULT_LOCALE: SupportedLocale = 'zh-CN'

/**
 * 将任意语言字符串安全规范化为支持的语言，未匹配时回退到默认语言 DEFAULT_LOCALE ('zh-CN')。
 * 纯函数、零外部依赖、不直接访问浏览器存储。依据 SUPPORTED_LOCALES 统一判断。
 */
export function toSupportedLocale(locale: string | null | undefined): SupportedLocale {
  if (!locale) return DEFAULT_LOCALE
  return (SUPPORTED_LOCALES as readonly string[]).includes(locale)
    ? (locale as SupportedLocale)
    : DEFAULT_LOCALE
}
