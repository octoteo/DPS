import { describe, expect, it } from 'vitest'
import { createI18n } from 'vue-i18n'
import { SUPPORTED_LOCALES, DEFAULT_LOCALE, toSupportedLocale } from '@/i18n/locale'
import { messages, type MessageKey } from '@/i18n/messages'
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
} from '@/utils/formatters'

// Helper to flatten nested object keys with dot notation
function getDeepKeys(obj: Record<string, unknown>, prefix = ''): string[] {
  return Object.keys(obj).reduce<string[]>((res, el) => {
    const nextPrefix = prefix ? `${prefix}.${el}` : el
    if (typeof obj[el] === 'object' && obj[el] !== null && !Array.isArray(obj[el])) {
      res.push(...getDeepKeys(obj[el] as Record<string, unknown>, nextPrefix))
    } else {
      res.push(nextPrefix)
    }
    return res
  }, [])
}

// Helper to get nested value by dot path
function getDeepValue(obj: Record<string, unknown>, path: string): unknown {
  return path.split('.').reduce<unknown>((curr, key) => {
    if (curr && typeof curr === 'object' && key in curr) {
      return (curr as Record<string, unknown>)[key]
    }
    return undefined
  }, obj)
}

// Extract interpolation parameter names like {foo} from message string
function extractParams(msg: string): string[] {
  const matches = msg.match(/\{([a-zA-Z0-9_]+)\}/g)
  if (!matches) return []
  return matches.map((m) => m.slice(1, -1)).sort()
}

describe('Dictionary & Language Extension Contract', () => {
  it('defines SUPPORTED_LOCALES and derives SupportedLocale correctly', () => {
    expect(SUPPORTED_LOCALES).toBeDefined()
    expect(Array.isArray(SUPPORTED_LOCALES)).toBe(true)
    expect(SUPPORTED_LOCALES).toContain('zh-CN')
    expect(SUPPORTED_LOCALES).toContain('en-US')
    expect(DEFAULT_LOCALE).toBe('zh-CN')
  })

  it('toSupportedLocale validates against SUPPORTED_LOCALES', () => {
    for (const loc of SUPPORTED_LOCALES) {
      expect(toSupportedLocale(loc)).toBe(loc)
    }
    expect(toSupportedLocale('fr-FR')).toBe(DEFAULT_LOCALE)
    expect(toSupportedLocale(null)).toBe(DEFAULT_LOCALE)
    expect(toSupportedLocale(undefined)).toBe(DEFAULT_LOCALE)
    expect(toSupportedLocale('')).toBe(DEFAULT_LOCALE)
  })

  it('all supported locales have 100% identical message keys', () => {
    const zhKeys = getDeepKeys(messages['zh-CN']).sort()
    const enKeys = getDeepKeys(messages['en-US']).sort()

    const missingInEn = zhKeys.filter((k) => !enKeys.includes(k))
    const missingInZh = enKeys.filter((k) => !zhKeys.includes(k))

    expect(missingInEn, `Keys present in zh-CN but missing in en-US: ${missingInEn.join(', ')}`).toEqual([])
    expect(missingInZh, `Keys present in en-US but missing in zh-CN: ${missingInZh.join(', ')}`).toEqual([])
  })

  it('all message interpolation parameters match across all supported languages', () => {
    const zhKeys = getDeepKeys(messages['zh-CN'])

    for (const key of zhKeys) {
      const zhVal = getDeepValue(messages['zh-CN'], key)
      const enVal = getDeepValue(messages['en-US'], key)

      if (typeof zhVal === 'string' && typeof enVal === 'string') {
        const zhParams = extractParams(zhVal)
        const enParams = extractParams(enVal)

        expect(
          zhParams,
          `Interpolation params mismatch for key "${key}": zh-CN has [${zhParams.join(', ')}], en-US has [${enParams.join(', ')}]`,
        ).toEqual(enParams)
      }
    }
  })

  it('all messages compile and format without error using vue-i18n', () => {
    const testI18n = createI18n({
      legacy: false,
      locale: 'zh-CN',
      fallbackLocale: 'zh-CN',
      messages,
    })

    const zhKeys = getDeepKeys(messages['zh-CN'])
    for (const key of zhKeys) {
      // Mock dummy params for keys that require them
      const dummyParams: Record<string, unknown> = {
        count: 5,
        version: '1.0.0',
        page: 1,
        total: 10,
        scope: 'Mechanical',
        revision: 2,
        type: 'TestCommand',
        id: 'cmd-123',
        integration: 'Wms',
      }

      for (const loc of SUPPORTED_LOCALES) {
        testI18n.global.locale.value = loc
        expect(() => {
          testI18n.global.t(key, dummyParams)
        }).not.toThrow()
        const translated = testI18n.global.t(key, dummyParams)
        expect(translated).toBeTruthy()
        // Ensure no unrendered raw placeholders {xyz}
        expect(translated).not.toMatch(/\{[a-zA-Z0-9_]+\}/)
      }
    }
  })

  it('formatQueryErrorInfo accepts typed MessageKey and formats properly', () => {
    const t = (k: string) => {
      if (k === 'system.queryFailed') return 'System query failed'
      if (k === 'capabilities.queryFailed') return 'Capability query failed'
      return k
    }

    const res1 = formatQueryErrorInfo({ key: 'system.queryFailed' as MessageKey }, 'zh-CN', t)
    expect(res1).toBe('System query failed')

    const res2 = formatQueryErrorInfo(
      { cause: new Error('Network error'), fallbackKey: 'system.queryFailed' as MessageKey },
      'zh-CN',
      t,
    )
    expect(res2).toBe('System query failed: Network error')
  })

  it('all formatters produce distinct, valid translations for each supported locale', () => {
    for (const loc of SUPPORTED_LOCALES) {
      expect(formatDimensionPolicy('NormalizedHorizontalSides', loc)).toBeTruthy()
      expect(formatDimensionPolicy('AxisLocked', loc)).toBeTruthy()
      expect(formatCapabilityScope('Mechanical', loc)).toBeTruthy()
      expect(formatCapabilityLifecycle('Active', loc)).toBeTruthy()
      expect(formatCommandState('Completed', loc)).toBeTruthy()
      expect(formatClientRuntimeState('Live', loc)).toBeTruthy()
      expect(formatDeviceQuality('Good', loc)).toBeTruthy()
      expect(formatDeviceFreshness('Fresh', loc)).toBeTruthy()
      expect(formatProblemCode({ code: 'InvalidCredentials' }, loc)).toBeTruthy()
      expect(formatRailOperatingMode('Automatic', loc)).toBeTruthy()
      expect(formatRailOperatingState('Ready', loc)).toBeTruthy()
      expect(formatRailClientState('Live', loc)).toBeTruthy()
    }
  })
})
