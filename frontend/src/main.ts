import { createApp, type Component } from 'vue'
import { createPinia } from 'pinia'
import App from './App.vue'
import { createAppServices } from './app/services'
import { appServicesKey } from './app/service-key'
import { i18n } from './i18n'
import { router } from './router'
import { resolvePostAuthRedirect } from './router/post-auth-redirect'
import { usePreferencesStore } from './stores/preferences.store'
import { useRuntimeStore } from './stores/runtime.store'
import { useSessionStore } from './stores/session.store'
import { initGlobalVirtualKeyboard } from './app/use-global-virtual-keyboard'
import { installCryptoRandomUuidPolyfill } from './utils/uuid'
import './styles/index.css'

installCryptoRandomUuidPolyfill()

async function bootstrapApplication(): Promise<void> {
  const app = createApp(App as Component)
  const pinia = createPinia()
  app.use(pinia)
  const services = await createAppServices()
  app.use(router)
  app.use(i18n)
  app.provide(appServicesKey, services)
  usePreferencesStore(pinia).apply()
  initGlobalVirtualKeyboard(router)
  app.mount('#app')
  await services.coordinator.start()

  const session = useSessionStore(pinia)
  const runtime = useRuntimeStore(pinia)

  if (import.meta.env.DEV && typeof window !== 'undefined') {
    ;(window as unknown as { __dps_runtime_store__?: typeof runtime }).__dps_runtime_store__ = runtime
    // 仅开发构建暴露服务容器，供 E2E / 现场联调通过受控 Command 通道预置现场事实
    // （例如工位空盘就绪）。生产构建不会包含该分支，不构成对外接口。
    ;(
      window as unknown as {
        __dps_services__?: typeof services
      }
    ).__dps_services__ = services
  }
  const requested = router.currentRoute.value.query.redirect
  const redirect = resolvePostAuthRedirect(requested)
  if (
    session.authenticated &&
    session.user?.requiresPasswordChange &&
    runtime.clientState !== 'VersionMismatch'
  ) {
    await router.replace({ path: '/change-password', query: { redirect } })
    return
  }
  if (
    session.authenticated &&
    !session.user?.requiresPasswordChange &&
    ['/login', '/change-password'].includes(router.currentRoute.value.path)
  ) {
    await router.replace(redirect)
  }
}

void bootstrapApplication()
