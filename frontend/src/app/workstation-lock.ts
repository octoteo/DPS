import type { AuthPort } from '@/api/auth-client'
import { ApplicationError } from '@/api/http-client'
import type { RealtimeCoordinator } from '@/realtime/realtime-coordinator'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'

export async function lockWorkstation(
  auth: Pick<AuthPort, 'lockWorkstation'>,
  coordinator: Pick<RealtimeCoordinator, 'stop'>,
): Promise<void> {
  await auth.lockWorkstation()

  const session = useSessionStore()
  const runtime = useRuntimeStore()
  session.lock()
  runtime.lockProjection('工作站已由 Server 锁定；Runtime Projection 已从 HMI 内存清除')
  await coordinator.stop()
}

export async function unlockWorkstation(
  auth: Pick<AuthPort, 'unlockWorkstation' | 'refreshAntiforgery'>,
  coordinator: Pick<RealtimeCoordinator, 'start'>,
  password: string,
): Promise<void> {
  try {
    await auth.unlockWorkstation({ password })
  } catch (cause) {
    // The prior unlock may have succeeded while the following Bootstrap failed. A retry then
    // receives this stable conflict and must continue with authoritative Bootstrap recovery.
    if (!(cause instanceof ApplicationError && cause.problem.code === 'WorkstationNotLocked')) {
      throw cause
    }
  }

  await coordinator.start()
  const session = useSessionStore()
  if (!session.authenticated || session.locked) {
    throw new Error('Server 未返回已解锁的 CurrentUser；工作站继续保持锁定。')
  }
  await auth.refreshAntiforgery()
}
