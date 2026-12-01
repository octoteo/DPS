import { z } from 'zod'
import type { ProblemDetails } from '@/contracts/common'
import { ProblemDetailsSchema } from '@/contracts/schemas'

export class ApplicationError extends Error {
  readonly problem: ProblemDetails

  constructor(problem: ProblemDetails) {
    super(problem.detail || problem.title)
    this.name = 'ApplicationError'
    this.problem = problem
  }
}

export interface HttpPort {
  request<T>(path: `/${string}`, schema: z.ZodType<T>, init?: DpsRequestInit): Promise<T>
}

export interface DpsRequestInit extends RequestInit {
  preserveSessionOnUnauthorized?: boolean
  skipAntiForgeryToken?: boolean
}

export class SameOriginHttpClient {
  private antiForgery: { headerName: string; requestToken: string } | null = null

  constructor(private readonly onUnauthorized: () => void = () => undefined) {}

  setAntiForgeryToken(headerName: string, requestToken: string): void {
    this.antiForgery = { headerName, requestToken }
  }

  clearAntiForgeryToken(): void {
    this.antiForgery = null
  }

  async request<T>(path: `/${string}`, schema: z.ZodType<T>, init: DpsRequestInit = {}): Promise<T> {
    const url = new URL(path, window.location.origin)
    if (url.origin !== window.location.origin) throw new Error('Cross-origin API access is prohibited.')

    const { preserveSessionOnUnauthorized = false, skipAntiForgeryToken = false, ...fetchInit } = init
    const headers = new Headers(fetchInit.headers)
    const method = (fetchInit.method ?? 'GET').toUpperCase()
    const sideEffect = !['GET', 'HEAD', 'OPTIONS'].includes(method)
    headers.set('Accept', 'application/json')
    if (fetchInit.body !== undefined) headers.set('Content-Type', 'application/json')
    if (sideEffect && !skipAntiForgeryToken && !this.antiForgery) {
      throw new ApplicationError({
        type: 'about:blank',
        title: '请求被前端安全门禁阻断',
        status: 400,
        code: 'ANTI_FORGERY_TOKEN_MISSING',
        detail: '尚未获取当前 Session 的 Anti-forgery Token。',
        correlationId: 'client',
        recoveryHint: '重新获取 Anti-forgery Token 后再提交命令。',
      })
    }
    if (sideEffect && this.antiForgery) {
      headers.set(this.antiForgery.headerName, this.antiForgery.requestToken)
    }

    const resolvedCache = fetchInit.cache ?? (sideEffect ? undefined : 'no-store')
    const response = await window.fetch(url, {
      ...fetchInit,
      method,
      headers,
      credentials: 'same-origin',
      // 禁用 GET/HEAD 浏览器缓存，确保命令落库后重新查询能立即拿到最新投影事实
      ...(resolvedCache ? { cache: resolvedCache } : {}),
    })
    if (response.status === 401 && !preserveSessionOnUnauthorized) {
      this.clearAntiForgeryToken()
      this.onUnauthorized()
    }
    if (!response.ok) {
      const body: unknown = await response.json().catch(() => null)
      const parsed = ProblemDetailsSchema.safeParse(body)
      if (parsed.success) {
        const { errors, ...problem } = parsed.data
        throw new ApplicationError({
          ...problem,
          code: problem.code ?? `HTTP_${String(response.status)}`,
          correlationId: problem.correlationId ?? response.headers.get('X-Correlation-Id') ?? 'unknown',
          fieldErrors: problem.fieldErrors ?? errors,
        })
      }
      throw new ApplicationError({
        type: 'about:blank',
        title: '请求失败',
        status: response.status,
        code: 'HTTP_ERROR',
        detail: `服务返回 HTTP ${String(response.status)}`,
        correlationId: response.headers.get('X-Correlation-Id') ?? 'unknown',
      })
    }

    const body: unknown = response.status === 204 ? undefined : await response.json()
    const parsed = schema.safeParse(body)
    if (!parsed.success) {
      throw new ApplicationError({
        type: 'about:blank',
        title: '服务 Contract 不兼容',
        status: 502,
        code: 'CONTRACT_VALIDATION_FAILED',
        detail: `响应不符合当前声明的 Contract（${String(parsed.error.issues.length)} 项校验失败）。`,
        correlationId: response.headers.get('X-Correlation-Id') ?? 'unknown',
        recoveryHint: '停止危险操作并检查 Server/HMI ReleaseId 与 ContractVersion。',
      })
    }
    return parsed.data
  }
}
