import { expect } from 'vitest'
import { createI18n } from 'vue-i18n'

function flattenMessages(messages: Record<string, unknown>, prefix = ''): Record<string, string> {
  const result: Record<string, string> = {}
  for (const [key, value] of Object.entries(messages)) {
    const path = prefix ? `${prefix}.${key}` : key
    if (value !== null && typeof value === 'object' && !Array.isArray(value)) {
      Object.assign(result, flattenMessages(value as Record<string, unknown>, path))
    } else {
      expect(typeof value, path).toBe('string')
      result[path] = value as string
    }
  }
  return result
}

function parameters(message: string): string[] {
  return [
    ...new Set([...message.matchAll(/\{([a-zA-Z0-9_]+)\}/g)].map((match) => match[0].slice(1, -1))),
  ].sort()
}

/** 同一检查入口既校验生产字典，也用错误样本验证门禁能够拒绝回归。 */
export function assertDictionaryContract(
  catalogs: Record<string, Record<string, unknown>>,
  locales: readonly string[],
  baseLocale: string,
): void {
  expect(Object.keys(catalogs).sort()).toEqual([...locales].sort())
  const base = catalogs[baseLocale]
  if (!base) throw new Error(`Missing base catalog: ${baseLocale}`)
  const reference = flattenMessages(base)
  const keys = Object.keys(reference).sort()

  for (const locale of locales) {
    const catalog = catalogs[locale]
    if (!catalog) throw new Error(`Missing catalog: ${locale}`)
    const flat = flattenMessages(catalog)
    expect(Object.keys(flat).sort(), locale).toEqual(keys)
    const translator = createI18n({
      legacy: false,
      locale,
      fallbackLocale: false,
      flatJson: true,
      messages: { [locale]: { ...flat } },
      missing: (_locale, key) => {
        throw new Error(`Missing translation: ${locale}/${key}`)
      },
    })

    for (const [key, message] of Object.entries(reference)) {
      const names = parameters(message)
      expect(parameters(flat[key] ?? ''), `${locale}/${key}`).toEqual(names)
      const values = Object.fromEntries(names.map((name) => [name, `DPS_PARAM_${name}`]))
      const translated = translator.global.t(key, values)
      expect(translated, `${locale}/${key}`).toBeTruthy()
      for (const value of Object.values(values)) {
        expect(translated, `${locale}/${key}`).toContain(value)
      }
      expect(translated).not.toMatch(/\{[a-zA-Z0-9_]+\}/)
    }
  }
}
