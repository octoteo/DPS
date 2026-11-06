import { afterEach } from 'vitest'
import { config } from '@vue/test-utils'
import { i18n } from '@/i18n'

// happy-dom 环境兼容防护：确保 Vue 3.5 运行时指令中 (instanceof Document / ShadowRoot) 正确识别
// 无论测试环境运行期间还是 teardown 阶段，均保证全局 Document 与 ShadowRoot 标识符永不为 undefined
class FallbackDocument {}
class FallbackShadowRoot {}

const g = globalThis as unknown as Record<string, unknown>
if (typeof g.Document === 'undefined') {
  Object.defineProperty(g, 'Document', {
    value: typeof window !== 'undefined' && window.Document ? window.Document : FallbackDocument,
    writable: true,
    configurable: true,
  })
}
if (typeof g.ShadowRoot === 'undefined') {
  Object.defineProperty(g, 'ShadowRoot', {
    value: typeof window !== 'undefined' && window.ShadowRoot ? window.ShadowRoot : FallbackShadowRoot,
    writable: true,
    configurable: true,
  })
}

// 全局注册 i18n 插件，确保所有组件测试在挂载时均具备完备的本地化能力
config.global.plugins = [i18n]

afterEach(() => {
  document.body.innerHTML = ''
})
