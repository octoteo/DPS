import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { lockWorkstation, unlockWorkstation } from '@/app/workstation-lock'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

describe('workstation lock integration', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('marks the projection Stale only after the Server confirms lock and stops Realtime', async () => {
    const session = useSessionStore()
    const runtime = useRuntimeStore()
    const bootstrap = makeBootstrap()
    session.replaceUser(bootstrap.currentUser)
    runtime.markResyncing('test setup')
    runtime.acceptBootstrap(bootstrap)
    runtime.replaceSnapshot(makeSnapshot())
    runtime.markLive()
    const lock = vi.fn().mockResolvedValue(undefined)
    const stop = vi.fn().mockResolvedValue(undefined)

    await lockWorkstation({ lockWorkstation: lock }, { stop })

    expect(lock).toHaveBeenCalledOnce()
    expect(stop).toHaveBeenCalledOnce()
    expect(session.locked).toBe(true)
    expect(session.user?.sessionLocked).toBe(true)
    expect(runtime.clientState).toBe('Stale')
    expect(runtime.snapshot).toBeNull()
    expect(runtime.resyncReason).toContain('Server 锁定')
  })

  it('keeps the overlay locked until authoritative Bootstrap returns an unlocked user', async () => {
    const session = useSessionStore()
    const currentUser = makeBootstrap().currentUser
    if (!currentUser) throw new Error('Test Bootstrap must have a user.')
    session.replaceUser({ ...currentUser, sessionLocked: true })
    const unlock = vi.fn().mockResolvedValue(undefined)
    const refreshAntiforgery = vi.fn().mockResolvedValue({
      headerName: 'X-XSRF-TOKEN',
      requestToken: 'unlocked-token',
    })
    const start = vi.fn().mockImplementation(() => {
      session.replaceUser({ ...currentUser, sessionLocked: false })
      return Promise.resolve()
    })

    await unlockWorkstation({ unlockWorkstation: unlock, refreshAntiforgery }, { start }, 'Current-Passw0rd!')

    expect(unlock).toHaveBeenCalledWith({ password: 'Current-Passw0rd!' })
    expect(start).toHaveBeenCalledOnce()
    expect(refreshAntiforgery).toHaveBeenCalledOnce()
    expect(session.authenticated).toBe(true)
    expect(session.locked).toBe(false)
  })
})
