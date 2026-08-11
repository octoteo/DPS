import type { DataQuality, VersionedEntity } from './common'

export type MaterialKind = 'FinishedGoods' | 'Packaging'

export interface Material extends VersionedEntity {
  code: string
  name: string
  kind: MaterialKind
  status: 'Active' | 'Inactive' | 'NeedsMapping'
  dimensionsMm: { length: number; width: number; height: number } | null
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
