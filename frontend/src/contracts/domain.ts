import type { DataQuality, VersionedEntity } from './common'

export type MaterialKind = 'FinishedGoods' | 'Packaging'
export type MaterialStatus = 'Active' | 'Inactive' | 'NeedsMapping'

export interface Material extends VersionedEntity {
  code: string
  name: string
  spec?: string | null | undefined
  kind: MaterialKind
  status: MaterialStatus
  dimensionsMm: { length: number; width: number; height: number } | null
  lengthMm?: number | null | undefined
  widthMm?: number | null | undefined
  heightMm?: number | null | undefined
  unitOfMeasure: string
  barcode: string | null
  gtin: string | null
  tareWeightKg: number | null
  enabledForPalletizing: boolean
  labelFace?: 'Front' | 'Back' | 'Left' | 'Right' | null | undefined
  palletizingEligibility: {
    eligible: boolean
    code: string | null
    disabledReason: string | null
    capabilityProfileId: string | null
    capabilityRevision: number | null
    capabilityVersion: number | null
  }
  notes: string | null
  createdAt: string
  updatedAt: string
}

export interface MaterialSavePayload {
  materialId: string | null
  code: string
  name: string
  spec?: string | null | undefined
  kind: MaterialKind
  status: Material['status']
  lengthMm: number | null
  widthMm: number | null
  heightMm: number | null
  unitOfMeasure: string
  barcode: string | null
  gtin: string | null
  tareWeightKg: number | null
  enabledForPalletizing: boolean
  notes: string | null
  labelFace: 'Front' | 'Back' | 'Left' | 'Right' | null
}

export interface MaterialDeletePayload {
  materialId: string
}

export interface MaterialRecipeUsage {
  recipeVersionId: string
  recipeId: string
  recipeCode: string
  recipeName: string
  revision: number
  lifecycle: string
  version: number
}

export interface MaterialRecipeUsagePage {
  items: MaterialRecipeUsage[]
  page: number
  pageSize: number
  total: number
}

export interface MaterialDetail {
  material: Material
  recipeUsageCount: number
  recentRecipeUsages: MaterialRecipeUsage[]
  palletCycleCount: number
}

export type PalletStatus = 'Active' | 'Inactive'

export interface Pallet extends VersionedEntity {
  code: string
  name: string
  area: string
  status: PalletStatus
  dimensionsMm: { length: number; width: number; height: number } | null
  lengthMm: number | null
  widthMm: number | null
  heightMm: number | null
  /** 码垛总高上限（托盘 + 全部箱体），区别于 heightMm（托盘本体厚度）。 */
  maxStackHeightMm: number | null
  maxLoadKg: number | null
  notes: string | null
  createdAt: string
  updatedAt: string
}

export interface PalletSavePayload {
  palletId: string | null
  code: string
  name: string
  area: string
  status: PalletStatus
  lengthMm: number | null
  widthMm: number | null
  heightMm: number | null
  /** 码垛总高上限（mm）；启用托盘必填，停用可空。 */
  maxStackHeightMm: number | null
  maxLoadKg: number | null
  notes: string | null
}

export interface PalletDeletePayload {
  palletId: string
}

export type CapabilityScope = 'Mechanical' | 'Operational'
export type DimensionPolicy = 'NormalizedHorizontalSides' | 'AxisLocked'
export type CapabilityLifecycle = 'Draft' | 'Active' | 'Superseded'

export interface CapabilityProfile extends VersionedEntity {
  scope: CapabilityScope
  revision: number
  dimensionPolicy: DimensionPolicy
  lengthMm: { minimum: number; maximum: number }
  widthMm: { minimum: number; maximum: number }
  heightMm: { minimum: number; maximum: number }
  lifecycle: CapabilityLifecycle
  basedOnProfileId: string | null
  basedOnVersion: number | null
  reason: string
  createdBy: string
  activatedBy: string | null
  createdAt: string
  updatedAt: string
  activatedAt: string | null
  supersededAt: string | null
}

export interface CapabilityImpact {
  affectedPackagingMaterialCount: number
  affectedPublishedRecipeCount: number
  recipeEligibilityIntegrationAvailable: boolean
  disabledReasons: string[]
}

export interface CapabilityOverview {
  activeMechanical: CapabilityProfile | null
  activeOperational: CapabilityProfile | null
  profiles: CapabilityProfile[]
  impact: CapabilityImpact
}

export interface CapabilitySaveDraftPayload {
  profileId: string | null
  scope: CapabilityScope
  dimensionPolicy: DimensionPolicy
  minLengthMm: number
  maxLengthMm: number
  minWidthMm: number
  maxWidthMm: number
  minHeightMm: number
  maxHeightMm: number
}

export interface CapabilityActivatePayload {
  profileId: string
}

export type RecipeLifecycle =
  'Draft' | 'ReviewReady' | 'Approved' | 'Published' | 'NeedsRevalidation' | 'Disabled'
export type LayerRuleKind = 'SinglePatternRepeat' | 'Alternating'
export type BoxRotation = 'Deg0' | 'Deg90' | 'Deg180' | 'Deg270'
export type RecipeValidationSeverity = 'Blocking' | 'Warning' | 'NotEvaluated'
export type ProductionEligibilityStatus = 'Eligible' | 'Ineligible' | 'NotEvaluated'

export interface BoxPlacement {
  placementId: string
  sequence: number
  xMm: number
  yMm: number
  rotation: BoxRotation
  labelFace: string
}

export interface LayerPattern {
  key: string
  placements: BoxPlacement[]
}

export interface LayerRule {
  kind: LayerRuleKind
  primaryPatternKey: string
  alternatePatternKey: string | null
  layerCount: number
}

export interface RecipeSaveDraftPayload {
  recipeVersionId: string | null
  recipeId: string | null
  lifecycle: RecipeLifecycle
  code: string
  name: string
  finishedMaterialId: string
  packagingMaterialId: string
  nominalPackedUnitWeightKg: number | null
  patterns: LayerPattern[]
  layerRule: LayerRule
}

export interface RecipeCreateRevisionPayload {
  sourceRecipeVersionId: string
}

export interface RecipePublishPayload {
  recipeVersionId: string
}

export interface AutoLayoutCandidate {
  key: string
  boxCount: number
  placements: BoxPlacement[]
  alternatePlacements?: BoxPlacement[] | null | undefined
  interlockingRatio?: number | null | undefined
  interlockingDescription?: string | null | undefined
  displayName?: string | null | undefined
  topologyFamily?: string | null | undefined
  areaUtilizationRatio?: number | null | undefined
  centerOfMassOffsetMm?: number | null | undefined
  diagnostics?: string[] | null | undefined
}

export interface AutoLayoutResponse {
  packagingMaterialId: string
  packagingMaterialVersion: number
  candidates: AutoLayoutCandidate[]
}

export interface MaterialRevisionSnapshot {
  materialId: string
  version: number
  code: string
  name: string
  kind: string
  status: string
}

export interface PackagingMaterialRevisionSnapshot extends MaterialRevisionSnapshot {
  lengthMm: number
  widthMm: number
  heightMm: number
  enabledForPalletizing: boolean
  labelFace?: string | null | undefined
}

export interface CapabilityRevisionSnapshot {
  profileId: string
  revision: number
  version: number
  dimensionPolicy: string
  minLengthMm: number
  maxLengthMm: number
  minWidthMm: number
  maxWidthMm: number
  minHeightMm: number
  maxHeightMm: number
}

export interface RecipeDependencySnapshot {
  finishedMaterial: MaterialRevisionSnapshot
  packagingMaterial: PackagingMaterialRevisionSnapshot
  operationalCapability: CapabilityRevisionSnapshot
}

export interface PalletSpecificationSnapshot {
  version: string
  usableLengthMm: number
  usableWidthMm: number
  maximumHeightMm: number
  maximumLoadKg: number
}

export interface RecipeConstraintSnapshot {
  gripperAndLabelRulesVersion: string | null
  allowedLabelFaces: string[]
  minimumSupportRatio: number | null
  minimumBoxGapMm?: number | null | undefined
  maximumCenterOfMassOffsetMm: number | null
  palletSpecification: PalletSpecificationSnapshot | null
}

export interface ExpandedBoxPlacement {
  globalSequence: number
  layerNumber: number
  patternKey: string
  placementId: string
  layerSequence: number
  xMm: number
  yMm: number
  zMm: number
  rotation: BoxRotation
  labelFace: string
}

export interface ExpandedPalletLayout {
  nominalPalletLengthMm: number
  nominalPalletWidthMm: number
  layerCount: number
  totalBoxes: number
  totalHeightMm: number
  placements: ExpandedBoxPlacement[]
}

export interface RecipeValidationIssue {
  code: string
  severity: RecipeValidationSeverity
  path: string
  message: string
}

export interface ProductionEligibility {
  status: ProductionEligibilityStatus
  reasonCodes: string[]
}

export interface RecipePublication {
  ruleSetVersion: string
  dependencies: RecipeDependencySnapshot
  constraints: RecipeConstraintSnapshot
  layout: ExpandedPalletLayout
  issues: RecipeValidationIssue[]
  productionEligibility: ProductionEligibility
  contentHash: string
}

export interface RecipeSummary extends VersionedEntity {
  recipeId: string
  revision: number
  code: string
  name: string
  lifecycle: RecipeLifecycle
  finishedMaterialCode: string
  packagingMaterialCode: string
  layerCount: number
  boxesPerLayer: number
  totalBoxes: number
  nominalPackedUnitWeightKg: number | null
  productionEligibility: ProductionEligibility
  contentHash: string | null
  updatedAt: string
}

export interface RecipeVersion extends VersionedEntity {
  recipeId: string
  revision: number
  code: string
  name: string
  lifecycle: RecipeLifecycle
  finishedMaterialId: string
  packagingMaterialId: string
  nominalPackedUnitWeightKg: number | null
  patterns: LayerPattern[]
  layerRule: LayerRule
  publication: RecipePublication | null
  currentEvaluation: RecipePublication | null
  createdBy: string
  publishedBy: string | null
  publishReason: string | null
  createdAt: string
  updatedAt: string
  publishedAt: string | null
}

export interface LogicalPoint<T> {
  key: string
  value: T | null
  quality: DataQuality
  sourceTimestamp: string | null
  receivedAt: string | null
  writable: boolean
}
