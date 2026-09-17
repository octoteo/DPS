import { defineStore } from 'pinia'
import { i18n } from '@/i18n'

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
    /**
     * 将当前偏好应用到运行环境：
     * 1. 解析系统颜色并写入 dataset.theme
     * 2. 设置界面密度 dataset.density
     * 3. 设置 HTML lang 属性
     * 4. 同步至全局 vue-i18n 实例，确保组件挂载前及语言切换后国际化状态一致
     */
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

      // 同步 vue-i18n 全局响应式语言状态，解决刷新或启动后恢复中文的缺陷（P2）
      if (i18n.global.locale.value !== this.locale) {
        i18n.global.locale.value = this.locale
      }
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
    /**
     * 统一更新应用语言偏好并同步全系统。
     * 持久化到 localStorage，并通过 apply() 联动更新 DOM lang 与 vue-i18n 实例。
     */
    setLocale(locale: LocalePreference): void {
      this.locale = locale
      window.localStorage.setItem(allowedKeys.locale, locale)
      this.apply()
    },
  },
})
