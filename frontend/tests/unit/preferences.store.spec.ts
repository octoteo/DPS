import { beforeEach, describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { usePreferencesStore } from '@/stores/preferences.store'
import { i18n, readStoredLocale } from '@/i18n'

describe('Preferences Store & i18n Synchronization', () => {
  beforeEach(() => {
    window.localStorage.clear()
    document.documentElement.lang = 'zh-CN'
    i18n.global.locale.value = 'zh-CN'
    setActivePinia(createPinia())
  })

  it('initializes locale from localStorage when pre-configured', () => {
    window.localStorage.setItem('dps.preference.locale', 'en-US')
    const preferences = usePreferencesStore()
    expect(preferences.locale).toBe('en-US')
  })

  it('synchronizes document lang and vue-i18n instance on apply()', () => {
    window.localStorage.setItem('dps.preference.locale', 'en-US')
    const preferences = usePreferencesStore()

    // 挂载前应用偏好，模拟 main.ts 启动阶段
    preferences.apply()

    expect(document.documentElement.lang).toBe('en-US')
    expect(i18n.global.locale.value).toBe('en-US')
    expect(i18n.global.t('nav.overview')).toBe('Production Overview')
  })

  it('unifies locale switching through setLocale', () => {
    const preferences = usePreferencesStore()

    // 切换至英文
    preferences.setLocale('en-US')
    expect(preferences.locale).toBe('en-US')
    expect(window.localStorage.getItem('dps.preference.locale')).toBe('en-US')
    expect(document.documentElement.lang).toBe('en-US')
    expect(i18n.global.locale.value).toBe('en-US')
    expect(i18n.global.t('nav.overview')).toBe('Production Overview')

    // 切换回中文
    preferences.setLocale('zh-CN')
    expect(preferences.locale).toBe('zh-CN')
    expect(window.localStorage.getItem('dps.preference.locale')).toBe('zh-CN')
    expect(document.documentElement.lang).toBe('zh-CN')
    expect(i18n.global.locale.value).toBe('zh-CN')
    expect(i18n.global.t('nav.overview')).toBe('生产总览')
  })

  it('resolves readStoredLocale correctly with fallback guard', () => {
    expect(readStoredLocale()).toBe('zh-CN')

    window.localStorage.setItem('dps.preference.locale', 'en-US')
    expect(readStoredLocale()).toBe('en-US')

    window.localStorage.setItem('dps.preference.locale', 'invalid-locale')
    expect(readStoredLocale()).toBe('zh-CN')
  })
})
