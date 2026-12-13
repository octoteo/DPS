import type { Permission } from './permissions'
import { PERMISSIONS } from './permissions'

export type QueryImplementation = 'Active' | 'PlannedDisabled'

export interface QueryAccessPolicy {
  queryType: string
  method: 'GET'
  path: `/${string}`
  permission: Permission | null
  implementation: QueryImplementation
  allowsOperationalNotReady: boolean
  pagination: 'None' | 'Server'
}

export const QUERY_POLICIES = {
  Bootstrap: query('/api/v1/bootstrap', null, 'Active', true, 'None'),
  RuntimeSnapshot: query('/api/v1/runtime/snapshot', PERMISSIONS.productionRead, 'Active', true, 'None'),
  CommandStatus: query('/api/v1/commands/{commandId}', null, 'Active', true, 'None'),
  CommandAuditHistory: query('/api/v1/audit/commands', PERMISSIONS.auditRead, 'Active', true, 'Server'),
  AlarmHistory: query('/api/v1/alarms/history', PERMISSIONS.productionRead, 'Active', true, 'Server'),
  RuntimeObservability: query(
    '/api/v1/observability/runtime',
    PERMISSIONS.deviceRead,
    'Active',
    true,
    'None',
  ),
  MaterialList: query('/api/v1/materials', PERMISSIONS.materialRead, 'Active', true, 'Server'),
  MaterialDetail: query('/api/v1/materials/{id}', PERMISSIONS.materialRead, 'Active', true, 'None'),
  MaterialRecipeUsages: query(
    '/api/v1/materials/{id}/recipe-usages',
    PERMISSIONS.materialRead,
    'Active',
    true,
    'Server',
  ),
  BomList: query('/api/v1/boms', PERMISSIONS.bomRead, 'Active', true, 'Server'),
  BomUnboundFinishedMaterials: query(
    '/api/v1/boms/unbound-finished-materials',
    PERMISSIONS.bomRead,
    'Active',
    true,
    'Server',
  ),
  BomDetail: query('/api/v1/boms/{bomId}', PERMISSIONS.bomRead, 'Active', true, 'None'),
  BomResolve: query(
    '/api/v1/boms/resolve/{finishedMaterialCode}',
    PERMISSIONS.inspectionRead,
    'Active',
    true,
    'None',
  ),
  PalletList: query('/api/v1/pallets', PERMISSIONS.palletRead, 'Active', true, 'Server'),
  PalletDetail: query('/api/v1/pallets/{id}', PERMISSIONS.palletRead, 'Active', true, 'None'),
  CapabilityOverview: query('/api/v1/system/capabilities', PERMISSIONS.systemRead, 'Active', true, 'None'),
  DeviceLedgerList: query('/api/v1/devices', PERMISSIONS.deviceRead, 'Active', true, 'Server'),
  RecipeList: query('/api/v1/recipes', PERMISSIONS.recipeRead, 'Active', true, 'Server'),
  RecipeDetail: query('/api/v1/recipes/{recipeVersionId}', PERMISSIONS.recipeRead, 'Active', true, 'None'),
  RecipeLayoutCandidates: query(
    '/api/v1/recipes/layout-candidates',
    PERMISSIONS.recipeEdit,
    'Active',
    true,
    'None',
  ),
  CompletedPalletCycleList: query(
    '/api/v1/pallet-cycles/completed',
    PERMISSIONS.reportRead,
    'Active',
    true,
    'Server',
  ),
  ProductionOrderList: query(
    '/api/v1/production-orders',
    PERMISSIONS.productionRead,
    'Active',
    true,
    'Server',
  ),
  ProductionOrderDetail: query(
    '/api/v1/production-orders/{palletCycleId}',
    PERMISSIONS.productionRead,
    'Active',
    true,
    'None',
  ),
  PalletStationList: query('/api/v1/pallet-stations', PERMISSIONS.productionRead, 'Active', true, 'None'),
  OrderableFinishedMaterialList: query(
    '/api/v1/production-orders/orderable-materials',
    PERMISSIONS.productionRead,
    'Active',
    true,
    'None',
  ),
  LabelList: query('/api/v1/labels', PERMISSIONS.inspectionRead, 'Active', true, 'Server'),
  RecoveryCaseList: query('/api/v1/recovery-cases', PERMISSIONS.recoveryResolve, 'Active', true, 'Server'),
  LabelDetail: query('/api/v1/labels/{barcode}', PERMISSIONS.inspectionRead, 'Active', true, 'None'),
  LabelMesPreview: query('/api/v1/labels/mes-preview', PERMISSIONS.inspectionRead, 'Active', true, 'None'),
  PalletStationDetail: query(
    '/api/v1/pallet-stations/{palletStationId}',
    PERMISSIONS.productionRead,
    'Active',
    true,
    'None',
  ),
  ControlLeaseState: query('/api/v1/control-lease', PERMISSIONS.productionControl, 'Active', true, 'None'),
  TraceDetail: query('/api/v1/trace/{barcode}', PERMISSIONS.traceRead, 'Active', true, 'None'),
  SystemRoles: query('/api/v1/system/roles', PERMISSIONS.roleManage, 'Active', true, 'None'),
  SystemUsers: query('/api/v1/system/users', PERMISSIONS.userManage, 'Active', true, 'None'),
  SystemConfigs: query('/api/v1/system/configs', PERMISSIONS.systemRead, 'Active', true, 'Server'),
  DictTypes: query('/api/v1/system/dict-types', PERMISSIONS.systemRead, 'Active', true, 'Server'),
  DictSnapshot: query(
    '/api/v1/system/dicts/{typeCode}/snapshot',
    PERMISSIONS.systemRead,
    'Active',
    true,
    'None',
  ),
  DeploymentSettings: query(
    '/api/v1/system/deployment-settings',
    PERMISSIONS.systemRead,
    'Active',
    true,
    'None',
  ),
  DeviceProfileCatalog: query('/api/v1/devices/profiles', PERMISSIONS.deviceRead, 'Active', true, 'None'),
  DeviceDiagnostics: query(
    '/api/v1/devices/{deviceId}/diagnostics',
    PERMISSIONS.deviceDebug,
    'Active',
    true,
    'None',
  ),
  CalibrationOverview: query('/api/v1/calibration', PERMISSIONS.calibrationRead, 'Active', true, 'None'),
  DeviceTelemetry: query(
    '/api/v1/devices/{deviceId}/telemetry',
    PERMISSIONS.deviceRead,
    'Active',
    true,
    'None',
  ),
} as const satisfies Record<string, Omit<QueryAccessPolicy, 'queryType'>>

export type QueryType = keyof typeof QUERY_POLICIES

export class QueryContractUnavailableError extends Error {
  readonly code = 'QueryContractNotImplemented'
  readonly queryType: QueryType
  readonly disabledReason: string

  constructor(queryType: QueryType) {
    const policy = QUERY_POLICIES[queryType]
    const disabledReason = `${queryType} (${policy.method} ${policy.path}) 尚未由当前 Server Contract 实现。`
    super(disabledReason)
    this.name = 'QueryContractUnavailableError'
    this.queryType = queryType
    this.disabledReason = disabledReason
  }
}

export function assertQueryActive(queryType: QueryType): void {
  if (QUERY_POLICIES[queryType].implementation !== 'Active') {
    throw new QueryContractUnavailableError(queryType)
  }
}

function query(
  path: `/${string}`,
  permission: Permission | null,
  implementation: QueryImplementation,
  allowsOperationalNotReady: boolean,
  pagination: QueryAccessPolicy['pagination'],
): Omit<QueryAccessPolicy, 'queryType'> {
  return {
    method: 'GET',
    path,
    permission,
    implementation,
    allowsOperationalNotReady,
    pagination,
  }
}
