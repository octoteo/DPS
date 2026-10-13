import type { AuthPort } from '@/api/auth-client'
import type { CommandPort } from '@/api/command-client'
import type { QueryPort, DeviceLedgerPageRequest } from '@/api/query-client'
import type { AppServices } from '@/app/services'
import { RECIPE_TEMPLATES } from '@/modules/recipes/recipe-templates'
import { optimizeLabelsOutward, validateLayerGeometry } from '@/modules/recipes/geometry-rules'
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
import type { RuntimeObservability } from '@/contracts/observability'
import type {
  CapabilityActivatePayload,
  CapabilityOverview,
  CapabilityProfile,
  CapabilitySaveDraftPayload,
  AutoLayoutResponse,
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
import type { BootstrapResponse, CommandProjection, RuntimeSnapshot } from '@/contracts/runtime'
import type {
  Batch,
  BatchSummary,
  BoxFlow,
  ControlLeaseState,
  PalletStation,
  RecoveryCasePage,
  DeploymentSettings,
  DictSnapshotResponse,
  DictTypesResponse,
  DeviceLedgerItem,
  DeviceLedgerPageResponse,
  DeviceProfilesResponse,
  DeviceDiagnosticsResponse,
  SystemConfigs,
  SystemRoles,
  SystemUsers,
  TraceDetail,
} from '@/contracts/production'
import { setDictQueryPort } from '@/stores/dict.store'
import { setDeviceHealthQueryPort } from '@/stores/device-health.store'
import { RealtimeEnvelopeSchema, RuntimeSnapshotSchema } from '@/contracts/schemas'
import type { CommandType } from '@/security/command-gates'
import { PERMISSIONS } from '@/security/permissions'
import { RealtimeCoordinator } from '@/realtime/realtime-coordinator'
import type { RealtimeHandlers, RealtimePort } from '@/realtime/realtime-port'

const epoch = 'SIM-EPOCH-0001'
const timestamp = '2026-01-01T00:00:00.000Z'
const permissions = [
  PERMISSIONS.productionRead,
  PERMISSIONS.materialRead,
  PERMISSIONS.materialEdit,
  PERMISSIONS.recipeRead,
  PERMISSIONS.recipeEdit,
  PERMISSIONS.recipePublish,
  PERMISSIONS.palletRead,
  PERMISSIONS.palletChange,
  PERMISSIONS.batchRead,
  PERMISSIONS.deviceRead,
  PERMISSIONS.deviceDebug,
  PERMISSIONS.alarmRead,
  PERMISSIONS.traceRead,
  PERMISSIONS.reportRead,
  PERMISSIONS.auditRead,
  PERMISSIONS.systemRead,
  PERMISSIONS.systemConfigure,
  PERMISSIONS.capabilityActivate,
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
    maxLoadKg: null,
    notes: null,
    createdAt: timestamp,
    updatedAt: timestamp,
  }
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
    name: '450D 瓦楞纸箱',
    spec: '450*320*260mm',
    kind: 'Packaging',
    status: 'Active',
    dimensionsMm: { length: 450, width: 320, height: 260 },
    lengthMm: 450,
    widthMm: 320,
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
    id: 'SIM-RCP-STD-INTERLOCK-V1',
    recipeId: 'SIM-RCP-STD-INTERLOCK',
    revision: 1,
    version: 1,
    code: 'RCP-STD-INTERLOCK',
    name: '标准砖砌交错垛模板',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'PKG-LINE',
    layerCount: 4,
    boxesPerLayer: 10,
    totalBoxes: 40,
    nominalPackedUnitWeightKg: 20,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-std-interlock',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-PINWHEEL-V1',
    recipeId: 'SIM-RCP-PINWHEEL-01',
    revision: 1,
    version: 1,
    code: 'RCP-PINWHEEL-01',
    name: '长箱正交矩阵垛模板',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'PACK-H',
    layerCount: 4,
    boxesPerLayer: 10,
    totalBoxes: 40,
    nominalPackedUnitWeightKg: 12,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-pinwheel',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-HEAVY-LOAD-V1',
    recipeId: 'SIM-RCP-HEAVY-LOAD',
    revision: 1,
    version: 1,
    code: 'RCP-HEAVY-LOAD',
    name: '重载大件对齐垛模板',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'XMSU7BZ',
    layerCount: 3,
    boxesPerLayer: 4,
    totalBoxes: 12,
    nominalPackedUnitWeightKg: 25,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-heavy-load',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-VOL-INTERLOCK-V1',
    recipeId: 'SIM-RCP-VOL-INTERLOCK',
    revision: 1,
    version: 1,
    code: 'RCP-VOL-INTERLOCK',
    name: '高容积交替互锁垛模板',
    lifecycle: 'Published',
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialCode: 'XMSU8BZ',
    layerCount: 4,
    boxesPerLayer: 8,
    totalBoxes: 32,
    nominalPackedUnitWeightKg: 15,
    productionEligibility: { status: 'Eligible', reasonCodes: [] },
    contentHash: 'sim-hash-vol-interlock',
    updatedAt: timestamp,
  },
  {
    id: 'SIM-RCP-BASE-A-V1',
    recipeId: 'SIM-RCP-BASE-A',
    revision: 1,
    version: 1,
    code: 'RCP-BASE-A',
    name: '基线A-550×410×380 (30箱/5层)',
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
    name: '基线B-420×285×330 (54箱/6层)',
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
    name: '基线C-523×275×315 (60箱/6层)',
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
    name: '基线D-540×360×465 (28箱/4层)',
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
    name: '基线E-540×360×425 (35箱/5层)',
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
    name: '基线F-693×455×525 (20箱/4层)',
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
    name: '基线G-693×455×425 (25箱/5层)',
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
    name: '基线H-500×240×210 (120箱/10层)',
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
    name: '基线I-615×375×520 (24箱/4层)',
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
    name: '基线J-450×370×455 (36箱/4层)',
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
    name: '基线K-693×455×455 (20箱/4层)',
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
    name: '基线L-693×455×500 (20箱/4层)',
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
    id: 'SIM-RCP-STD-INTERLOCK-V1',
    recipeId: 'SIM-RCP-STD-INTERLOCK',
    revision: 1,
    version: 1,
    code: 'RCP-STD-INTERLOCK',
    name: '标准砖砌交错垛模板',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 20,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-STD-1',
            sequence: 1,
            xMm: 200,
            yMm: 150,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-STD-2',
            sequence: 2,
            xMm: 600,
            yMm: 150,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-STD-3',
            sequence: 3,
            xMm: 1000,
            yMm: 150,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-STD-4',
            sequence: 4,
            xMm: 200,
            yMm: 450,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-STD-5',
            sequence: 5,
            xMm: 600,
            yMm: 450,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-STD-6',
            sequence: 6,
            xMm: 1000,
            yMm: 450,
            rotation: 'Deg0',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-STD-7',
            sequence: 7,
            xMm: 150,
            yMm: 800,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-STD-8',
            sequence: 8,
            xMm: 450,
            yMm: 800,
            rotation: 'Deg90',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-STD-9',
            sequence: 9,
            xMm: 750,
            yMm: 800,
            rotation: 'Deg90',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-STD-10',
            sequence: 10,
            xMm: 1050,
            yMm: 800,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
        ],
      },
    ],
    layerRule: {
      kind: 'Alternating',
      primaryPatternKey: 'A',
      alternatePatternKey: 'A',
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
    id: 'SIM-RCP-PINWHEEL-V1',
    recipeId: 'SIM-RCP-PINWHEEL-01',
    revision: 1,
    version: 1,
    code: 'RCP-PINWHEEL-01',
    name: '长箱正交矩阵垛模板',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 12,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-PIN-1',
            sequence: 1,
            xMm: 120,
            yMm: 250,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-PIN-2',
            sequence: 2,
            xMm: 360,
            yMm: 250,
            rotation: 'Deg90',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-PIN-3',
            sequence: 3,
            xMm: 600,
            yMm: 250,
            rotation: 'Deg90',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-PIN-4',
            sequence: 4,
            xMm: 840,
            yMm: 250,
            rotation: 'Deg90',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-PIN-5',
            sequence: 5,
            xMm: 1080,
            yMm: 250,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-PIN-6',
            sequence: 6,
            xMm: 120,
            yMm: 750,
            rotation: 'Deg90',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-PIN-7',
            sequence: 7,
            xMm: 360,
            yMm: 750,
            rotation: 'Deg90',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-PIN-8',
            sequence: 8,
            xMm: 600,
            yMm: 750,
            rotation: 'Deg90',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-PIN-9',
            sequence: 9,
            xMm: 840,
            yMm: 750,
            rotation: 'Deg90',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-PIN-10',
            sequence: 10,
            xMm: 1080,
            yMm: 750,
            rotation: 'Deg90',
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
    id: 'SIM-RCP-HEAVY-LOAD-V1',
    recipeId: 'SIM-RCP-HEAVY-LOAD',
    revision: 1,
    version: 1,
    code: 'RCP-HEAVY-LOAD',
    name: '重载大件对齐垛模板',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 25,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-HVY-1',
            sequence: 1,
            xMm: 325,
            yMm: 295,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-HVY-2',
            sequence: 2,
            xMm: 875,
            yMm: 295,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-HVY-3',
            sequence: 3,
            xMm: 325,
            yMm: 705,
            rotation: 'Deg0',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-HVY-4',
            sequence: 4,
            xMm: 875,
            yMm: 705,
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
      layerCount: 3,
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
    id: 'SIM-RCP-VOL-INTERLOCK-V1',
    recipeId: 'SIM-RCP-VOL-INTERLOCK',
    revision: 1,
    version: 1,
    code: 'RCP-VOL-INTERLOCK',
    name: '高容积交替互锁垛模板',
    lifecycle: 'Published',
    finishedMaterialId: 'SIM-MAT-FG-001',
    packagingMaterialId: 'SIM-MAT-PKG-001',
    nominalPackedUnitWeightKg: 15,
    patterns: [
      {
        key: 'A',
        placements: [
          {
            placementId: 'SIM-PLC-VOL-1',
            sequence: 1,
            xMm: 250,
            yMm: 180,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-VOL-2',
            sequence: 2,
            xMm: 670,
            yMm: 180,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-VOL-3',
            sequence: 3,
            xMm: 1030,
            yMm: 250,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-VOL-4',
            sequence: 4,
            xMm: 250,
            yMm: 465,
            rotation: 'Deg0',
            labelFace: 'Left',
          },
          {
            placementId: 'SIM-PLC-VOL-5',
            sequence: 5,
            xMm: 670,
            yMm: 465,
            rotation: 'Deg0',
            labelFace: 'Front',
          },
          {
            placementId: 'SIM-PLC-VOL-6',
            sequence: 6,
            xMm: 1030,
            yMm: 670,
            rotation: 'Deg90',
            labelFace: 'Right',
          },
          {
            placementId: 'SIM-PLC-VOL-7',
            sequence: 7,
            xMm: 250,
            yMm: 750,
            rotation: 'Deg0',
            labelFace: 'Back',
          },
          {
            placementId: 'SIM-PLC-VOL-8',
            sequence: 8,
            xMm: 670,
            yMm: 750,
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

class SimulatorState {
  readonly snapshot = initialSnapshot()
  authenticated = true
  locked = false
  recentReauthenticationUntil: string | null = null
  handlers: RealtimeHandlers | null = null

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
    this.state.recentReauthenticationUntil = '2026-01-01T00:05:00.000Z'
    return Promise.resolve({ validUntil: this.state.recentReauthenticationUntil })
  }
}

class SimulatorQuery implements QueryPort {
  constructor(private readonly state: SimulatorState) {}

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
      productionBatchCount: 0,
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
    const gap = request.gapMm ?? 0
    const columns = Math.floor((1400 + gap) / (dimensions.length + gap))
    const rows = Math.floor((1200 + gap) / (dimensions.width + gap))
    const count = request.targetBoxesPerLayer ?? columns * rows
    if (gap < 0 || count < 1 || count > columns * rows)
      return Promise.reject(new Error('当前箱数与间隙约束下没有可用模拟候选'))
    const placements = optimizeLabelsOutward(
      Array.from({ length: count }, (_, index) => ({
        placementId: `SIM-CANDIDATE-${String(index)}`,
        sequence: index + 1,
        xMm: dimensions.length / 2 + (index % columns) * (dimensions.length + gap),
        yMm: dimensions.width / 2 + Math.floor(index / columns) * (dimensions.width + gap),
        rotation: 'Deg0',
        labelFace: packaging.labelFace ?? request.labelFace ?? 'Front',
      })),
      dimensions,
    )
    const validation = validateLayerGeometry({ key: 'GRID-0', placements }, dimensions, 1, null, {
      pallet: { length: 1400, width: 1200 },
      boxGapMm: gap,
    })
    if (validation.outOfBoundsIds.size || validation.overlappingIds.size || validation.inwardLabelIds.size)
      return Promise.reject(new Error('模拟候选未满足边界、间隙或标签规则'))
    return Promise.resolve({
      packagingMaterialId: packaging.id,
      packagingMaterialVersion: packaging.version,
      candidates: [
        {
          key: 'GRID-0',
          boxCount: count,
          placements,
        },
      ],
    })
  }

  batches(): Promise<PagedResult<BatchSummary>> {
    return Promise.resolve({ items: [], page: 1, pageSize: 50, total: 0 })
  }

  batch(): Promise<Batch> {
    return Promise.reject(new Error('BatchNotFound'))
  }

  boxFlows(): Promise<PagedResult<BoxFlow>> {
    return Promise.resolve({ items: [], page: 1, pageSize: 50, total: 0 })
  }

  boxFlow(): Promise<BoxFlow> {
    return Promise.reject(new Error('BoxFlowNotFound'))
  }

  palletStations(): Promise<PalletStation[]> {
    return Promise.resolve(
      Array.from({ length: 20 }, (_, index) => {
        const stationNumber = String(index + 1).padStart(2, '0')
        return {
          palletStationId: `P${stationNumber}`,
          state: 'Empty' as const,
          stateVersion: 1,
          currentCycle: null,
          blockedReason: null,
          createdAt: timestamp,
          updatedAt: timestamp,
        }
      }),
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
      apiContractVersion: '2.1.0-candidate',
      realtimeContractVersion: '2.1.0-candidate',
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
    return this.palletStations().then((items) => {
      const station = items.find((item) => item.palletStationId === palletStationId)
      if (!station) throw new Error('PalletStationNotFound')
      return station
    })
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
      status.state = 'Completed'
      status.version += 1
      status.updatedAt = timestamp
      projection.state = 'Completed'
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
  const commands = new SimulatorCommands(state)
  const realtime = new SimulatorRealtime(state)
  return { auth, query, commands, realtime, coordinator: new RealtimeCoordinator(query, realtime) }
}
