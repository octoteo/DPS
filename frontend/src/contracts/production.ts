import type { BoxRotation } from './domain'

export type PalletStationState = 'Empty' | 'Active' | 'Full' | 'Clearing' | 'Reconciling' | 'Blocked'
export type PalletCycleStatus = 'Active' | 'Clearing' | 'Completed' | 'ForceEnded' | 'Terminated' | 'Deleted'

export interface PalletPositionSnapshot {
  globalSequence: number
  layerNumber: number
  placementId: string
  layerSequence: number
  xMm: number
  yMm: number
  zMm: number
  rotation: BoxRotation
  labelFace: string
}

export interface RecipeProductionSnapshot {
  recipeVersionId: string
  recipeId: string
  recipeRevision: number
  recipeVersion: number
  recipeCode: string
  recipeName: string
  finishedMaterialId: string
  finishedMaterialVersion: number
  finishedMaterialCode: string
  packagingMaterialId: string
  packagingMaterialVersion: number
  packagingMaterialCode: string
  layerCount: number
  totalBoxes: number
  /** 标称包装单元重量（kg）。配方未配置时为 null，重量判定随之 fail-closed。 */
  nominalPackedUnitWeightKg: number | null
  contentHash: string
  ruleSetVersion: string
  positions: PalletPositionSnapshot[]
  packagingMaterialLengthMm: number
  packagingMaterialWidthMm: number
  packagingMaterialHeightMm: number
}

export interface PalletPlacement {
  globalSequence: number
  layerNumber: number
  placementId: string
  committedAt: string
}

export interface PalletBindingSnapshot {
  palletId: string
  code: string
  name: string
  area: string
  lengthMm: number | null
  widthMm: number | null
  heightMm: number | null
  maxLoadKg: number | null
}

export interface PalletCycle {
  palletCycleId: string
  palletStationId: string
  finishedMaterialCode: string
  finishedMaterialName: string | null
  recipeVersionId: string
  recipe: RecipeProductionSnapshot
  status: PalletCycleStatus
  totalPlacedCount: number
  currentLayer: number
  currentLayerCount: number
  placements: PalletPlacement[]
  startedBy: string
  clearReason: string | null
  clearedBy: string | null
  clearDeviceResult: string | null
  version: number
  startedAt: string
  updatedAt: string
  endedAt: string | null
  clearedAt: string | null
  documentNo?: string
  businessDate?: string
  palletId?: string | null
  palletCode?: string | null
  palletName?: string | null
  palletLengthMm?: number | null
  palletWidthMm?: number | null
  palletHeightMm?: number | null
  palletMaxLoadKg?: number | null
  /** 操作员备注 */
  remark?: string | null
  /** 软删除时间；未删除为 null */
  deletedAt?: string | null
  /** 软删除执行人 */
  deletedBy?: string | null
  /** 软删除原因 */
  deleteReason?: string | null
}

export interface ProductionOrderSummary {
  totalOrders: number
  activeOrders: number
  completedOrders: number
  totalBoxes: number
}

export interface ProductionOrderPage {
  items: PalletCycle[]
  page: number
  pageSize: number
  total: number
  summary: ProductionOrderSummary
}

export interface ProductionOrderQueryRequest {
  page?: number | undefined
  pageSize?: number | undefined
  businessDate?: string | undefined
  status?: PalletCycleStatus | undefined
  palletId?: string | undefined
  palletStationId?: string | undefined
  search?: string | undefined
  /** 是否包含已软删除的单据；默认 false，台账默认视图不显示。 */
  includeDeleted?: boolean | undefined
}

export interface CompletedMaterialTotal {
  finishedMaterialCode: string
  finishedMaterialName: string | null
  pallets: number
  boxes: number
}

export interface PalletStation {
  palletStationId: string
  state: PalletStationState
  stateVersion: number
  currentCycle: PalletCycle | null
  blockedReason: string | null
  createdAt: string
  updatedAt: string
  recipeCode?: string | null | undefined
  routeDomain: PalletRouteDomain
  zoneName: string
  displayOrder: number
  plcIndex: number | null
  isEnabled: boolean
  isPalletPresent: boolean
  dispatchMode: PalletDispatchMode
  lockedMaterialCode: string | null
  pallet?: PalletBindingSnapshot | null | undefined
  /** PLC 垛状态的只读现场观察；null 或缺失表示暂无合格且新鲜的读数。 */
  observedPalletPresent?: boolean | null | undefined
}

export type PalletRouteDomain = 'Upper' | 'Lower' | 'ManualOrAgv'
export type PalletDispatchMode = 'Auto' | 'Locked'

export interface StationConfigPayload {
  palletStationId: string
  routeDomain: PalletRouteDomain
  zoneName: string
  displayOrder: number
  isEnabled: boolean
  dispatchMode: PalletDispatchMode
  lockedMaterialCode: string | null
  palletId?: string | null | undefined
}

export interface PalletStartCyclePayload {
  palletStationId: string
  finishedMaterialCode: string
  palletId?: string | null | undefined
}

export interface PalletRequestClearPayload {
  palletStationId: string
}

export interface PalletConfirmClearedPayload {
  palletStationId: string
  physicalPalletAbsentConfirmed: boolean
  plcResult: string
}

export interface RecollectPickArrivalPayload {
  barcode: string
  area: PalletRoute
  physicalBoxConfirmed: boolean
}

export type LabelSource = 'MesSync' | 'ExcelImport' | 'LineScan' | 'Manual'

export type LabelStatus = 'Created' | 'InProgress' | 'Completed' | 'Ng' | 'Voided'

export type LinePassStage =
  | 'Idle'
  | 'Identified'
  | 'Weighing'
  | 'Judged'
  | 'Weighed'
  | 'RejectedNg'
  | 'Routing'
  | 'RouteCommitted'
  | 'Routed'
  | 'Picking'
  | 'HeldByRobot'
  | 'Placing'
  | 'Placed'
  | 'Blocked'

export type LabelBlockReason =
  | 'WeightEvidenceInvalid'
  | 'WeightPolicyUnconfigured'
  | 'WeightBaselineMissing'
  | 'ScaleResultUnknown'
  | 'CompletionConflict'
  | 'RouteIdentityMismatch'
  | 'RouteReadFailed'
  | 'RoutePolicyUnconfigured'
  | 'RouteDomainUnavailable'
  | 'RouteCompletionConflict'
  | 'PickIdentityMismatch'
  | 'RobotBusy'
  | 'PickFailed'
  | 'PlaceTargetUnavailable'
  | 'PlaceFailed'

export type WeightVerdict = 'Continue' | 'Ng'

export type PalletRoute = 'Upper' | 'Lower' | 'Manual'

export interface BarcodeLabel {
  barcode: string
  workOrderCode: string | null
  finishedMaterialCode: string | null
  finishedMaterialName: string | null
  producedAt: string | null
  grossWeightKg: number | null
  netWeightKg: number | null
  weightKg: number | null
  remark: string | null
  source: LabelSource
  materialBindingStatus: string
  status: LabelStatus
  lineStage: LinePassStage
  mesSyncedAt: string | null
  recipeVersionId: string | null
  recipeCode: string | null
  weightUnit: string | null
  weightQuality: string
  weightFreshness: string
  weightStable: boolean
  weightObservedAt: string | null
  nominalPackedUnitWeightKg: number | null
  deviationKg: number | null
  deviationPercent: number | null
  verdict: WeightVerdict | null
  judgmentReason: string | null
  policyVersion: string | null
  route: PalletRoute | null
  routingPolicyVersion: string | null
  routedAt: string | null
  blockedReason: LabelBlockReason | null
  blockDetail: string | null
  /** S2 扫码时分配的具体托盘工位；取料后到放料前的改派以事件留痕。 */
  reservedPalletStationId: string | null
  /** 放料进行时的目标箱位序号；尚未锁定箱位时为 null。 */
  targetBoxSequence: number | null
  /** 抓取位侧当前阻断与处置指引（如缺定位面标定）。 */
  pickStationBlockDetail: string | null
  /** 抓取位侧当前阻断原因码（如 PickArrivalIdentityConflict），仅用于前端选择恢复入口，不直接展示。 */
  pickStationBlockReason: string | null
  createdBy: string | null
  createdAt: string
  identifiedAt: string | null
  updatedAt: string
  endedAt: string | null
  version: number
}

export interface BarcodeLabelPage {
  items: BarcodeLabel[]
  page: number
  pageSize: number
  total: number
  pendingBindingCount?: number | undefined
  boundCount?: number | undefined
  inProgressCount?: number | undefined
  mesConnected?: boolean | undefined
}

export interface BarcodeLabelImportItem {
  barcode: string
  workOrderCode?: string | null | undefined
  finishedMaterialCode?: string | null | undefined
  finishedMaterialName?: string | null | undefined
  grossWeightKg?: number | null | undefined
  netWeightKg?: number | null | undefined
  measuredWeightKg?: number | null | undefined
  producedAt?: string | null | undefined
  remark?: string | null | undefined
}

export interface LabelBindMaterialPayload {
  barcode: string
  finishedMaterialCode?: string | null
  recipeVersionId?: string | null
}

export interface LabelCreatePayload {
  barcode: string
  workOrderCode?: string | null
  finishedMaterialCode?: string | null
  recipeVersionId?: string | null
  grossWeightKg?: number | null
  netWeightKg?: number | null
  measuredWeightKg?: number | null
  remark?: string | null
}

export interface LabelRemovePayload {
  barcode: string
  reason?: string | null
  physicalDelete?: boolean
}

export interface LabelBatchRemovePayload {
  barcodes: string[]
  reason?: string | null
  physicalDelete?: boolean
}

export interface LabelUpdatePayload {
  barcode: string
  workOrderCode?: string | null
  finishedMaterialCode?: string | null
  recipeVersionId?: string | null
  grossWeightKg?: number | null
  netWeightKg?: number | null
  measuredWeightKg?: number | null
  remark?: string | null
}

export interface LabelBatchImportPayload {
  items: BarcodeLabelImportItem[]
  source?: string | null
}

export interface LabelSyncFromMesPayload {
  workOrderCode: string
  items: BarcodeLabelImportItem[]
}

export interface MesWorkOrderLabelsPreviewResponse {
  success: boolean
  statusCode: number
  message: string
  items: BarcodeLabelImportItem[]
}

// ---- Recovery projection (R8 runtime / R10 HMI convergence) ----

export type RecoveryTargetKind = 'PickTask' | 'PlaceTask' | 'BarcodeLabel'
export type RecoveryReason = 'RobotTaskUnknown' | 'HeldByRobotStalled' | 'BarcodeLabelBlocked'
export type RecoveryVerdict = 'ConfirmedStillAtPickStation' | 'ConfirmedHeldByRobot' | 'ConfirmedPlaced'
export type RecoveryCaseStatus = 'Open' | 'Resolved' | 'Cancelled'

export interface RecoveryCase {
  caseId: string
  targetKind: RecoveryTargetKind
  targetId: string
  barcode: string | null
  reason: RecoveryReason
  reasonDetail: string
  status: RecoveryCaseStatus
  verdict: RecoveryVerdict | null
  resolvedBy: string | null
  resolutionReason: string | null
  version: number
  createdAt: string
  updatedAt: string
  resolvedAt: string | null
}

export interface RecoveryCasePage {
  items: RecoveryCase[]
  page: number
  pageSize: number
  total: number
}

// ---- Control authority projection (R9 runtime / R10 HMI convergence) ----

export type ControlLeaseStatus = 'Held' | 'Released' | 'Expired' | 'TakenOver'

export interface ControlLeaseSnapshot {
  leaseId: string
  target: string
  ownerUserId: string
  status: ControlLeaseStatus
  lastHeartbeatAt: string
  endedAt: string | null
  version: number
}

export interface ControlLeaseState {
  lease: ControlLeaseSnapshot | null
  remoteControlEnabled: boolean
  heartbeatTimeoutSeconds: number
  generatedAt: string
}

// ---- Trace query (R12 prototype parity) ----

export type RobotTaskStatus = 'Planned' | 'Submitted' | 'Executing' | 'Done' | 'Failed' | 'Unknown'

export interface TracePickTask {
  taskId: string
  barcode: string
  area: PalletRoute
  robotId: string
  pickReqSeq: number
  taskSeq: number | null
  status: RobotTaskStatus
  failureDetail: string | null
  version: number
  createdAt: string
  updatedAt: string
  finishedAt: string | null
}

export interface TracePlaceTask {
  taskId: string
  barcode: string
  area: PalletRoute
  robotId: string
  palletStationId: string
  globalSequence: number
  layerNumber: number
  placementId: string
  taskSeq: number | null
  status: RobotTaskStatus
  failureDetail: string | null
  version: number
  createdAt: string
  updatedAt: string
  finishedAt: string | null
}

export interface TraceDetail {
  label: BarcodeLabel
  pickTasks: TracePickTask[]
  placeTasks: TracePlaceTask[]
}

// ---- System roles read-only projection (R12 prototype parity) ----

export interface SystemRole {
  roleId: string
  name: string
  displayName: string
  isSystemRole: boolean
  permissions: string[]
  userCount: number
  /** 角色 RowVersion：Role.SavePermissions 的 expectedVersion 乐观并发证据。 */
  rowVersion: number
}

export interface SystemRoles {
  items: SystemRole[]
  /** 服务端原子权限目录（Permissions.All）；授权编辑器数据源。 */
  permissionCatalog: string[]
}

// ---- System users read-only projection (R12 prototype parity) ----

export interface SystemUser {
  userId: string
  userName: string
  displayName: string
  roles: string[]
  isDisabled: boolean
  requiresPasswordChange: boolean
  createdAt: string
  lastLoginAt: string | null
  /** 用户 RowVersion：AssignRoles/ResetPassword 的 expectedVersion 乐观并发证据。 */
  version: number
}

export interface SystemUsers {
  items: SystemUser[]
}

// ---- Identity admin command payloads ----

export interface UserCreatePayload {
  userName: string
  displayName: string
  temporaryPassword: string
  roleNames: string[]
}

export interface UserAssignRolesPayload {
  userId: string
  roleNames: string[]
}

export interface RoleCreatePayload {
  roleName: string
  displayName: string
}

// ---- System config domain（在线可改参数 + 部署参数只读投影） ----

export interface SystemConfig {
  code: string
  name: string
  value: string | null
  groupCode: string | null
  isSystem: boolean
  orderNo: number
  remark: string | null
  /** RowVersion：SystemConfig.Save 更新时的 expectedVersion 乐观并发证据。 */
  version: number
  updatedBy: string | null
  updatedAt: string
}

export interface SystemConfigs {
  items: SystemConfig[]
  page: number
  pageSize: number
  total: number
}

export interface DeploymentSettingConstraint {
  key: string
  value: string
}

/** 部署参数（appsettings 生效值只读投影；修改走受控变更流程，不接受在线写）。 */
export interface DeploymentSettings {
  transportMode: string
  sessionLifetimeMinutesDefault: number
  runtimeQueueCapacity: number
  executionQueueCapacity: number
  outboxBatchSize: number
  outboxPollIntervalMilliseconds: number
  communicationDefaultTimeoutMs: number
  communicationReconnectMinMs: number
  communicationReconnectMaxMs: number
  persistenceBusyTimeoutSeconds: number
  serverReleaseId: string
  hmiReleaseId: string
  apiContractVersion: string
  realtimeContractVersion: string
  siteConstraints: DeploymentSettingConstraint[]
}

// ---- System config command payloads ----

export interface SystemConfigSavePayload {
  code: string
  name: string
  value: string
  groupCode: string | null
  orderNo: number
  remark: string | null
}

export interface SystemConfigDeletePayload {
  code: string
}

// ---- System dict contracts & payloads ----

export interface DictTypeResponse {
  code: string
  name: string
  isSystem: boolean
  isClosed: boolean
  orderNo: number
  remark: string | null
  typeInstanceId: string
  version: number
  updatedBy: string | null
  updatedAt: string
}

export interface DictTypesResponse {
  items: DictTypeResponse[]
  page: number
  pageSize: number
  total: number
}

export interface DictDataResponse {
  id: string
  typeCode: string
  typeInstanceId: string
  label: string
  value: string
  isEnabled: boolean
  isSystem: boolean
  isCore: boolean
  orderNo: number
  remark: string | null
  version: number
  updatedBy: string | null
  updatedAt: string
}

export interface DictSnapshotResponse {
  typeCode: string
  typeInstanceId: string
  typeVersion: number
  items: DictDataResponse[]
}

export interface SystemDictUpdated {
  typeCode: string
  typeInstanceId: string
  version: number
  action: string
  occurredAt: string
}

export interface DictTypeSavePayload {
  code: string
  name: string
  isClosed: boolean
  orderNo: number
  remark: string | null
  typeInstanceId?: string | null
}

export interface DictTypeDeletePayload {
  code: string
  typeInstanceId: string
}

export interface DictDataSavePayload {
  id?: string | null
  typeCode: string
  typeInstanceId: string
  label: string
  value: string
  isEnabled: boolean
  orderNo: number
  remark: string | null
  cssClass?: string | null
  listClass?: string | null
}

export interface DictDataDeletePayload {
  id: string
  typeCode: string
  typeInstanceId: string
  value?: string | null
}

export type DeviceLedgerCriticality = 'Normal' | 'Critical'

export interface DeviceLedgerItem {
  deviceId: string
  name: string
  deviceType: string
  deviceProfile: string
  protocol: string
  connectionProfile: string
  bindingProfile: string
  timingProfile: string | null
  enabled: boolean
  criticality: DeviceLedgerCriticality
  revision: number
  activeRevision: number | null
  configurationSha256: string | null
  activationPhase: string
  createdAtUtc: string
  updatedAtUtc: string
  observationSummary?: string | null | undefined
}

export interface DeviceLedgerPageResponse {
  items: DeviceLedgerItem[]
  page: number
  pageSize: number
  total: number
}

export interface DeviceProfileTemplate {
  profileId: string
  displayName: string
  supportedProtocols: string[]
  defaultConnectionProfileJson: string
  defaultBindingProfileJson: string
  defaultTimingProfileJson: string | null
}

export interface DeviceProfilesResponse {
  profiles: DeviceProfileTemplate[]
}

export interface DeviceWriteAuditItem {
  auditId: string
  deviceId: string
  operationKind: string
  logicalKey: string
  valueSummary: string
  resultTransportStatus: string
  protocolStatus: string | null
  requestedAtUtc: string
  durationMs: number
}

export interface DeviceDiagnosticsResponse {
  deviceId: string
  name: string
  deviceType: string
  protocol: string
  activeRevision: number | null
  configurationSha256: string | null
  runtimeState: string
  quality: string
  freshness: string
  connected: boolean
  reconnectCount: number
  consecutiveFailures: number
  lastHeartbeatUtc: string | null
  latencyMs: number
  lastError: string | null
  isSuspended: boolean
  latestWriteAudits: DeviceWriteAuditItem[]
}

export interface PeripheralRecordItem {
  sequence: number
  deviceId: string
  timestampUtc: string
  barcode: string | null
  weight: number | null
  unit: string | null
  stable: boolean | null
  quality: string
  freshness: string
  detail: string | null
}

export interface PeripheralLiveResponse {
  deviceId: string
  deviceType: string
  protocol: string
  connected: boolean
  sampledAtUtc: string
  currentWeight: number | null
  weightUnit: string | null
  isStable: boolean | null
  lastBarcode: string | null
  lastScanTimeUtc: string | null
  quality: string
  history: PeripheralRecordItem[]
  decimals?: number | undefined
}

export interface PeripheralHistoryResponse {
  deviceId: string
  page: number
  pageSize: number
  totalCount: number
  items: PeripheralRecordItem[]
}

export interface PeripheralTriggerRequest {
  parameter?: string | null | undefined
}

export interface PeripheralTriggerResponse {
  success: boolean
  message: string
  barcode?: string | null | undefined
  weight?: number | null | undefined
  unit?: string | null | undefined
  stable?: boolean | null | undefined
  latencyMs?: number | undefined
  decimals?: number | undefined
}

export interface DeviceLedgerSavePayload {
  deviceId: string
  name: string
  deviceType: string
  deviceProfile: string
  protocol: string
  connectionProfile: Record<string, unknown>
  bindingProfile: Record<string, unknown>
  timingProfile?: Record<string, unknown> | null
  enabled: boolean
  criticality: DeviceLedgerCriticality
}

export interface DeviceLedgerActivatePayload {
  deviceId: string
}

export interface DeviceLogItem {
  logId: number
  correlationId: string | null
  deviceId: string
  stationId: string | null
  interactionType: string
  direction: string
  status: string
  durationMs: number
  payloadSummary: string | null
  detail: string | null
  occurredAtUtc: string
  barcode: string | null
  rawData: string | null
}

export interface DeviceLogPageResponse {
  items: DeviceLogItem[]
  page: number
  pageSize: number
  totalCount: number
}

export interface DeviceLogStatisticsResponse {
  todayTotal: number
  avgScanLatencyMs: number
  avgScaleLatencyMs: number
  watchdogRescueCount: number
}
