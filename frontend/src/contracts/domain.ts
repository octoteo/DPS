import type { DataQuality, VersionedEntity } from './common'

export type MaterialKind = 'FinishedGoods' | 'Packaging'

export interface Material extends VersionedEntity {
  code: string
  name: string
  kind: MaterialKind
  status: 'Active' | 'Inactive' | 'NeedsMapping'
  dimensionsMm: { length: number; width: number; height: number } | null
  unitOfMeasure: string
  barcode: string | null
  gtin: string | null
  tareWeightKg: number | null
  enabledForPalletizing: boolean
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

export type RecipeLifecycle = 'Draft' | 'ReviewReady' | 'Approved' | 'Published'

export interface RecipeSummary extends VersionedEntity {
  code: string
  name: string
  lifecycle: RecipeLifecycle
  finishedMaterialCode: string
  packagingMaterialCode: string
  layerCount: number
  boxesPerLayer: number
  totalBoxes: number
  nominalPackedUnitWeightKg: number
}

export interface LogicalPoint<T> {
  key: string
  value: T | null
  quality: DataQuality
  sourceTimestamp: string | null
  receivedAt: string | null
  writable: boolean
}
