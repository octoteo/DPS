/**
 * 标定领域与 API 契约定义。
 * 包含：20 个托盘工位物理世界原点偏置与 A/B 区来料抓取点基准绝对坐标。
 * 遵循严格与配方解耦原则：配方仅维护相对排布，绝对物理坐标由标定原点与相对坐标矢量叠加得出。
 */

export type CalibrationTargetType = 'Station' | 'PickPoint'

/** 抓取位坐标基准语义：历史示教点仅 XYZR；定位面确认才可用于生产取料。 */
export type PickFrameKind = 'LegacyTeachPoint' | 'LocatingFaces'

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
  /** 当前坐标基准语义；历史记录为 LegacyTeachPoint，需按定位面重新确认后才能用于生产。 */
  frameKind?: PickFrameKind | null
  inwardUDeg?: number | null
  inwardVDeg?: number | null
  approachRDeg?: number | null
  entrySwapLengthWidth?: boolean | null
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
  /** 抓取位坐标基准语义：定位面确认时必须显式提交 LocatingFaces。 */
  frameKind?: PickFrameKind | null
  /** 从挡停面指向箱内的水平方向（度）。 */
  inwardUDeg?: number | null
  /** 从侧靠面指向箱内的水平方向（度），必须与 U 正交。 */
  inwardVDeg?: number | null
  /** 入口抓取姿态的 R 角（度）。 */
  approachRDeg?: number | null
  /** 入口方向旋转 90° 时是否交换长宽投影。 */
  entrySwapLengthWidth?: boolean | null
}
