import type { Router } from 'vue-router'
import type { AuthPort } from '@/api/auth-client'
import type { RealtimeCoordinator } from '@/realtime/realtime-coordinator'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'

export interface TerminateSessionResult {
  serverLogoutConfirmed: boolean
  error: unknown
}

export async function terminateSession(
  auth: Pick<AuthPort, 'logout'>,
  coordinator: Pick<RealtimeCoordinator, 'stop'>,
  router: Router,
): Promise<TerminateSessionResult> {
  let serverError: unknown = null
  let coordinatorError: unknown = null
  try {
    await auth.logout()
  } catch (cause) {
    serverError = cause
  }

  try {
    await coordinator.stop()
  } catch (cause) {
    coordinatorError = cause
  } finally {
    useSessionStore().expire()
    useRuntimeStore().resetForAnonymous()
  }

  await router.replace(serverError ? { path: '/login', query: { logout: 'local-only' } } : '/login')
  return {
    serverLogoutConfirmed: serverError === null,
    error: serverError ?? coordinatorError,
  }
}
