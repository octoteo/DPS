import { defineStore } from 'pinia'
import type { QueryClient } from '@/api/query-client'
import type {
  SubscriptionPageResponse,
  SubscriptionDetailResponse,
  SubscriptionPointsPageResponse,
  SubscriptionParameterItem,
  SubscriptionAuditsPageResponse,
  SubscriptionDiagnosticsExportResponse,
} from '@/contracts/subscriptions'

let configuredQueryClient: QueryClient | null = null
let inFlightOverviewPromise: Promise<SubscriptionPageResponse | null> | null = null

export function setSubscriptionQueryClient(client: QueryClient | null): void {
  configuredQueryClient = client
}

export interface SubscriptionState {
  overview: SubscriptionPageResponse | null
  activeSubscriptionId: string | null
  detail: SubscriptionDetailResponse | null
  points: SubscriptionPointsPageResponse | null
  parameters: SubscriptionParameterItem[]
  audits: SubscriptionAuditsPageResponse | null
  loading: boolean
  detailLoading: boolean
  pointsLoading: boolean
  error: string | null
}

export const useSubscriptionStore = defineStore('subscription', {
  state: (): SubscriptionState => ({
    overview: null,
    activeSubscriptionId: null,
    detail: null,
    points: null,
    parameters: [],
    audits: null,
    loading: false,
    detailLoading: false,
    pointsLoading: false,
    error: null,
  }),

  getters: {
    metrics: (state) =>
      state.overview?.metrics ?? {
        totalPlanned: 0,
        establishedCount: 0,
        abnormalCount: 0,
        unestablishedCount: 0,
      },
    items: (state) => state.overview?.items ?? [],
    hasPendingDraft: (state) => state.detail?.hasPendingDraft ?? false,
    currentStatus: (state) => state.detail?.status ?? 'Unestablished',
    currentStatusText: (state) => state.detail?.statusText ?? '未建立',
  },

  actions: {
    async fetchOverview(
      params: { page?: number; pageSize?: number; keyword?: string; status?: string; deviceId?: string } = {},
      client?: QueryClient,
    ): Promise<SubscriptionPageResponse | null> {
      const qc = client ?? configuredQueryClient
      if (!qc) {
        this.error = 'QueryClient 未配置，无法加载订阅列表。'
        return null
      }

      if (inFlightOverviewPromise) {
        return await inFlightOverviewPromise
      }

      this.loading = true
      this.error = null

      inFlightOverviewPromise = (async () => {
        try {
          const res = await qc.subscriptions(params)
          this.overview = res
          return res
        } catch (err) {
          const message = err instanceof Error ? err.message : String(err)
          this.error = `拉取订阅列表失败: ${message}`
          return null
        } finally {
          this.loading = false
          inFlightOverviewPromise = null
        }
      })()

      return await inFlightOverviewPromise
    },

    async loadDetail(
      subscriptionId: string,
      client?: QueryClient,
    ): Promise<SubscriptionDetailResponse | null> {
      const qc = client ?? configuredQueryClient
      if (!qc) {
        this.error = 'QueryClient 未配置，无法加载订阅详情。'
        return null
      }

      this.activeSubscriptionId = subscriptionId
      this.detailLoading = true
      try {
        const [det, paramRes] = await Promise.all([
          qc.subscriptionDetail(subscriptionId),
          qc.subscriptionParameters(subscriptionId).catch(() => ({ subscriptionId, parameters: [] })),
        ])
        this.detail = det
        this.parameters = paramRes.parameters
        return det
      } catch (err) {
        const message = err instanceof Error ? err.message : String(err)
        this.error = `拉取订阅详情失败: ${message}`
        return null
      } finally {
        this.detailLoading = false
      }
    },

    async loadPoints(
      subscriptionId: string,
      params: {
        page?: number
        pageSize?: number
        keyword?: string
        quality?: string
        abnormalOnly?: boolean
        deviceId?: string
      } = {},
      client?: QueryClient,
    ): Promise<SubscriptionPointsPageResponse | null> {
      const qc = client ?? configuredQueryClient
      if (!qc) {
        return null
      }

      this.pointsLoading = true
      try {
        const res = await qc.subscriptionPoints(subscriptionId, params)
        this.points = res
        return res
      } catch (err) {
        const message = err instanceof Error ? err.message : String(err)
        this.error = `拉取点位清单失败: ${message}`
        return null
      } finally {
        this.pointsLoading = false
      }
    },

    async loadAudits(
      subscriptionId: string,
      page = 1,
      pageSize = 50,
      client?: QueryClient,
    ): Promise<SubscriptionAuditsPageResponse | null> {
      const qc = client ?? configuredQueryClient
      if (!qc) return null

      try {
        const res = await qc.subscriptionAudits(subscriptionId, page, pageSize)
        this.audits = res
        return res
      } catch (err) {
        const message = err instanceof Error ? err.message : String(err)
        this.error = `拉取操作审计失败: ${message}`
        return null
      }
    },

    async exportDiagnostics(
      subscriptionId: string,
      abnormalOnly = false,
      client?: QueryClient,
    ): Promise<SubscriptionDiagnosticsExportResponse | null> {
      const qc = client ?? configuredQueryClient
      if (!qc) return null

      try {
        return await qc.exportSubscriptionDiagnostics(subscriptionId, abnormalOnly)
      } catch (err) {
        const message = err instanceof Error ? err.message : String(err)
        this.error = `导出诊断报告失败: ${message}`
        return null
      }
    },
  },
})
