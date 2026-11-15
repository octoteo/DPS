import { AuthClient, type AuthPort } from '@/api/auth-client'
import { CommandClient, type CommandPort } from '@/api/command-client'
import { SameOriginHttpClient } from '@/api/http-client'
import { QueryClient, type QueryPort } from '@/api/query-client'
import { RealtimeCoordinator } from '@/realtime/realtime-coordinator'
import type { RealtimePort } from '@/realtime/realtime-port'
import { SignalRClient } from '@/realtime/signalr-client'
import { router } from '@/router'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { useDictStore, setDictQueryPort } from '@/stores/dict.store'
import { useDeviceHealthStore, setDeviceHealthQueryPort } from '@/stores/device-health.store'
import { setSubscriptionQueryClient } from '@/stores/subscription.store'
import { currentCommandGateContext } from '@/security/current-command-gate'

export interface AppServices {
  auth: AuthPort
  query: QueryPort
  commands: CommandPort
  realtime: RealtimePort
  coordinator: RealtimeCoordinator
}

export async function createAppServices(): Promise<AppServices> {
  if (import.meta.env.DEV && import.meta.env.VITE_ENABLE_CONTRACT_SIMULATOR === 'true') {
    const { createSimulatorServices } = await import('@/simulator/create-simulator-services')
    return createSimulatorServices()
  }

  let coordinator: RealtimeCoordinator | null = null
  const invalidateSession = (): void => {
    const currentPath = router.currentRoute.value.fullPath
    useSessionStore().expire()
    useRuntimeStore().resetForAnonymous()
    useDictStore().invalidateAll()
    useDeviceHealthStore().reset()
    if (coordinator) void coordinator.stop()
    if (router.currentRoute.value.path !== '/login') {
      void router.replace({ path: '/login', query: { redirect: currentPath } })
    }
  }
  const http = new SameOriginHttpClient(invalidateSession)
  const auth = new AuthClient(http)
  const query = new QueryClient(http)
  setDictQueryPort(query)
  setDeviceHealthQueryPort(query)
  setSubscriptionQueryClient(query)
  const commands = new CommandClient(http, currentCommandGateContext)
  const realtime = new SignalRClient()
  coordinator = new RealtimeCoordinator(query, realtime, undefined, invalidateSession)
  return { auth, query, commands, realtime, coordinator }
}
