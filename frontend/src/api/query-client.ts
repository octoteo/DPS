import type { PagedResult } from '@/contracts/common'
import type { CommandAuditItem } from '@/contracts/audit'
import type { RuntimeObservability } from '@/contracts/observability'
import type { Material, RecipeSummary } from '@/contracts/domain'
import type { BootstrapResponse, RuntimeSnapshot } from '@/contracts/runtime'
import {
  BootstrapResponseSchema,
  CommandAuditItemSchema,
  MaterialSchema,
  PagedResultSchema,
  RecipeSummarySchema,
  RuntimeObservabilitySchema,
  RuntimeSnapshotSchema,
} from '@/contracts/schemas'
import type { HttpPort } from './http-client'
import { assertQueryActive } from '@/security/query-access'

export interface PageRequest {
  page?: number
  pageSize?: number
}

export interface QueryPort {
  bootstrap(): Promise<BootstrapResponse>
  runtimeSnapshot(): Promise<RuntimeSnapshot>
  materials(request?: PageRequest): Promise<PagedResult<Material>>
  recipes(request?: PageRequest): Promise<PagedResult<RecipeSummary>>
  commandAudit(request?: PageRequest): Promise<PagedResult<CommandAuditItem>>
  runtimeObservability(): Promise<RuntimeObservability>
}

export class QueryClient implements QueryPort {
  constructor(private readonly http: HttpPort) {}

  async bootstrap(): Promise<BootstrapResponse> {
    assertQueryActive('Bootstrap')
    return await this.http.request('/api/v1/bootstrap', BootstrapResponseSchema)
  }

  async runtimeSnapshot(): Promise<RuntimeSnapshot> {
    assertQueryActive('RuntimeSnapshot')
    return await this.http.request('/api/v1/runtime/snapshot', RuntimeSnapshotSchema)
  }

  async materials(request: PageRequest = {}): Promise<PagedResult<Material>> {
    assertQueryActive('MaterialList')
    return await this.http.request(pagePath('/api/v1/materials', request), PagedResultSchema(MaterialSchema))
  }

  async recipes(request: PageRequest = {}): Promise<PagedResult<RecipeSummary>> {
    assertQueryActive('RecipeList')
    return await this.http.request(
      pagePath('/api/v1/recipes', request),
      PagedResultSchema(RecipeSummarySchema),
    )
  }

  async commandAudit(request: PageRequest = {}): Promise<PagedResult<CommandAuditItem>> {
    assertQueryActive('CommandAuditHistory')
    return await this.http.request(
      pagePath('/api/v1/audit/commands', request),
      PagedResultSchema(CommandAuditItemSchema),
    )
  }

  async runtimeObservability(): Promise<RuntimeObservability> {
    assertQueryActive('RuntimeObservability')
    return await this.http.request('/api/v1/observability/runtime', RuntimeObservabilitySchema)
  }
}

function pagePath(path: `/${string}`, request: PageRequest): `/${string}` {
  const page = Math.max(1, Math.trunc(request.page ?? 1))
  const pageSize = Math.min(200, Math.max(1, Math.trunc(request.pageSize ?? 50)))
  return `${path}?page=${String(page)}&pageSize=${String(pageSize)}`
}
