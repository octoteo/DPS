import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap } from '../helpers/contracts'

describe('Session Store', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.useRealTimers()
  })

  it('projects the Server lock fact and clears recent reauthentication when locked', () => {
    const currentUser = makeBootstrap().currentUser
    if (!currentUser) throw new Error('Test Bootstrap must have a user.')
    const session = useSessionStore()
    session.replaceUser({
      ...currentUser,
      sessionLocked: true,
      recentReauthenticationUntil: '2099-01-01T00:00:00.000Z',
    })

    expect(session.locked).toBe(true)
    session.lock()
    expect(session.user?.recentReauthenticationUntil).toBeNull()
  })

  it('recognizes only a future recent-reauthentication claim', () => {
    vi.useFakeTimers()
    vi.setSystemTime(new Date('2026-08-11T00:00:00.000Z'))
    const currentUser = makeBootstrap().currentUser
    if (!currentUser) throw new Error('Test Bootstrap must have a user.')
    const session = useSessionStore()
    session.replaceUser(currentUser)

    session.markReauthenticated('2026-08-11T00:05:00.000Z')
    expect(session.hasRecentReauthentication()).toBe(true)
    vi.setSystemTime(new Date('2026-08-11T00:06:00.000Z'))
    expect(session.hasRecentReauthentication()).toBe(false)
  })
})
