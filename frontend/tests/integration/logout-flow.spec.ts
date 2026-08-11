import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { terminateSession } from '@/app/terminate-session'
import { createDpsRouter } from '@/router'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

describe('Shell logout integration', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('clears local Session and Runtime even when Server logout fails', async () => {
    const session = useSessionStore()
    const runtime = useRuntimeStore()
    const bootstrap = makeBootstrap()
    session.replaceUser(bootstrap.currentUser)
    runtime.markResyncing('test setup')
    runtime.acceptBootstrap(bootstrap)
    runtime.replaceSnapshot(makeSnapshot())
    runtime.markLive()
    const router = createDpsRouter(createMemoryHistory())
    await router.push('/overview')
    const logout = vi.fn().mockRejectedValue(new Error('Server unavailable'))
    const stop = vi.fn().mockResolvedValue(undefined)

    const result = await terminateSession({ logout }, { stop }, router)

    expect(result.serverLogoutConfirmed).toBe(false)
    expect(stop).toHaveBeenCalledOnce()
    expect(session.status).toBe('Anonymous')
    expect(session.user).toBeNull()
    expect(runtime.snapshot).toBeNull()
    expect(runtime.bootstrap).toBeNull()
    expect(router.currentRoute.value.path).toBe('/login')
    expect(router.currentRoute.value.query.logout).toBe('local-only')
  })
})
