import { afterEach } from 'vitest'
import { config } from '@vue/test-utils'
import { i18n } from '@/i18n'

// happy-dom 环境兼容防护：确保 Vue 3.5 运行时指令中 (instanceof Document / ShadowRoot) 正确识别
const g = globalThis as unknown as Record<string, unknown>
if (typeof g.Document === 'undefined') {
  Object.defineProperty(g, 'Document', {
    value: window.Document,
    writable: true,
    configurable: true,
  })
}
if (typeof g.ShadowRoot === 'undefined') {
  Object.defineProperty(g, 'ShadowRoot', {
    value: window.ShadowRoot,
    writable: true,
    configurable: true,
  })
}

// 全局注册 i18n 插件，确保所有组件测试在挂载时均具备完备的本地化能力
config.global.plugins = [i18n]

afterEach(() => {
  document.body.innerHTML = ''
})
