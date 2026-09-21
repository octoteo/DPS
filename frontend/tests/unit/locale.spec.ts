import { describe, expect, it } from 'vitest'
import { DEFAULT_LOCALE, LOCALE_STORAGE_KEY, toSupportedLocale } from '@/i18n/locale'
import {
  DEFAULT_LOCALE as I18N_DEFAULT_LOCALE,
  LOCALE_STORAGE_KEY as I18N_LOCALE_STORAGE_KEY,
  toSupportedLocale as i18nToSupportedLocale,
} from '@/i18n'
import { toSupportedLocale as formattersToSupportedLocale } from '@/utils/formatters'

describe('locale 规范化与单一事实源', () => {
  it('验证核心常量与各导出通道的一致性', () => {
    expect(LOCALE_STORAGE_KEY).toBe('dps.preference.locale')
    expect(DEFAULT_LOCALE).toBe('zh-CN')

    // 验证 @/i18n 与 @/i18n/locale 导出一致
    expect(I18N_LOCALE_STORAGE_KEY).toBe(LOCALE_STORAGE_KEY)
    expect(I18N_DEFAULT_LOCALE).toBe(DEFAULT_LOCALE)
    expect(i18nToSupportedLocale).toBe(toSupportedLocale)

    // 验证 @/utils/formatters 导出的函数引用一致
    expect(formattersToSupportedLocale).toBe(toSupportedLocale)
  })

  it('正确解析合法 locale', () => {
    expect(toSupportedLocale('zh-CN')).toBe('zh-CN')
    expect(toSupportedLocale('en-US')).toBe('en-US')
  })

  it('对非法或不支持的语言安全回退为 DEFAULT_LOCALE', () => {
    expect(toSupportedLocale('zh')).toBe('zh-CN')
    expect(toSupportedLocale('en')).toBe('zh-CN')
    expect(toSupportedLocale('ja-JP')).toBe('zh-CN')
    expect(toSupportedLocale('invalid-locale')).toBe('zh-CN')
    expect(toSupportedLocale('')).toBe('zh-CN')
  })

  it('对 null 与 undefined 安全回退为 DEFAULT_LOCALE', () => {
    expect(toSupportedLocale(null)).toBe('zh-CN')
    expect(toSupportedLocale(undefined)).toBe('zh-CN')
  })
})
