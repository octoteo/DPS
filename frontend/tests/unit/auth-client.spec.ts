import { z } from 'zod'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { AuthClient } from '@/api/auth-client'
import { ApplicationError, SameOriginHttpClient } from '@/api/http-client'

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

describe('Auth Client', () => {
  afterEach(() => vi.restoreAllMocks())

  it('gets an antiforgery token before login and sends the server-selected header', async () => {
    const fetchMock = vi
      .spyOn(window, 'fetch')
      .mockResolvedValueOnce(jsonResponse({ headerName: 'X-DPS-CSRF', requestToken: 'csrf-login-token' }))
      .mockResolvedValueOnce(
        jsonResponse({
          userId: 'USER-TEST',
          userName: 'operator',
          displayName: 'Operator',
          requiresPasswordChange: false,
          sessionExpiresAt: '2026-08-11T08:00:00.000Z',
        }),
      )

    const http = new SameOriginHttpClient()
    const client = new AuthClient(http)
    const login = await client.login({ userName: 'operator', password: 'secret', rememberMe: false })

    expect(login.userId).toBe('USER-TEST')
    expect(fetchMock).toHaveBeenCalledTimes(2)
    const antiforgeryCall = fetchMock.mock.calls[0]
    const loginCall = fetchMock.mock.calls[1]
    expect(antiforgeryCall && requestUrl(antiforgeryCall[0]).endsWith('/api/v1/security/antiforgery')).toBe(
      true,
    )
    expect(loginCall && requestUrl(loginCall[0]).endsWith('/api/v1/auth/login')).toBe(true)
    const loginInit = fetchMock.mock.calls[1]?.[1]
    expect(loginInit?.method).toBe('POST')
    expect(loginInit?.credentials).toBe('same-origin')
    expect(new Headers(loginInit?.headers).get('X-DPS-CSRF')).toBe('csrf-login-token')
    if (typeof loginInit?.body !== 'string') throw new Error('Login request body must be JSON text.')
    expect(JSON.parse(loginInit.body)).toEqual({
      userName: 'operator',
      password: 'secret',
      rememberMe: false,
    })
    await expect(
      http.request('/api/v1/commands/System.Ping', z.unknown(), { method: 'POST' }),
    ).rejects.toMatchObject({ problem: { code: 'ANTI_FORGERY_TOKEN_MISSING' } })
    expect(fetchMock).toHaveBeenCalledTimes(2)
  })

  it('refreshes the authenticated antiforgery token before logout', async () => {
    const fetchMock = vi
      .spyOn(window, 'fetch')
      .mockResolvedValueOnce(jsonResponse({ headerName: 'X-XSRF-TOKEN', requestToken: 'csrf-logout-token' }))
      .mockResolvedValueOnce(new Response(undefined, { status: 204 }))

    await new AuthClient(new SameOriginHttpClient()).logout()

    expect(fetchMock).toHaveBeenCalledTimes(2)
    const antiforgeryCall = fetchMock.mock.calls[0]
    const logoutCall = fetchMock.mock.calls[1]
    expect(antiforgeryCall && requestUrl(antiforgeryCall[0]).endsWith('/api/v1/security/antiforgery')).toBe(
      true,
    )
    expect(logoutCall && requestUrl(logoutCall[0]).endsWith('/api/v1/auth/logout')).toBe(true)
    const logoutInit = fetchMock.mock.calls[1]?.[1]
    expect(logoutInit?.method).toBe('POST')
    expect(new Headers(logoutInit?.headers).get('X-XSRF-TOKEN')).toBe('csrf-logout-token')
  })

  it('uses a fresh antiforgery token for first password change', async () => {
    const fetchMock = vi
      .spyOn(window, 'fetch')
      .mockResolvedValueOnce(jsonResponse({ headerName: 'X-XSRF-TOKEN', requestToken: 'csrf-change-token' }))
      .mockResolvedValueOnce(new Response(undefined, { status: 204 }))

    await new AuthClient(new SameOriginHttpClient()).changePassword({
      currentPassword: 'Temporary-1!',
      newPassword: 'Personal-2!',
    })

    expect(fetchMock).toHaveBeenCalledTimes(2)
    const changeCall = fetchMock.mock.calls[1]
    expect(changeCall && requestUrl(changeCall[0]).endsWith('/api/v1/auth/change-password')).toBe(true)
    const changeInit = changeCall?.[1]
    expect(changeInit?.method).toBe('POST')
    expect(new Headers(changeInit?.headers).get('X-XSRF-TOKEN')).toBe('csrf-change-token')
    if (typeof changeInit?.body !== 'string') throw new Error('ChangePassword body must be JSON text.')
    expect(JSON.parse(changeInit.body)).toEqual({
      currentPassword: 'Temporary-1!',
      newPassword: 'Personal-2!',
    })
  })

  it('locks with a fresh token and preserves the Session when unlock credentials are rejected', async () => {
    const unauthorized = vi.fn()
    const fetchMock = vi
      .spyOn(window, 'fetch')
      .mockResolvedValueOnce(jsonResponse({ headerName: 'X-XSRF-TOKEN', requestToken: 'csrf-lock' }))
      .mockResolvedValueOnce(new Response(undefined, { status: 204 }))
      .mockResolvedValueOnce(jsonResponse({ headerName: 'X-XSRF-TOKEN', requestToken: 'csrf-unlock' }))
      .mockResolvedValueOnce(
        jsonResponse(
          {
            type: 'https://domec.local/problems/InvalidCredentials',
            title: 'Authentication failed',
            status: 401,
            code: 'InvalidCredentials',
            detail: 'The credentials are invalid.',
            correlationId: 'CORR-UNLOCK',
          },
          { status: 401 },
        ),
      )
    const client = new AuthClient(new SameOriginHttpClient(unauthorized))

    await client.lockWorkstation()
    await expect(client.unlockWorkstation({ password: 'Wrong-Passw0rd!' })).rejects.toMatchObject({
      problem: { code: 'InvalidCredentials', correlationId: 'CORR-UNLOCK' },
    })

    expect(unauthorized).not.toHaveBeenCalled()
    expect(fetchMock).toHaveBeenCalledTimes(4)
    const lockCall = fetchMock.mock.calls[1]
    const unlockCall = fetchMock.mock.calls[3]
    expect(lockCall && requestUrl(lockCall[0]).endsWith('/api/v1/auth/lock')).toBe(true)
    expect(unlockCall && requestUrl(unlockCall[0]).endsWith('/api/v1/auth/unlock')).toBe(true)
    if (typeof unlockCall?.[1]?.body !== 'string') throw new Error('Unlock body must be JSON text.')
    expect(JSON.parse(unlockCall[1].body)).toEqual({ password: 'Wrong-Passw0rd!' })
  })

  it('returns the bounded recent reauthentication expiry without retaining the password', async () => {
    const fetchMock = vi
      .spyOn(window, 'fetch')
      .mockResolvedValueOnce(jsonResponse({ headerName: 'X-XSRF-TOKEN', requestToken: 'csrf-reauth' }))
      .mockResolvedValueOnce(jsonResponse({ validUntil: '2026-08-11T00:05:00.000Z' }))

    const response = await new AuthClient(new SameOriginHttpClient()).reauthenticate({
      password: 'Current-Passw0rd!',
    })

    expect(response.validUntil).toBe('2026-08-11T00:05:00.000Z')
    const reauthCall = fetchMock.mock.calls[1]
    expect(reauthCall && requestUrl(reauthCall[0]).endsWith('/api/v1/auth/reauthenticate')).toBe(true)
    if (typeof reauthCall?.[1]?.body !== 'string') throw new Error('Reauth body must be JSON text.')
    expect(JSON.parse(reauthCall[1].body)).toEqual({ password: 'Current-Passw0rd!' })
  })

  it('maps ASP.NET ValidationProblem errors to fieldErrors', async () => {
    vi.spyOn(window, 'fetch')
      .mockResolvedValueOnce(jsonResponse({ headerName: 'X-XSRF-TOKEN', requestToken: 'csrf-change-token' }))
      .mockResolvedValueOnce(
        jsonResponse(
          {
            type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
            title: 'One or more validation errors occurred.',
            status: 400,
            errors: { newPassword: ['Password policy was not satisfied.'] },
          },
          { status: 400 },
        ),
      )

    await expect(
      new AuthClient(new SameOriginHttpClient()).changePassword({
        currentPassword: 'Temporary-1!',
        newPassword: 'weak',
      }),
    ).rejects.toMatchObject({
      problem: {
        status: 400,
        code: 'HTTP_400',
        fieldErrors: { newPassword: ['Password policy was not satisfied.'] },
      },
    })
  })

  it('clears antiforgery state and invokes the unauthorized handler on HTTP 401', async () => {
    const unauthorized = vi.fn()
    const http = new SameOriginHttpClient(unauthorized)
    http.setAntiForgeryToken('X-XSRF-TOKEN', 'stale-token')
    vi.spyOn(window, 'fetch').mockResolvedValueOnce(
      jsonResponse(
        {
          type: 'about:blank',
          title: 'Unauthorized',
          status: 401,
          detail: 'Session expired.',
        },
        { status: 401, headers: { 'X-Correlation-Id': 'CORR-401' } },
      ),
    )

    await expect(http.request('/api/v1/runtime/snapshot', z.unknown())).rejects.toMatchObject({
      problem: { status: 401, correlationId: 'CORR-401' },
    })
    expect(unauthorized).toHaveBeenCalledOnce()
    await expect(
      http.request('/api/v1/auth/logout', z.undefined(), { method: 'POST' }),
    ).rejects.toBeInstanceOf(ApplicationError)
  })

  it('allows POST requests without antiforgery token when skipAntiForgeryToken is true', async () => {
    const fetchMock = vi
      .spyOn(window, 'fetch')
      .mockResolvedValueOnce(jsonResponse({ success: true, message: 'Sampling success' }))
    const http = new SameOriginHttpClient()
    const result = await http.request(
      '/api/v1/devices/SCALE-01/peripheral-trigger',
      z.object({ success: z.boolean(), message: z.string() }),
      {
        method: 'POST',
        body: JSON.stringify({}),
        skipAntiForgeryToken: true,
      },
    )

    expect(result.success).toBe(true)
    expect(fetchMock).toHaveBeenCalledOnce()
    const call = fetchMock.mock.calls[0]
    expect(call && requestUrl(call[0]).endsWith('/api/v1/devices/SCALE-01/peripheral-trigger')).toBe(true)
    const init = call?.[1]
    expect(init?.method).toBe('POST')
    expect(new Headers(init?.headers).has('X-DPS-CSRF')).toBe(false)
  })
})
