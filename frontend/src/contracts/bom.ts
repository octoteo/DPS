export type BomImportConflictStrategy = 'Fail' | 'SkipConflict' | 'Reassign'

export interface BomCreateHeaderPayload {
  packagingMaterialId: string
  bomCode?: string | null
  isEnabled?: boolean
  notes?: string | null
}

export interface BomUpdateHeaderPayload {
  bomId: string
  bomCode?: string | null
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
  packQuantity: number
  nominalGrossWeightKg?: number | null
  nominalNetWeightKg?: number | null
  isEnabled?: boolean
  notes?: string | null
  reassignFromConflict?: boolean
}

export interface BomUpdateItemPayload {
  itemId: string
  packQuantity: number
  nominalGrossWeightKg?: number | null
  nominalNetWeightKg?: number | null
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
  isEnabled: boolean
  notes: string | null
  enabledItemCount: number
  totalItemCount: number
  version: number
  createdAt: string
  updatedAt: string
}

export interface BomKpiSummaryResponse {
  totalHeaderCount: number
  enabledHeaderCount: number
  boundFinishedMaterialCount: number
  unboundFinishedMaterialCount: number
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
  packQuantity: number
  nominalGrossWeightKg: number | null
  nominalNetWeightKg: number | null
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
}

/**
 * 可开单成品（生产开单下拉项）。
 *
 * 判定口径与后端 `Pallet.StartCycle` 完全同源：成品 → 生效 BOM → 包装物料 → 已发布配方。
 * `packagingMaterialCode` 与 `recipeCode` 仅作为可追溯依据展示，不包含技术 Version。
 */
export interface OrderableFinishedMaterialResponse {
  materialId: string
  code: string
  name: string
  spec: string | null
  packagingMaterialCode: string
  recipeCode: string
}

export interface OrderableFinishedMaterialPageResponse {
  items: OrderableFinishedMaterialResponse[]
  total: number
}
