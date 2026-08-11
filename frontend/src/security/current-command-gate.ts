import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import type { RuntimeCommandGateContext } from './command-gates'

export function currentCommandGateContext(): RuntimeCommandGateContext {
  const runtime = useRuntimeStore()
  const session = useSessionStore()
  const snapshot = runtime.snapshot
  const bootstrap = runtime.bootstrap
  return {
    permissions: session.user?.permissions ?? [],
    clientState: runtime.clientState,
    recentReauthenticationSatisfied: session.hasRecentReauthentication(),
    serviceReady: bootstrap?.serviceReady === true && snapshot?.serviceReady === true,
    operationalReady: bootstrap?.operationalReady === true && snapshot?.operationalReady === true,
    operationalDisabledReasons:
      snapshot?.operationalDisabledReasons ?? bootstrap?.operationalDisabledReasons ?? [],
    operatingMode: snapshot?.operatingMode ?? 'Unknown',
    runtimeState: snapshot?.runtimeState ?? bootstrap?.runtimeState ?? 'Unknown',
  }
}
