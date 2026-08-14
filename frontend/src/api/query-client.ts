import type { PagedResult } from '@/contracts/common'
import type { CommandAuditItem } from '@/contracts/audit'
import type { RuntimeObservability } from '@/contracts/observability'
import type { CapabilityOverview, Material, RecipeSummary } from '@/contracts/domain'
import type { BootstrapResponse, RuntimeSnapshot } from '@/contracts/runtime'
import {
  BootstrapResponseSchema,
  CapabilityOverviewSchema,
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

export interface MaterialPageRequest extends PageRequest {
  kind?: Material['kind']
  status?: Material['status']
  search?: string
}

export interface QueryPort {
  bootstrap(): Promise<BootstrapResponse>
  runtimeSnapshot(): Promise<RuntimeSnapshot>
  materials(request?: MaterialPageRequest): Promise<PagedResult<Material>>
  recipes(request?: PageRequest): Promise<PagedResult<RecipeSummary>>
  commandAudit(request?: PageRequest): Promise<PagedResult<CommandAuditItem>>
  runtimeObservability(): Promise<RuntimeObservability>
  capabilityOverview(): Promise<CapabilityOverview>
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

  async materials(request: MaterialPageRequest = {}): Promise<PagedResult<Material>> {
    assertQueryActive('MaterialList')
    const params = pageParams(request)
    if (request.kind) params.set('kind', request.kind)
    if (request.status) params.set('status', request.status)
    if (request.search?.trim()) params.set('search', request.search.trim())
    return await this.http.request(
      `/api/v1/materials?${params.toString()}`,
      PagedResultSchema(MaterialSchema),
    )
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

  async capabilityOverview(): Promise<CapabilityOverview> {
    assertQueryActive('CapabilityOverview')
    return await this.http.request('/api/v1/system/capabilities', CapabilityOverviewSchema)
  }
}

function pagePath(path: `/${string}`, request: PageRequest): `/${string}` {
  return `${path}?${pageParams(request).toString()}`
}

function pageParams(request: PageRequest): URLSearchParams {
  const page = Math.max(1, Math.trunc(request.page ?? 1))
  const pageSize = Math.min(200, Math.max(1, Math.trunc(request.pageSize ?? 50)))
  return new URLSearchParams({ page: String(page), pageSize: String(pageSize) })
}
