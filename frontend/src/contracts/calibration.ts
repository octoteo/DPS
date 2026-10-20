/**
 * 标定领域与 API 契约定义。
 * 包含：20 个托盘工位物理世界原点偏置与 A/B 区来料抓取点基准绝对坐标。
 * 遵循严格与配方解耦原则：配方仅维护相对排布，绝对物理坐标由标定原点与相对坐标矢量叠加得出。
 */

export type CalibrationTargetType = 'Station' | 'PickPoint'

export interface PalletStationCalibrationResponse {
  stationId: string
  area: 'A' | 'B'
  stationIndex: number
  originX: number
  originY: number
  originZ: number
  originR: number
  version: number
  updatedAt: string
  updatedBy: string | null
  notes: string | null
}

export interface PickPointCalibrationResponse {
  area: 'A' | 'B'
  pickX: number
  pickY: number
  pickZ: number
  pickR: number
  version: number
  updatedAt: string
  updatedBy: string | null
  notes: string | null
}

export interface CalibrationSnapshotResponse {
  stations: PalletStationCalibrationResponse[]
  pickPoints: PickPointCalibrationResponse[]
  timestamp: string
}

export interface CalibrationSavePayload {
  targetType: CalibrationTargetType
  targetId: string
  x: number
  y: number
  z: number
  r: number
  notes?: string | null
}
