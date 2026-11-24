import { defineStore } from 'pinia'
import { i18n, LOCALE_STORAGE_KEY, readStoredLocale, type SupportedLocale } from '@/i18n'
import { safeSetItem, readSafePreference, isStorageDegraded } from '@/utils/preference-storage'

export type ThemePreference = 'light' | 'dark' | 'system'
export type DensityPreference = 'compact' | 'standard' | 'comfortable'
export type VirtualKeyboardPreference = 'auto' | 'enabled' | 'disabled'

const allowedKeys = {
  theme: 'dps.preference.theme',
  density: 'dps.preference.density',
  locale: LOCALE_STORAGE_KEY,
  virtualKeyboard: 'dps.preference.virtual_keyboard',
} as const

/**
 * 环境感知辅助函数：判断在 'auto' 策略下是否应激活触控虚拟键盘
 * 1. URL 包含 touch=1, touch=true, kiosk=1, vk=1 明确指定触控/一体机场景 -> 激活
 * 2. 生产构建运行环境（现场工控一体机专用 HMI） -> 激活（默认开启，保障现场无实体键盘时正常交互）
 * 3. 本地开发环境（DEV）：若检测到触控特征（粗指针/触控点/触控事件）则激活，纯鼠标桌面环境则静默关闭
 */
export function resolveAutoVirtualKeyboard(): boolean {
  if (typeof window !== 'undefined' && window.location.search) {
    const search = window.location.search
    if (
      search.includes('touch=1') ||
      search.includes('touch=true') ||
      search.includes('kiosk=1') ||
      search.includes('vk=1')
    ) {
      return true
    }
    if (search.includes('touch=0') || search.includes('vk=0')) {
      return false
    }
  }

  // 1. 生产发布环境（现场工控一体机终端交付场景）：默认开启兜底保障
  // 工业一体机通常作为 HMI 专用终端部署，现场操作员极可能无外接实体键盘；
  // 生产环境默认激活虚拟键盘，现场亦可通过键盘控制栏随时一键关闭并持久化。
  if (import.meta.env.PROD) {
    return true
  }

  // 2. 本地开发与测试调试环境（DEV）：硬件与输入设备特征探测
  if (typeof window !== 'undefined') {
    try {
      const hasMatchMedia = typeof window.matchMedia === 'function'
      const isCoarsePointer = hasMatchMedia && window.matchMedia('(pointer: coarse)').matches
      const hasAnyCoarsePointer = hasMatchMedia && window.matchMedia('(any-pointer: coarse)').matches
      const hasTouchPoints = typeof navigator !== 'undefined' && navigator.maxTouchPoints > 0
      const hasTouchEvent = 'ontouchstart' in window

      // 若具备任何触控特征，则激活虚拟键盘
      if (isCoarsePointer || hasAnyCoarsePointer || hasTouchPoints || hasTouchEvent) {
        return true
      }
    } catch {
      // 静默降级
    }
  }

  // 本地纯开发调试环境且无触控特征时静默关闭（避免遮挡普通桌面排版调试）
  return false
}

export const usePreferencesStore = defineStore('preferences', {
  state: () => ({
    theme: readSafePreference(allowedKeys.theme, 'light', ['light', 'dark', 'system'] as const),
    density: readSafePreference(allowedKeys.density, 'standard', [
      'compact',
      'standard',
      'comfortable',
    ] as const),
    locale: readStoredLocale(),
    virtualKeyboard: readSafePreference(allowedKeys.virtualKeyboard, 'auto', [
      'auto',
      'enabled',
      'disabled',
    ] as const),
    storageDegraded: isStorageDegraded(),
  }),
  getters: {
    /**
     * 当前运行环境下工业触控虚拟全键盘是否处于开启状态
     */
    isVirtualKeyboardEnabled(state): boolean {
      if (state.virtualKeyboard === 'enabled') return true
      if (state.virtualKeyboard === 'disabled') return false
      return resolveAutoVirtualKeyboard()
    },
  },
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
      safeSetItem(allowedKeys.theme, theme)
      this.storageDegraded = isStorageDegraded()
    },
    setDensity(density: DensityPreference): void {
      this.density = density
      this.apply()
      safeSetItem(allowedKeys.density, density)
      this.storageDegraded = isStorageDegraded()
    },
    /**
     * 统一更新应用语言偏好并同步全系统。
     * 先完整更新当前会话状态并应用至 DOM 与 i18n，再尝试持久化到 localStorage。
     * 持久化失败不得中断界面同步或回滚已生效语言，但保留最小诊断状态。
     */
    setLocale(locale: SupportedLocale): void {
      this.locale = locale
      this.apply()
      safeSetItem(allowedKeys.locale, locale)
      this.storageDegraded = isStorageDegraded()
    },
    /**
     * 设置屏幕虚拟键盘偏好：
     * 'auto'（生产环境或特定URL参数开启，开发默认关闭）| 'enabled'（强制开启）| 'disabled'（强制关闭）
     */
    setVirtualKeyboard(preference: VirtualKeyboardPreference): void {
      this.virtualKeyboard = preference
      safeSetItem(allowedKeys.virtualKeyboard, preference)
      this.storageDegraded = isStorageDegraded()
    },
  },
})
