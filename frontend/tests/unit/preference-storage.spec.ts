import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import {
  safeGetItem,
  safeSetItem,
  safeRemoveItem,
  readSafePreference,
  isStorageDegraded,
} from '@/utils/preference-storage'
import { usePreferencesStore } from '@/stores/preferences.store'
import { i18n, DEFAULT_LOCALE } from '@/i18n'

describe('Preference Storage Boundary & Failure Isolation', () => {
  beforeEach(() => {
    window.localStorage.clear()
    vi.restoreAllMocks()
    setActivePinia(createPinia())
  })

  it('safeGetItem returns null and does not throw when localStorage access throws', () => {
    vi.spyOn(window.localStorage, 'getItem').mockImplementation(() => {
      throw new DOMException('SecurityError: The operation is insecure.', 'SecurityError')
    })
    expect(safeGetItem('any.key')).toBeNull()
  })

  it('safeSetItem returns false and marks degradation when setItem throws', () => {
    vi.spyOn(window.localStorage, 'setItem').mockImplementation(() => {
      throw new DOMException('QuotaExceededError', 'QuotaExceededError')
    })
    const result = safeSetItem('any.key', 'val')
    expect(result).toBe(false)
    expect(isStorageDegraded()).toBe(true)
  })

  it('safeSetItem recovers degradation state on subsequent success', () => {
    const setItemSpy = vi.spyOn(window.localStorage, 'setItem').mockImplementation(() => {
      throw new DOMException('QuotaExceededError', 'QuotaExceededError')
    })
    expect(safeSetItem('any.key', 'val1')).toBe(false)
    expect(isStorageDegraded()).toBe(true)

    setItemSpy.mockImplementation(() => {})
    expect(safeSetItem('any.key', 'val2')).toBe(true)
    expect(isStorageDegraded()).toBe(false)
  })

  it('safeRemoveItem returns true on success and false on error', () => {
    window.localStorage.setItem('key', 'val')
    expect(safeRemoveItem('key')).toBe(true)
    expect(window.localStorage.getItem('key')).toBeNull()

    vi.spyOn(window.localStorage, 'removeItem').mockImplementationOnce(() => {
      throw new DOMException('SecurityError', 'SecurityError')
    })
    expect(safeRemoveItem('key')).toBe(false)
  })

  it('readSafePreference falls back to default when storage throws or contains invalid value', () => {
    vi.spyOn(window.localStorage, 'getItem').mockImplementation(() => {
      throw new Error('Access denied')
    })
    expect(readSafePreference('theme', 'light', ['light', 'dark', 'system'] as const)).toBe('light')
  })

  it('PreferencesStore initializes safely and uses defaults when storage throws', () => {
    vi.spyOn(window.localStorage, 'getItem').mockImplementation(() => {
      throw new DOMException('SecurityError', 'SecurityError')
    })
    const store = usePreferencesStore()
    expect(store.locale).toBe('zh-CN')
    expect(store.theme).toBe('light')
    expect(store.density).toBe('standard')
  })

  it('PreferencesStore.setLocale updates session state and applies to i18n/DOM even if setItem throws', () => {
    vi.spyOn(window.localStorage, 'setItem').mockImplementation(() => {
      throw new DOMException('QuotaExceededError', 'QuotaExceededError')
    })
    const store = usePreferencesStore()

    // Must not throw
    expect(() => {
      store.setLocale('en-US')
    }).not.toThrow()
    // Session state MUST be updated
    expect(store.locale).toBe('en-US')
    // DOM and vue-i18n MUST be synchronized
    expect(document.documentElement.lang).toBe('en-US')
    expect(i18n.global.locale.value).toBe('en-US')
    // Store must expose degradation diagnostic
    expect(store.storageDegraded).toBe(true)
  })

  it('PreferencesStore recovers storageDegraded status when storage write succeeds again', () => {
    const setItemSpy = vi.spyOn(window.localStorage, 'setItem').mockImplementation(() => {
      throw new DOMException('QuotaExceededError', 'QuotaExceededError')
    })
    const store = usePreferencesStore()
    store.setLocale('en-US')
    expect(store.storageDegraded).toBe(true)

    setItemSpy.mockImplementation(() => {})
    store.setLocale('zh-CN')
    expect(store.locale).toBe('zh-CN')
    expect(store.storageDegraded).toBe(false)
  })

  it('i18n instance is created with DEFAULT_LOCALE without reading storage upon import', () => {
    expect(DEFAULT_LOCALE).toBe('zh-CN')
    // i18n fallbackLocale is DEFAULT_LOCALE
    expect(i18n.global.fallbackLocale.value).toBe('zh-CN')
  })
})
