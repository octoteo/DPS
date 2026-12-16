import { ROBOT_POINTS_CATALOG } from '@/modules/manual/robot-points-catalog'
import type { AuthPort } from '@/api/auth-client'
import type { CommandPort } from '@/api/command-client'
import type { QueryPort, DeviceLedgerPageRequest, PageRequest } from '@/api/query-client'
import type { AppServices } from '@/app/services'
import { RECIPE_TEMPLATES } from '@/modules/recipes/recipe-templates'
import {
  optimizeLabelsOutward,
  calculateBoxFootprint,
  getExposedPerimeterDirections,
  getBoxLabelWorldDirection,
} from '@/modules/recipes/geometry-rules'
import { calculateInterlockingRatio } from '@/modules/recipes/layout-analysis'
import type { RecipeLayoutCandidatesRequest } from '@/api/query-client'
import type {
  AntiforgeryTokenResponse,
  ChangePasswordRequest,
  LoginRequest,
  LoginResponse,
  ReauthenticateRequest,
  ReauthenticateResponse,
  UnlockWorkstationRequest,
} from '@/contracts/auth'
import type { CommandReceipt, CommandRequest, CommandStatus } from '@/contracts/commands'
import type { CommandAuditItem } from '@/contracts/audit'
import type { PagedResult } from '@/contracts/common'
import type {
  BomDetailResponse,
  BomHeaderPageResponse,
  OrderableFinishedMaterialPageResponse,
  OrderableFinishedMaterialResponse,
  ResolvedMaterialBomResponse,
  UnboundFinishedMaterialPageResponse,
} from '@/contracts/bom'
import type { RuntimeObservability } from '@/contracts/observability'
import type {
  CapabilityActivatePayload,
  CapabilityOverview,
  CapabilityProfile,
  CapabilitySaveDraftPayload,
  AutoLayoutResponse,
  BoxPlacement,
  Material,
  MaterialDetail,
  MaterialDeletePayload,
  MaterialRecipeUsagePage,
  MaterialSavePayload,
  Pallet,
  PalletDeletePayload,
  PalletSavePayload,
  PalletStatus,
  RecipeSummary,
  RecipeVersion,
} from '@/contracts/domain'
import type {
  BootstrapResponse,
  CommandProjection,
  RuntimeSnapshot,
  AlarmProjection,
  AlarmHistoryRequest,
} from '@/contracts/runtime'
import type {
  BarcodeLabel,
  BarcodeLabelPage,
  ControlLeaseState,
  PalletStation,
  PalletBindingSnapshot,
  StationConfigPayload,
  PalletCycle,
  PalletStartCyclePayload,
  PalletConfirmClearedPayload,
  CompletedMaterialTotal,
  RecoveryCasePage,
  DeploymentSettings,
  DictSnapshotResponse,
  DictTypesResponse,
  DeviceLedgerItem,
  DeviceLedgerPageResponse,
  DeviceProfilesResponse,
  DeviceDiagnosticsResponse,
  PeripheralLiveResponse,
  PeripheralHistoryResponse,
  PeripheralRecordItem,
  PeripheralTriggerResponse,
  DeviceLogItem,
  DeviceLogPageResponse,
  DeviceLogStatisticsResponse,
  SystemConfigs,
  SystemRoles,
  SystemUsers,
  TraceDetail,
} from '@/contracts/production'
import type {
  DeviceTelemetryResponse,
  DeviceConnectionProbeRequest,
  DeviceConnectionProbeResponse,
  DevicePointsResponse,
  DeviceJogRenewLeaseResponse,
  DeviceReconnectResponse,
} from '@/contracts/devices'
import type {
  CalibrationSnapshotResponse,
  CalibrationSavePayload,
  PalletStationCalibrationResponse,
  PickPointCalibrationResponse,
} from '@/contracts/calibration'
import type {
  SubscriptionPageResponse,
  SubscriptionDetailResponse,
  SubscriptionPointsPageResponse,
  SubscriptionParametersResponse,
  SubscriptionAuditsPageResponse,
  SubscriptionDiagnosticsExportResponse,
} from '@/contracts/subscriptions'
import { setDictQueryPort } from '@/stores/dict.store'
import { setDeviceHealthQueryPort } from '@/stores/device-health.store'
import { setSubscriptionQueryClient } from '@/stores/subscription.store'
import { RealtimeEnvelopeSchema, RuntimeSnapshotSchema } from '@/contracts/schemas'
import type { CommandType } from '@/security/command-gates'
import { PERMISSIONS } from '@/security/permissions'
import { RealtimeCoordinator } from '@/realtime/realtime-coordinator'
import type { RealtimeHandlers, RealtimePort } from '@/realtime/realtime-port'

/**
 * 业务日期必须与后端 `now.ToLocalTime()` 同语义，使用现场本地日期。
 * 若改用 UTC 日期，凌晨时段生成的新单据会与页面默认的本地日期筛选不一致而查不到。
 */
function formatLocalBusinessDate(date: Date): string {
  const month = String(date.getMonth() + 1).padStart(2, '0')
  const day = String(date.getDate()).padStart(2, '0')
  return `${String(date.getFullYear())}-${month}-${day}`
}

const epoch = 'SIM-EPOCH-0001'
const timestamp = '2026-01-01T00:00:00.000Z'
const permissions = [
  PERMISSIONS.productionRead,
  PERMISSIONS.materialRead,
  PERMISSIONS.materialEdit,
  PERMISSIONS.bomRead,
  PERMISSIONS.bomEdit,
  PERMISSIONS.recipeRead,
  PERMISSIONS.recipeEdit,
  PERMISSIONS.recipePublish,
  PERMISSIONS.palletRead,
  PERMISSIONS.palletChange,
  PERMISSIONS.labelEdit,
  PERMISSIONS.inspectionRead,
  PERMISSIONS.deviceRead,
  PERMISSIONS.deviceDebug,
  PERMISSIONS.deviceControl,
  PERMISSIONS.calibrationRead,
  PERMISSIONS.calibrationEdit,
  PERMISSIONS.alarmRead,
  PERMISSIONS.traceRead,
  PERMISSIONS.reportRead,
  PERMISSIONS.auditRead,
  PERMISSIONS.systemRead,
  PERMISSIONS.systemConfigure,
  PERMISSIONS.capabilityActivate,
]

const simulatedStations: PalletStationCalibrationResponse[] = Array.from({ length: 20 }, (_, index) => {
  const isAreaA = index < 10
  const area = isAreaA ? 'A' : 'B'
  const num = (index % 10) + 1
  const stationId = `${area}1${String(num).padStart(2, '0')}`
  const x = isAreaA ? 1000 + num * 150 : 2500 + num * 150
  const y = isAreaA ? 800 : -800
  return {
    stationId,
    area,
    stationIndex: 100 + num,
    originX: x,
    originY: y,
    originZ: 0,
    originR: 0,
    version: 1,
    updatedAt: timestamp,
    updatedBy: '系统初始化',
    notes: `${area}区${stationId}工位标定基准`,
  }
})

const simulatedPickPoints: PickPointCalibrationResponse[] = [
  {
    area: 'A',
    pickX: 500,
    pickY: 1200,
    pickZ: 300,
    pickR: 0,
    version: 1,
    updatedAt: timestamp,
    updatedBy: '系统初始化',
    notes: 'A区进料输送线抓取点基准',
  },
  {
    area: 'B',
    pickX: 500,
    pickY: -1200,
    pickZ: 300,
    pickR: 0,
    version: 1,
    updatedAt: timestamp,
    updatedBy: '系统初始化',
    notes: 'B区进料输送线抓取点基准',
  },
]

const pallets: Pallet[] = Array.from({ length: 20 }, (_, index) => {
  const isAreaA = index < 10
  const area = isAreaA ? 'A' : 'B'
  const seq = String((index % 10) + 1).padStart(2, '0')
  const code = `${area}${seq}`
  return {
    id: `00000000-0000-0000-0000-0000000002${String(index + 1).padStart(2, '0')}`,
    version: 1,
    code,
    name: `${area}区${seq}号托盘`,
    area,
    status: 'Inactive',
    dimensionsMm: null,
    lengthMm: null,
    widthMm: null,
    heightMm: null,
    maxStackHeightMm: null,
    maxLoadKg: null,
    notes: null,
    createdAt: timestamp,
    updatedAt: timestamp,
  }
})
pallets.push({
  id: '00000000-0000-0000-0000-000000000299',
  version: 1,
  code: 'PLT-1412',
  name: '1400×1200 标准托盘',
  area: 'A',
  status: 'Active',
  dimensionsMm: { length: 1400, width: 1200, height: 150 },
  lengthMm: 1400,
  widthMm: 1200,
  heightMm: 150,
  maxStackHeightMm: 2125,
  maxLoadKg: 3000,
  notes: '生产默认启用托盘',
  createdAt: timestamp,
  updatedAt: timestamp,
})

const materials: Material[] = [
  {
    id: 'SIM-MAT-FG-001',
    version: 1,
    code: 'SIM-FG-001',
    name: '模拟成品',
    spec: '500ml*24',
    kind: 'FinishedGoods',
    status: 'Active',
    dimensionsMm: null,
    lengthMm: null,
    widthMm: null,
    heightMm: null,
    unitOfMeasure: 'piece',
    barcode: null,
    gtin: null,
    tareWeightKg: null,
    enabledForPalletizing: false,
    palletizingEligibility: ineligible('MaterialPalletizingNotEnabled'),
    labelFace: null,
    notes: null,
    createdAt: timestamp,
    updatedAt: timestamp,
  },
  {
    id: 'SIM-MAT-PKG-001',
    version: 1,
    code: 'SIM-PKG-001',
    name: '693×455 大尺寸瓦楞纸箱',
    spec: '693*455*260mm',
    kind: 'Packaging',
    status: 'Active',
    dimensionsMm: { length: 693, width: 455, height: 260 },
    lengthMm: 693,
    widthMm: 455,
    heightMm: 260,
    unitOfMeasure: 'box',
    barcode: 'SIM-BARCODE-001',
    gtin: null,
    tareWeightKg: 0.8,
    labelFace: 'Right',
    enabledForPalletizing: true,
    palletizingEligibility: {
      eligible: true,
      code: null,
      disabledReason: null,
      capabilityProfileId: 'SIM-CAP-001',
      capabilityRevision: 1,
      capabilityVersion: 1,
    },
    notes: '标准瓦楞纸箱包装',
    createdAt: timestamp,
    updatedAt: timestamp,
  },
]

const recipes: RecipeSummary[] = [
  {
    id: 'SIM-RCP-001-V1',
    recipeId: 'SIM-RCP-001',
    revision: 1,
    version: 1,
    code: 'SIM-RCP-001',
    name: '模拟配方',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'SIM-PKG-001',
    layerCount: 1,
    boxesPerLayer: 1,
    totalBoxes: 1,
    nominalPackedUnitWeightKg: 1,
    productionEligibility: { status: 'NotEvaluated', reasonCodes: ['SITE-008', 'SITE-009'] },
    contentHash: 'simulated-recipe-content-hash',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-A-V1',
    recipeId: 'SIM-RCP-BASE-A',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-A',
    name: '大件风车互锁-550×410（30箱/5层）',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'XMSU7BZ',
    layerCount: 5,
    boxesPerLayer: 6,
    totalBoxes: 30,
    nominalPackedUnitWeightKg: 21.39,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-base-a',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-B-V1',
    recipeId: 'SIM-RCP-BASE-B',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-B',
    name: '标准九箱正交-420×285（54箱/6层）',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'XMSU8BZ',
    layerCount: 6,
    boxesPerLayer: 9,
    totalBoxes: 54,
    nominalPackedUnitWeightKg: 17.5,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-base-b',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-C-V1',
    recipeId: 'SIM-RCP-BASE-C',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-C',
    name: '双列风车互锁-523×275（60箱/6层）',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'XMSU9BZ',
    layerCount: 6,
    boxesPerLayer: 10,
    totalBoxes: 60,
    nominalPackedUnitWeightKg: 29,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-base-c',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-D-V1',
    recipeId: 'SIM-RCP-BASE-D',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-D',
    name: '七箱正交错缝-540×360（28箱/4层）',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'PACK-D',
    layerCount: 4,
    boxesPerLayer: 7,
    totalBoxes: 28,
    nominalPackedUnitWeightKg: 19.825,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-base-d',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-E-V1',
    recipeId: 'SIM-RCP-BASE-E',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-E',
    name: '高密七箱互锁-540×360（35箱/5层）',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'PACK-E',
    layerCount: 5,
    boxesPerLayer: 7,
    totalBoxes: 35,
    nominalPackedUnitWeightKg: 21.96,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-base-e',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-F-V1',
    recipeId: 'SIM-RCP-BASE-F',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-F',
    name: '超大五箱风车-693×455（20箱/4层）',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'PACK-F',
    layerCount: 4,
    boxesPerLayer: 5,
    totalBoxes: 20,
    nominalPackedUnitWeightKg: 26.57,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-base-f',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-G-V1',
    recipeId: 'SIM-RCP-BASE-G',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-G',
    name: '中载五箱风车-693×455（25箱/5层）',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'PACK-G',
    layerCount: 5,
    boxesPerLayer: 5,
    totalBoxes: 25,
    nominalPackedUnitWeightKg: 13.375,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-base-g',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-H-V1',
    recipeId: 'SIM-RCP-BASE-H',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-H',
    name: '长箱正交混排-500×240（120箱/10层）',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'PACK-H',
    layerCount: 10,
    boxesPerLayer: 12,
    totalBoxes: 120,
    nominalPackedUnitWeightKg: 23,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-base-h',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-I-V1',
    recipeId: 'SIM-RCP-BASE-I',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-I',
    name: '双列六箱错位-615×375（24箱/4层）',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'PACK-I',
    layerCount: 4,
    boxesPerLayer: 6,
    totalBoxes: 24,
    nominalPackedUnitWeightKg: 15.175,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-base-i',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-J-V1',
    recipeId: 'SIM-RCP-BASE-J',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-J',
    name: '九箱矩阵咬合-450×370（36箱/4层）',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'PACK-J',
    layerCount: 4,
    boxesPerLayer: 9,
    totalBoxes: 36,
    nominalPackedUnitWeightKg: 12.11,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-base-j',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-K-V1',
    recipeId: 'SIM-RCP-BASE-K',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-K',
    name: '重型五箱风车-693×455（20箱/4层）',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'PACK-K',
    layerCount: 4,
    boxesPerLayer: 5,
    totalBoxes: 20,
    nominalPackedUnitWeightKg: 19.27,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-base-k',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-L-V1',
    recipeId: 'SIM-RCP-BASE-L',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-L',
    name: '高容五箱风车-693×455（20箱/4层）',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'PACK-L',
    layerCount: 4,
    boxesPerLayer: 5,
    totalBoxes: 20,
    nominalPackedUnitWeightKg: 18.334,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-base-l',
    updatedAt: timestamp,
  },
]

const recipeVersions: RecipeVersion[] = [
  {
    id: 'SIM-RCP-001-V1',
    recipeId: 'SIM-RCP-001',
    revision: 1,
    version: 1,
    code: 'SIM-RCP-001',
    name: '模拟配方',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 1,
    patterns: [
      {
        key: 'GRID-0',
        placements: [
          {
            placementId: 'SIM-PLC-001',
            sequence: 1,
            xMm: 0,
            yMm: 0,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'GRID-0',
      alternatePatternKey: null,
      layerCount: 1,
    },
    publication: null,
    currentEvaluation: null,
    createdBy: 'simulator',
    publishedBy: 'simulator',
    publishReason: 'Simulator fixture',
    createdAt: timestamp,
    updatedAt: timestamp,
    publishedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-A-V1',
    recipeId: 'SIM-RCP-BASE-A',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-A',
    name: '基线A-550×410×380 (30箱/5层)',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 21.39,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-BASE-A-1',
            sequence: 1,
            xMm: 290,
            yMm: 325,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-A-2',
            sequence: 2,
            xMm: 700,
            yMm: 325,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-A-3',
            sequence: 3,
            xMm: 1110,
            yMm: 325,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-A-4',
            sequence: 4,
            xMm: 290,
            yMm: 875,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-A-5',
            sequence: 5,
            xMm: 700,
            yMm: 875,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-A-6',
            sequence: 6,
            xMm: 1110,
            yMm: 875,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 5,
    },
    publication: null,
    currentEvaluation: null,
    createdBy: 'simulator',
    publishedBy: 'simulator',
    publishReason: 'Simulator fixture',
    createdAt: timestamp,
    updatedAt: timestamp,
    publishedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-B-V1',
    recipeId: 'SIM-RCP-BASE-B',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-B',
    name: '基线B-420×285×330 (54箱/6层)',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 17.5,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-BASE-B-1',
            sequence: 1,
            xMm: 280,
            yMm: 315,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-B-2',
            sequence: 2,
            xMm: 700,
            yMm: 315,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-B-3',
            sequence: 3,
            xMm: 1120,
            yMm: 315,
            rotation: 'Deg0',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-B-4',
            sequence: 4,
            xMm: 280,
            yMm: 600,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-B-5',
            sequence: 5,
            xMm: 700,
            yMm: 600,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-B-6',
            sequence: 6,
            xMm: 1120,
            yMm: 600,
            rotation: 'Deg0',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-B-7',
            sequence: 7,
            xMm: 280,
            yMm: 885,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-B-8',
            sequence: 8,
            xMm: 700,
            yMm: 885,
            rotation: 'Deg0',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-BASE-B-9',
            sequence: 9,
            xMm: 1120,
            yMm: 885,
            rotation: 'Deg0',
            labelFace: 'Right',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 6,
    },
    publication: null,
    currentEvaluation: null,
    createdBy: 'simulator',
    publishedBy: 'simulator',
    publishReason: 'Simulator fixture',
    createdAt: timestamp,
    updatedAt: timestamp,
    publishedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-C-V1',
    recipeId: 'SIM-RCP-BASE-C',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-C',
    name: '基线C-523×275×315 (60箱/6层)',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 29,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-BASE-C-1',
            sequence: 1,
            xMm: 150,
            yMm: 338.5,
            rotation: 'Deg90',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-C-2',
            sequence: 2,
            xMm: 425,
            yMm: 338.5,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-C-3',
            sequence: 3,
            xMm: 700,
            yMm: 338.5,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-C-4',
            sequence: 4,
            xMm: 975,
            yMm: 338.5,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-C-5',
            sequence: 5,
            xMm: 1250,
            yMm: 338.5,
            rotation: 'Deg90',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-BASE-C-6',
            sequence: 6,
            xMm: 150,
            yMm: 861.5,
            rotation: 'Deg90',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-C-7',
            sequence: 7,
            xMm: 425,
            yMm: 861.5,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-C-8',
            sequence: 8,
            xMm: 700,
            yMm: 861.5,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-C-9',
            sequence: 9,
            xMm: 975,
            yMm: 861.5,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-C-10',
            sequence: 10,
            xMm: 1250,
            yMm: 861.5,
            rotation: 'Deg90',
            labelFace: 'Back',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 6,
    },
    publication: null,
    currentEvaluation: null,
    createdBy: 'simulator',
    publishedBy: 'simulator',
    publishReason: 'Simulator fixture',
    createdAt: timestamp,
    updatedAt: timestamp,
    publishedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-D-V1',
    recipeId: 'SIM-RCP-BASE-D',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-D',
    name: '基线D-540×360×465 (28箱/4层)',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 19.825,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-BASE-D-1',
            sequence: 1,
            xMm: 340,
            yMm: 240,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-D-2',
            sequence: 2,
            xMm: 340,
            yMm: 600,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-D-3',
            sequence: 3,
            xMm: 340,
            yMm: 960,
            rotation: 'Deg0',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-BASE-D-4',
            sequence: 4,
            xMm: 790,
            yMm: 330,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-D-5',
            sequence: 5,
            xMm: 1150,
            yMm: 330,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-D-6',
            sequence: 6,
            xMm: 790,
            yMm: 870,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-D-7',
            sequence: 7,
            xMm: 1150,
            yMm: 870,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 4,
    },
    publication: null,
    currentEvaluation: null,
    createdBy: 'simulator',
    publishedBy: 'simulator',
    publishReason: 'Simulator fixture',
    createdAt: timestamp,
    updatedAt: timestamp,
    publishedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-E-V1',
    recipeId: 'SIM-RCP-BASE-E',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-E',
    name: '基线E-540×360×425 (35箱/5层)',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 21.96,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-BASE-E-1',
            sequence: 1,
            xMm: 340,
            yMm: 240,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-E-2',
            sequence: 2,
            xMm: 340,
            yMm: 600,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-E-3',
            sequence: 3,
            xMm: 340,
            yMm: 960,
            rotation: 'Deg0',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-BASE-E-4',
            sequence: 4,
            xMm: 790,
            yMm: 330,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-E-5',
            sequence: 5,
            xMm: 1150,
            yMm: 330,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-E-6',
            sequence: 6,
            xMm: 790,
            yMm: 870,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-E-7',
            sequence: 7,
            xMm: 1150,
            yMm: 870,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 5,
    },
    publication: null,
    currentEvaluation: null,
    createdBy: 'simulator',
    publishedBy: 'simulator',
    publishReason: 'Simulator fixture',
    createdAt: timestamp,
    updatedAt: timestamp,
    publishedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-F-V1',
    recipeId: 'SIM-RCP-BASE-F',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-F',
    name: '基线F-693×455×525 (20箱/4层)',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 26.57,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-BASE-F-1',
            sequence: 1,
            xMm: 353.5,
            yMm: 253.5,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-F-2',
            sequence: 2,
            xMm: 1046.5,
            yMm: 253.5,
            rotation: 'Deg0',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-F-3',
            sequence: 3,
            xMm: 234.5,
            yMm: 827.5,
            rotation: 'Deg90',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-F-4',
            sequence: 4,
            xMm: 689.5,
            yMm: 827.5,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-F-5',
            sequence: 5,
            xMm: 1144.5,
            yMm: 827.5,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 4,
    },
    publication: null,
    currentEvaluation: null,
    createdBy: 'simulator',
    publishedBy: 'simulator',
    publishReason: 'Simulator fixture',
    createdAt: timestamp,
    updatedAt: timestamp,
    publishedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-G-V1',
    recipeId: 'SIM-RCP-BASE-G',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-G',
    name: '基线G-693×455×425 (25箱/5层)',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 13.375,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-BASE-G-1',
            sequence: 1,
            xMm: 353.5,
            yMm: 253.5,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-G-2',
            sequence: 2,
            xMm: 1046.5,
            yMm: 253.5,
            rotation: 'Deg0',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-G-3',
            sequence: 3,
            xMm: 234.5,
            yMm: 827.5,
            rotation: 'Deg90',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-G-4',
            sequence: 4,
            xMm: 689.5,
            yMm: 827.5,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-G-5',
            sequence: 5,
            xMm: 1144.5,
            yMm: 827.5,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 5,
    },
    publication: null,
    currentEvaluation: null,
    createdBy: 'simulator',
    publishedBy: 'simulator',
    publishReason: 'Simulator fixture',
    createdAt: timestamp,
    updatedAt: timestamp,
    publishedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-H-V1',
    recipeId: 'SIM-RCP-BASE-H',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-H',
    name: '基线H-500×240×210 (120箱/10层)',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 23,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-BASE-H-1',
            sequence: 1,
            xMm: 330,
            yMm: 120,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-H-2',
            sequence: 2,
            xMm: 830,
            yMm: 120,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-H-3',
            sequence: 3,
            xMm: 330,
            yMm: 360,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-H-4',
            sequence: 4,
            xMm: 830,
            yMm: 360,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-H-5',
            sequence: 5,
            xMm: 330,
            yMm: 600,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-H-6',
            sequence: 6,
            xMm: 830,
            yMm: 600,
            rotation: 'Deg0',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-H-7',
            sequence: 7,
            xMm: 330,
            yMm: 840,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-H-8',
            sequence: 8,
            xMm: 830,
            yMm: 840,
            rotation: 'Deg0',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-BASE-H-9',
            sequence: 9,
            xMm: 330,
            yMm: 1080,
            rotation: 'Deg0',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-BASE-H-10',
            sequence: 10,
            xMm: 830,
            yMm: 1080,
            rotation: 'Deg0',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-BASE-H-11',
            sequence: 11,
            xMm: 1200,
            yMm: 250,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-H-12',
            sequence: 12,
            xMm: 1200,
            yMm: 750,
            rotation: 'Deg90',
            labelFace: 'Back',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 10,
    },
    publication: null,
    currentEvaluation: null,
    createdBy: 'simulator',
    publishedBy: 'simulator',
    publishReason: 'Simulator fixture',
    createdAt: timestamp,
    updatedAt: timestamp,
    publishedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-I-V1',
    recipeId: 'SIM-RCP-BASE-I',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-I',
    name: '基线I-615×375×520 (24箱/4层)',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 15.175,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-BASE-I-1',
            sequence: 1,
            xMm: 392.5,
            yMm: 225,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-I-2',
            sequence: 2,
            xMm: 1007.5,
            yMm: 225,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-I-3',
            sequence: 3,
            xMm: 392.5,
            yMm: 600,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-I-4',
            sequence: 4,
            xMm: 1007.5,
            yMm: 600,
            rotation: 'Deg0',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-I-5',
            sequence: 5,
            xMm: 392.5,
            yMm: 975,
            rotation: 'Deg0',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-BASE-I-6',
            sequence: 6,
            xMm: 1007.5,
            yMm: 975,
            rotation: 'Deg0',
            labelFace: 'Back',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 4,
    },
    publication: null,
    currentEvaluation: null,
    createdBy: 'simulator',
    publishedBy: 'simulator',
    publishReason: 'Simulator fixture',
    createdAt: timestamp,
    updatedAt: timestamp,
    publishedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-J-V1',
    recipeId: 'SIM-RCP-BASE-J',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-J',
    name: '基线J-450×370×455 (36箱/4层)',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 12.11,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-BASE-J-1',
            sequence: 1,
            xMm: 250,
            yMm: 230,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-J-2',
            sequence: 2,
            xMm: 700,
            yMm: 230,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-J-3',
            sequence: 3,
            xMm: 1150,
            yMm: 230,
            rotation: 'Deg0',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-J-4',
            sequence: 4,
            xMm: 250,
            yMm: 600,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-J-5',
            sequence: 5,
            xMm: 700,
            yMm: 600,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-J-6',
            sequence: 6,
            xMm: 1150,
            yMm: 600,
            rotation: 'Deg0',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-J-7',
            sequence: 7,
            xMm: 250,
            yMm: 970,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-J-8',
            sequence: 8,
            xMm: 700,
            yMm: 970,
            rotation: 'Deg0',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-BASE-J-9',
            sequence: 9,
            xMm: 1150,
            yMm: 970,
            rotation: 'Deg0',
            labelFace: 'Right',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 4,
    },
    publication: null,
    currentEvaluation: null,
    createdBy: 'simulator',
    publishedBy: 'simulator',
    publishReason: 'Simulator fixture',
    createdAt: timestamp,
    updatedAt: timestamp,
    publishedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-K-V1',
    recipeId: 'SIM-RCP-BASE-K',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-K',
    name: '基线K-693×455×455 (20箱/4层)',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 19.27,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-BASE-K-1',
            sequence: 1,
            xMm: 353.5,
            yMm: 253.5,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-K-2',
            sequence: 2,
            xMm: 1046.5,
            yMm: 253.5,
            rotation: 'Deg0',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-K-3',
            sequence: 3,
            xMm: 234.5,
            yMm: 827.5,
            rotation: 'Deg90',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-K-4',
            sequence: 4,
            xMm: 689.5,
            yMm: 827.5,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-K-5',
            sequence: 5,
            xMm: 1144.5,
            yMm: 827.5,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 4,
    },
    publication: null,
    currentEvaluation: null,
    createdBy: 'simulator',
    publishedBy: 'simulator',
    publishReason: 'Simulator fixture',
    createdAt: timestamp,
    updatedAt: timestamp,
    publishedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-L-V1',
    recipeId: 'SIM-RCP-BASE-L',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-L',
    name: '基线L-693×455×500 (20箱/4层)',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 18.334,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-BASE-L-1',
            sequence: 1,
            xMm: 353.5,
            yMm: 253.5,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-L-2',
            sequence: 2,
            xMm: 1046.5,
            yMm: 253.5,
            rotation: 'Deg0',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-BASE-L-3',
            sequence: 3,
            xMm: 234.5,
            yMm: 827.5,
            rotation: 'Deg90',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-BASE-L-4',
            sequence: 4,
            xMm: 689.5,
            yMm: 827.5,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-BASE-L-5',
            sequence: 5,
            xMm: 1144.5,
            yMm: 827.5,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'SinglePatternRepeat',
      primaryPatternKey: 'A',
      alternatePatternKey: null,
      layerCount: 4,
    },
    publication: null,
    currentEvaluation: null,
    createdBy: 'simulator',
    publishedBy: 'simulator',
    publishReason: 'Simulator fixture',
    createdAt: timestamp,
    updatedAt: timestamp,
    publishedAt: timestamp,
  },
]

// 开发夹具与默认模板使用同一来源；名义设计不能冒充已发布生产事实。
for (const template of RECIPE_TEMPLATES) {
  const basePackaging = materials.find((material) => material.kind === 'Packaging')
  const baseFinished = materials.find((material) => material.kind === 'FinishedGoods')
  if (!basePackaging || !baseFinished) continue
  let finished = materials.find((material) => material.code === template.finishedMaterialCode)
  if (!finished) {
    finished = {
      ...structuredClone(baseFinished),
      id: `SIM-MAT-${template.finishedMaterialCode}`,
      code: template.finishedMaterialCode,
      name: '模拟基线成品',
    }
    materials.push(finished)
  }
  let packaging = materials.find((material) => material.code === template.packagingMaterialCode)
  if (!packaging) {
    packaging = {
      ...structuredClone(basePackaging),
      id: `SIM-MAT-${template.packagingMaterialCode}`,
      code: template.packagingMaterialCode,
      name: template.cartonSpec,
      dimensionsMm: template.cartonDimensions,
      labelFace: 'Right',
    }
    materials.push(packaging)
  }
  const version = recipeVersions.find((recipe) => recipe.code === template.code)
  const summary = recipes.find((recipe) => recipe.code === template.code)
  if (!version || !summary) continue
  const payload = template.buildPayload([
    { id: finished.id, code: template.finishedMaterialCode },
    { id: packaging.id, code: template.packagingMaterialCode },
  ])
  Object.assign(version, {
    name: template.name,
    lifecycle: 'Draft',
    finishedMaterialId: finished.id,
    packagingMaterialId: packaging.id,
    nominalPackedUnitWeightKg: template.unitWeightKg,
    patterns: payload.patterns,
    layerRule: payload.layerRule,
    publication: null,
    currentEvaluation: null,
    publishedAt: null,
    publishedBy: null,
    publishReason: null,
  })
  Object.assign(summary, {
    name: template.name,
    lifecycle: 'Draft',
    packagingMaterialCode: packaging.code,
    layerCount: template.layerCount,
    boxesPerLayer: payload.patterns[0]?.placements.length ?? 0,
    totalBoxes: template.totalBoxes,
    totalHeightMm: template.layerCount * template.cartonDimensions.height,
    productionEligibility: { status: 'NotEvaluated', reasonCodes: ['SIMULATOR_NOT_PRODUCTION', 'SITE-022'] },
  })
}

const capabilityProfiles: CapabilityProfile[] = []

function initialSnapshot(): RuntimeSnapshot {
  return RuntimeSnapshotSchema.parse({
    serverEpoch: epoch,
    snapshotVersion: 1,
    lastStreamSeq: 0,
    generatedAt: timestamp,
    operatingMode: 'Automatic',
    runtimeState: 'Maintenance',
    serviceReady: true,
    operationalReady: false,
    operationalDisabledReasons: ['SIMULATOR_NOT_PRODUCTION'],
    devices: [
      {
        deviceId: 'SIM-DEVICE-001',
        runtimeState: 'Simulated',
        quality: 'Good',
        freshness: 'Fresh',
        sourceTimestamp: timestamp,
        receivedAt: timestamp,
        connectionEpoch: 1,
        version: 1,
        disabledReason: null,
      },
    ],
    activeCommandCount: 0,
    activeCommandsTruncated: false,
    activeCommands: [],
    activeAlarms: [],
  })
}

// 模拟器工位统一绑定的启用托盘（与上面种子托盘 PLT-1412 保持同一 id）。
// 单独抽常量是为了避免在 20 个工位的初始化里重复字面量而导致后续不一致。
const SIMULATED_STATION_BINDING: PalletBindingSnapshot = {
  palletId: '00000000-0000-0000-0000-000000000299',
  code: 'PLT-1412',
  name: '1400×1200 标准托盘',
  area: 'A',
  lengthMm: 1400,
  widthMm: 1200,
  heightMm: 150,
  maxLoadKg: 3000,
}

class SimulatorState {
  readonly snapshot = initialSnapshot()
  readonly completedCycles: PalletCycle[] = []
  readonly stations: PalletStation[] = Array.from({ length: 20 }, (_, index) => {
    const upper = index < 10
    const stationNumber = (upper ? 'A' : 'B') + String(101 + (index % 10))
    return {
      palletStationId: stationNumber,
      routeDomain: upper ? 'Upper' : 'Lower',
      zoneName: upper ? 'A区' : 'B区',
      displayOrder: index + 1,
      plcIndex: index + 1,
      isEnabled: true,
      isPalletPresent: false,
      observedPalletPresent: index === 0 ? true : index === 1 ? false : null,
      dispatchMode: 'Auto',
      lockedMaterialCode: null,
      state: 'Empty' as const,
      stateVersion: 1,
      currentCycle: null,
      blockedReason: null,
      // 路线 A（工位即托盘）：每个工位必须在登记时绑定一个启用托盘，否则开单会被
      // PalletStationPalletBindingRequired 拒绝，前端也不会把该工位列为可选候选。
      // 模拟器必须与真实后端语义保持一致，否则 E2E 会出现「工位已就绪却选不到」的假故障。
      pallet: SIMULATED_STATION_BINDING,
      createdAt: timestamp,
      updatedAt: timestamp,
    }
  })
  authenticated =
    typeof window !== 'undefined'
      ? !window.location.pathname.startsWith('/login') &&
        !window.location.search.includes('unauthenticated=1')
      : true
  locked = false
  recentReauthenticationUntil: string | null = null
  handlers: RealtimeHandlers | null = null

  emitStation(station: PalletStation): void {
    this.snapshot.lastStreamSeq += 1
    this.snapshot.snapshotVersion += 1
    this.handlers?.onEnvelope(
      RealtimeEnvelopeSchema.parse({
        serverEpoch: epoch,
        snapshotVersion: this.snapshot.snapshotVersion,
        streamSeq: this.snapshot.lastStreamSeq,
        occurredAt: station.updatedAt,
        type: 'PalletStationChanged',
        data: {
          palletStationId: station.palletStationId,
          stateVersion: station.stateVersion,
          state: station.state,
          palletCycleId: station.currentCycle?.palletCycleId ?? null,
          totalPlacedCount: station.currentCycle?.totalPlacedCount ?? 0,
          changedAt: station.updatedAt,
          isEnabled: station.isEnabled,
          isPalletPresent: station.isPalletPresent,
        },
      }),
    )
  }

  emitCommand(command: CommandProjection): void {
    this.snapshot.lastStreamSeq += 1
    this.snapshot.snapshotVersion += 1
    this.snapshot.generatedAt = command.updatedAt
    this.handlers?.onEnvelope(
      RealtimeEnvelopeSchema.parse({
        serverEpoch: epoch,
        snapshotVersion: this.snapshot.snapshotVersion,
        streamSeq: this.snapshot.lastStreamSeq,
        occurredAt: command.updatedAt,
        type: 'CommandStateChanged',
        data: {
          commandId: command.commandId,
          commandType: command.commandType,
          state: command.state,
          version: command.version,
          correlationId: command.correlationId,
          failureCode: command.failureCode,
          failureDetail: command.failureDetail,
        },
      }),
    )
  }
}

class SimulatorAuth implements AuthPort {
  constructor(private readonly state: SimulatorState) {}

  refreshAntiforgery(): Promise<AntiforgeryTokenResponse> {
    return Promise.resolve({ headerName: 'X-XSRF-TOKEN', requestToken: 'simulator-token' })
  }

  login(request: LoginRequest): Promise<LoginResponse> {
    this.state.authenticated = Boolean(request.userName && request.password)
    return Promise.resolve({
      userId: '00000000-0000-0000-0000-000000000001',
      userName: request.userName,
      displayName: 'Simulator User',
      requiresPasswordChange: false,
      sessionExpiresAt: null,
    })
  }

  changePassword(_request: ChangePasswordRequest): Promise<void> {
    void _request
    return Promise.resolve()
  }

  logout(): Promise<void> {
    this.state.authenticated = false
    return Promise.resolve()
  }

  lockWorkstation(): Promise<void> {
    this.state.locked = true
    this.state.recentReauthenticationUntil = null
    return Promise.resolve()
  }

  unlockWorkstation(request: UnlockWorkstationRequest): Promise<void> {
    if (!request.password) return Promise.reject(new Error('Password is required.'))
    this.state.locked = false
    return Promise.resolve()
  }

  reauthenticate(request: ReauthenticateRequest): Promise<ReauthenticateResponse> {
    if (!request.password) return Promise.reject(new Error('Password is required.'))
    this.state.recentReauthenticationUntil = new Date(Date.now() + 5 * 60_000).toISOString()
    return Promise.resolve({ validUntil: this.state.recentReauthenticationUntil })
  }
}

const SIMULATOR_MOCK_DEVICE_LOGS: DeviceLogItem[] = [
  {
    logId: 101,
    correlationId: 'TRC-3011-20261208-0001',
    barcode: null,
    rawData: '{"pointKey":"Station3011.ScanRequest","value":true,"quality":"Good","freshness":"Fresh"}',
    deviceId: 'CONVEYOR-01',
    stationId: '3011',
    interactionType: 'ArrivalRequest',
    direction: 'Inbound',
    status: 'Success',
    durationMs: 0,
    payloadSummary: null,
    detail: '3011 扫码工位纸箱到位请求上升沿到达',
    occurredAtUtc: new Date(Date.now() - 3000).toISOString(),
  },
  {
    logId: 102,
    correlationId: 'TRC-3011-20261208-0001',
    barcode: '690123456789',
    rawData: null,
    deviceId: 'CAM-01',
    stationId: '3011',
    interactionType: 'TriggerRead',
    direction: 'Outbound',
    status: 'Success',
    durationMs: 180,
    payloadSummary: '{"barcode":"690123456789"}',
    detail: '条码识别成功',
    occurredAtUtc: new Date(Date.now() - 2800).toISOString(),
  },
  {
    logId: 103,
    correlationId: 'TRC-3011-20261208-0001',
    barcode: '690123456789',
    rawData: null,
    deviceId: 'CONVEYOR-01',
    stationId: '3011',
    interactionType: 'ResultWriteback',
    direction: 'Outbound',
    status: 'Success',
    durationMs: 15,
    payloadSummary: '{"barcode":"690123456789","success":true}',
    detail: '3011 扫码结果写回 (ProtocolSucceeded)',
    occurredAtUtc: new Date(Date.now() - 2750).toISOString(),
  },
  {
    logId: 104,
    correlationId: 'TRC-3011-20261208-0001',
    barcode: '690123456789',
    rawData: null,
    deviceId: 'CONVEYOR-01',
    stationId: '3011',
    interactionType: 'HandshakeClear',
    direction: 'Internal',
    status: 'Success',
    durationMs: 0,
    payloadSummary: null,
    detail: '3011 扫码完成标志清零复位',
    occurredAtUtc: new Date(Date.now() - 2500).toISOString(),
  },
  {
    logId: 105,
    correlationId: 'TRC-3012-20261208-0002',
    barcode: '690123456789',
    rawData: null,
    deviceId: 'CONVEYOR-01',
    stationId: '3012',
    interactionType: 'ArrivalRequest',
    direction: 'Inbound',
    status: 'Success',
    durationMs: 0,
    payloadSummary: null,
    detail: '3012 称重工位纸箱到位请求上升沿到达',
    occurredAtUtc: new Date(Date.now() - 1500).toISOString(),
  },
  {
    logId: 106,
    correlationId: 'TRC-3012-20261208-0002',
    barcode: '690123456789',
    rawData: null,
    deviceId: 'SCALE-01',
    stationId: '3012',
    interactionType: 'ScaleAcquire',
    direction: 'Outbound',
    status: 'Success',
    durationMs: 620,
    payloadSummary: '{"weight":20.45}',
    detail: '称重采集结果: ProtocolSucceeded',
    occurredAtUtc: new Date(Date.now() - 880).toISOString(),
  },
]

class SimulatorQuery implements QueryPort {
  constructor(private readonly state: SimulatorState) {}

  alarmHistory(_request?: AlarmHistoryRequest): Promise<AlarmProjection[]> {
    void _request
    return Promise.resolve([])
  }

  bootstrap(): Promise<BootstrapResponse> {
    return Promise.resolve({
      apiContractVersion: __API_CONTRACT_VERSION__,
      realtimeContractVersion: __REALTIME_CONTRACT_VERSION__,
      serverReleaseId: __HMI_RELEASE_ID__,
      hmiReleaseId: __HMI_RELEASE_ID__,
      schemaVersions: { dps: 'simulator', identity: 'simulator' },
      serverEpoch: epoch,
      runtimeState: 'Maintenance',
      serviceReady: true,
      operationalReady: false,
      operationalDisabledReasons: ['SIMULATOR_NOT_PRODUCTION'],
      currentUser: this.state.authenticated
        ? {
            userId: '00000000-0000-0000-0000-000000000001',
            userName: 'sim-user',
            displayName: 'Simulator User',
            roles: ['Simulator'],
            permissions,
            requiresPasswordChange: false,
            sessionLocked: this.state.locked,
            sessionExpiresAt: null,
            recentReauthenticationUntil: this.state.recentReauthenticationUntil,
          }
        : null,
      serverTime: timestamp,
    })
  }

  runtimeSnapshot(): Promise<RuntimeSnapshot> {
    return Promise.resolve(structuredClone(this.state.snapshot))
  }

  materials(
    request: {
      page?: number
      pageSize?: number
      kind?: Material['kind']
      status?: Material['status']
      search?: string
    } = {},
  ): Promise<PagedResult<Material>> {
    const filtered = materials.filter(
      (material) =>
        (!request.kind || material.kind === request.kind) &&
        (!request.status || material.status === request.status) &&
        (!request.search ||
          `${material.code} ${material.name}`.toLowerCase().includes(request.search.toLowerCase())),
    )
    const page = request.page ?? 1
    const pageSize = request.pageSize ?? 50
    const start = (page - 1) * pageSize
    return Promise.resolve({
      items: structuredClone(filtered.slice(start, start + pageSize)),
      page,
      pageSize,
      total: filtered.length,
    })
  }

  materialDetail(id: string): Promise<MaterialDetail> {
    const material = materials.find((m) => m.id === id)
    if (!material) return Promise.reject(new Error('MaterialNotFound'))
    const usages = recipeVersions
      .filter((rv) => rv.finishedMaterialId === id || rv.packagingMaterialId === id)
      .map((rv) => ({
        recipeVersionId: rv.id,
        recipeId: rv.recipeId,
        recipeCode: rv.code,
        recipeName: rv.name,
        revision: rv.revision,
        lifecycle: rv.lifecycle,
        version: rv.version,
      }))
    return Promise.resolve({
      material: structuredClone(material),
      recipeUsageCount: usages.length,
      recentRecipeUsages: structuredClone(usages.slice(0, 5)),
      palletCycleCount: 0,
    })
  }

  materialRecipeUsages(
    id: string,
    request: { page?: number; pageSize?: number } = {},
  ): Promise<MaterialRecipeUsagePage> {
    const usages = recipeVersions
      .filter((rv) => rv.finishedMaterialId === id || rv.packagingMaterialId === id)
      .map((rv) => ({
        recipeVersionId: rv.id,
        recipeId: rv.recipeId,
        recipeCode: rv.code,
        recipeName: rv.name,
        revision: rv.revision,
        lifecycle: rv.lifecycle,
        version: rv.version,
      }))
    const page = request.page ?? 1
    const pageSize = request.pageSize ?? 20
    const start = (page - 1) * pageSize
    return Promise.resolve({
      items: structuredClone(usages.slice(start, start + pageSize)),
      page,
      pageSize,
      total: usages.length,
    })
  }

  pallets(
    request: {
      page?: number
      pageSize?: number
      area?: string
      status?: PalletStatus
      search?: string
    } = {},
  ): Promise<PagedResult<Pallet>> {
    const filtered = pallets.filter(
      (item) =>
        (!request.area || item.area === request.area.trim().toUpperCase()) &&
        (!request.status || item.status === request.status) &&
        (!request.search || `${item.code} ${item.name}`.toLowerCase().includes(request.search.toLowerCase())),
    )
    const page = request.page ?? 1
    const pageSize = request.pageSize ?? 50
    const start = (page - 1) * pageSize
    return Promise.resolve({
      items: structuredClone(filtered.slice(start, start + pageSize)),
      page,
      pageSize,
      total: filtered.length,
    })
  }

  pallet(id: string): Promise<Pallet> {
    const found = pallets.find((item) => item.id === id)
    if (!found) return Promise.reject(new Error('PalletNotFound'))
    return Promise.resolve(structuredClone(found))
  }

  recipes(): Promise<PagedResult<RecipeSummary>> {
    return Promise.resolve({ items: structuredClone(recipes), page: 1, pageSize: 50, total: recipes.length })
  }

  recipe(recipeVersionId: string): Promise<RecipeVersion> {
    const recipe = recipeVersions.find((item) => item.id === recipeVersionId)
    if (!recipe) return Promise.reject(new Error('RecipeVersionNotFound'))
    return Promise.resolve(structuredClone(recipe))
  }

  recipeLayoutCandidates(request: RecipeLayoutCandidatesRequest): Promise<AutoLayoutResponse> {
    const packaging = materials.find((material) => material.id === request.packagingMaterialId)
    const dimensions = packaging?.dimensionsMm
    if (!packaging || !dimensions) return Promise.reject(new Error('包装尺寸未配置'))
    const gap = Math.max(0, request.gapMm ?? 0)
    const palletL = 1400
    const palletW = 1200
    const palletArea = palletL * palletW
    const boxArea = dimensions.length * dimensions.width

    // 候选 1: 横向矩阵 (GRID-0)
    const cols0 = Math.floor((palletL + gap) / (dimensions.length + gap))
    const rows0 = Math.floor((palletW + gap) / (dimensions.width + gap))
    const max0 = cols0 * rows0

    // 候选 2: 纵向矩阵 (GRID-90)
    const cols90 = Math.floor((palletL + gap) / (dimensions.width + gap))
    const rows90 = Math.floor((palletW + gap) / (dimensions.length + gap))
    const max90 = cols90 * rows90

    if (max0 === 0 && max90 === 0) {
      return Promise.reject(new Error('物料尺寸超出托盘物理边界，无法放置'))
    }

    const requested =
      request.targetBoxesPerLayer && request.targetBoxesPerLayer > 0 ? request.targetBoxesPerLayer : undefined
    const enforceOutward = request.enforceOutwardLabels ?? false
    const candidates: AutoLayoutResponse['candidates'] = []

    const buildGridPlacements = (
      boxL: number,
      boxW: number,
      cols: number,
      rows: number,
      targetCount: number,
      rotation: 'Deg0' | 'Deg90',
    ) => {
      const actualCount = Math.min(targetCount, cols * rows)
      const usedW = cols * boxL + (cols - 1) * gap
      const usedH = rows * boxW + (rows - 1) * gap
      const startX = (palletL - usedW) / 2
      const startY = (palletW - usedH) / 2

      const rawPlacements = Array.from({ length: actualCount }, (_, index) => {
        const c = index % cols
        const r = Math.floor(index / cols)
        return {
          placementId: `SIM-CANDIDATE-${rotation}-${String(index)}`,
          sequence: index + 1,
          xMm: startX + c * (boxL + gap) + boxL / 2,
          yMm: startY + r * (boxW + gap) + boxW / 2,
          rotation,
          labelFace: packaging.labelFace ?? request.labelFace ?? 'Front',
        }
      })

      return enforceOutward ? optimizeLabelsOutward(rawPlacements, dimensions) : rawPlacements
    }

    if (max0 > 0) {
      const count0 = requested != null ? Math.min(requested, max0) : max0
      const diags0: string[] = []
      if (requested != null && requested > max0) {
        diags0.push(
          `指定目标箱数（${String(requested)} 箱）超出托盘物理承载极限，已自动降级为理论最大物理容量排布（${String(count0)} 箱）。`,
        )
      }
      const placements0 = buildGridPlacements(
        dimensions.length,
        dimensions.width,
        cols0,
        rows0,
        count0,
        'Deg0',
      )
      candidates.push({
        key: 'GRID-0',
        displayName: '标准横向矩阵',
        topologyFamily: 'OrthogonalGrid',
        boxCount: count0,
        areaUtilizationRatio: Number(((count0 * boxArea) / palletArea).toFixed(4)),
        centerOfMassOffsetMm: 0,
        diagnostics: diags0.length ? diags0 : null,
        placements: placements0,
      })
    }

    if (max90 > 0) {
      const count90 = requested != null ? Math.min(requested, max90) : max90
      const diags90: string[] = []
      if (requested != null && requested > max90) {
        diags90.push(
          `指定目标箱数（${String(requested)} 箱）超出托盘物理承载极限，已自动降级为理论最大物理容量排布（${String(count90)} 箱）。`,
        )
      }
      const placements90 = buildGridPlacements(
        dimensions.width,
        dimensions.length,
        cols90,
        rows90,
        count90,
        'Deg90',
      )
      candidates.push({
        key: 'GRID-90',
        displayName: '标准纵向矩阵',
        topologyFamily: 'OrthogonalGrid',
        boxCount: count90,
        areaUtilizationRatio: Number(((count90 * boxArea) / palletArea).toFixed(4)),
        centerOfMassOffsetMm: 0,
        diagnostics: diags90.length ? diags90 : null,
        placements: placements90,
      })
    }

    // 3. 工字横向边框环绕策略 (PERIMETER-FRAME-H)：上下横放，中间竖放
    if (dimensions.length !== dimensions.width) {
      const edgeL = dimensions.length
      const edgeW = dimensions.width
      const midL = dimensions.width
      const midW = dimensions.length

      const edgeCols = Math.floor((palletL + gap) / (edgeL + gap))
      const midCols = Math.floor((palletL + gap) / (midL + gap))
      const midRows = Math.floor((palletW - 2 * edgeW - gap) / (midW + gap))
      const midH = midRows * (midW + gap) - (midRows > 0 ? gap : 0)
      const totalH = 2 * edgeW + midH + (midRows > 0 ? 2 * gap : gap)

      if (edgeCols > 0 && midCols > 0 && midRows > 0 && totalH <= palletW) {
        const countH = edgeCols * 2 + midCols * midRows
        if (requested == null || countH <= requested) {
          const rowSlackX = Math.max(0, palletL - (edgeCols * edgeL + (edgeCols - 1) * gap))
          const midSlackX = Math.max(0, palletL - (midCols * midL + (midCols - 1) * gap))
          const slackY = Math.max(0, palletW - totalH)

          const primaryPlacements: BoxPlacement[] = []
          let seq = 1
          // 底部行
          for (let c = 0; c < edgeCols; c++) {
            primaryPlacements.push({
              placementId: `SIM-PFH-${String(seq)}`,
              sequence: seq++,
              xMm: edgeL / 2 + c * (edgeL + gap),
              yMm: edgeW / 2,
              rotation: 'Deg0',
              labelFace: packaging.labelFace ?? request.labelFace ?? 'Front',
            })
          }
          // 中间行
          for (let r = 0; r < midRows; r++) {
            for (let c = 0; c < midCols; c++) {
              const rot = c === midCols - 1 ? 'Deg270' : 'Deg90'
              primaryPlacements.push({
                placementId: `SIM-PFH-${String(seq)}`,
                sequence: seq++,
                xMm: midL / 2 + c * (midL + gap),
                yMm: edgeW + gap + midW / 2 + r * (midW + gap),
                rotation: rot,
                labelFace: packaging.labelFace ?? request.labelFace ?? 'Front',
              })
            }
          }
          // 顶部行
          for (let c = 0; c < edgeCols; c++) {
            primaryPlacements.push({
              placementId: `SIM-PFH-${String(seq)}`,
              sequence: seq++,
              xMm: rowSlackX + edgeL / 2 + c * (edgeL + gap),
              yMm: palletW - edgeW / 2,
              rotation: 'Deg180',
              labelFace: packaging.labelFace ?? request.labelFace ?? 'Front',
            })
          }

          const altPlacements: BoxPlacement[] = []
          let aSeq = 1
          // 交替层：反向错动
          for (let c = 0; c < edgeCols; c++) {
            altPlacements.push({
              placementId: `SIM-PFH-ALT-${String(aSeq)}`,
              sequence: aSeq++,
              xMm: rowSlackX + edgeL / 2 + c * (edgeL + gap),
              yMm: edgeW / 2,
              rotation: 'Deg0',
              labelFace: packaging.labelFace ?? request.labelFace ?? 'Front',
            })
          }
          for (let r = 0; r < midRows; r++) {
            for (let c = 0; c < midCols; c++) {
              const rot = c === midCols - 1 ? 'Deg270' : 'Deg90'
              altPlacements.push({
                placementId: `SIM-PFH-ALT-${String(aSeq)}`,
                sequence: aSeq++,
                xMm: midSlackX + midL / 2 + c * (midL + gap),
                yMm: edgeW + gap + slackY + midW / 2 + r * (midW + gap),
                rotation: rot,
                labelFace: packaging.labelFace ?? request.labelFace ?? 'Front',
              })
            }
          }
          for (let c = 0; c < edgeCols; c++) {
            altPlacements.push({
              placementId: `SIM-PFH-ALT-${String(aSeq)}`,
              sequence: aSeq++,
              xMm: edgeL / 2 + c * (edgeL + gap),
              yMm: palletW - edgeW / 2,
              rotation: 'Deg180',
              labelFace: packaging.labelFace ?? request.labelFace ?? 'Front',
            })
          }

          const fpsA = primaryPlacements.map((p) => calculateBoxFootprint(p, dimensions))
          const fpsB = altPlacements.map((p) => calculateBoxFootprint(p, dimensions))
          const ratio = calculateInterlockingRatio(fpsA, fpsB)

          candidates.push({
            key: 'PERIMETER-FRAME-H',
            displayName: '工字横向环绕',
            topologyFamily: 'PerimeterFrame',
            boxCount: countH,
            areaUtilizationRatio: Number(((countH * boxArea) / palletArea).toFixed(4)),
            centerOfMassOffsetMm: 0,
            diagnostics: null,
            placements: primaryPlacements,
            alternatePlacements: altPlacements,
            interlockingRatio: ratio,
            interlockingDescription:
              ratio >= 0.3
                ? `工字正交错动互锁，错缝咬合率 ${(ratio * 100).toFixed(1)}%`
                : `工字正交错动弱咬合，错缝搭接率 ${(ratio * 100).toFixed(1)}%`,
          })
        }
      }
    }

    if (request.layerRuleKind === 'Alternating') {
      for (const cand of candidates) {
        if (cand.alternatePlacements && cand.interlockingRatio != null) {
          if (enforceOutward) {
            cand.alternatePlacements = optimizeLabelsOutward(cand.alternatePlacements, dimensions, {
              length: palletL,
              width: palletW,
            })
          }
          continue
        }

        if (cand.boxCount <= 1 || cand.placements.length <= 1) {
          cand.alternatePlacements = cand.placements
          cand.interlockingRatio = 0
          cand.interlockingDescription = '直立柱通缝（无错缝咬合）'
          continue
        }

        const peer = candidates.find((c) => c.key !== cand.key && c.boxCount === cand.boxCount)
        let bestAlt = peer
          ? peer.placements.map((p, idx) => ({ ...p, placementId: `SIM-ALT-${String(idx)}` }))
          : null
        let bestRatio = 0
        let bestDesc = '直立柱通缝（无错缝咬合）'

        const fpsA = cand.placements.map((p) => calculateBoxFootprint(p, dimensions))
        if (bestAlt) {
          const fpsB = bestAlt.map((p) => calculateBoxFootprint(p, dimensions))
          bestRatio = calculateInterlockingRatio(fpsA, fpsB)
          if (bestRatio >= 0.3) {
            bestDesc = `正交 90° 成对互锁，错缝咬合率 ${(bestRatio * 100).toFixed(1)}%`
          } else if (bestRatio > 0) {
            bestDesc = `对偶交替弱咬合，错缝搭接率 ${(bestRatio * 100).toFixed(1)}%`
          }
        }

        // 若正交旋转搭接率低于 30%（如正方形纸箱 ratio 为 0），尝试无悬空的安全砌砖错位
        if (bestRatio < 0.3) {
          const isGrid0 = cand.key === 'GRID-0'
          const cols = isGrid0 ? cols0 : cols90
          const rows = isGrid0 ? rows0 : rows90
          const boxL = isGrid0 ? dimensions.length : dimensions.width
          const boxW = isGrid0 ? dimensions.width : dimensions.length
          const rot: 'Deg0' | 'Deg90' = isGrid0 ? 'Deg0' : 'Deg90'

          if (cols > 0 && rows > 0 && cols * rows > 1) {
            const usedL = cols * boxL + (cols - 1) * gap
            const slackX = Math.max(0, palletL - usedL)
            const usedW = rows * boxW + (rows - 1) * gap
            const slackY = Math.max(0, palletW - usedW)

            // 仅在无单列悬空风险的前提下平移
            if (slackX >= 1.0) {
              const placementsX: BoxPlacement[] = []
              let seqX = 1
              for (let r = 0; r < rows; r++) {
                const rowStartX = rows > 1 ? (r % 2 === 1 ? slackX : 0) : slackX
                const rowStartY = slackY / 2
                for (let c = 0; c < cols; c++) {
                  placementsX.push({
                    placementId: `SIM-ALT-${String(seqX)}`,
                    sequence: seqX++,
                    xMm: rowStartX + boxL / 2 + c * (boxL + gap),
                    yMm: rowStartY + boxW / 2 + r * (boxW + gap),
                    rotation: rot,
                    labelFace: packaging.labelFace ?? request.labelFace ?? 'Front',
                  })
                }
              }
              const fpsX = placementsX.map((p) => calculateBoxFootprint(p, dimensions))
              const ratioX = calculateInterlockingRatio(fpsA, fpsX)
              if (ratioX > bestRatio) {
                bestAlt = placementsX
                bestRatio = ratioX
                bestDesc =
                  ratioX >= 0.3
                    ? `砌砖平移错位互锁，错缝咬合率 ${(ratioX * 100).toFixed(1)}%`
                    : `砌砖平移弱咬合，错缝搭接率 ${(ratioX * 100).toFixed(1)}%`
              }
            }
          }
        }

        let finalAlt = bestAlt ?? cand.placements
        // 关键加固：交替层必须强制执行外周标签朝外优化，落实一等公民铁律
        if (enforceOutward) {
          finalAlt = optimizeLabelsOutward(finalAlt, dimensions, { length: palletL, width: palletW })
        }

        cand.alternatePlacements = finalAlt
        cand.interlockingRatio = bestRatio
        cand.interlockingDescription = bestDesc
      }
    }

    const countInward = (placements?: BoxPlacement[] | null) => {
      if (!placements || placements.length === 0) return 0
      const fps = placements.map((p) => calculateBoxFootprint(p, dimensions))
      let inward = 0
      for (const fp of fps) {
        const exposed = getExposedPerimeterDirections(fp, fps)
        if (exposed.length === 0) continue
        const worldDir = getBoxLabelWorldDirection(fp.rotation, fp.labelFace)
        if (!exposed.includes(worldDir)) inward++
      }
      return inward
    }

    const sortedCandidates = candidates.sort((a, b) => {
      const maxBoxes = candidates.length > 0 ? Math.max(...candidates.map((c) => c.boxCount)) : 0
      const capacityThreshold = Math.max(1, Math.min(maxBoxes - 1, Math.ceil(maxBoxes * 0.8)))

      if (request.layerRuleKind === 'Alternating') {
        const tierA = a.boxCount >= capacityThreshold ? 0 : 1
        const tierB = b.boxCount >= capacityThreshold ? 0 : 1
        if (tierA !== tierB) return tierA - tierB

        if (enforceOutward) {
          const inwardA = countInward(a.placements) + countInward(a.alternatePlacements)
          const inwardB = countInward(b.placements) + countInward(b.alternatePlacements)
          const isZeroA = inwardA === 0 ? 0 : 1
          const isZeroB = inwardB === 0 ? 0 : 1
          if (isZeroA !== isZeroB) return isZeroA - isZeroB // 0 缺陷全朝外方案严格优先
        }

        const stableA = (a.interlockingRatio ?? 0) >= 0.3 ? 0 : 1
        const stableB = (b.interlockingRatio ?? 0) >= 0.3 ? 0 : 1
        if (stableA !== stableB) return stableA - stableB

        if (enforceOutward) {
          const inwardA = countInward(a.placements) + countInward(a.alternatePlacements)
          const inwardB = countInward(b.placements) + countInward(b.alternatePlacements)
          if (inwardA !== inwardB) return inwardA - inwardB
        }

        if ((b.interlockingRatio ?? 0) !== (a.interlockingRatio ?? 0))
          return (b.interlockingRatio ?? 0) - (a.interlockingRatio ?? 0)
      } else if (enforceOutward) {
        const tierA = a.boxCount >= capacityThreshold ? 0 : 1
        const tierB = b.boxCount >= capacityThreshold ? 0 : 1
        if (tierA !== tierB) return tierA - tierB

        const inwardA = countInward(a.placements)
        const inwardB = countInward(b.placements)
        if (inwardA !== inwardB) return inwardA - inwardB
      }

      if (b.boxCount !== a.boxCount) return b.boxCount - a.boxCount
      if ((b.areaUtilizationRatio ?? 0) !== (a.areaUtilizationRatio ?? 0))
        return (b.areaUtilizationRatio ?? 0) - (a.areaUtilizationRatio ?? 0)
      const offsetA = a.centerOfMassOffsetMm ?? 0
      const offsetB = b.centerOfMassOffsetMm ?? 0
      if (offsetA !== offsetB) return offsetA - offsetB
      return a.key.localeCompare(b.key)
    })

    return Promise.resolve({
      packagingMaterialId: packaging.id,
      packagingMaterialVersion: packaging.version,
      candidates: sortedCandidates,
    })
  }

  labels(): Promise<BarcodeLabelPage> {
    return Promise.resolve({ items: [], page: 1, pageSize: 50, total: 0 })
  }

  boms(): Promise<BomHeaderPageResponse> {
    const header = {
      bomId: '11111111-1111-1111-1111-111111111111',
      bomCode: 'BOM-PKG-540',
      packagingMaterialId: '22222222-2222-2222-2222-222222222222',
      packagingMaterialCode: 'PKG-540',
      packagingMaterialName: '540标准大纸箱',
      packagingMaterialStatus: 'Active',
      lengthMm: 540,
      widthMm: 360,
      heightMm: 465,
      tareWeightKg: 1.2,
      isEnabled: true,
      notes: '主力出口箱',
      enabledItemCount: 1,
      totalItemCount: 1,
      version: 1,
      createdAt: timestamp,
      updatedAt: timestamp,
    }
    return Promise.resolve({
      items: [header],
      page: 1,
      pageSize: 20,
      total: 1,
      kpi: {
        totalHeaderCount: 1,
        enabledHeaderCount: 1,
        boundFinishedMaterialCount: 1,
        unboundFinishedMaterialCount: 0,
      },
    })
  }

  bomDetail(bomId: string): Promise<BomDetailResponse> {
    if (bomId !== '11111111-1111-1111-1111-111111111111') {
      return Promise.reject(new Error('BomHeaderNotFound'))
    }
    const header = {
      bomId: '11111111-1111-1111-1111-111111111111',
      bomCode: 'BOM-PKG-540',
      packagingMaterialId: '22222222-2222-2222-2222-222222222222',
      packagingMaterialCode: 'PKG-540',
      packagingMaterialName: '540标准大纸箱',
      packagingMaterialStatus: 'Active',
      lengthMm: 540,
      widthMm: 360,
      heightMm: 465,
      tareWeightKg: 1.2,
      isEnabled: true,
      notes: '主力出口箱',
      enabledItemCount: 1,
      totalItemCount: 1,
      version: 1,
      createdAt: timestamp,
      updatedAt: timestamp,
    }
    return Promise.resolve({
      header,
      items: [
        {
          itemId: '44444444-4444-4444-4444-444444444444',
          bomId: header.bomId,
          finishedMaterialId: '55555555-5555-5555-5555-555555555555',
          finishedMaterialCode: 'FG-101',
          finishedMaterialName: '日丰PPR三通',
          finishedMaterialSpec: 'DN25',
          finishedMaterialStatus: 'Active',
          unitOfMeasure: 'piece',
          packQuantity: 20,
          nominalGrossWeightKg: 12.5,
          nominalNetWeightKg: 11.3,
          isEnabled: true,
          notes: '标准装箱',
          version: 1,
          createdAt: timestamp,
          updatedAt: timestamp,
        },
      ],
    })
  }

  bomUnboundFinishedMaterials(): Promise<UnboundFinishedMaterialPageResponse> {
    return Promise.resolve({ items: [], page: 1, pageSize: 50, total: 0 })
  }

  resolveBom(): Promise<ResolvedMaterialBomResponse> {
    return Promise.reject(new Error('ActiveMaterialBomNotFound'))
  }

  /**
   * 模拟器可开单成品数据源。
   *
   * 模拟器不维护真实 BOM/配方关联，故返回静态示例，仅用于 UI 交互（搜索过滤）验证；
   * 不得以模拟器结果宣称现场可开单范围。
   *
   * 取值必须与模拟器开工命令（SIM-FG-001 / SIM-RCP-001 / PLT-1412）自洽，
   * 否则会出现在下拉里选得到、但开工被拒的矛盾体验。
   */
  orderableFinishedMaterials(keyword?: string): Promise<OrderableFinishedMaterialPageResponse> {
    const all: OrderableFinishedMaterialResponse[] = [
      {
        materialId: '00000000-0000-0000-0000-000000001001',
        code: 'SIM-FG-001',
        name: '模拟成品（标准包装）',
        spec: 'SIM-SPEC-001',
        packagingMaterialCode: 'SIM-PKG-001',
        recipeCode: 'SIM-RCP-001',
      },
    ]
    const normalized = keyword?.trim().toLowerCase()
    const items = normalized
      ? all.filter(
          (item) =>
            item.code.toLowerCase().includes(normalized) || item.name.toLowerCase().includes(normalized),
        )
      : all
    return Promise.resolve({ items, total: items.length })
  }

  label(): Promise<BarcodeLabel> {
    return Promise.reject(new Error('BarcodeLabelNotFound'))
  }

  previewMesWorkOrderLabels() {
    return Promise.resolve({ success: false, statusCode: 503, message: 'Simulator offline', items: [] })
  }

  completedPalletCycles(
    request: PageRequest = {},
  ): Promise<PagedResult<PalletCycle> & { materialTotals: CompletedMaterialTotal[] }> {
    const page = request.page ?? 1
    const pageSize = request.pageSize ?? 50
    const start = (page - 1) * pageSize
    const materialTotals = new Map<string, CompletedMaterialTotal>()
    for (const cycle of this.state.completedCycles) {
      const code = cycle.finishedMaterialCode
      const total = materialTotals.get(code) ?? {
        finishedMaterialCode: code,
        finishedMaterialName: cycle.finishedMaterialName,
        pallets: 0,
        boxes: 0,
      }
      total.pallets += 1
      total.boxes += cycle.totalPlacedCount
      materialTotals.set(code, total)
    }
    return Promise.resolve({
      items: this.state.completedCycles.slice(start, start + pageSize).map(palletCycleSummary),
      page,
      pageSize,
      total: this.state.completedCycles.length,
      materialTotals: [...materialTotals.values()],
    })
  }

  productionOrders(
    request: {
      page?: number | undefined
      pageSize?: number | undefined
      businessDate?: string | undefined
      status?: PalletCycle['status'] | undefined
      palletId?: string | undefined
      palletStationId?: string | undefined
      search?: string | undefined
    } = {},
  ) {
    const page = request.page ?? 1
    const pageSize = request.pageSize ?? 20
    const activeCycles = this.state.stations
      .filter((s) => s.state !== 'Empty' && s.currentCycle)
      .map((s) => s.currentCycle)
      .filter((cycle): cycle is PalletCycle => cycle !== null)
    const all = [...activeCycles, ...this.state.completedCycles].sort((a, b) =>
      b.startedAt.localeCompare(a.startedAt),
    )
    const filtered = all.filter((cycle) => {
      if (request.businessDate?.trim() && cycle.businessDate !== request.businessDate.trim()) return false
      if (request.status && cycle.status !== request.status) return false
      if (request.palletId?.trim() && cycle.palletId !== request.palletId.trim()) return false
      if (request.palletStationId?.trim() && cycle.palletStationId !== request.palletStationId.trim())
        return false
      if (request.search?.trim()) {
        const term = request.search.trim().toLowerCase()
        const haystack = [
          cycle.documentNo,
          cycle.palletStationId,
          cycle.finishedMaterialCode,
          cycle.finishedMaterialName,
          cycle.palletCode,
          cycle.palletName,
        ]
        if (!haystack.some((v) => v?.toLowerCase().includes(term))) return false
      }
      return true
    })
    const activeOrders = all.filter((c) => c.status === 'Active' || c.status === 'Clearing').length
    const completedOrders = all.filter((c) => c.status === 'Completed' || c.status === 'ForceEnded').length
    const totalBoxes = all.reduce((sum, c) => sum + c.totalPlacedCount, 0)
    const start = (page - 1) * pageSize
    return Promise.resolve({
      items: filtered.slice(start, start + pageSize).map(palletCycleSummary),
      page,
      pageSize,
      total: filtered.length,
      summary: {
        totalOrders: all.length,
        activeOrders,
        completedOrders,
        totalBoxes,
      },
    })
  }

  productionOrder(palletCycleId: string): Promise<PalletCycle> {
    const active = this.state.stations.find(
      (s) => s.currentCycle?.palletCycleId === palletCycleId,
    )?.currentCycle
    const found = active ?? this.state.completedCycles.find((c) => c.palletCycleId === palletCycleId)
    return found
      ? Promise.resolve(structuredClone(found))
      : Promise.reject(new Error('ProductionOrderNotFound'))
  }

  palletStations(): Promise<PalletStation[]> {
    return Promise.resolve(
      this.state.stations.map((station) => ({
        ...station,
        currentCycle: station.currentCycle ? palletCycleSummary(station.currentCycle) : null,
      })),
    )
  }

  recoveryCases(): Promise<RecoveryCasePage> {
    return Promise.resolve({ items: [], page: 1, pageSize: 50, total: 0 })
  }

  traceDetail(): Promise<TraceDetail> {
    return Promise.reject(new Error('TraceNotFound'))
  }

  systemRoles(): Promise<SystemRoles> {
    return Promise.resolve({ items: [], permissionCatalog: [] })
  }

  systemUsers(): Promise<SystemUsers> {
    return Promise.resolve({ items: [] })
  }

  systemConfigs(): Promise<SystemConfigs> {
    return Promise.resolve({ items: [], page: 1, pageSize: 50, total: 0 })
  }

  deploymentSettings(): Promise<DeploymentSettings> {
    return Promise.resolve({
      transportMode: 'HttpLan',
      sessionLifetimeMinutesDefault: 480,
      runtimeQueueCapacity: 256,
      executionQueueCapacity: 64,
      outboxBatchSize: 128,
      outboxPollIntervalMilliseconds: 50,
      communicationDefaultTimeoutMs: 5000,
      communicationReconnectMinMs: 1000,
      communicationReconnectMaxMs: 30000,
      persistenceBusyTimeoutSeconds: 5,
      serverReleaseId: __HMI_RELEASE_ID__,
      hmiReleaseId: __HMI_RELEASE_ID__,
      apiContractVersion: __API_CONTRACT_VERSION__,
      realtimeContractVersion: __REALTIME_CONTRACT_VERSION__,
      siteConstraints: [],
    })
  }

  controlLease(): Promise<ControlLeaseState> {
    return Promise.resolve({
      lease: null,
      remoteControlEnabled: false,
      heartbeatTimeoutSeconds: 15,
      generatedAt: timestamp,
    })
  }

  palletStation(palletStationId: string): Promise<PalletStation> {
    const station = this.state.stations.find((item) => item.palletStationId === palletStationId)
    if (!station) return Promise.reject(new Error('PalletStationNotFound'))
    return Promise.resolve(structuredClone(station))
  }

  commandAudit(): Promise<PagedResult<CommandAuditItem>> {
    return Promise.resolve({ items: [], page: 1, pageSize: 50, total: 0 })
  }

  runtimeObservability(): Promise<RuntimeObservability> {
    return Promise.resolve({
      serverEpoch: epoch,
      snapshotVersion: this.state.snapshot.snapshotVersion,
      lastStreamSeq: this.state.snapshot.lastStreamSeq,
      generatedAt: this.state.snapshot.generatedAt,
      operatingMode: this.state.snapshot.operatingMode,
      runtimeState: this.state.snapshot.runtimeState,
      serviceReady: true,
      operationalReady: false,
      disabledReasons: ['SIMULATOR_NOT_PRODUCTION'],
      dpsDatabase: { schemaVersion: 'simulator', writable: true, disabledReason: null },
      identityDatabase: { schemaVersion: 'simulator', writable: true, disabledReason: null },
      realtimeDelivery: {
        ready: true,
        lastSuccessfulCycleAt: timestamp,
        lastAttemptAt: timestamp,
        consecutiveFailures: 0,
        lastBatchSize: 0,
        lastBatchSaturated: false,
        disabledReason: null,
      },
      process: {
        startedAt: timestamp,
        uptime: '00:00:00',
        workingSetBytes: 0,
        managedHeapBytes: 0,
        threadCount: 0,
      },
    })
  }

  capabilityOverview(): Promise<CapabilityOverview> {
    const activeMechanical = capabilityProfiles.find(
      (profile) => profile.scope === 'Mechanical' && profile.lifecycle === 'Active',
    )
    const activeOperational = capabilityProfiles.find(
      (profile) => profile.scope === 'Operational' && profile.lifecycle === 'Active',
    )
    return Promise.resolve({
      activeMechanical: activeMechanical ? structuredClone(activeMechanical) : null,
      activeOperational: activeOperational ? structuredClone(activeOperational) : null,
      profiles: structuredClone(capabilityProfiles),
      impact: {
        affectedPackagingMaterialCount: materials.filter((material) => material.kind === 'Packaging').length,
        affectedPublishedRecipeCount: 0,
        recipeEligibilityIntegrationAvailable: false,
        disabledReasons: ['RECIPE_CAPABILITY_REVALIDATION_NOT_IMPLEMENTED'],
      },
    })
  }

  dictTypes(): Promise<DictTypesResponse> {
    return Promise.resolve({
      items: [
        {
          code: 'UnitOfMeasure',
          name: '计量单位',
          isSystem: true,
          isClosed: false,
          orderNo: 10,
          remark: '模拟器计量单位',
          typeInstanceId: '00000000-0000-0000-0000-000000000010',
          version: 1,
          updatedBy: 'simulator',
          updatedAt: timestamp,
        },
        {
          code: 'MaterialKind',
          name: '物料分类',
          isSystem: true,
          isClosed: true,
          orderNo: 20,
          remark: '模拟器物料分类',
          typeInstanceId: '00000000-0000-0000-0000-000000000020',
          version: 1,
          updatedBy: 'simulator',
          updatedAt: timestamp,
        },
        {
          code: 'PalletStatus',
          name: '状态',
          isSystem: true,
          isClosed: true,
          orderNo: 100,
          remark: '模拟器托盘状态',
          typeInstanceId: '00000000-0000-0000-0000-000000000100',
          version: 1,
          updatedBy: 'simulator',
          updatedAt: timestamp,
        },
        {
          code: 'PalletArea',
          name: '托盘所属区域',
          isSystem: true,
          isClosed: false,
          orderNo: 110,
          remark: '模拟器托盘区域',
          typeInstanceId: '00000000-0000-0000-0000-000000000110',
          version: 1,
          updatedBy: 'simulator',
          updatedAt: timestamp,
        },
        {
          code: 'CommonStatus',
          name: '通用状态',
          isSystem: true,
          isClosed: true,
          orderNo: 35,
          remark: '系统公共启用与停用状态',
          typeInstanceId: '01920000-0000-7000-8000-00000000000c',
          version: 1,
          updatedBy: 'simulator',
          updatedAt: timestamp,
        },
        {
          code: 'RecipeLifecycle',
          name: '配方生命周期',
          isSystem: true,
          isClosed: true,
          orderNo: 120,
          remark: '码垛配方生命周期状态',
          typeInstanceId: '01920000-0000-7000-8000-00000000000d',
          version: 1,
          updatedBy: 'simulator',
          updatedAt: timestamp,
        },
        {
          code: 'LayerRuleKind',
          name: '层排布规则',
          isSystem: true,
          isClosed: true,
          orderNo: 130,
          remark: '配方层结构展开规则',
          typeInstanceId: '01920000-0000-7000-8000-00000000000e',
          version: 1,
          updatedBy: 'simulator',
          updatedAt: timestamp,
        },
        {
          code: 'BoxRotation',
          name: '箱体旋转角',
          isSystem: true,
          isClosed: true,
          orderNo: 140,
          remark: '码垛箱位正交旋转角度',
          typeInstanceId: '01920000-0000-7000-8000-00000000000f',
          version: 1,
          updatedBy: 'simulator',
          updatedAt: timestamp,
        },
        {
          code: 'LabelFace',
          name: '标签朝向',
          isSystem: true,
          isClosed: true,
          orderNo: 150,
          remark: '纸箱标签面朝向',
          typeInstanceId: '01920000-0000-7000-8000-000000000010',
          version: 1,
          updatedBy: 'simulator',
          updatedAt: timestamp,
        },
      ],
      page: 1,
      pageSize: 50,
      total: 9,
    })
  }

  dictSnapshot(typeCode: string): Promise<DictSnapshotResponse> {
    if (typeCode === 'UnitOfMeasure') {
      return Promise.resolve({
        typeCode: 'UnitOfMeasure',
        typeInstanceId: '00000000-0000-0000-0000-000000000010',
        typeVersion: 1,
        items: [
          {
            id: '00000000-0000-0000-0000-000000000011',
            typeCode: 'UnitOfMeasure',
            typeInstanceId: '00000000-0000-0000-0000-000000000010',
            label: '件/个',
            value: 'piece',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 1,
            remark: '系统核心项',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '00000000-0000-0000-0000-000000000012',
            typeCode: 'UnitOfMeasure',
            typeInstanceId: '00000000-0000-0000-0000-000000000010',
            label: '千克',
            value: 'kg',
            isEnabled: true,
            isSystem: false,
            isCore: false,
            orderNo: 2,
            remark: null,
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
        ],
      })
    }
    if (typeCode === 'PalletStatus') {
      return Promise.resolve({
        typeCode: 'PalletStatus',
        typeInstanceId: '00000000-0000-0000-0000-000000000100',
        typeVersion: 1,
        items: [
          {
            id: '00000000-0000-0000-0000-000000000101',
            typeCode: 'PalletStatus',
            typeInstanceId: '00000000-0000-0000-0000-000000000100',
            label: '启用',
            value: 'Active',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 10,
            remark: '已补齐规格并允许被业务选用',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '00000000-0000-0000-0000-000000000102',
            typeCode: 'PalletStatus',
            typeInstanceId: '00000000-0000-0000-0000-000000000100',
            label: '停用',
            value: 'Inactive',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 20,
            remark: '停用或尚未完成规格确认',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
        ],
      })
    }
    if (typeCode === 'PalletArea') {
      return Promise.resolve({
        typeCode: 'PalletArea',
        typeInstanceId: '00000000-0000-0000-0000-000000000110',
        typeVersion: 1,
        items: [
          {
            id: '00000000-0000-0000-0000-000000000111',
            typeCode: 'PalletArea',
            typeInstanceId: '00000000-0000-0000-0000-000000000110',
            label: 'A区',
            value: 'A',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 10,
            remark: 'A区（A01~A10）',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '00000000-0000-0000-0000-000000000112',
            typeCode: 'PalletArea',
            typeInstanceId: '00000000-0000-0000-0000-000000000110',
            label: 'B区',
            value: 'B',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 20,
            remark: 'B区（B01~B10）',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
        ],
      })
    }
    if (typeCode === 'CommonStatus') {
      return Promise.resolve({
        typeCode: 'CommonStatus',
        typeInstanceId: '01920000-0000-7000-8000-00000000000c',
        typeVersion: 1,
        items: [
          {
            id: '01920000-0000-7000-8000-0000000000c1',
            typeCode: 'CommonStatus',
            typeInstanceId: '01920000-0000-7000-8000-00000000000c',
            label: '启用',
            value: 'Enabled',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 10,
            remark: '已启用',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '01920000-0000-7000-8000-0000000000c2',
            typeCode: 'CommonStatus',
            typeInstanceId: '01920000-0000-7000-8000-00000000000c',
            label: '停用',
            value: 'Disabled',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 20,
            remark: '已停用',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
        ],
      })
    }
    if (typeCode === 'RecipeLifecycle') {
      return Promise.resolve({
        typeCode: 'RecipeLifecycle',
        typeInstanceId: '01920000-0000-7000-8000-00000000000d',
        typeVersion: 1,
        items: [
          {
            id: '01920000-0000-7000-8000-0000000000d1',
            typeCode: 'RecipeLifecycle',
            typeInstanceId: '01920000-0000-7000-8000-00000000000d',
            label: '草稿',
            value: 'Draft',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 10,
            remark: '草稿设计中',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '01920000-0000-7000-8000-0000000000d2',
            typeCode: 'RecipeLifecycle',
            typeInstanceId: '01920000-0000-7000-8000-00000000000d',
            label: '待复核',
            value: 'ReviewReady',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 20,
            remark: '设计完成待复核',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '01920000-0000-7000-8000-0000000000d3',
            typeCode: 'RecipeLifecycle',
            typeInstanceId: '01920000-0000-7000-8000-00000000000d',
            label: '已批准',
            value: 'Approved',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 30,
            remark: '复核通过可发布',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '01920000-0000-7000-8000-0000000000d4',
            typeCode: 'RecipeLifecycle',
            typeInstanceId: '01920000-0000-7000-8000-00000000000d',
            label: '已发布',
            value: 'Published',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 40,
            remark: '已发布不可修改',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '01920000-0000-7000-8000-0000000000d5',
            typeCode: 'RecipeLifecycle',
            typeInstanceId: '01920000-0000-7000-8000-00000000000d',
            label: '待重新校验',
            value: 'NeedsRevalidation',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 50,
            remark: '依赖变更待复验',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '01920000-0000-7000-8000-0000000000d6',
            typeCode: 'RecipeLifecycle',
            typeInstanceId: '01920000-0000-7000-8000-00000000000d',
            label: '已停用',
            value: 'Disabled',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 60,
            remark: '已停用禁止生产',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
        ],
      })
    }
    if (typeCode === 'LayerRuleKind') {
      return Promise.resolve({
        typeCode: 'LayerRuleKind',
        typeInstanceId: '01920000-0000-7000-8000-00000000000e',
        typeVersion: 1,
        items: [
          {
            id: '01920000-0000-7000-8000-0000000000e1',
            typeCode: 'LayerRuleKind',
            typeInstanceId: '01920000-0000-7000-8000-00000000000e',
            label: '单层重复',
            value: 'SinglePatternRepeat',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 10,
            remark: '各层重复相同层型',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '01920000-0000-7000-8000-0000000000e2',
            typeCode: 'LayerRuleKind',
            typeInstanceId: '01920000-0000-7000-8000-00000000000e',
            label: '奇偶层交替',
            value: 'Alternating',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 20,
            remark: '奇数层与偶数层交错',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
        ],
      })
    }
    if (typeCode === 'BoxRotation') {
      return Promise.resolve({
        typeCode: 'BoxRotation',
        typeInstanceId: '01920000-0000-7000-8000-00000000000f',
        typeVersion: 1,
        items: [
          {
            id: '01920000-0000-7000-8000-0000000000f1',
            typeCode: 'BoxRotation',
            typeInstanceId: '01920000-0000-7000-8000-00000000000f',
            label: '0° (正向)',
            value: 'Deg0',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 10,
            remark: '保持正向',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '01920000-0000-7000-8000-0000000000f2',
            typeCode: 'BoxRotation',
            typeInstanceId: '01920000-0000-7000-8000-00000000000f',
            label: '90° (右旋)',
            value: 'Deg90',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 20,
            remark: '顺时针90度',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '01920000-0000-7000-8000-0000000000f3',
            typeCode: 'BoxRotation',
            typeInstanceId: '01920000-0000-7000-8000-00000000000f',
            label: '180° (反向)',
            value: 'Deg180',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 30,
            remark: '旋转180度',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '01920000-0000-7000-8000-0000000000f4',
            typeCode: 'BoxRotation',
            typeInstanceId: '01920000-0000-7000-8000-00000000000f',
            label: '270° (左旋)',
            value: 'Deg270',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 40,
            remark: '顺时针270度',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
        ],
      })
    }
    if (typeCode === 'LabelFace') {
      return Promise.resolve({
        typeCode: 'LabelFace',
        typeInstanceId: '01920000-0000-7000-8000-000000000010',
        typeVersion: 1,
        items: [
          {
            id: '01920000-0000-7000-8000-000000000101',
            typeCode: 'LabelFace',
            typeInstanceId: '01920000-0000-7000-8000-000000000010',
            label: '前向 (外侧)',
            value: 'Front',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 10,
            remark: '标签朝前/外侧',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '01920000-0000-7000-8000-000000000102',
            typeCode: 'LabelFace',
            typeInstanceId: '01920000-0000-7000-8000-000000000010',
            label: '后向 (内侧)',
            value: 'Back',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 20,
            remark: '标签朝后/内侧',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '01920000-0000-7000-8000-000000000103',
            typeCode: 'LabelFace',
            typeInstanceId: '01920000-0000-7000-8000-000000000010',
            label: '左向',
            value: 'Left',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 30,
            remark: '标签朝左',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
          {
            id: '01920000-0000-7000-8000-000000000104',
            typeCode: 'LabelFace',
            typeInstanceId: '01920000-0000-7000-8000-000000000010',
            label: '右向',
            value: 'Right',
            isEnabled: true,
            isSystem: true,
            isCore: true,
            orderNo: 40,
            remark: '标签朝右',
            version: 1,
            updatedBy: 'simulator',
            updatedAt: timestamp,
          },
        ],
      })
    }
    return Promise.resolve({
      typeCode,
      typeInstanceId: '00000000-0000-0000-0000-000000000000',
      typeVersion: 1,
      items: [],
    })
  }

  deviceLedger(request: DeviceLedgerPageRequest = {}): Promise<DeviceLedgerPageResponse> {
    const allDevices: DeviceLedgerItem[] = [
      {
        deviceId: 'ROBOT-01',
        name: '1号码垛机器人',
        deviceType: 'Robot',
        deviceProfile: 'GantryRobot.V1',
        protocol: 'OpcUa',
        connectionProfile:
          '{"host":"192.168.1.10","port":4840,"extraOptions":{"endpointUrl":"opc.tcp://192.168.1.10:4840/"}}',
        bindingProfile:
          '{"profileId":"GantryRobot.V1.OpcUa","protocol":"OpcUa","points":{"Status.Ready":{"kind":"Point","nodeId":"ns=2;s=Robot.Status.Ready"}},"operations":{}}',
        timingProfile: null,
        enabled: true,
        criticality: 'Critical',
        revision: 1,
        activeRevision: 1,
        configurationSha256: 'sim-sha-robot-01',
        activationPhase: 'None',
        createdAtUtc: timestamp,
        updatedAtUtc: timestamp,
      },
      {
        deviceId: 'ROBOT-02',
        name: '2号码垛机器人',
        deviceType: 'Robot',
        deviceProfile: 'GantryRobot.V1',
        protocol: 'OpcUa',
        connectionProfile:
          '{"host":"192.168.1.11","port":4840,"extraOptions":{"endpointUrl":"opc.tcp://192.168.1.11:4840/"}}',
        bindingProfile:
          '{"profileId":"GantryRobot.V1.OpcUa","protocol":"OpcUa","points":{"Status.Ready":{"kind":"Point","nodeId":"ns=2;s=Robot.Status.Ready"}},"operations":{}}',
        timingProfile: null,
        enabled: true,
        criticality: 'Critical',
        revision: 1,
        activeRevision: 1,
        configurationSha256: 'sim-sha-robot-02',
        activationPhase: 'None',
        createdAtUtc: timestamp,
        updatedAtUtc: timestamp,
      },
      {
        deviceId: 'CONVEYOR-01',
        name: '主进料输送线',
        deviceType: 'Conveyor',
        deviceProfile: 'Conveyor.V1',
        protocol: 'OpcUa',
        connectionProfile:
          '{"host":"192.168.1.20","port":4840,"extraOptions":{"endpointUrl":"opc.tcp://192.168.1.20:4840/"}}',
        bindingProfile: '{"profileId":"Conveyor.V1.OpcUa","protocol":"OpcUa","points":{},"operations":{}}',
        timingProfile: null,
        enabled: true,
        criticality: 'Normal',
        revision: 1,
        activeRevision: 1,
        configurationSha256: 'sim-sha-conveyor-01',
        activationPhase: 'None',
        createdAtUtc: timestamp,
        updatedAtUtc: timestamp,
      },
      {
        deviceId: 'CAMERA-01',
        name: '1号条码相机',
        deviceType: 'Camera',
        deviceProfile: 'CodeReader.V1',
        protocol: 'CustomTcp',
        connectionProfile: '{"host":"192.168.1.30","port":3000}',
        bindingProfile:
          '{"profileId":"CodeReader.V1.Tcp","protocol":"CustomTcp","points":{},"operations":{}}',
        timingProfile: null,
        enabled: true,
        criticality: 'Normal',
        revision: 1,
        activeRevision: 1,
        configurationSha256: 'sim-sha-camera-01',
        activationPhase: 'None',
        createdAtUtc: timestamp,
        updatedAtUtc: timestamp,
      },
      {
        deviceId: 'CAMERA-02',
        name: '2号条码相机',
        deviceType: 'Camera',
        deviceProfile: 'CodeReader.V1',
        protocol: 'CustomTcp',
        connectionProfile: '{"host":"192.168.1.31","port":3000}',
        bindingProfile:
          '{"profileId":"CodeReader.V1.Tcp","protocol":"CustomTcp","points":{},"operations":{}}',
        timingProfile: null,
        enabled: true,
        criticality: 'Normal',
        revision: 1,
        activeRevision: 1,
        configurationSha256: 'sim-sha-camera-02',
        activationPhase: 'None',
        createdAtUtc: timestamp,
        updatedAtUtc: timestamp,
      },
      {
        deviceId: 'SCALE-01',
        name: '高精度检重秤',
        deviceType: 'Scale',
        deviceProfile: 'Scale.V1',
        protocol: 'CustomTcp',
        connectionProfile: '{"host":"192.168.1.40","port":4000}',
        bindingProfile: '{"profileId":"Scale.V1.Tcp","protocol":"CustomTcp","points":{},"operations":{}}',
        timingProfile: null,
        enabled: true,
        criticality: 'Normal',
        revision: 1,
        activeRevision: 1,
        configurationSha256: 'sim-sha-scale-01',
        activationPhase: 'None',
        createdAtUtc: timestamp,
        updatedAtUtc: timestamp,
      },
    ]

    const filtered = allDevices.filter((d) => {
      if (request.enabled !== undefined && d.enabled !== request.enabled) return false
      if (request.search?.trim()) {
        const keyword = request.search.trim().toLowerCase()
        return d.deviceId.toLowerCase().includes(keyword) || d.name.toLowerCase().includes(keyword)
      }
      return true
    })

    const page = request.page ?? 1
    const pageSize = request.pageSize ?? 50
    const start = (page - 1) * pageSize
    return Promise.resolve({
      items: filtered.slice(start, start + pageSize),
      page,
      pageSize,
      total: filtered.length,
    })
  }

  deviceProfiles(): Promise<DeviceProfilesResponse> {
    return Promise.resolve({
      profiles: [
        {
          profileId: 'GantryRobot.V1',
          displayName: '龙门/码垛机器人',
          supportedProtocols: ['OpcUa'],
          defaultConnectionProfileJson:
            '{"host":"127.0.0.1","port":4840,"extraOptions":{"endpointUrl":"opc.tcp://127.0.0.1:4840/"}}',
          defaultBindingProfileJson:
            '{"profileId":"GantryRobot.V1.OpcUa","protocol":"OpcUa","points":{"Status.Ready":{"kind":"Point","nodeId":"ns=2;s=Robot.Status.Ready"}},"operations":{}}',
          defaultTimingProfileJson: null,
        },
        {
          profileId: 'Conveyor.V1',
          displayName: '输送线控制器',
          supportedProtocols: ['OpcUa', 'ModbusTcp'],
          defaultConnectionProfileJson:
            '{"host":"127.0.0.1","port":4840,"extraOptions":{"endpointUrl":"opc.tcp://127.0.0.1:4840/"}}',
          defaultBindingProfileJson:
            '{"profileId":"Conveyor.V1.OpcUa","protocol":"OpcUa","points":{},"operations":{}}',
          defaultTimingProfileJson: null,
        },
        {
          profileId: 'CodeReader.V1',
          displayName: '工业条码相机',
          supportedProtocols: ['CustomTcp', 'Tcp'],
          defaultConnectionProfileJson: '{"host":"127.0.0.1","port":3000}',
          defaultBindingProfileJson:
            '{"profileId":"CodeReader.V1.Tcp","protocol":"CustomTcp","points":{},"operations":{}}',
          defaultTimingProfileJson: null,
        },
        {
          profileId: 'Scale.V1',
          displayName: '在线称重机',
          supportedProtocols: ['CustomTcp', 'Tcp', 'ModbusTcp'],
          defaultConnectionProfileJson: '{"host":"127.0.0.1","port":4000}',
          defaultBindingProfileJson:
            '{"profileId":"Scale.V1.Tcp","protocol":"CustomTcp","points":{},"operations":{}}',
          defaultTimingProfileJson: null,
        },
      ],
    })
  }

  deviceDiagnostics(deviceId: string): Promise<DeviceDiagnosticsResponse> {
    return Promise.resolve({
      deviceId,
      name: `设备 ${deviceId}`,
      deviceType: 'Robot',
      protocol: 'OpcUa',
      activeRevision: 1,
      configurationSha256: `sim-sha-${deviceId}`,
      runtimeState: 'Ready',
      quality: 'Good',
      freshness: 'Fresh',
      connected: true,
      reconnectCount: 0,
      consecutiveFailures: 0,
      lastHeartbeatUtc: timestamp,
      latencyMs: 12.5,
      lastError: null,
      isSuspended: false,
      latestWriteAudits: [
        {
          auditId: 'audit-sim-1',
          deviceId,
          operationKind: 'WritePoint',
          logicalKey: 'Speed',
          valueSummary: '{"value": 1.25}',
          resultTransportStatus: 'Success',
          protocolStatus: 'Good',
          requestedAtUtc: timestamp,
          durationMs: 8,
        },
      ],
    })
  }

  peripheralLive(deviceId: string): Promise<PeripheralLiveResponse> {
    const isScale = deviceId.toUpperCase().includes('SCALE')
    return Promise.resolve({
      deviceId,
      deviceType: isScale ? 'Scale' : 'BarcodeScanner',
      protocol: 'ModbusTcp',
      connected: true,
      sampledAtUtc: new Date().toISOString(),
      currentWeight: isScale ? 20.0 : null,
      weightUnit: 'kg',
      isStable: isScale ? true : null,
      lastBarcode: !isScale ? 'FR625608602839;01100880284' : null,
      lastScanTimeUtc: new Date().toISOString(),
      quality: 'Good',
      history: [
        {
          sequence: 1,
          deviceId,
          timestampUtc: new Date().toISOString(),
          barcode: !isScale ? 'FR625608602839;01100880284' : null,
          weight: isScale ? 20.0 : null,
          unit: 'kg',
          stable: true,
          quality: 'Good',
          freshness: 'Fresh',
          detail: isScale ? '静态采样' : '条码识别正常',
        },
      ],
      decimals: 3,
    })
  }

  peripheralHistory(
    deviceId: string,
    page: number = 1,
    pageSize: number = 10,
  ): Promise<PeripheralHistoryResponse> {
    const isScale = deviceId.toUpperCase().includes('SCALE')
    const total = 25
    const mockItems: PeripheralRecordItem[] = Array.from({ length: total }, (_, i) => ({
      sequence: total - i,
      deviceId,
      timestampUtc: new Date(Date.now() - i * 5000).toISOString(),
      barcode: !isScale ? `FR6256086028${String(39 - i)};01100880284` : null,
      weight: isScale ? +(20.0 + i * 0.05).toFixed(3) : null,
      unit: 'kg',
      stable: true,
      quality: 'Good',
      freshness: 'Fresh',
      detail: isScale ? '模拟称重采样' : '模拟条码识别',
    }))
    const safePage = Math.max(1, page)
    const safePageSize = Math.max(1, pageSize)
    const start = (safePage - 1) * safePageSize
    const paged = mockItems.slice(start, start + safePageSize)
    return Promise.resolve({
      deviceId,
      page: safePage,
      pageSize: safePageSize,
      totalCount: total,
      items: paged,
    })
  }

  peripheralTrigger(deviceId: string): Promise<PeripheralTriggerResponse> {
    const isScale = deviceId.toUpperCase().includes('SCALE')
    return Promise.resolve({
      success: true,
      message: isScale ? '称重采样成功: 20.000 kg (稳定)' : '读码成功: FR625608602839;01100880284',
      barcode: !isScale ? 'FR625608602839;01100880284' : null,
      weight: isScale ? 20.0 : null,
      unit: 'kg',
      stable: true,
      latencyMs: 15,
      decimals: 3,
    })
  }

  devicePoints(deviceId: string): Promise<DevicePointsResponse> {
    const timestamp = new Date().toISOString()
    return Promise.resolve({
      deviceId,
      sampledAtUtc: timestamp,
      totalCount: ROBOT_POINTS_CATALOG.length,
      points: ROBOT_POINTS_CATALOG.map((p) => ({
        pointKey: p.key,
        nodeId: p.nodeId,
        category: p.category,
        area: p.area,
        dataType: p.dataType,
        access: p.access,
        currentValue: p.dataType === 'Boolean' ? false : p.dataType === 'String' ? '' : 0,
        sampledAtUtc: timestamp,
      })),
    })
  }

  deviceTelemetry(deviceId: string): Promise<DeviceTelemetryResponse> {
    return Promise.resolve({
      deviceId,
      robotId: deviceId,
      actualX: 0.0,
      actualY: 0.0,
      actualZ: 0.0,
      actualR: 0.0,
      targetX: 0.0,
      targetY: 0.0,
      targetZ: 0.0,
      targetR: 0.0,
      emergencyStop: false,
      safetyDoorInterlock: true,
      servoEnabled: true,
      flowReset: false,
      materialPresent: false,
      inMotion: false,
      inPosition: true,
      error: false,
      errorCode: 0,
      suctionCups: [
        { cupIndex: 1, suctionActive: false, breakActive: false, vacuumOk: false },
        { cupIndex: 2, suctionActive: false, breakActive: false, vacuumOk: false },
        { cupIndex: 3, suctionActive: false, breakActive: false, vacuumOk: false },
      ],
      sampledAtUtc: timestamp,
    })
  }

  renewJogLease(deviceId: string): Promise<DeviceJogRenewLeaseResponse> {
    return Promise.resolve({
      success: true,
      deviceId,
      remainingMs: 3000,
      message: 'OK',
    })
  }

  reconnectDevice(deviceId: string): Promise<DeviceReconnectResponse> {
    return Promise.resolve({
      success: true,
      deviceId,
      message: `模拟器：已向设备 ${deviceId} 成功派发重连信号`,
    })
  }

  deviceLogs(request?: {
    deviceId?: string
    stationId?: string
    correlationId?: string
    barcode?: string
    status?: string
    fromUtc?: string
    toUtc?: string
    page?: number
    pageSize?: number
  }): Promise<DeviceLogPageResponse> {
    const page = request?.page ?? 1
    const pageSize = request?.pageSize ?? 20
    const items = SIMULATOR_MOCK_DEVICE_LOGS.filter(
      (item) =>
        (!request?.deviceId || item.deviceId === request.deviceId) &&
        (!request?.stationId || item.stationId === request.stationId) &&
        (!request?.status || item.status === request.status) &&
        (!request?.correlationId || item.correlationId?.includes(request.correlationId)) &&
        (!request?.barcode || item.barcode?.includes(request.barcode)),
    )
    return Promise.resolve({
      items: items.slice((page - 1) * pageSize, page * pageSize),
      page,
      pageSize,
      totalCount: items.length,
    })
  }

  deviceLogStatistics(): Promise<DeviceLogStatisticsResponse> {
    const total = SIMULATOR_MOCK_DEVICE_LOGS.length
    const scanLogs = SIMULATOR_MOCK_DEVICE_LOGS.filter(
      (l: DeviceLogItem) => l.interactionType === 'TriggerRead' && l.durationMs > 0,
    )
    const scaleLogs = SIMULATOR_MOCK_DEVICE_LOGS.filter(
      (l: DeviceLogItem) => l.interactionType === 'ScaleAcquire' && l.durationMs > 0,
    )
    const rescueLogs = SIMULATOR_MOCK_DEVICE_LOGS.filter(
      (l: DeviceLogItem) => l.interactionType === 'WatchdogRescue' || l.status === 'Rescued',
    )

    return Promise.resolve({
      todayTotal: total,
      avgScanLatencyMs: scanLogs.length
        ? Math.round(scanLogs.reduce((s: number, c: DeviceLogItem) => s + c.durationMs, 0) / scanLogs.length)
        : 0,
      avgScaleLatencyMs: scaleLogs.length
        ? Math.round(
            scaleLogs.reduce((s: number, c: DeviceLogItem) => s + c.durationMs, 0) / scaleLogs.length,
          )
        : 0,
      watchdogRescueCount: rescueLogs.length,
    })
  }

  deviceLogFlow(correlationId: string): Promise<DeviceLogItem[]> {
    const traces = new Set(
      SIMULATOR_MOCK_DEVICE_LOGS.filter((item) => item.barcode === correlationId).map(
        (item) => item.correlationId,
      ),
    )
    traces.add(correlationId)
    return Promise.resolve(
      SIMULATOR_MOCK_DEVICE_LOGS.filter((item) => traces.has(item.correlationId)).sort((left, right) =>
        left.occurredAtUtc.localeCompare(right.occurredAtUtc),
      ),
    )
  }

  deviceLogsRecent(count: number = 50): Promise<DeviceLogItem[]> {
    return this.deviceLogs({ pageSize: count }).then((res) => res.items)
  }

  probeDeviceConnection(request: DeviceConnectionProbeRequest): Promise<DeviceConnectionProbeResponse> {
    return Promise.resolve({
      success: true,
      latencyMs: 12,
      message: `Simulator: 模拟端点 ${request.endpointUrl ?? `${request.host}:${String(request.port)}`} 探测成功`,
      details: null,
    })
  }

  calibrationOverview(): Promise<CalibrationSnapshotResponse> {
    return Promise.resolve({
      stations: [...simulatedStations],
      pickPoints: [...simulatedPickPoints],
      timestamp,
    })
  }

  subscriptions(): Promise<SubscriptionPageResponse> {
    return Promise.resolve({
      metrics: {
        totalPlanned: 1,
        establishedCount: 1,
        abnormalCount: 0,
        unestablishedCount: 0,
      },
      items: [
        {
          subscriptionId: 'sub-opcua-sim',
          subscriptionName: '码垛机器人西门子PLC 采集订阅',
          endpointUrl: 'opc.tcp://127.0.0.1:4840',
          status: 'NormalCollecting',
          statusText: '正常采集',
          activePointsCount: 238,
          totalPointsCount: 238,
          publishingIntervalMs: 100,
          associatedDevices: [
            {
              deviceId: 'ROBOT-01',
              deviceName: '1号码垛机器人',
              deviceType: 'Robot',
              revision: 1,
              activeRevision: 1,
              hasDraft: false,
            },
            {
              deviceId: 'ROBOT-02',
              deviceName: '2号码垛机器人',
              deviceType: 'Robot',
              revision: 1,
              activeRevision: 1,
              hasDraft: false,
            },
          ],
          hasPendingDraft: false,
        },
      ],
      page: 1,
      pageSize: 20,
      total: 1,
    })
  }

  subscriptionDetail(subscriptionId: string): Promise<SubscriptionDetailResponse> {
    return Promise.resolve({
      subscriptionId,
      subscriptionName: '码垛机器人西门子PLC 采集订阅',
      endpointUrl: 'opc.tcp://127.0.0.1:4840',
      status: 'NormalCollecting',
      statusText: '正常采集',
      activePointsCount: 238,
      totalPointsCount: 238,
      publishingIntervalMs: 100,
      keepAliveCount: 10,
      lifetimeCount: 30,
      maxNotificationsPerPublish: 1000,
      associatedDevices: [
        {
          deviceId: 'ROBOT-01',
          deviceName: '1号码垛机器人',
          deviceType: 'Robot',
          revision: 1,
          activeRevision: 1,
          hasDraft: false,
        },
        {
          deviceId: 'ROBOT-02',
          deviceName: '2号码垛机器人',
          deviceType: 'Robot',
          revision: 1,
          activeRevision: 1,
          hasDraft: false,
        },
      ],
      hasPendingDraft: false,
    })
  }

  subscriptionPoints(
    _subscriptionId: string,
    request: {
      page?: number
      pageSize?: number
      keyword?: string
      quality?: string
      abnormalOnly?: boolean
      deviceId?: string
    } = {},
  ): Promise<SubscriptionPointsPageResponse> {
    const page = request.page || 1
    const pageSize = request.pageSize || 50
    return Promise.resolve({
      items: [
        {
          pointId: 'Watchdog.Heartbeat',
          pointName: '上位机在线心跳看门狗',
          nodeId: 'ns=3;s="上位机读写变量"."上位机在线状态"',
          dataType: 'Boolean',
          quality: 'Good',
          qualityText: '良好',
          samplingIntervalMs: 50,
          assignedDevices: ['ROBOT-01', 'ROBOT-02'],
          isRequired: true,
          isAbnormal: false,
        },
      ],
      page,
      pageSize,
      total: 1,
    })
  }

  subscriptionParameters(subscriptionId: string): Promise<SubscriptionParametersResponse> {
    return Promise.resolve({
      subscriptionId,
      parameters: [
        {
          name: 'publishingInterval',
          displayName: '发布周期 (Publishing Interval)',
          activeValue: 100,
          revisedValue: 100,
          draftValue: 100,
          unit: 'ms',
          description: 'OPC UA 服务端向客户端推送变更通知的周期',
        },
        {
          name: 'samplingInterval',
          displayName: '硬件采样周期 (Sampling Interval)',
          activeValue: 50,
          revisedValue: 50,
          draftValue: 50,
          unit: 'ms',
          description: '底层采集器向 PLC 读取变量的硬件周期',
        },
      ],
    })
  }

  subscriptionAudits(): Promise<SubscriptionAuditsPageResponse> {
    return Promise.resolve({
      items: [],
      page: 1,
      pageSize: 50,
      total: 0,
    })
  }

  exportSubscriptionDiagnostics(subscriptionId: string): Promise<SubscriptionDiagnosticsExportResponse> {
    return Promise.resolve({
      subscriptionId,
      fileName: `opcua-diagnostics-${subscriptionId}.md`,
      content: '# 模拟导出报告',
      exportedAtUtc: new Date().toISOString(),
    })
  }
}

class SimulatorRealtime implements RealtimePort {
  constructor(private readonly state: SimulatorState) {}

  connect(handlers: RealtimeHandlers): Promise<void> {
    this.state.handlers = handlers
    return Promise.resolve()
  }

  disconnect(): Promise<void> {
    this.state.handlers = null
    return Promise.resolve()
  }
}

class SimulatorCommands implements CommandPort {
  private readonly receipts = new Map<string, CommandReceipt>()
  private readonly statuses = new Map<string, CommandStatus>()

  constructor(private readonly state: SimulatorState) {}

  submit<T>(commandType: CommandType, request: CommandRequest<T>): Promise<CommandReceipt> {
    const existing = this.receipts.get(request.commandId)
    if (existing) return Promise.resolve({ ...existing, duplicate: true })
    const receipt: CommandReceipt = {
      commandId: request.commandId,
      correlationId: `SIM-${request.commandId}`,
      currentState: 'Accepted',
      acceptedAt: timestamp,
      version: 1,
      duplicate: false,
    }
    const status: CommandStatus = {
      commandId: request.commandId,
      commandType,
      state: 'Accepted',
      version: 1,
      createdAt: timestamp,
      updatedAt: timestamp,
      correlationId: receipt.correlationId,
      failureCode: null,
      failureDetail: null,
    }
    this.receipts.set(request.commandId, receipt)
    this.statuses.set(request.commandId, status)
    const projection: CommandProjection = {
      commandId: status.commandId,
      commandType: status.commandType,
      state: status.state,
      version: status.version,
      updatedAt: status.updatedAt,
      correlationId: status.correlationId,
      failureCode: null,
      failureDetail: null,
    }
    this.state.snapshot.activeCommands.push(projection)
    this.state.emitCommand(projection)
    window.setTimeout(() => {
      if (commandType === 'Material.Save')
        this.applyMaterial(request.payload as MaterialSavePayload, request.expectedVersion)
      if (commandType === 'Material.Delete')
        this.deleteMaterial(request.payload as MaterialDeletePayload, request.expectedVersion)
      if (commandType === 'Pallet.Save')
        this.applyPallet(request.payload as PalletSavePayload, request.expectedVersion)
      if (commandType === 'Pallet.Delete')
        this.deletePallet(request.payload as PalletDeletePayload, request.expectedVersion)
      if (commandType === 'Capability.SaveDraft')
        this.applyCapabilityDraft(
          request.payload as CapabilitySaveDraftPayload,
          request.reason,
          request.expectedVersion,
        )
      if (commandType === 'Capability.Activate')
        this.activateCapability(request.payload as CapabilityActivatePayload, request.expectedVersion)
      if (commandType === 'Calibration.Save')
        this.applyCalibration(request.payload as CalibrationSavePayload, request.expectedVersion)
      let stationError: string | null = null
      if (commandType === 'Station.Register' || commandType === 'Station.UpdateConfig')
        stationError = this.updateStation(
          commandType,
          request.payload as StationConfigPayload,
          request.expectedVersion,
        )
      if (commandType === 'Station.SetPalletPresence')
        stationError = this.setStationPresence(
          request.payload as { palletStationId: string; isPalletPresent: boolean },
          request.expectedVersion,
        )
      if (commandType === 'Pallet.StartCycle')
        stationError = this.startPalletCycle(
          request.payload as PalletStartCyclePayload,
          request.commandId,
          request.expectedVersion,
        )
      if (commandType === 'Pallet.RequestClear' || commandType === 'Pallet.ConfirmCleared')
        stationError = this.clearPalletCycle(commandType, request)
      status.state = stationError ? 'Failed' : 'Completed'
      status.failureCode = stationError ? 'StationUpdateRejected' : null
      status.failureDetail = stationError
      status.version += 1
      status.updatedAt = timestamp
      projection.state = status.state
      projection.failureCode = status.failureCode
      projection.failureDetail = status.failureDetail
      projection.version = status.version
      projection.updatedAt = status.updatedAt
      this.state.emitCommand(projection)
    }, 20)
    return Promise.resolve(receipt)
  }

  get(commandId: string): Promise<CommandStatus> {
    const status = this.statuses.get(commandId)
    if (!status) return Promise.reject(new Error(`Unknown command ${commandId}`))
    return Promise.resolve(status)
  }

  private updateStation(
    type: 'Station.Register' | 'Station.UpdateConfig',
    payload: StationConfigPayload,
    expectedVersion?: number,
  ): string | null {
    const id = payload.palletStationId.trim().toUpperCase()
    const station = this.state.stations.find((item) => item.palletStationId === id)
    let palletBinding = station?.pallet ?? null
    if (payload.palletId) {
      const foundPallet = pallets.find((p) => p.id === payload.palletId && p.status === 'Active')
      if (!foundPallet) return '所选托盘不存在或未启用，请在「托盘管理」中启用后再关联。'
      palletBinding = {
        palletId: foundPallet.id,
        code: foundPallet.code,
        name: foundPallet.name,
        area: foundPallet.area,
        lengthMm: foundPallet.lengthMm,
        widthMm: foundPallet.widthMm,
        heightMm: foundPallet.heightMm,
        maxLoadKg: foundPallet.maxLoadKg,
      }
    } else if (payload.palletId === null) {
      palletBinding = null
    }
    if (type === 'Station.Register') {
      if (station || !/^[A-Z0-9_-]{1,32}$/.test(id)) return '工位号已使用或格式不正确。'
      const created: PalletStation = {
        ...payload,
        palletStationId: id,
        state: 'Empty',
        stateVersion: 1,
        plcIndex: null,
        isPalletPresent: false,
        createdAt: timestamp,
        updatedAt: timestamp,
        currentCycle: null,
        blockedReason: null,
        pallet: palletBinding,
      }
      this.state.stations.push(created)
      this.state.emitStation(created)
      return null
    }
    if (!station || station.stateVersion !== expectedVersion || station.state !== 'Empty')
      return '工位状态已变化，请刷新。'
    Object.assign(station, payload, {
      palletStationId: id,
      pallet: palletBinding,
      stateVersion: station.stateVersion + 1,
    })
    this.state.emitStation(station)
    return null
  }

  private setStationPresence(
    payload: { palletStationId: string; isPalletPresent: boolean; palletId?: string | null },
    expectedVersion?: number,
  ): string | null {
    const station = this.state.stations.find((item) => item.palletStationId === payload.palletStationId)
    if (!station || station.stateVersion !== expectedVersion || station.state !== 'Empty')
      return '工位状态已变化，请刷新。'
    if (payload.palletId) {
      const foundPallet = pallets.find((p) => p.id === payload.palletId && p.status === 'Active')
      if (!foundPallet) return '所选托盘不存在或未启用，请在「托盘管理」中启用后再关联。'
      station.pallet = {
        palletId: foundPallet.id,
        code: foundPallet.code,
        name: foundPallet.name,
        area: foundPallet.area,
        lengthMm: foundPallet.lengthMm,
        widthMm: foundPallet.widthMm,
        heightMm: foundPallet.heightMm,
        maxLoadKg: foundPallet.maxLoadKg,
      }
    }
    station.isPalletPresent = payload.isPalletPresent
    station.observedPalletPresent = payload.isPalletPresent
    station.stateVersion += 1
    this.state.emitStation(station)
    return null
  }

  private startPalletCycle(
    payload: PalletStartCyclePayload,
    id: string,
    expectedVersion?: number,
  ): string | null {
    const station = this.state.stations.find((item) => item.palletStationId === payload.palletStationId)
    if (!station || station.stateVersion !== expectedVersion || station.state !== 'Empty')
      return '工位状态已变化，请刷新。'
    if (!station.isEnabled || !station.isPalletPresent) return '请启用工位并确认空托盘在位。'
    const resolvedPalletId = payload.palletId || station.pallet?.palletId
    const selectedPallet = resolvedPalletId
      ? pallets.find((p) => p.id === resolvedPalletId && p.status === 'Active')
      : undefined
    if (!selectedPallet) return '开工前必须从「托盘管理」中选中一个启用状态的托盘。'
    station.pallet = {
      palletId: selectedPallet.id,
      code: selectedPallet.code,
      name: selectedPallet.name,
      area: selectedPallet.area,
      lengthMm: selectedPallet.lengthMm,
      widthMm: selectedPallet.widthMm,
      heightMm: selectedPallet.heightMm,
      maxLoadKg: selectedPallet.maxLoadKg,
    }
    const code = payload.finishedMaterialCode.trim().toUpperCase()
    if (station.dispatchMode === 'Locked' && station.lockedMaterialCode?.toUpperCase() !== code)
      return '请选择工位锁定的成品。'

    const recipe = recipeVersions.find(
      (item) => item.id === 'SIM-RCP-001-V1' && item.lifecycle === 'Published',
    )
    const summary = recipes.find((item) => item.id === recipe?.id)
    const material = materials.find((item) => item.id === recipe?.finishedMaterialId && item.code === code)
    const carton = materials.find((item) => item.id === recipe?.packagingMaterialId)
    const dimensions = carton?.dimensionsMm
    if (!recipe || !summary?.contentHash || !material || !carton || !dimensions)
      return '未找到该成品的模拟配方，请使用模拟成品 SIM-FG-001。'
    const positions = recipe.patterns.flatMap((pattern) =>
      pattern.placements.map((box) => ({
        ...box,
        globalSequence: box.sequence,
        layerSequence: box.sequence,
        layerNumber: 1,
        zMm: 0,
      })),
    )
    const nowDate = new Date()
    const now = nowDate.toISOString()
    const businessDate = formatLocalBusinessDate(nowDate)
    const seq =
      this.state.completedCycles.length + this.state.stations.filter((s) => s.currentCycle).length + 1
    const documentNo = `PO${businessDate.replaceAll('-', '')}${String(seq).padStart(4, '0')}`
    station.currentCycle = {
      palletCycleId: id,
      palletStationId: station.palletStationId,
      documentNo,
      businessDate,
      palletId: selectedPallet.id,
      palletCode: selectedPallet.code,
      palletName: selectedPallet.name,
      palletLengthMm: selectedPallet.lengthMm,
      palletWidthMm: selectedPallet.widthMm,
      palletHeightMm: selectedPallet.heightMm,
      palletMaxLoadKg: selectedPallet.maxLoadKg,
      finishedMaterialCode: material.code,
      finishedMaterialName: material.name,
      recipeVersionId: recipe.id,
      recipe: {
        recipeVersionId: recipe.id,
        recipeId: recipe.recipeId,
        recipeRevision: recipe.revision,
        recipeVersion: recipe.version,
        recipeCode: recipe.code,
        recipeName: recipe.name,
        finishedMaterialId: material.id,
        finishedMaterialCode: material.code,
        finishedMaterialVersion: material.version,
        packagingMaterialId: carton.id,
        packagingMaterialCode: carton.code,
        packagingMaterialVersion: carton.version,
        packagingMaterialLengthMm: dimensions.length,
        packagingMaterialWidthMm: dimensions.width,
        packagingMaterialHeightMm: dimensions.height,
        nominalPackedUnitWeightKg: recipe.nominalPackedUnitWeightKg,
        layerCount: summary.layerCount,
        totalBoxes: summary.totalBoxes,
        contentHash: summary.contentHash,
        ruleSetVersion: 'Simulator',
        positions,
      },
      status: 'Active',
      totalPlacedCount: 0,
      currentLayer: 1,
      currentLayerCount: 0,
      placements: [],
      startedBy: '模拟操作员',
      clearReason: null,
      clearedBy: null,
      clearDeviceResult: null,
      version: 1,
      startedAt: now,
      updatedAt: now,
      endedAt: null,
      clearedAt: null,
    }
    station.state = 'Active'
    station.stateVersion += 1
    station.updatedAt = now
    this.state.emitStation(station)
    return null
  }

  private clearPalletCycle(
    commandType: 'Pallet.RequestClear' | 'Pallet.ConfirmCleared',
    request: CommandRequest<unknown>,
  ): string | null {
    const payload = request.payload as PalletConfirmClearedPayload
    const station = this.state.stations.find((item) => item.palletStationId === payload.palletStationId)
    const cycle = station?.currentCycle
    if (!station || !cycle || station.stateVersion !== request.expectedVersion)
      return '工位状态已变化，请刷新。'
    const now = new Date().toISOString()
    if (commandType === 'Pallet.RequestClear') {
      if ((station.state !== 'Active' && station.state !== 'Full') || !request.reason?.trim())
        return '请核对工位状态并填写清线原因。'
      cycle.clearReason = request.reason.trim()
      if (cycle.status === 'Active') cycle.status = 'Clearing'
      station.state = 'Clearing'
    } else {
      if (station.state !== 'Clearing' || !payload.physicalPalletAbsentConfirmed || !payload.plcResult.trim())
        return '请确认原托盘已移走后再清线。'
      // 路线 A 下 20 个工位均绑定 PLC 索引（PLC 20 点托盘感应），
      // 因此不能以「有 PLC 绑定」为由拒绝离位确认；这里只要求携带操作员对
      // 设备动作结果的回执（plcResult），与实际现场语义一致。
      if (station.plcIndex !== null && !payload.plcResult.trim()) {
        return '请填写设备动作结果后再确认离位。'
      }
      cycle.status = cycle.status === 'Completed' ? 'Completed' : 'ForceEnded'
      cycle.endedAt ??= now
      cycle.clearedAt = now
      cycle.clearedBy = '模拟操作员'
      cycle.clearDeviceResult = payload.plcResult
      station.state = 'Empty'
      station.isPalletPresent = false
    }
    station.stateVersion += 1
    station.updatedAt = now
    cycle.version += 1
    cycle.updatedAt = now
    if (commandType === 'Pallet.ConfirmCleared') {
      this.state.completedCycles.unshift(structuredClone(cycle))
      station.currentCycle = null
    }
    this.state.emitStation(station)
    return null
  }

  private applyCalibration(payload: CalibrationSavePayload, expectedVersion: number | undefined): void {
    if (payload.targetType === 'Station') {
      const station = simulatedStations.find((s) => s.stationId === payload.targetId)
      if (!station) return
      if (expectedVersion !== undefined && station.version !== expectedVersion) return
      station.originX = payload.x
      station.originY = payload.y
      station.originZ = payload.z
      station.originR = payload.r
      station.version += 1
      station.updatedAt = timestamp
      station.updatedBy = '操作员'
      if (payload.notes !== undefined) station.notes = payload.notes
    } else {
      const pickPoint = simulatedPickPoints.find((p) => p.area === payload.targetId)
      if (!pickPoint) return
      if (expectedVersion !== undefined && pickPoint.version !== expectedVersion) return
      pickPoint.pickX = payload.x
      pickPoint.pickY = payload.y
      pickPoint.pickZ = payload.z
      pickPoint.pickR = payload.r
      pickPoint.version += 1
      pickPoint.updatedAt = timestamp
      pickPoint.updatedBy = '操作员'
      if (payload.notes !== undefined) pickPoint.notes = payload.notes
    }
  }

  private applyMaterial(payload: MaterialSavePayload, expectedVersion: number | undefined): void {
    const existing = payload.materialId
      ? materials.find((material) => material.id === payload.materialId)
      : undefined
    if (existing && existing.version !== expectedVersion) return
    const model: Material = {
      id: existing?.id ?? `SIM-MAT-${String(materials.length + 1).padStart(3, '0')}`,
      version: (existing?.version ?? 0) + 1,
      code: payload.code.trim().toUpperCase(),
      name: payload.name.trim(),
      spec: payload.spec !== undefined ? payload.spec : (existing?.spec ?? null),
      kind: payload.kind,
      status: payload.status,
      dimensionsMm: payload.kind === 'Packaging' ? packagingDimensions(payload) : null,
      lengthMm: payload.lengthMm,
      widthMm: payload.widthMm,
      heightMm: payload.heightMm,
      unitOfMeasure: payload.unitOfMeasure.trim(),
      barcode: payload.barcode?.trim() || null,
      gtin: payload.gtin?.trim() || null,
      tareWeightKg: payload.kind === 'Packaging' ? payload.tareWeightKg : null,
      labelFace: payload.kind === 'Packaging' ? (payload.labelFace ?? 'Right') : null,
      enabledForPalletizing: false,
      palletizingEligibility: ineligible('MaterialPalletizingNotEnabled'),
      notes: payload.notes?.trim() || null,
      createdAt: existing?.createdAt ?? timestamp,
      updatedAt: timestamp,
    }
    if (existing) Object.assign(existing, model)
    else materials.push(model)
  }

  private deleteMaterial(payload: MaterialDeletePayload, expectedVersion: number | undefined): void {
    const index = materials.findIndex((material) => material.id === payload.materialId)
    if (index >= 0) {
      const existing = materials[index]
      if (!existing) return
      if (expectedVersion !== undefined && existing.version !== expectedVersion) return
      materials.splice(index, 1)
    }
  }

  private applyPallet(payload: PalletSavePayload, expectedVersion: number | undefined): void {
    const existing = payload.palletId ? pallets.find((item) => item.id === payload.palletId) : undefined
    if (existing && existing.version !== expectedVersion) return
    const dimensionsMm =
      payload.lengthMm !== null && payload.widthMm !== null && payload.heightMm !== null
        ? { length: payload.lengthMm, width: payload.widthMm, height: payload.heightMm }
        : null
    const model: Pallet = {
      id: existing?.id ?? `00000000-0000-0000-0000-0000000002${String(pallets.length + 1).padStart(2, '0')}`,
      version: (existing?.version ?? 0) + 1,
      code: payload.code.trim().toUpperCase(),
      name: payload.name.trim(),
      area: payload.area.trim().toUpperCase(),
      status: payload.status,
      dimensionsMm,
      lengthMm: payload.lengthMm,
      widthMm: payload.widthMm,
      heightMm: payload.heightMm,
      maxStackHeightMm: payload.maxStackHeightMm,
      maxLoadKg: payload.maxLoadKg,
      notes: payload.notes?.trim() || null,
      createdAt: existing?.createdAt ?? timestamp,
      updatedAt: timestamp,
    }
    if (existing) Object.assign(existing, model)
    else pallets.push(model)
  }

  private deletePallet(payload: PalletDeletePayload, expectedVersion: number | undefined): void {
    const index = pallets.findIndex((item) => item.id === payload.palletId)
    if (index >= 0) {
      const existing = pallets[index]
      if (!existing) return
      if (expectedVersion !== undefined && existing.version !== expectedVersion) return
      pallets.splice(index, 1)
    }
  }

  private applyCapabilityDraft(
    payload: CapabilitySaveDraftPayload,
    reason: string | undefined,
    expectedVersion: number | undefined,
  ): void {
    const existing = payload.profileId
      ? capabilityProfiles.find((profile) => profile.id === payload.profileId)
      : undefined
    if (existing && existing.version !== expectedVersion) return
    const revision =
      existing?.revision ??
      Math.max(
        0,
        ...capabilityProfiles
          .filter((profile) => profile.scope === payload.scope)
          .map((profile) => profile.revision),
      ) + 1
    const active = capabilityProfiles.find(
      (profile) => profile.scope === payload.scope && profile.lifecycle === 'Active',
    )
    const model: CapabilityProfile = {
      id: existing?.id ?? `SIM-CAP-${payload.scope}-${String(revision).padStart(3, '0')}`,
      version: (existing?.version ?? 0) + 1,
      scope: payload.scope,
      revision,
      dimensionPolicy: payload.dimensionPolicy,
      lengthMm: { minimum: payload.minLengthMm, maximum: payload.maxLengthMm },
      widthMm: { minimum: payload.minWidthMm, maximum: payload.maxWidthMm },
      heightMm: { minimum: payload.minHeightMm, maximum: payload.maxHeightMm },
      lifecycle: 'Draft',
      basedOnProfileId: existing?.basedOnProfileId ?? active?.id ?? null,
      basedOnVersion: existing?.basedOnVersion ?? active?.version ?? null,
      reason: reason?.trim() || 'Simulator test change',
      createdBy: existing?.createdBy ?? 'sim-user',
      activatedBy: null,
      createdAt: existing?.createdAt ?? timestamp,
      updatedAt: timestamp,
      activatedAt: null,
      supersededAt: null,
    }
    if (existing) Object.assign(existing, model)
    else capabilityProfiles.push(model)
  }

  private activateCapability(payload: CapabilityActivatePayload, expectedVersion: number | undefined): void {
    const draft = capabilityProfiles.find((profile) => profile.id === payload.profileId)
    if (!draft || draft.version !== expectedVersion || draft.lifecycle !== 'Draft') return
    const previous = capabilityProfiles.find(
      (profile) => profile.scope === draft.scope && profile.lifecycle === 'Active',
    )
    if (previous) {
      previous.lifecycle = 'Superseded'
      previous.version += 1
      previous.supersededAt = timestamp
      previous.updatedAt = timestamp
    }
    draft.lifecycle = 'Active'
    draft.version += 1
    draft.activatedBy = 'sim-user'
    draft.activatedAt = timestamp
    draft.updatedAt = timestamp
  }
}

function palletCycleSummary(cycle: PalletCycle): PalletCycle {
  return { ...cycle, recipe: { ...cycle.recipe, positions: [] }, placements: [] }
}

function packagingDimensions(payload: MaterialSavePayload): Material['dimensionsMm'] {
  if (payload.lengthMm === null || payload.widthMm === null || payload.heightMm === null) {
    throw new Error('Simulator Material Contract requires Packaging dimensions.')
  }
  return { length: payload.lengthMm, width: payload.widthMm, height: payload.heightMm }
}

function ineligible(code: string): Material['palletizingEligibility'] {
  return {
    eligible: false,
    code,
    disabledReason: code,
    capabilityProfileId: null,
    capabilityRevision: null,
    capabilityVersion: null,
  }
}

export function createSimulatorServices(): AppServices {
  const state = new SimulatorState()
  const auth = new SimulatorAuth(state)
  const query = new SimulatorQuery(state)
  setDictQueryPort(query)
  setDeviceHealthQueryPort(query)
  setSubscriptionQueryClient(query)
  const commands = new SimulatorCommands(state)
  const realtime = new SimulatorRealtime(state)
  return { auth, query, commands, realtime, coordinator: new RealtimeCoordinator(query, realtime) }
}
