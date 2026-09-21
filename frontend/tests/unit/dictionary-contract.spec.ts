import { describe, expect, expectTypeOf, it } from 'vitest'
import { SUPPORTED_LOCALES, DEFAULT_LOCALE, toSupportedLocale, type SupportedLocale } from '@/i18n/locale'
import { messages, type MessageKey } from '@/i18n/messages'
import type { SafeI18nContext } from '@/i18n'
import {
  formatDimensionPolicy,
  formatCapabilityScope,
  formatCapabilityLifecycle,
  formatCommandState,
  formatClientRuntimeState,
  formatDeviceQuality,
  formatDeviceFreshness,
  formatProblemCode,
  formatRailOperatingMode,
  formatRailOperatingState,
  formatRailClientState,
  formatQueryErrorInfo,
  type QueryErrorInfo,
} from '@/utils/formatters'
import { assertDictionaryContract } from '../helpers/dictionary-contract'

describe('Dictionary & Language Extension Contract', () => {
  it('normalizes every supported locale and rejects unknown input', () => {
    expect(SUPPORTED_LOCALES).toContain('zh-CN')
    expect(SUPPORTED_LOCALES).toContain('en-US')
    expect(DEFAULT_LOCALE).toBe('zh-CN')
    for (const locale of SUPPORTED_LOCALES) expect(toSupportedLocale(locale)).toBe(locale)
    for (const locale of [null, undefined, '', 'unsupported-locale']) {
      expect(toSupportedLocale(locale)).toBe(DEFAULT_LOCALE)
    }
  })

  it('checks keys, interpolation parameters and real rendering for every supported locale', () => {
    assertDictionaryContract(messages, SUPPORTED_LOCALES, DEFAULT_LOCALE)
  })

  it('rejects missing keys and mismatched parameters in an additional locale', () => {
    const catalogs = {
      'zh-CN': { message: '鍛戒护 {id}' },
      'en-US': { message: 'Command {id}' },
      'de-DE': { message: 'Befehl {id}' },
    }
    const locales = Object.keys(catalogs)
    expect(() => {
      assertDictionaryContract(catalogs, locales, DEFAULT_LOCALE)
    }).not.toThrow()
    expect(() => {
      assertDictionaryContract({ ...catalogs, 'de-DE': {} }, locales, DEFAULT_LOCALE)
    }).toThrow()
    expect(() => {
      assertDictionaryContract(
        { ...catalogs, 'de-DE': { message: 'Befehl {newParam}' } },
        locales,
        DEFAULT_LOCALE,
      )
    }).toThrow()
  })

  it('rejects syntax errors and missing linked messages rather than silently falling back', () => {
    for (const message of ['Invalid }', 'Missing @:absent']) {
      expect(() => {
        assertDictionaryContract({ 'zh-CN': { message } }, ['zh-CN'], DEFAULT_LOCALE)
      }).toThrow()
    }
  })

  it('accepts repeated parameters as a set and verifies their rendered values', () => {
    expect(() => {
      assertDictionaryContract(
        { 'zh-CN': { message: '{id}/{id}' }, 'en-US': { message: 'ID: {id}' } },
        ['zh-CN', 'en-US'],
        DEFAULT_LOCALE,
      )
    }).not.toThrow()
  })

  it('only exposes string leaf paths through translation and query error APIs', () => {
    expectTypeOf<'system.queryFailed'>().toExtend<MessageKey>()
    expectTypeOf<'system'>().not.toExtend<MessageKey>()
    expectTypeOf<'nav'>().not.toExtend<MessageKey>()
    expectTypeOf<'system.doesNotExist'>().not.toExtend<MessageKey>()
    expectTypeOf<Parameters<SafeI18nContext['t']>[0]>().toEqualTypeOf<MessageKey>()
    expectTypeOf<Extract<QueryErrorInfo, { key: MessageKey }>['key']>().toEqualTypeOf<MessageKey>()
  })

  it.each(SUPPORTED_LOCALES)(
    'checks exact formatter outputs and raw diagnostic preservation in %s',
    (locale) => {
      const expected: Record<SupportedLocale, string[]> = {
        'zh-CN': [
          '水平边长短归一 (NormalizedHorizontalSides)',
          '机械极限 (Mechanical)',
          '已生效 (Active)',
          '已完成 (Completed)',
          '实时在线 (Live)',
          '良好 (Good)',
          '即时 (Fresh)',
          '自动',
          '就绪',
          '在线',
        ],
        'en-US': [
          'Normalized Horizontal Sides',
          'Mechanical Limit',
          'Active',
          'Completed',
          'Live',
          'Good',
          'Fresh',
          'Automatic',
          'Ready',
          'Live',
        ],
      }
      expect([
        formatDimensionPolicy('NormalizedHorizontalSides', locale),
        formatCapabilityScope('Mechanical', locale),
        formatCapabilityLifecycle('Active', locale),
        formatCommandState('Completed', locale),
        formatClientRuntimeState('Live', locale),
        formatDeviceQuality('Good', locale),
        formatDeviceFreshness('Fresh', locale),
        formatRailOperatingMode('Automatic', locale),
        formatRailOperatingState('Ready', locale),
        formatRailClientState('Live', locale),
      ]).toEqual(expected[locale])
      expect(formatCommandState('FutureState', locale)).toBe('FutureState')
      expect(formatProblemCode({ code: 'FutureCode', detail: 'raw diagnostic' }, locale)).toContain(
        'raw diagnostic (FutureCode)',
      )
      const t = (key: MessageKey) => (key === 'system.queryFailed' ? 'Query failed' : key)
      expect(formatQueryErrorInfo({ key: 'system.queryFailed' }, locale, t)).toBe('Query failed')
      expect(formatQueryErrorInfo({ cause: new Error('Network error') }, locale, t)).toBe(
        'Query failed: Network error',
      )
    },
  )
})
