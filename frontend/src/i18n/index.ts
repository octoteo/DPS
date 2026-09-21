import { getCurrentInstance } from 'vue'
import { createI18n, useI18n } from 'vue-i18n'
import { DEFAULT_LOCALE, LOCALE_STORAGE_KEY, toSupportedLocale, type SupportedLocale } from './locale'
import { messages, type MessageKey } from './messages'
import { safeGetItem } from '@/utils/preference-storage'

export * from './locale'
export * from './messages'

/**
 * 安全读取持久化的语言偏好并规范化为受支持的 locale。
 * 通过 safeGetItem 隔离存储异常，读取失败或值非法时安全回退至 DEFAULT_LOCALE。
 */
export function readStoredLocale(): SupportedLocale {
  return toSupportedLocale(safeGetItem(LOCALE_STORAGE_KEY))
}

/**
 * 全局 i18n 实例。
 * 模块导入时不访问浏览器存储，统一使用 DEFAULT_LOCALE ('zh-CN') 创建。
 * 偏好恢复与同步由应用启动阶段经 PreferencesStore 在 app.mount() 前显式完成。
 */
export const i18n = createI18n({
  legacy: false,
  locale: DEFAULT_LOCALE,
  fallbackLocale: DEFAULT_LOCALE,
  messages,
})

export interface SafeI18nContext {
  t: (key: MessageKey, ...args: unknown[]) => string
  locale: { value: string }
}

/**
 * 组件内或外部获取 i18n 翻译能力。
 * 若在 Vue 组件 setup 上下文内，依赖应用注入的 vue-i18n 插件；
 * 若在组件外部调用，回退至全局单例实例。
 * 移除了宽泛 catch，使插件未安装等编程错误在开发/测试期明确暴露。
 */
export function useSafeI18n(): SafeI18nContext {
  const instance = getCurrentInstance()
  if (!instance) {
    return {
      t: (key: MessageKey, ...args: unknown[]) =>
        (i18n.global.t as unknown as (k: string, ...a: unknown[]) => string)(key, ...args),
      locale: i18n.global.locale,
    }
  }

  const composer = useI18n()
  return {
    t: (key: MessageKey, ...args: unknown[]) =>
      (composer.t as unknown as (k: string, ...a: unknown[]) => string)(key, ...args),
    locale: composer.locale,
  }
}
