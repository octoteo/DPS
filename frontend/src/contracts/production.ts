import type { BoxRotation } from './domain'

export type BatchStatus = 'Planned' | 'Active' | 'Completed' | 'Cancelled'
export type PalletStationState = 'Empty' | 'Active' | 'Full' | 'Clearing' | 'Reconciling' | 'Blocked'
export type PalletCycleStatus = 'Active' | 'Clearing' | 'Completed' | 'ForceEnded' | 'Terminated'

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
  contentHash: string
  ruleSetVersion: string
  positions: PalletPositionSnapshot[]
}

export interface BatchSummary {
  batchId: string
  code: string
  recipe: RecipeProductionSnapshot
  plannedQuantity: number
  actualQuantity: number
  source: string
  status: BatchStatus
  version: number
  createdAt: string
  updatedAt: string
  startedAt: string | null
  completedAt: string | null
}

export interface Batch extends BatchSummary {
  createdBy: string
  startedBy: string | null
  completedBy: string | null
  completionReason: string | null
}

export interface PalletPlacement {
  globalSequence: number
  layerNumber: number
  placementId: string
  committedAt: string
}

export interface PalletCycle {
  palletCycleId: string
  palletStationId: string
  batchId: string | null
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
}

export interface PalletStation {
  palletStationId: string
  state: PalletStationState
  stateVersion: number
  currentCycle: PalletCycle | null
  blockedReason: string | null
  createdAt: string
  updatedAt: string
}

export interface BatchCreatePayload {
  code: string
  recipeVersionId: string
  plannedQuantity: number
  source: string
}

export interface BatchStartPayload {
  batchId: string
}

export interface BatchCompletePayload {
  batchId: string
}

export interface PalletStartCyclePayload {
  palletStationId: string
  recipeVersionId: string
  batchId: string | null
}

export interface PalletRequestClearPayload {
  palletStationId: string
}

export interface PalletConfirmClearedPayload {
  palletStationId: string
  physicalPalletAbsentConfirmed: boolean
  plcResult: string
}
