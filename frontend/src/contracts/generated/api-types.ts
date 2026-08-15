/**
 * 此文件由 generate-api-types.mjs 自动生成，请勿手动编辑。
 * 源：contracts/generated/openapi.json
 * 生成时间：2026-08-15T08:44:27.306Z
 * 说明：此处仅保留 OpenAPI 描述的 DTO 形状；手写 Zod 投影位于 src/contracts/schemas.ts，
 *       作为运行时 Schema 验证层继续保留。两份定义之间的漂移由 check-contract-drift.mjs 检测。
 */

// Generator: fallback
// Schemas: 52

// 生成方式：fallback 解析器（openapi-typescript 未安装）
// 警告：仅生成结构形状，不包含 JSON Schema 的 format/pattern 等约束。

export type AlarmProjectionResponse = {
  alarmId: string
  severity: string
  code: string
  message: string
  raisedAt: string
  acknowledged: boolean
}

export type AntiforgeryTokenResponse = {
  headerName: string
  requestToken: string
}

export type BootstrapResponse = {
  apiContractVersion: string
  realtimeContractVersion: string
  serverReleaseId: string
  hmiReleaseId: string
  schemaVersions: SchemaVersionsResponse
  serverEpoch: string
  runtimeState: string
  serviceReady: boolean
  operationalReady: boolean
  operationalDisabledReasons: string[]
  currentUser: null | CurrentUserResponse
  serverTime: string
}

export type CapabilityActivatePayload = {
  profileId: string
}

export type CapabilityImpactResponse = {
  affectedPackagingMaterialCount: number | string
  affectedPublishedRecipeCount: number | string
  recipeEligibilityIntegrationAvailable: boolean
  disabledReasons: string[]
}

export type CapabilityLifecycle = 'Draft' | 'Active' | 'Superseded'

export type CapabilityOverviewResponse = {
  activeMechanical: null | CapabilityProfileResponse
  activeOperational: null | CapabilityProfileResponse
  profiles: CapabilityProfileResponse[]
  impact: CapabilityImpactResponse
}

export type CapabilityProfileResponse = {
  id: string
  version: number | string
  scope: CapabilityScope
  revision: number | string
  dimensionPolicy: DimensionPolicy
  lengthMm: CapabilityRangeResponse
  widthMm: CapabilityRangeResponse
  heightMm: CapabilityRangeResponse
  lifecycle: CapabilityLifecycle
  basedOnProfileId: string | null
  basedOnVersion: number | string | null
  reason: string
  createdBy: string
  activatedBy: string | null
  createdAt: string
  updatedAt: string
  activatedAt: string | null
  supersededAt: string | null
}

export type CapabilityRangeResponse = {
  minimum: number | string
  maximum: number | string
}

export type CapabilitySaveDraftPayload = {
  profileId: string | null
  scope: 'Mechanical' | 'Operational'
  dimensionPolicy: 'NormalizedHorizontalSides' | 'AxisLocked'
  minLengthMm: number | string
  maxLengthMm: number | string
  minWidthMm: number | string
  maxWidthMm: number | string
  minHeightMm: number | string
  maxHeightMm: number | string
}

export type CapabilityScope = 'Mechanical' | 'Operational'

export type ChangePasswordRequest = {
  currentPassword: string
  newPassword: string
}

export type CommandAcceptedResponse = {
  commandId: string
  correlationId: string
  currentState: CommandState
  acceptedAt: string
  version: number | string
  duplicate: boolean
}

export type CommandAuditItemResponse = {
  commandId: string
  commandType: string
  state: CommandState
  actorUserId: string
  reason: string | null
  expectedVersion: number | string | null
  version: number | string
  createdAt: string
  updatedAt: string
  correlationId: string
  failureCode: string | null
}

export type CommandAuditPageResponse = {
  items: CommandAuditItemResponse[]
  page: number | string
  pageSize: number | string
  total: number | string
}

export type CommandProjectionResponse = {
  commandId: string
  commandType: string
  state: string
  version: number | string
  updatedAt: string
  correlationId: string
  failureCode: string | null
  failureDetail: string | null
}

export type CommandRequest = {
  commandId: string
  expectedVersion: number | string | null
  reason: string | null
  clientTimestamp: string
  payload: JsonElement
}

export type CommandState =
  | 'Requested'
  | 'Validating'
  | 'Accepted'
  | 'Executing'
  | 'Completed'
  | 'Rejected'
  | 'Failed'
  | 'TimedOut'
  | 'Cancelled'
  | 'Unknown'

export type CommandStatusResponse = {
  commandId: string
  commandType: string
  state: CommandState
  version: number | string
  createdAt: string
  updatedAt: string
  correlationId: string
  failureCode: string | null
  failureDetail: string | null
}

export type CurrentUserResponse = {
  userId: string
  userName: string
  displayName: string
  roles: string[]
  permissions: string[]
  requiresPasswordChange: boolean
  sessionLocked: boolean
  sessionExpiresAt: string | null
  recentReauthenticationUntil: string | null
}

export type DataQuality = 'Unknown' | 'Good' | 'Uncertain' | 'Bad' | 'Stale'

export type DeviceHealthResponse = {
  deviceId: string
  runtimeState: string
  quality: DataQuality
  freshness: FreshnessState
  sourceTimestamp: string | null
  receivedAt: string | null
  connectionEpoch: number | string
  version: number | string
  disabledReason: string | null
}

export type DeviceLedgerActivatePayload = {
  deviceId: string
}

export type DeviceLedgerCriticality = 'Normal' | 'Critical'

export type DeviceLedgerItem = {
  deviceId: string
  name: string
  deviceType: string
  deviceProfile: string
  protocol: string
  connectionProfile: string
  bindingProfile: string
  timingProfile: string
  enabled: boolean
  criticality: DeviceLedgerCriticality
  revision: number | string
  activeRevision: number | string | null
  configurationSha256: string | null
  createdAtUtc: string
  updatedAtUtc: string
}

export type DeviceLedgerPageResponse = {
  items: DeviceLedgerItem[]
  page: number | string
  pageSize: number | string
  total: number | string
}

export type DeviceLedgerSavePayload = {
  deviceId: string
  name: string
  deviceType: string
  deviceProfile: string
  protocol: string
  connectionProfile: unknown
  bindingProfile: unknown
  timingProfile: unknown
  enabled: boolean
  criticality: string
}

export type DimensionPolicy = 'NormalizedHorizontalSides' | 'AxisLocked'

export type FreshnessState = 'Unknown' | 'Fresh' | 'Aging' | 'Stale'

export type HttpValidationProblemDetails = {
  type?: string | null
  title?: string | null
  status?: number | string | null
  detail?: string | null
  instance?: string | null
  errors?: Record<string, string[]>
}

export type JsonElement = unknown

export type LoginRequest = {
  userName: string
  password: string
  rememberMe?: boolean
}

export type LoginResponse = {
  userId: string
  userName: string
  displayName: string
  requiresPasswordChange: boolean
  sessionExpiresAt: string | null
}

export type MaterialDimensionsResponse = {
  length: number | string
  width: number | string
  height: number | string
}

export type MaterialKind = 'FinishedGoods' | 'Packaging'

export type MaterialPageResponse = {
  items: MaterialResponse[]
  page: number | string
  pageSize: number | string
  total: number | string
}

export type MaterialPalletizingEligibilityResponse = {
  eligible: boolean
  code: string | null
  disabledReason: string | null
  capabilityProfileId: string | null
  capabilityRevision: number | string | null
  capabilityVersion: number | string | null
}

export type MaterialResponse = {
  id: string
  version: number | string
  code: string
  name: string
  kind: MaterialKind
  status: MaterialStatus
  dimensionsMm: null | MaterialDimensionsResponse
  unitOfMeasure: string
  barcode: string | null
  gtin: string | null
  tareWeightKg: number | string | null
  enabledForPalletizing: boolean
  palletizingEligibility: MaterialPalletizingEligibilityResponse
  notes: string | null
  createdAt: string
  updatedAt: string
}

export type MaterialSavePayload = {
  materialId: string | null
  code: string
  name: string
  kind: 'FinishedGoods' | 'Packaging'
  status: 'Active' | 'Inactive' | 'NeedsMapping'
  lengthMm: number | string | null
  widthMm: number | string | null
  heightMm: number | string | null
  unitOfMeasure: string
  barcode: string | null
  gtin: string | null
  tareWeightKg: number | string | null
  enabledForPalletizing: boolean
  notes: string | null
}

export type MaterialStatus = 'Active' | 'Inactive' | 'NeedsMapping'

export type ObservabilityDatabaseResponse = {
  schemaVersion: string
  writable: boolean
  disabledReason: string | null
}

export type ObservabilityResponse = {
  serverEpoch: string
  snapshotVersion: number | string
  lastStreamSeq: number | string
  generatedAt: string
  operatingMode: OperatingMode
  runtimeState: RuntimeState
  serviceReady: boolean
  operationalReady: boolean
  disabledReasons: string[]
  dpsDatabase: ObservabilityDatabaseResponse
  identityDatabase: ObservabilityDatabaseResponse
  realtimeDelivery: RealtimeDeliveryResponse
  process: ProcessResourceResponse
}

export type OperatingMode = 'Unknown' | 'Manual' | 'Automatic'

export type ProblemDetails = {
  type?: string | null
  title?: string | null
  status?: number | string | null
  detail?: string | null
  instance?: string | null
}

export type ProcessResourceResponse = {
  startedAt: string
  uptime: string
  workingSetBytes: number | string
  managedHeapBytes: number | string
  threadCount: number | string
}

export type RealtimeDeliveryResponse = {
  ready: boolean
  lastSuccessfulCycleAt: string | null
  lastAttemptAt: string | null
  consecutiveFailures: number | string
  lastBatchSize: number | string
  lastBatchSaturated: boolean
  disabledReason: string | null
}

export type ReauthenticateRequest = {
  password: string
}

export type ReauthenticateResponse = {
  validUntil: string
}

export type RuntimeSnapshotResponse = {
  serverEpoch: string
  snapshotVersion: number | string
  lastStreamSeq: number | string
  generatedAt: string
  operatingMode: OperatingMode
  runtimeState: RuntimeState
  serviceReady: boolean
  operationalReady: boolean
  operationalDisabledReasons: string[]
  devices: DeviceHealthResponse[]
  activeCommandCount: number | string
  activeCommandsTruncated: boolean
  activeCommands: CommandProjectionResponse[]
  activeAlarms: AlarmProjectionResponse[]
}

export type RuntimeState =
  'Unknown' | 'Initializing' | 'Ready' | 'Paused' | 'Recovery' | 'Faulted' | 'Maintenance' | 'Stopping'

export type SchemaVersionsResponse = {
  dps: string
  identity: string
}

export type UnlockWorkstationRequest = {
  password: string
}
