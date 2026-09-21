import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'

let storage: typeof import('@/utils/preference-storage')
let usePreferencesStore: (typeof import('@/stores/preferences.store'))['usePreferencesStore']
let i18n: (typeof import('@/i18n'))['i18n']

describe('Preference Storage Boundary & Failure Isolation', () => {
  beforeEach(async () => {
    vi.restoreAllMocks()
    window.localStorage.clear()
    vi.resetModules()
    storage = await import('@/utils/preference-storage')
    ;({ usePreferencesStore } = await import('@/stores/preferences.store'))
    ;({ i18n } = await import('@/i18n'))
    setActivePinia(createPinia())
  })
  afterEach(() => vi.restoreAllMocks())

  it('marks failed reads and distinguishes missing or invalid preferences', () => {
    expect(storage.safeGetItem('missing')).toBeNull()
    expect(storage.isStorageDegraded()).toBe(false)
    window.localStorage.setItem('theme', 'invalid')
    expect(storage.readSafePreference('theme', 'light', ['light', 'dark'])).toBe('light')
    expect(storage.isStorageDegraded()).toBe(false)
    vi.spyOn(window.localStorage, 'getItem').mockImplementation(() => {
      throw new DOMException('Access denied', 'SecurityError')
    })
    expect(storage.safeGetItem('theme')).toBeNull()
    expect(storage.readSafePreference('theme', 'light', ['light', 'dark'])).toBe('light')
    expect(storage.isStorageDegraded()).toBe(true)
  })

  it('only clears a failed read after that key is read successfully', () => {
    const getItem = vi.spyOn(window.localStorage, 'getItem').mockImplementationOnce(() => {
      throw new DOMException('Access denied', 'SecurityError')
    })
    storage.safeGetItem('dps.preference.locale')
    expect(storage.isStorageDegraded()).toBe(true)
    storage.safeGetItem('dps.preference.theme')
    storage.safeSetItem('dps.preference.locale', 'en-US')
    expect(storage.isStorageDegraded()).toBe(true)
    getItem.mockRestore()
    expect(storage.safeGetItem('dps.preference.locale')).toBe('en-US')
    expect(storage.isStorageDegraded()).toBe(false)
  })

  it('returns false on a failed write and recovers after a successful write', () => {
    const setItem = vi.spyOn(window.localStorage, 'setItem').mockImplementation(() => {
      throw new DOMException('Quota exceeded', 'QuotaExceededError')
    })
    expect(storage.safeSetItem('key', 'value')).toBe(false)
    expect(storage.isStorageDegraded()).toBe(true)
    setItem.mockRestore()
    expect(storage.safeSetItem('key', 'value')).toBe(true)
    expect(storage.isStorageDegraded()).toBe(false)
    expect(window.localStorage.getItem('key')).toBe('value')
  })

  it('isolates deletion failures and clears them after successful deletion', () => {
    window.localStorage.setItem('key', 'value')
    const removeItem = vi.spyOn(window.localStorage, 'removeItem').mockImplementation(() => {
      throw new DOMException('Access denied', 'SecurityError')
    })
    expect(storage.safeRemoveItem('key')).toBe(false)
    expect(storage.isStorageDegraded()).toBe(true)
    removeItem.mockRestore()
    expect(storage.safeRemoveItem('key')).toBe(true)
    expect(storage.isStorageDegraded()).toBe(false)
    expect(window.localStorage.getItem('key')).toBeNull()
  })

  it('initializes all preferences safely when the localStorage getter throws', () => {
    vi.spyOn(window, 'localStorage', 'get').mockImplementation(() => {
      throw new DOMException('Access denied', 'SecurityError')
    })
    const store = usePreferencesStore()
    expect(() => {
      store.apply()
    }).not.toThrow()
    expect(store.locale).toBe('zh-CN')
    expect(store.theme).toBe('light')
    expect(store.density).toBe('standard')
    expect(store.storageDegraded).toBe(true)
    expect(() => {
      store.setLocale('en-US')
    }).not.toThrow()
    expect(i18n.global.locale.value).toBe('en-US')
    expect(document.documentElement.lang).toBe('en-US')
  })

  it('initializes all preferences safely when getItem throws', () => {
    vi.spyOn(window.localStorage, 'getItem').mockImplementation(() => {
      throw new DOMException('Access denied', 'SecurityError')
    })
    const store = usePreferencesStore()
    expect(store.locale).toBe('zh-CN')
    expect(store.theme).toBe('light')
    expect(store.density).toBe('standard')
    expect(store.storageDegraded).toBe(true)
  })

  it('keeps session state synchronized despite write failure and recovers persistence', () => {
    const setItem = vi.spyOn(window.localStorage, 'setItem').mockImplementation(() => {
      throw new DOMException('Quota exceeded', 'QuotaExceededError')
    })
    const store = usePreferencesStore()
    expect(() => {
      store.setLocale('en-US')
    }).not.toThrow()
    expect(store.locale).toBe('en-US')
    expect(i18n.global.locale.value).toBe('en-US')
    expect(document.documentElement.lang).toBe('en-US')
    expect(store.storageDegraded).toBe(true)
    setItem.mockRestore()
    store.setLocale('zh-CN')
    expect(store.locale).toBe('zh-CN')
    expect(store.storageDegraded).toBe(false)
    expect(window.localStorage.getItem('dps.preference.locale')).toBe('zh-CN')
  })

  it('does not let another preference write clear an unsaved locale diagnostic', () => {
    const setItem = vi.spyOn(window.localStorage, 'setItem').mockImplementationOnce(() => {
      throw new DOMException('Quota exceeded', 'QuotaExceededError')
    })
    const store = usePreferencesStore()
    store.setLocale('en-US')
    setItem.mockRestore()
    store.setTheme('dark')
    store.setDensity('compact')
    expect(store.storageDegraded).toBe(true)
    store.setLocale('en-US')
    expect(store.storageDegraded).toBe(false)
    expect(window.localStorage.getItem('dps.preference.locale')).toBe('en-US')
  })

  it('i18n import does not access storage and starts with the default locale', async () => {
    vi.resetModules()
    const getter = vi.spyOn(window, 'localStorage', 'get').mockImplementation(() => {
      throw new DOMException('Access denied', 'SecurityError')
    })
    const fresh = await import('@/i18n')
    expect(getter).not.toHaveBeenCalled()
    expect(fresh.i18n.global.locale.value).toBe('zh-CN')
    expect(fresh.i18n.global.fallbackLocale.value).toBe('zh-CN')
  })
})
