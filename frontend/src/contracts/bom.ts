export type BomImportConflictStrategy = 'Fail' | 'SkipConflict' | 'Reassign'

export interface BomCreateHeaderPayload {
  packagingMaterialId: string
  bomCode?: string | null
  packQuantity: number
  nominalGrossWeightKg?: number | null
  nominalNetWeightKg?: number | null
  isEnabled?: boolean
  notes?: string | null
}

export interface BomUpdateHeaderPayload {
  bomId: string
  bomCode?: string | null
  packQuantity: number
  nominalGrossWeightKg?: number | null
  nominalNetWeightKg?: number | null
  isEnabled?: boolean
  notes?: string | null
}

export interface BomDeleteHeaderPayload {
  bomId: string
  physicalDelete?: boolean
  reason?: string | null
}

export interface BomBatchDeleteHeaderEntryPayload {
  bomId: string
  expectedVersion: number
}

export interface BomBatchDeleteHeadersPayload {
  headers: BomBatchDeleteHeaderEntryPayload[]
  physicalDelete?: boolean
  reason?: string | null
}

export interface BomAddItemPayload {
  bomId: string
  finishedMaterialId: string
  isEnabled?: boolean
  notes?: string | null
  reassignFromConflict?: boolean
}

export interface BomUpdateItemPayload {
  itemId: string
  isEnabled?: boolean
  notes?: string | null
  reassignFromConflict?: boolean
}

export interface BomRemoveItemPayload {
  itemId: string
  physicalDelete?: boolean
  reason?: string | null
}

export interface BomBatchRemoveItemEntryPayload {
  itemId: string
  expectedVersion: number
}

export interface BomBatchRemoveItemsPayload {
  bomId: string
  items: BomBatchRemoveItemEntryPayload[]
  physicalDelete?: boolean
  reason?: string | null
}

export interface BomImportItemPayload {
  packagingMaterialCode: string
  finishedMaterialCode: string
  packQuantity: number
  nominalGrossWeightKg?: number | null
  nominalNetWeightKg?: number | null
  isEnabled?: boolean
  notes?: string | null
  bomCode?: string | null
}

export interface BomBatchImportPayload {
  items: BomImportItemPayload[]
  conflictStrategy?: BomImportConflictStrategy
}

export interface BomHeaderResponse {
  bomId: string
  bomCode: string
  packagingMaterialId: string
  packagingMaterialCode: string
  packagingMaterialName: string
  packagingMaterialStatus: string
  lengthMm: number | null
  widthMm: number | null
  heightMm: number | null
  tareWeightKg: number | null
  packQuantity: number
  nominalGrossWeightKg: number | null
  nominalNetWeightKg: number | null
  isEnabled: boolean
  notes: string | null
  enabledItemCount: number
  totalItemCount: number
  publishedRecipeVersionId: string | null
  publishedRecipeCode: string | null
  publishedRecipeName: string | null
  version: number
  createdAt: string
  updatedAt: string
}

export interface BomKpiSummaryResponse {
  totalHeaderCount: number
  enabledHeaderCount: number
  boundFinishedMaterialCount: number
  unboundFinishedMaterialCount: number
  recipeCoverageCount: number
}

export interface BomHeaderPageResponse {
  items: BomHeaderResponse[]
  page: number
  pageSize: number
  total: number
  kpi: BomKpiSummaryResponse
}

export interface BomItemResponse {
  itemId: string
  bomId: string
  finishedMaterialId: string
  finishedMaterialCode: string
  finishedMaterialName: string
  finishedMaterialSpec: string | null
  finishedMaterialStatus: string
  unitOfMeasure: string
  isEnabled: boolean
  notes: string | null
  version: number
  createdAt: string
  updatedAt: string
}

export interface BomDetailResponse {
  header: BomHeaderResponse
  items: BomItemResponse[]
}

export interface UnboundFinishedMaterialResponse {
  materialId: string
  code: string
  name: string
  spec: string | null
  status: string
  unitOfMeasure: string
}

export interface UnboundFinishedMaterialPageResponse {
  items: UnboundFinishedMaterialResponse[]
  page: number
  pageSize: number
  total: number
}

export interface ResolvedMaterialBomResponse {
  bomId: string
  bomCode: string
  packagingMaterialId: string
  packagingMaterialCode: string
  packagingMaterialName: string
  packagingLengthMm: number | null
  packagingWidthMm: number | null
  packagingHeightMm: number | null
  packagingTareWeightKg: number | null
  finishedMaterialId: string
  finishedMaterialCode: string
  finishedMaterialName: string
  packQuantity: number
  nominalGrossWeightKg: number | null
  nominalNetWeightKg: number | null
  publishedRecipeVersionId: string | null
  publishedRecipeCode: string | null
  publishedRecipeName: string | null
}
