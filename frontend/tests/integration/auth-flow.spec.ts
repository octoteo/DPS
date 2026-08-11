import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { AuthClient } from '@/api/auth-client'
import { SameOriginHttpClient } from '@/api/http-client'
import { QueryClient } from '@/api/query-client'
import { createAppServices } from '@/app/services'
import { RealtimeCoordinator } from '@/realtime/realtime-coordinator'
import type { RealtimeHandlers, RealtimePort } from '@/realtime/realtime-port'
import { router } from '@/router'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

function jsonResponse(body: unknown, init: ResponseInit = {}): Response {
  const headers = new Headers(init.headers)
  headers.set('Content-Type', 'application/json')
  return new Response(JSON.stringify(body), {
    ...init,
    headers,
  })
}

function requestUrl(input: string | URL | Request): string {
  if (input instanceof Request) return input.url
  return input instanceof URL ? input.href : input
}

class OrderedRealtime implements RealtimePort {
  constructor(private readonly order: string[]) {}

  connect(_handlers: RealtimeHandlers): Promise<void> {
    void _handlers
    this.order.push('signalr')
    return Promise.resolve()
  }

  disconnect(): Promise<void> {
    return Promise.resolve()
  }
}

describe('same-origin authentication integration', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
  })

  it('runs antiforgery, login, Bootstrap, Snapshot and SignalR in order', async () => {
    const order: string[] = []
    vi.spyOn(window, 'fetch').mockImplementation((input) => {
      const path = new URL(requestUrl(input)).pathname
      order.push(path)
      switch (path) {
        case '/api/v1/security/antiforgery':
          return Promise.resolve(
            jsonResponse({ headerName: 'X-XSRF-TOKEN', requestToken: 'csrf-login-token' }),
          )
        case '/api/v1/auth/login':
          return Promise.resolve(
            jsonResponse({
              userId: 'USER-TEST',
              userName: 'test-user',
              displayName: 'Test User',
              requiresPasswordChange: false,
              sessionExpiresAt: '2026-08-11T08:00:00.000Z',
            }),
          )
        case '/api/v1/bootstrap':
          return Promise.resolve(jsonResponse(makeBootstrap()))
        case '/api/v1/runtime/snapshot':
          return Promise.resolve(jsonResponse(makeSnapshot()))
        default:
          return Promise.reject(new Error(`Unexpected request ${path}`))
      }
    })

    const http = new SameOriginHttpClient()
    const auth = new AuthClient(http)
    const coordinator = new RealtimeCoordinator(new QueryClient(http), new OrderedRealtime(order))

    await auth.login({ userName: 'test-user', password: 'secret', rememberMe: false })
    await coordinator.start()

    expect(order).toEqual([
      '/api/v1/security/antiforgery',
      '/api/v1/auth/login',
      '/api/v1/bootstrap',
      'signalr',
      '/api/v1/runtime/snapshot',
    ])
    expect(useSessionStore().authenticated).toBe(true)
    expect(useRuntimeStore().clientState).toBe('Live')
    await coordinator.stop()
  })

  it('changes the first password before entering the Hub-first Snapshot flow', async () => {
    const order: string[] = []
    let requiresPasswordChange = true
    vi.spyOn(window, 'fetch').mockImplementation((input) => {
      const path = new URL(requestUrl(input)).pathname
      order.push(path)
      switch (path) {
        case '/api/v1/security/antiforgery':
          return Promise.resolve(
            jsonResponse({ headerName: 'X-XSRF-TOKEN', requestToken: 'csrf-change-token' }),
          )
        case '/api/v1/auth/change-password':
          requiresPasswordChange = false
          return Promise.resolve(new Response(undefined, { status: 204 }))
        case '/api/v1/bootstrap': {
          const bootstrap = makeBootstrap()
          if (!bootstrap.currentUser) return Promise.reject(new Error('Test Bootstrap requires a user.'))
          return Promise.resolve(
            jsonResponse({
              ...bootstrap,
              currentUser: { ...bootstrap.currentUser, requiresPasswordChange },
            }),
          )
        }
        case '/api/v1/runtime/snapshot':
          return Promise.resolve(jsonResponse(makeSnapshot()))
        default:
          return Promise.reject(new Error(`Unexpected request ${path}`))
      }
    })

    const http = new SameOriginHttpClient()
    const auth = new AuthClient(http)
    const coordinator = new RealtimeCoordinator(new QueryClient(http), new OrderedRealtime(order))
    await coordinator.start()

    expect(useSessionStore().user?.requiresPasswordChange).toBe(true)
    expect(useRuntimeStore().clientState).toBe('Stale')
    expect(order).toEqual(['/api/v1/bootstrap'])

    await auth.changePassword({ currentPassword: 'Temporary-1!', newPassword: 'Personal-2!' })
    await coordinator.start()

    expect(order).toEqual([
      '/api/v1/bootstrap',
      '/api/v1/security/antiforgery',
      '/api/v1/auth/change-password',
      '/api/v1/bootstrap',
      'signalr',
      '/api/v1/runtime/snapshot',
    ])
    expect(useSessionStore().user?.requiresPasswordChange).toBe(false)
    expect(useRuntimeStore().clientState).toBe('Live')
    await coordinator.stop()
  })

  it('clears Session and Runtime projection when an authenticated query returns 401', async () => {
    const session = useSessionStore()
    const runtime = useRuntimeStore()
    const bootstrap = makeBootstrap()
    session.replaceUser(bootstrap.currentUser)
    runtime.markResyncing('test setup')
    runtime.acceptBootstrap(bootstrap)
    runtime.replaceSnapshot(makeSnapshot())
    runtime.markLive()

    const http = new SameOriginHttpClient(() => {
      session.expire()
      runtime.resetForAnonymous()
    })
    vi.spyOn(window, 'fetch').mockResolvedValueOnce(
      jsonResponse(
        { type: 'about:blank', title: 'Unauthorized', status: 401, detail: 'Session expired.' },
        { status: 401 },
      ),
    )

    await expect(new QueryClient(http).runtimeSnapshot()).rejects.toMatchObject({
      problem: { status: 401 },
    })
    expect(session.status).toBe('Anonymous')
    expect(session.user).toBeNull()
    expect(runtime.snapshot).toBeNull()
    expect(runtime.bootstrap).toBeNull()
  })

  it('returns the application router to Login when a Session expires', async () => {
    const session = useSessionStore()
    const currentUser = makeBootstrap().currentUser
    if (!currentUser) throw new Error('Test Bootstrap must have a user.')
    session.replaceUser(currentUser)
    await router.replace('/overview')
    const services = await createAppServices()
    vi.spyOn(window, 'fetch').mockResolvedValueOnce(
      jsonResponse(
        { type: 'about:blank', title: 'Unauthorized', status: 401, detail: 'Session expired.' },
        { status: 401 },
      ),
    )

    await expect(services.query.runtimeSnapshot()).rejects.toMatchObject({
      problem: { status: 401 },
    })
    await vi.waitFor(() => {
      expect(router.currentRoute.value.path).toBe('/login')
    })

    expect(router.currentRoute.value.query.redirect).toBe('/overview')
    expect(session.status).toBe('Anonymous')
  })
})
