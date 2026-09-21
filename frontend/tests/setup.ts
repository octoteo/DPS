import { afterEach } from 'vitest'
import { config } from '@vue/test-utils'
import { i18n } from '@/i18n'

// 全局注册 i18n 插件，确保所有组件测试在挂载时均具备完备的本地化能力
config.global.plugins = [i18n]

afterEach(() => {
  document.body.innerHTML = ''
})
