/**
 * OPC UA 订阅管理契约定义（PRD v0.4.0 §4.2 / §5.2）。
 * 遵循规范简体中文与类型安全，不暴露内部技术 Version。
 */

export interface SubscriptionMetrics {
  totalPlanned: number
  establishedCount: number
  abnormalCount: number
  unestablishedCount: number
}

export interface SubscriptionAssociatedDevice {
  deviceId: string
  deviceName: string
  deviceType: string
  revision: number
  activeRevision: number | null
  hasDraft: boolean
}

export interface SubscriptionItem {
  subscriptionId: string
  subscriptionName: string
  endpointUrl: string
  associatedDevices: SubscriptionAssociatedDevice[]
  status:
    | 'NormalCollecting'
    | 'Connecting'
    | 'Creating'
    | 'PartialAbnormal'
    | 'Unestablished'
    | 'Faulted'
    | 'Stale'
    | 'Closed'
  statusText: string
  activePointsCount: number
  totalPointsCount: number
  publishingIntervalMs: number
  lastPublishTimeUtc?: string | null | undefined
  hasPendingDraft: boolean
}

export interface SubscriptionPageResponse {
  metrics: SubscriptionMetrics
  items: SubscriptionItem[]
  page: number
  pageSize: number
  total: number
}

export interface SubscriptionDetailResponse {
  subscriptionId: string
  subscriptionName: string
  endpointUrl: string
  status: string
  statusText: string
  associatedDevices: SubscriptionAssociatedDevice[]
  activePointsCount: number
  totalPointsCount: number
  publishingIntervalMs: number
  keepAliveCount: number
  lifetimeCount: number
  maxNotificationsPerPublish: number
  lastPublishTimeUtc?: string | null | undefined
  hasPendingDraft: boolean
  pendingDraftSummary?: string | null | undefined
  connectionEpoch?: string | null | undefined
  lastError?: string | null | undefined
}

export interface SubscriptionPointItem {
  pointId: string
  pointName: string
  nodeId: string
  dataType: string
  quality: 'Good' | 'Bad' | 'Uncertain' | 'Unknown'
  qualityText: string
  value?: unknown
  samplingIntervalMs: number
  assignedDevices: string[]
  isRequired: boolean
  isAbnormal: boolean
  failureReason?: string | null | undefined
  lastUpdatedUtc?: string | null | undefined
}

export interface SubscriptionPointsPageResponse {
  items: SubscriptionPointItem[]
  page: number
  pageSize: number
  total: number
}

export interface SubscriptionParameterItem {
  name: string
  displayName: string
  activeValue?: unknown
  revisedValue?: unknown
  draftValue?: unknown
  unit: string
  description: string
}

export interface SubscriptionParametersResponse {
  subscriptionId: string
  parameters: SubscriptionParameterItem[]
}

export interface SubscriptionAuditItem {
  auditId: string
  timestampUtc: string
  operator: string
  actionType: string
  reason: string
  scope: string
  result: string
  detail: string
}

export interface SubscriptionAuditsPageResponse {
  items: SubscriptionAuditItem[]
  page: number
  pageSize: number
  total: number
}

export interface SubscriptionDiagnosticsExportResponse {
  subscriptionId: string
  content: string
  fileName: string
  exportedAtUtc: string
}

export interface DeviceLedgerDraftDiscardPayload {
  deviceId: string
}

export interface ObservationCommandPayload {
  subscriptionId: string
  reason?: string | undefined
}
