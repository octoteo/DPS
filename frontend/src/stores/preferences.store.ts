import { defineStore } from 'pinia'

export type ThemePreference = 'light' | 'dark' | 'system'
export type DensityPreference = 'compact' | 'standard' | 'comfortable'
export type LocalePreference = 'zh-CN' | 'en-US'

const allowedKeys = {
  theme: 'dps.preference.theme',
  density: 'dps.preference.density',
  locale: 'dps.preference.locale',
} as const

function readPreference<T extends string>(key: string, fallback: T, values: readonly T[]): T {
  const value = window.localStorage.getItem(key)
  return value && values.includes(value as T) ? (value as T) : fallback
}

export const usePreferencesStore = defineStore('preferences', {
  state: () => ({
    theme: readPreference(allowedKeys.theme, 'light', ['light', 'dark', 'system'] as const),
    density: readPreference(allowedKeys.density, 'standard', ['compact', 'standard', 'comfortable'] as const),
    locale: readPreference(allowedKeys.locale, 'zh-CN', ['zh-CN', 'en-US'] as const),
  }),
  actions: {
    apply(): void {
      const resolvedTheme =
        this.theme === 'system'
          ? window.matchMedia('(prefers-color-scheme: dark)').matches
            ? 'dark'
            : 'light'
          : this.theme
      document.documentElement.dataset.theme = resolvedTheme
      document.documentElement.dataset.density = this.density
      document.documentElement.lang = this.locale
    },
    setTheme(theme: ThemePreference): void {
      this.theme = theme
      window.localStorage.setItem(allowedKeys.theme, theme)
      this.apply()
    },
    setDensity(density: DensityPreference): void {
      this.density = density
      window.localStorage.setItem(allowedKeys.density, density)
      this.apply()
    },
    setLocale(locale: LocalePreference): void {
      this.locale = locale
      window.localStorage.setItem(allowedKeys.locale, locale)
      this.apply()
    },
  },
})
