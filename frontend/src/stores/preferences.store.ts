import { defineStore } from 'pinia'
import { i18n, LOCALE_STORAGE_KEY, readStoredLocale, type SupportedLocale } from '@/i18n'
import { safeSetItem, readSafePreference, isStorageDegraded } from '@/utils/preference-storage'

export type ThemePreference = 'light' | 'dark' | 'system'
export type DensityPreference = 'compact' | 'standard' | 'comfortable'

const allowedKeys = {
  theme: 'dps.preference.theme',
  density: 'dps.preference.density',
  locale: LOCALE_STORAGE_KEY,
} as const

export const usePreferencesStore = defineStore('preferences', {
  state: () => ({
    theme: readSafePreference(allowedKeys.theme, 'light', ['light', 'dark', 'system'] as const),
    density: readSafePreference(allowedKeys.density, 'standard', [
      'compact',
      'standard',
      'comfortable',
    ] as const),
    locale: readStoredLocale(),
    storageDegraded: isStorageDegraded(),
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

      // 同步 vue-i18n 全局响应式语言状态，确保启动恢复与即时切换一致
      if (i18n.global.locale.value !== this.locale) {
        i18n.global.locale.value = this.locale
      }
    },
    setTheme(theme: ThemePreference): void {
      this.theme = theme
      this.apply()
      const saved = safeSetItem(allowedKeys.theme, theme)
      this.storageDegraded = !saved
    },
    setDensity(density: DensityPreference): void {
      this.density = density
      this.apply()
      const saved = safeSetItem(allowedKeys.density, density)
      this.storageDegraded = !saved
    },
    /**
     * 统一更新应用语言偏好并同步全系统。
     * 先完整更新当前会话状态并应用至 DOM 与 i18n，再尝试持久化到 localStorage。
     * 持久化失败不得中断界面同步或回滚已生效语言，但保留最小诊断状态。
     */
    setLocale(locale: SupportedLocale): void {
      this.locale = locale
      this.apply()
      const saved = safeSetItem(allowedKeys.locale, locale)
      this.storageDegraded = !saved
    },
  },
})
