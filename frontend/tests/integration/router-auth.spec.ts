import { beforeEach, describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory } from 'vue-router'
import { createDpsRouter } from '@/router'
import { useSessionStore } from '@/stores/session.store'

describe('Router authentication and authorization', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('redirects an unresolved or anonymous session to Login', async () => {
    const router = createDpsRouter(createMemoryHistory())
    await router.push('/overview')
    expect(router.currentRoute.value.path).toBe('/login')
    expect(router.currentRoute.value.query.redirect).toBe('/overview')
    await router.push('/profile')
    expect(router.currentRoute.value.path).toBe('/login')
  })

  it('allows an authorized session and rejects a missing Permission', async () => {
    const session = useSessionStore()
    session.replaceUser({
      userId: 'USER-TEST',
      userName: 'test-user',
      displayName: 'Test User',
      roles: ['Operator'],
      permissions: ['Production.Read'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: '2026-08-11T08:00:00.000Z',
      recentReauthenticationUntil: null,
    })
    const router = createDpsRouter(createMemoryHistory())

    await router.push('/overview')
    expect(router.currentRoute.value.path).toBe('/overview')
    await router.push('/production')
    expect(router.currentRoute.value.path).toBe('/production')
    await router.push('/reports')
    expect(router.currentRoute.value.path).toBe('/forbidden')
    await router.push('/devices')
    expect(router.currentRoute.value.path).toBe('/forbidden')
  })

  it('forces a first-login session to ChangePassword and blocks business routes', async () => {
    const session = useSessionStore()
    session.replaceUser({
      userId: 'USER-FIRST-LOGIN',
      userName: 'temporary-operator',
      displayName: 'Temporary Operator',
      roles: ['Operator'],
      permissions: ['Production.Read'],
      requiresPasswordChange: true,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })
    const router = createDpsRouter(createMemoryHistory())

    await router.push('/overview')

    expect(router.currentRoute.value.path).toBe('/change-password')
    expect(router.currentRoute.value.query.redirect).toBe('/overview')

    await router.push('/change-password?redirect=/devices')
    expect(router.currentRoute.value.path).toBe('/change-password')
  })

  it('recovers a refreshed ChangePassword route through Login and rejects it after completion', async () => {
    const router = createDpsRouter(createMemoryHistory())

    await router.push('/change-password?redirect=/devices')
    expect(router.currentRoute.value.path).toBe('/login')
    expect(router.currentRoute.value.query.redirect).toBe('/devices')

    const session = useSessionStore()
    session.replaceUser({
      userId: 'USER-CHANGED',
      userName: 'operator',
      displayName: 'Operator',
      roles: ['Operator'],
      permissions: ['Production.Read', 'Device.Read'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })
    await router.push('/change-password?redirect=/devices')
    expect(router.currentRoute.value.path).toBe('/devices')
  })

  it('requires Production.Read separately from report and system permissions', async () => {
    const session = useSessionStore()
    session.replaceUser({
      userId: 'USER-ATOMIC-READ',
      userName: 'atomic-reader',
      displayName: 'Atomic Reader',
      roles: ['Operator'],
      permissions: ['Report.Read', 'System.Read'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })
    const router = createDpsRouter(createMemoryHistory())

    for (const path of ['/reports', '/system/system-info']) {
      await router.push(path)
      expect(router.currentRoute.value.path).toBe(path)
    }

    await router.push('/overview')
    expect(router.currentRoute.value.path).toBe('/forbidden')
    await router.push('/production')
    expect(router.currentRoute.value.path).toBe('/forbidden')
  })
})
