import type { PagedResult } from '@/contracts/common'
import type {
  BomDetailResponse,
  BomHeaderPageResponse,
  OrderableFinishedMaterialPageResponse,
  ResolvedMaterialBomResponse,
  UnboundFinishedMaterialPageResponse,
} from '@/contracts/bom'
import type { CommandAuditItem } from '@/contracts/audit'
import type { RuntimeObservability } from '@/contracts/observability'
import type {
  AutoLayoutResponse,
  CapabilityOverview,
  Material,
  MaterialDetail,
  MaterialRecipeUsagePage,
  Pallet,
  PalletStatus,
  RecipeLifecycle,
  RecipeSummary,
  RecipeVersion,
  LayerRuleKind,
} from '@/contracts/domain'
import type {
  BootstrapResponse,
  RuntimeSnapshot,
  AlarmProjection,
  AlarmHistoryRequest,
} from '@/contracts/runtime'
import type {
  BarcodeLabel,
  BarcodeLabelPage,
  LabelSource,
  LabelStatus,
  LinePassStage,
  MesWorkOrderLabelsPreviewResponse,
  ControlLeaseState,
  DeploymentSettings,
  PalletStation,
  PalletCycle,
  ProductionOrderPage,
  ProductionOrderQueryRequest,
  CompletedMaterialTotal,
  RecoveryCasePage,
  SystemConfigs,
  SystemRoles,
  SystemUsers,
  TraceDetail,
  DictTypesResponse,
  DictSnapshotResponse,
  DeviceLedgerPageResponse,
  DeviceProfilesResponse,
  DeviceDiagnosticsResponse,
  DeviceLogItem,
  DeviceLogPageResponse,
  DeviceLogStatisticsResponse,
  PeripheralLiveResponse,
  PeripheralHistoryResponse,
  PeripheralTriggerRequest,
  PeripheralTriggerResponse,
} from '@/contracts/production'
import type {
  DeviceTelemetryResponse,
  DeviceConnectionProbeRequest,
  DeviceConnectionProbeResponse,
  DevicePointsResponse,
  DeviceJogRenewLeaseResponse,
  DeviceReconnectResponse,
} from '@/contracts/devices'
import type { CalibrationSnapshotResponse } from '@/contracts/calibration'
import type {
  SubscriptionPageResponse,
  SubscriptionDetailResponse,
  SubscriptionPointsPageResponse,
  SubscriptionParametersResponse,
  SubscriptionAuditsPageResponse,
  SubscriptionDiagnosticsExportResponse,
} from '@/contracts/subscriptions'
import {
  AlarmHistoryResponseSchema,
  BootstrapResponseSchema,
  AutoLayoutResponseSchema,
  CalibrationSnapshotResponseSchema,
  CapabilityOverviewSchema,
  CommandAuditItemSchema,
  DeploymentSettingsSchema,
  DictTypesResponseSchema,
  DictSnapshotResponseSchema,
  DeviceLedgerPageResponseSchema,
  DeviceProfilesResponseSchema,
  DeviceDiagnosticsResponseSchema,
  DeviceTelemetryResponseSchema,
  DeviceConnectionProbeResponseSchema,
  DeviceJogRenewLeaseResponseSchema,
  DeviceReconnectResponseSchema,
  DevicePointsResponseSchema,
  PeripheralLiveResponseSchema,
  PeripheralHistoryResponseSchema,
  PeripheralTriggerResponseSchema,
  SubscriptionPageResponseSchema,
  SubscriptionDetailResponseSchema,
  SubscriptionPointsPageResponseSchema,
  SubscriptionParametersResponseSchema,
  SubscriptionAuditsPageResponseSchema,
  SubscriptionDiagnosticsExportResponseSchema,
  DeviceLogItemListSchema,
  DeviceLogPageResponseSchema,
  DeviceLogStatisticsResponseSchema,
  MaterialSchema,
  MaterialDetailSchema,
  MaterialRecipeUsagePageSchema,
  BomHeaderPageResponseSchema,
  BomDetailResponseSchema,
  UnboundFinishedMaterialPageResponseSchema,
  OrderableFinishedMaterialPageResponseSchema,
  ResolvedMaterialBomResponseSchema,
  PagedResultSchema,
  PalletSchema,
  RecipeSummarySchema,
  RecipeVersionSchema,
  PalletStationPageSchema,
  PalletStationSchema,
  PalletCycleSchema,
  ProductionOrderPageSchema,
  CompletedPalletCyclePageSchema,
  BarcodeLabelSchema,
  BarcodeLabelPageSchema,
  MesWorkOrderLabelsPreviewResponseSchema,
  ControlLeaseStateSchema,
  RecoveryCaseSchema,
  SystemConfigsSchema,
  SystemRolesSchema,
  SystemUsersSchema,
  TraceDetailSchema,
  RuntimeObservabilitySchema,
  RuntimeSnapshotSchema,
} from '@/contracts/schemas'
import type { HttpPort } from './http-client'
import { assertQueryActive } from '@/security/query-access'

export interface PageRequest {
  page?: number
  pageSize?: number
}

export interface DictTypePageRequest extends PageRequest {
  search?: string
}

export interface DeviceLedgerPageRequest extends PageRequest {
  search?: string
  enabled?: boolean
  deviceType?: string
  protocol?: string
}

export interface MaterialPageRequest extends PageRequest {
  kind?: Material['kind']
  status?: Material['status']
  search?: string
}

export interface BomHeaderPageRequest extends PageRequest {
  keyword?: string | undefined
  isEnabled?: boolean | undefined
  hasRecipe?: boolean | undefined
}

export interface PalletPageRequest extends PageRequest {
  area?: string
  status?: PalletStatus
  search?: string
}

export interface RecipePageRequest extends PageRequest {
  lifecycle?: RecipeLifecycle
  search?: string
}

export interface RecipeLayoutCandidatesRequest {
  targetBoxesPerLayer?: number | undefined
  packagingMaterialId: string
  gapMm?: number
  labelFace?: string
  layerRuleKind?: LayerRuleKind | undefined
  allowFallback?: boolean | undefined
  enforceOutwardLabels?: boolean | undefined
}

export interface LabelPageRequest extends PageRequest {
  keyword?: string | undefined
  source?: LabelSource | undefined
  bindingStatus?: string | undefined
  status?: LabelStatus | undefined
  workOrderCode?: string | undefined
  lineStage?: LinePassStage | undefined
}

export interface SystemConfigPageRequest extends PageRequest {
  group?: string
  search?: string
}

export interface QueryPort {
  alarmHistory(request?: AlarmHistoryRequest): Promise<AlarmProjection[]>
  bootstrap(): Promise<BootstrapResponse>
  runtimeSnapshot(): Promise<RuntimeSnapshot>
  materials(request?: MaterialPageRequest): Promise<PagedResult<Material>>
  materialDetail(id: string): Promise<MaterialDetail>
  materialRecipeUsages(id: string, request?: PageRequest): Promise<MaterialRecipeUsagePage>
  boms(request?: BomHeaderPageRequest): Promise<BomHeaderPageResponse>
  bomDetail(bomId: string): Promise<BomDetailResponse>
  bomUnboundFinishedMaterials(
    request?: PageRequest & { keyword?: string | undefined },
  ): Promise<UnboundFinishedMaterialPageResponse>
  /**
   * 读取生产开单可选的成品（口径与 `Pallet.StartCycle` 同源）。
   *
   * @param keyword 可选模糊关键字，匹配成品编码或名称
   */
  orderableFinishedMaterials(keyword?: string): Promise<OrderableFinishedMaterialPageResponse>
  resolveBom(finishedMaterialCode: string): Promise<ResolvedMaterialBomResponse>
  pallets(request?: PalletPageRequest): Promise<PagedResult<Pallet>>
  pallet(id: string): Promise<Pallet>
  recipes(request?: RecipePageRequest): Promise<PagedResult<RecipeSummary>>
  recipe(recipeVersionId: string): Promise<RecipeVersion>
  recipeLayoutCandidates(request: RecipeLayoutCandidatesRequest): Promise<AutoLayoutResponse>
  completedPalletCycles(
    request?: PageRequest,
  ): Promise<PagedResult<PalletCycle> & { materialTotals: CompletedMaterialTotal[] }>
  productionOrders(request?: ProductionOrderQueryRequest): Promise<ProductionOrderPage>
  productionOrder(palletCycleId: string): Promise<PalletCycle>
  labels(request?: LabelPageRequest): Promise<BarcodeLabelPage>
  label(barcode: string): Promise<BarcodeLabel>
  previewMesWorkOrderLabels(workOrderCode: string): Promise<MesWorkOrderLabelsPreviewResponse>
  palletStations(): Promise<PalletStation[]>
  palletStation(palletStationId: string): Promise<PalletStation>
  recoveryCases(request?: PageRequest): Promise<RecoveryCasePage>
  controlLease(): Promise<ControlLeaseState>
  traceDetail(barcode: string): Promise<TraceDetail>
  systemRoles(): Promise<SystemRoles>
  systemUsers(): Promise<SystemUsers>
  systemConfigs(request?: SystemConfigPageRequest): Promise<SystemConfigs>
  dictTypes(request?: DictTypePageRequest): Promise<DictTypesResponse>
  dictSnapshot(typeCode: string): Promise<DictSnapshotResponse>
  deploymentSettings(): Promise<DeploymentSettings>
  commandAudit(request?: PageRequest): Promise<PagedResult<CommandAuditItem>>
  runtimeObservability(): Promise<RuntimeObservability>
  capabilityOverview(): Promise<CapabilityOverview>
  deviceLedger(request?: DeviceLedgerPageRequest): Promise<DeviceLedgerPageResponse>
  deviceProfiles(): Promise<DeviceProfilesResponse>
  deviceDiagnostics(deviceId: string, limit?: number): Promise<DeviceDiagnosticsResponse>
  peripheralLive(deviceId: string): Promise<PeripheralLiveResponse>
  peripheralHistory(deviceId: string, page?: number, pageSize?: number): Promise<PeripheralHistoryResponse>
  peripheralTrigger(deviceId: string, request?: PeripheralTriggerRequest): Promise<PeripheralTriggerResponse>
  deviceTelemetry(deviceId: string): Promise<DeviceTelemetryResponse>
  renewJogLease(deviceId: string): Promise<DeviceJogRenewLeaseResponse>
  reconnectDevice(deviceId: string): Promise<DeviceReconnectResponse>
  devicePoints(deviceId: string): Promise<DevicePointsResponse>
  probeDeviceConnection(request: DeviceConnectionProbeRequest): Promise<DeviceConnectionProbeResponse>
  calibrationOverview(): Promise<CalibrationSnapshotResponse>
  subscriptions(request?: {
    page?: number
    pageSize?: number
    keyword?: string
    status?: string
    deviceId?: string
  }): Promise<SubscriptionPageResponse>
  subscriptionDetail(subscriptionId: string): Promise<SubscriptionDetailResponse>
  subscriptionPoints(
    subscriptionId: string,
    request?: {
      page?: number
      pageSize?: number
      keyword?: string
      quality?: string
      abnormalOnly?: boolean
      deviceId?: string
    },
  ): Promise<SubscriptionPointsPageResponse>
  subscriptionParameters(subscriptionId: string): Promise<SubscriptionParametersResponse>
  subscriptionAudits(
    subscriptionId: string,
    page?: number,
    pageSize?: number,
  ): Promise<SubscriptionAuditsPageResponse>
  exportSubscriptionDiagnostics(
    subscriptionId: string,
    abnormalOnly?: boolean,
  ): Promise<SubscriptionDiagnosticsExportResponse>
  deviceLogs(request?: {
    deviceId?: string | undefined
    stationId?: string | undefined
    correlationId?: string | undefined
    barcode?: string | undefined
    status?: string | undefined
    fromUtc?: string | undefined
    toUtc?: string | undefined
    page?: number | undefined
    pageSize?: number | undefined
  }): Promise<DeviceLogPageResponse>
  deviceLogStatistics(): Promise<DeviceLogStatisticsResponse>
  deviceLogFlow(correlationId: string): Promise<DeviceLogItem[]>
  deviceLogsRecent(count?: number): Promise<DeviceLogItem[]>
}

export class QueryClient implements QueryPort {
  constructor(private readonly http: HttpPort) {}

  async alarmHistory(request: AlarmHistoryRequest = {}): Promise<AlarmProjection[]> {
    assertQueryActive('AlarmHistory')
    const params = new URLSearchParams()
    if (request.severity?.trim()) params.set('severity', request.severity.trim())
    if (request.source?.trim()) params.set('source', request.source.trim())
    if (request.state?.trim()) params.set('state', request.state.trim())
    if (request.keyword?.trim()) params.set('keyword', request.keyword.trim())
    if (request.startTime?.trim()) params.set('startTime', request.startTime.trim())
    if (request.endTime?.trim()) params.set('endTime', request.endTime.trim())
    if (request.limit) params.set('limit', String(request.limit))
    const queryStr = params.toString()
    return await this.http.request(
      queryStr ? `/api/v1/alarms/history?${queryStr}` : '/api/v1/alarms/history',
      AlarmHistoryResponseSchema,
    )
  }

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
    const params = pageParams({
      ...(request.page !== undefined ? { page: request.page } : {}),
      ...(request.pageSize !== undefined ? { pageSize: request.pageSize } : {}),
    })
    if (request.kind) params.set('kind', request.kind)
    if (request.status) params.set('status', request.status)
    if (request.search?.trim()) params.set('search', request.search.trim())
    return await this.http.request(
      `/api/v1/materials?${params.toString()}`,
      PagedResultSchema(MaterialSchema),
    )
  }

  async materialDetail(id: string): Promise<MaterialDetail> {
    assertQueryActive('MaterialDetail')
    return await this.http.request(`/api/v1/materials/${encodeURIComponent(id)}`, MaterialDetailSchema)
  }

  async materialRecipeUsages(id: string, request: PageRequest = {}): Promise<MaterialRecipeUsagePage> {
    assertQueryActive('MaterialRecipeUsages')
    const params = pageParams({
      ...(request.page !== undefined ? { page: request.page } : {}),
      ...(request.pageSize !== undefined ? { pageSize: request.pageSize } : {}),
    })
    return await this.http.request(
      `/api/v1/materials/${encodeURIComponent(id)}/recipe-usages?${params.toString()}`,
      MaterialRecipeUsagePageSchema,
    )
  }

  async boms(request: BomHeaderPageRequest = {}): Promise<BomHeaderPageResponse> {
    assertQueryActive('BomList')
    const params = pageParams({
      ...(request.page !== undefined ? { page: request.page } : {}),
      ...(request.pageSize !== undefined ? { pageSize: request.pageSize } : {}),
    })
    if (request.keyword?.trim()) params.set('keyword', request.keyword.trim())
    if (request.isEnabled !== undefined) params.set('isEnabled', String(request.isEnabled))
    if (request.hasRecipe !== undefined) params.set('hasRecipe', String(request.hasRecipe))
    return await this.http.request(`/api/v1/boms?${params.toString()}`, BomHeaderPageResponseSchema)
  }

  async bomDetail(bomId: string): Promise<BomDetailResponse> {
    assertQueryActive('BomDetail')
    return await this.http.request(`/api/v1/boms/${encodeURIComponent(bomId)}`, BomDetailResponseSchema)
  }

  async bomUnboundFinishedMaterials(
    request: PageRequest & { keyword?: string | undefined } = {},
  ): Promise<UnboundFinishedMaterialPageResponse> {
    assertQueryActive('BomUnboundFinishedMaterials')
    const params = pageParams({
      ...(request.page !== undefined ? { page: request.page } : {}),
      ...(request.pageSize !== undefined ? { pageSize: request.pageSize } : {}),
    })
    if (request.keyword?.trim()) params.set('keyword', request.keyword.trim())
    return await this.http.request(
      `/api/v1/boms/unbound-finished-materials?${params.toString()}`,
      UnboundFinishedMaterialPageResponseSchema,
    )
  }

  async resolveBom(finishedMaterialCode: string): Promise<ResolvedMaterialBomResponse> {
    assertQueryActive('BomResolve')
    return await this.http.request(
      `/api/v1/boms/resolve/${encodeURIComponent(finishedMaterialCode)}`,
      ResolvedMaterialBomResponseSchema,
    )
  }

  async orderableFinishedMaterials(keyword?: string): Promise<OrderableFinishedMaterialPageResponse> {
    assertQueryActive('OrderableFinishedMaterialList')
    const params = new URLSearchParams()
    if (keyword?.trim()) params.set('keyword', keyword.trim())
    const suffix = params.size > 0 ? `?${params.toString()}` : ''
    return await this.http.request(
      `/api/v1/production-orders/orderable-materials${suffix}`,
      OrderableFinishedMaterialPageResponseSchema,
    )
  }

  async pallets(request: PalletPageRequest = {}): Promise<PagedResult<Pallet>> {
    assertQueryActive('PalletList')
    const params = pageParams({
      ...(request.page !== undefined ? { page: request.page } : {}),
      ...(request.pageSize !== undefined ? { pageSize: request.pageSize } : {}),
    })
    if (request.area?.trim()) params.set('area', request.area.trim())
    if (request.status) params.set('status', request.status)
    if (request.search?.trim()) params.set('search', request.search.trim())
    return await this.http.request(`/api/v1/pallets?${params.toString()}`, PagedResultSchema(PalletSchema))
  }

  async pallet(id: string): Promise<Pallet> {
    assertQueryActive('PalletDetail')
    return await this.http.request(`/api/v1/pallets/${encodeURIComponent(id)}`, PalletSchema)
  }

  async recipes(request: RecipePageRequest = {}): Promise<PagedResult<RecipeSummary>> {
    assertQueryActive('RecipeList')
    const params = pageParams({
      ...(request.page !== undefined ? { page: request.page } : {}),
      ...(request.pageSize !== undefined ? { pageSize: request.pageSize } : {}),
    })
    if (request.lifecycle) params.set('lifecycle', request.lifecycle)
    if (request.search?.trim()) params.set('search', request.search.trim())
    return await this.http.request(
      `/api/v1/recipes?${params.toString()}`,
      PagedResultSchema(RecipeSummarySchema),
    )
  }

  async recipe(recipeVersionId: string): Promise<RecipeVersion> {
    assertQueryActive('RecipeDetail')
    return await this.http.request(
      `/api/v1/recipes/${encodeURIComponent(recipeVersionId)}`,
      RecipeVersionSchema,
    )
  }

  async recipeLayoutCandidates(request: RecipeLayoutCandidatesRequest): Promise<AutoLayoutResponse> {
    assertQueryActive('RecipeLayoutCandidates')
    const params = new URLSearchParams({ packagingMaterialId: request.packagingMaterialId })
    if (request.targetBoxesPerLayer !== undefined)
      params.set('targetBoxesPerLayer', String(request.targetBoxesPerLayer))
    if (request.gapMm !== undefined) params.set('gapMm', String(request.gapMm))
    if (request.labelFace?.trim()) params.set('labelFace', request.labelFace.trim())
    if (request.layerRuleKind?.trim()) params.set('layerRuleKind', request.layerRuleKind.trim())
    if (request.allowFallback !== undefined) params.set('allowFallback', String(request.allowFallback))
    if (request.enforceOutwardLabels !== undefined)
      params.set('enforceOutwardLabels', String(request.enforceOutwardLabels))
    return await this.http.request(
      `/api/v1/recipes/layout-candidates?${params.toString()}`,
      AutoLayoutResponseSchema,
    )
  }

  async completedPalletCycles(
    request: PageRequest = {},
  ): Promise<PagedResult<PalletCycle> & { materialTotals: CompletedMaterialTotal[] }> {
    assertQueryActive('CompletedPalletCycleList')
    return await this.http.request(
      `/api/v1/pallet-cycles/completed?${pageParams(request).toString()}`,
      CompletedPalletCyclePageSchema,
    )
  }

  async productionOrders(request: ProductionOrderQueryRequest = {}): Promise<ProductionOrderPage> {
    assertQueryActive('ProductionOrderList')
    const params = pageParams({
      ...(request.page !== undefined ? { page: request.page } : {}),
      ...(request.pageSize !== undefined ? { pageSize: request.pageSize } : {}),
    })
    if (request.businessDate?.trim()) params.set('businessDate', request.businessDate.trim())
    if (request.status) params.set('status', request.status)
    if (request.palletId?.trim()) params.set('palletId', request.palletId.trim())
    if (request.palletStationId?.trim()) params.set('palletStationId', request.palletStationId.trim())
    if (request.search?.trim()) params.set('search', request.search.trim())
    // 仅当显式要求时才传，避免默认视图多带一个无意义参数。
    if (request.includeDeleted) params.set('includeDeleted', 'true')
    return await this.http.request(
      `/api/v1/production-orders?${params.toString()}`,
      ProductionOrderPageSchema,
    )
  }

  async productionOrder(palletCycleId: string): Promise<PalletCycle> {
    assertQueryActive('ProductionOrderDetail')
    return await this.http.request(
      `/api/v1/production-orders/${encodeURIComponent(palletCycleId)}`,
      PalletCycleSchema,
    )
  }

  async labels(request: LabelPageRequest = {}): Promise<BarcodeLabelPage> {
    assertQueryActive('LabelList')
    const params = pageParams({
      ...(request.page !== undefined ? { page: request.page } : {}),
      ...(request.pageSize !== undefined ? { pageSize: request.pageSize } : {}),
    })
    if (request.keyword?.trim()) params.set('keyword', request.keyword.trim())
    if (request.source) params.set('source', request.source)
    if (request.bindingStatus) params.set('bindingStatus', request.bindingStatus)
    if (request.status) params.set('status', request.status)
    if (request.workOrderCode?.trim()) params.set('workOrderCode', request.workOrderCode.trim())
    if (request.lineStage) params.set('lineStage', request.lineStage)
    return await this.http.request(`/api/v1/labels?${params.toString()}`, BarcodeLabelPageSchema)
  }

  async label(barcode: string): Promise<BarcodeLabel> {
    assertQueryActive('LabelDetail')
    return await this.http.request(`/api/v1/labels/${encodeURIComponent(barcode)}`, BarcodeLabelSchema)
  }

  async previewMesWorkOrderLabels(workOrderCode: string): Promise<MesWorkOrderLabelsPreviewResponse> {
    assertQueryActive('LabelMesPreview')
    const params = new URLSearchParams({ workOrderCode: workOrderCode.trim() })
    return await this.http.request(
      `/api/v1/labels/mes-preview?${params.toString()}`,
      MesWorkOrderLabelsPreviewResponseSchema,
    )
  }

  async palletStations(): Promise<PalletStation[]> {
    assertQueryActive('PalletStationList')
    const response = await this.http.request('/api/v1/pallet-stations', PalletStationPageSchema)
    return response.items
  }

  async palletStation(palletStationId: string): Promise<PalletStation> {
    assertQueryActive('PalletStationDetail')
    return await this.http.request(
      `/api/v1/pallet-stations/${encodeURIComponent(palletStationId)}`,
      PalletStationSchema,
    )
  }

  async recoveryCases(request: PageRequest = {}): Promise<RecoveryCasePage> {
    assertQueryActive('RecoveryCaseList')
    const params = pageParams({
      ...(request.page !== undefined ? { page: request.page } : {}),
      ...(request.pageSize !== undefined ? { pageSize: request.pageSize } : {}),
    })
    return await this.http.request(
      `/api/v1/recovery-cases?${params.toString()}`,
      PagedResultSchema(RecoveryCaseSchema),
    )
  }

  async traceDetail(barcode: string): Promise<TraceDetail> {
    assertQueryActive('TraceDetail')
    return await this.http.request(`/api/v1/trace/${encodeURIComponent(barcode.trim())}`, TraceDetailSchema)
  }

  async systemUsers(): Promise<SystemUsers> {
    assertQueryActive('SystemUsers')
    return await this.http.request('/api/v1/system/users', SystemUsersSchema)
  }

  async systemRoles(): Promise<SystemRoles> {
    assertQueryActive('SystemRoles')
    return await this.http.request('/api/v1/system/roles', SystemRolesSchema)
  }

  async systemConfigs(request: SystemConfigPageRequest = {}): Promise<SystemConfigs> {
    assertQueryActive('SystemConfigs')
    const params = pageParams({
      ...(request.page !== undefined ? { page: request.page } : {}),
      ...(request.pageSize !== undefined ? { pageSize: request.pageSize } : {}),
    })
    if (request.group?.trim()) params.set('group', request.group.trim())
    if (request.search?.trim()) params.set('search', request.search.trim())
    return await this.http.request(`/api/v1/system/configs?${params.toString()}`, SystemConfigsSchema)
  }

  async dictTypes(request: DictTypePageRequest = {}): Promise<DictTypesResponse> {
    assertQueryActive('DictTypes')
    const params = pageParams({
      ...(request.page !== undefined ? { page: request.page } : {}),
      ...(request.pageSize !== undefined ? { pageSize: request.pageSize } : {}),
    })
    if (request.search?.trim()) params.set('search', request.search.trim())
    return await this.http.request(`/api/v1/system/dict-types?${params.toString()}`, DictTypesResponseSchema)
  }

  async dictSnapshot(typeCode: string): Promise<DictSnapshotResponse> {
    assertQueryActive('DictSnapshot')
    return await this.http.request(
      `/api/v1/system/dicts/${encodeURIComponent(typeCode)}/snapshot`,
      DictSnapshotResponseSchema,
    )
  }

  async deploymentSettings(): Promise<DeploymentSettings> {
    assertQueryActive('DeploymentSettings')
    return await this.http.request('/api/v1/system/deployment-settings', DeploymentSettingsSchema)
  }

  async controlLease(): Promise<ControlLeaseState> {
    assertQueryActive('ControlLeaseState')
    return await this.http.request('/api/v1/control-lease', ControlLeaseStateSchema)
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

  async deviceLedger(request: DeviceLedgerPageRequest = {}): Promise<DeviceLedgerPageResponse> {
    assertQueryActive('DeviceLedgerList')
    const params = pageParams({
      ...(request.page !== undefined ? { page: request.page } : {}),
      ...(request.pageSize !== undefined ? { pageSize: request.pageSize } : {}),
    })
    if (request.search?.trim()) params.set('search', request.search.trim())
    if (request.enabled !== undefined) params.set('enabled', String(request.enabled))
    if (request.deviceType?.trim()) params.set('deviceType', request.deviceType.trim())
    if (request.protocol?.trim()) params.set('protocol', request.protocol.trim())
    return await this.http.request(`/api/v1/devices?${params.toString()}`, DeviceLedgerPageResponseSchema)
  }

  async deviceProfiles(): Promise<DeviceProfilesResponse> {
    assertQueryActive('DeviceProfileCatalog')
    return await this.http.request('/api/v1/devices/profiles', DeviceProfilesResponseSchema)
  }

  async deviceDiagnostics(deviceId: string, limit?: number): Promise<DeviceDiagnosticsResponse> {
    assertQueryActive('DeviceDiagnostics')
    const params = new URLSearchParams()
    if (limit !== undefined) params.set('limit', String(limit))
    const query = params.toString() ? `?${params.toString()}` : ''
    return await this.http.request(
      `/api/v1/devices/${encodeURIComponent(deviceId)}/diagnostics${query}`,
      DeviceDiagnosticsResponseSchema,
    )
  }

  async peripheralLive(deviceId: string): Promise<PeripheralLiveResponse> {
    assertQueryActive('DeviceDiagnostics')
    return await this.http.request(
      `/api/v1/devices/${encodeURIComponent(deviceId)}/peripheral-live`,
      PeripheralLiveResponseSchema,
    )
  }

  async peripheralHistory(
    deviceId: string,
    page: number = 1,
    pageSize: number = 10,
  ): Promise<PeripheralHistoryResponse> {
    assertQueryActive('DeviceDiagnostics')
    const params = new URLSearchParams({
      page: String(page),
      pageSize: String(pageSize),
    })
    return await this.http.request(
      `/api/v1/devices/${encodeURIComponent(deviceId)}/peripheral-history?${params.toString()}`,
      PeripheralHistoryResponseSchema,
    )
  }

  async peripheralTrigger(
    deviceId: string,
    request?: PeripheralTriggerRequest,
  ): Promise<PeripheralTriggerResponse> {
    assertQueryActive('DeviceDiagnostics')
    return await this.http.request(
      `/api/v1/devices/${encodeURIComponent(deviceId)}/peripheral-trigger`,
      PeripheralTriggerResponseSchema,
      {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(request ?? {}),
        skipAntiForgeryToken: true,
      },
    )
  }

  async devicePoints(deviceId: string): Promise<DevicePointsResponse> {
    assertQueryActive('DeviceTelemetry')
    return await this.http.request(
      `/api/v1/devices/${encodeURIComponent(deviceId)}/points`,
      DevicePointsResponseSchema,
    )
  }

  async deviceTelemetry(deviceId: string): Promise<DeviceTelemetryResponse> {
    assertQueryActive('DeviceTelemetry')
    return await this.http.request(
      `/api/v1/devices/${encodeURIComponent(deviceId)}/telemetry`,
      DeviceTelemetryResponseSchema,
    )
  }

  async renewJogLease(deviceId: string): Promise<DeviceJogRenewLeaseResponse> {
    return await this.http.request(
      `/api/v1/devices/${encodeURIComponent(deviceId)}/jog/renew-lease`,
      DeviceJogRenewLeaseResponseSchema,
      {
        method: 'POST',
      },
    )
  }

  async reconnectDevice(deviceId: string): Promise<DeviceReconnectResponse> {
    return await this.http.request(
      `/api/v1/devices/${encodeURIComponent(deviceId)}/reconnect`,
      DeviceReconnectResponseSchema,
      {
        method: 'POST',
      },
    )
  }

  async probeDeviceConnection(request: DeviceConnectionProbeRequest): Promise<DeviceConnectionProbeResponse> {
    assertQueryActive('DeviceTelemetry')
    return await this.http.request('/api/v1/devices/probe', DeviceConnectionProbeResponseSchema, {
      method: 'POST',
      body: JSON.stringify(request),
      headers: { 'Content-Type': 'application/json' },
      skipAntiForgeryToken: true,
    })
  }

  async calibrationOverview(): Promise<CalibrationSnapshotResponse> {
    assertQueryActive('CalibrationOverview')
    return await this.http.request('/api/v1/calibration', CalibrationSnapshotResponseSchema)
  }

  async subscriptions(
    request: { page?: number; pageSize?: number; keyword?: string; status?: string; deviceId?: string } = {},
  ): Promise<SubscriptionPageResponse> {
    assertQueryActive('DeviceLedgerList')
    const params = new URLSearchParams()
    if (request.page) params.set('page', String(request.page))
    if (request.pageSize) params.set('pageSize', String(request.pageSize))
    if (request.keyword?.trim()) params.set('keyword', request.keyword.trim())
    if (request.status?.trim()) params.set('status', request.status.trim())
    if (request.deviceId?.trim()) params.set('deviceId', request.deviceId.trim())
    return await this.http.request(
      `/api/v1/subscriptions?${params.toString()}`,
      SubscriptionPageResponseSchema,
    )
  }

  async subscriptionDetail(subscriptionId: string): Promise<SubscriptionDetailResponse> {
    assertQueryActive('DeviceLedgerList')
    return await this.http.request(
      `/api/v1/subscriptions/${encodeURIComponent(subscriptionId)}`,
      SubscriptionDetailResponseSchema,
    )
  }

  async subscriptionPoints(
    subscriptionId: string,
    request: {
      page?: number
      pageSize?: number
      keyword?: string
      quality?: string
      abnormalOnly?: boolean
      deviceId?: string
    } = {},
  ): Promise<SubscriptionPointsPageResponse> {
    assertQueryActive('DeviceLedgerList')
    const params = new URLSearchParams()
    if (request.page) params.set('page', String(request.page))
    if (request.pageSize) params.set('pageSize', String(request.pageSize))
    if (request.keyword?.trim()) params.set('keyword', request.keyword.trim())
    if (request.quality?.trim()) params.set('quality', request.quality.trim())
    if (request.abnormalOnly !== undefined) params.set('abnormalOnly', String(request.abnormalOnly))
    if (request.deviceId?.trim()) params.set('deviceId', request.deviceId.trim())
    return await this.http.request(
      `/api/v1/subscriptions/${encodeURIComponent(subscriptionId)}/points?${params.toString()}`,
      SubscriptionPointsPageResponseSchema,
    )
  }

  async subscriptionParameters(subscriptionId: string): Promise<SubscriptionParametersResponse> {
    assertQueryActive('DeviceLedgerList')
    return await this.http.request(
      `/api/v1/subscriptions/${encodeURIComponent(subscriptionId)}/parameters`,
      SubscriptionParametersResponseSchema,
    )
  }

  async subscriptionAudits(
    subscriptionId: string,
    page = 1,
    pageSize = 50,
  ): Promise<SubscriptionAuditsPageResponse> {
    assertQueryActive('DeviceLedgerList')
    const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) })
    return await this.http.request(
      `/api/v1/subscriptions/${encodeURIComponent(subscriptionId)}/audits?${params.toString()}`,
      SubscriptionAuditsPageResponseSchema,
    )
  }

  async exportSubscriptionDiagnostics(
    subscriptionId: string,
    abnormalOnly = false,
  ): Promise<SubscriptionDiagnosticsExportResponse> {
    assertQueryActive('DeviceLedgerList')
    const params = new URLSearchParams({ abnormalOnly: String(abnormalOnly) })
    return await this.http.request(
      `/api/v1/subscriptions/${encodeURIComponent(subscriptionId)}/diagnostics/export?${params.toString()}`,
      SubscriptionDiagnosticsExportResponseSchema,
    )
  }

  async deviceLogs(request?: {
    deviceId?: string | undefined
    stationId?: string | undefined
    correlationId?: string | undefined
    barcode?: string | undefined
    status?: string | undefined
    fromUtc?: string | undefined
    toUtc?: string | undefined
    page?: number | undefined
    pageSize?: number | undefined
  }): Promise<DeviceLogPageResponse> {
    assertQueryActive('DeviceDiagnostics')
    const params = new URLSearchParams()
    if (request?.deviceId) params.set('deviceId', request.deviceId)
    if (request?.stationId) params.set('stationId', request.stationId)
    if (request?.correlationId) params.set('correlationId', request.correlationId)
    if (request?.barcode) params.set('barcode', request.barcode)
    if (request?.status) params.set('status', request.status)
    if (request?.fromUtc) params.set('fromUtc', request.fromUtc)
    if (request?.toUtc) params.set('toUtc', request.toUtc)
    if (request?.page !== undefined) params.set('page', String(request.page))
    if (request?.pageSize !== undefined) params.set('pageSize', String(request.pageSize))
    const query = params.toString() ? `?${params.toString()}` : ''
    return await this.http.request(`/api/v1/devices/logs${query}`, DeviceLogPageResponseSchema)
  }

  async deviceLogStatistics(): Promise<DeviceLogStatisticsResponse> {
    assertQueryActive('DeviceDiagnostics')
    return await this.http.request('/api/v1/devices/logs/statistics', DeviceLogStatisticsResponseSchema)
  }

  async deviceLogFlow(correlationId: string): Promise<DeviceLogItem[]> {
    assertQueryActive('DeviceDiagnostics')
    return await this.http.request(
      `/api/v1/devices/logs/flow/${encodeURIComponent(correlationId)}`,
      DeviceLogItemListSchema,
    )
  }

  async deviceLogsRecent(count: number = 50): Promise<DeviceLogItem[]> {
    assertQueryActive('DeviceDiagnostics')
    return await this.http.request(
      `/api/v1/devices/logs/recent?count=${String(count)}`,
      DeviceLogItemListSchema,
    )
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
