/**
 * 码垛机械手专用设备控制命令与交互负载契约。
 * 对应《码垛机信号交互V1.2》与后端 PalletizerRobotProfile / DeviceCommandExecutors。
 */

export interface DeviceStartJogPayload {
  robotId?: string
  axis: string
  direction: 'Positive' | 'Negative'
  isStepJog?: boolean
  stepDistanceMm?: number
  speedPercent?: number
}

export interface DeviceStopJogPayload {
  robotId?: string | null
  axis?: string | null
}

export interface DeviceSetSuctionPayload {
  robotId?: string
  suctionCups: number
  action: 'Vacuum' | 'Release' | 'Blow' | 'Off'
}

export interface DeviceManualPositionPayload {
  robotId?: string
  targetX: number
  targetY: number
  targetZ: number
  targetR: number
  speedPercent?: number
}

export interface DeviceHomePayload {
  robotId?: string
  safeHeightZ?: number
}

export interface DeviceParkPayload {
  robotId?: string
  safeHeightZ?: number
}

export interface DeviceCalibratePayload {
  robotId?: string
  targetStationId?: string | null
  taughtX?: number | null
  taughtY?: number | null
  taughtZ?: number | null
  taughtR?: number | null
  reason?: string | null
}

export interface DeviceAcknowledgePlcDialogPayload {
  area?: string
  confirmed?: boolean
  reason?: string | null
}

export interface DeviceSetAxisEnablePayload {
  robotId?: string
  enabled?: boolean
}

export interface DeviceResetFlowPayload {
  robotId?: string
}

export interface DeviceSuctionCupStatus {
  cupIndex: number
  suctionActive: boolean
  breakActive: boolean
  vacuumOk: boolean
}

export interface DeviceTelemetryResponse {
  deviceId: string
  robotId: string
  actualX: number
  actualY: number
  actualZ: number
  actualR: number
  targetX: number
  targetY: number
  targetZ: number
  targetR: number
  emergencyStop: boolean
  safetyDoorInterlock: boolean
  servoEnabled: boolean
  flowReset: boolean
  materialPresent: boolean
  inMotion: boolean
  inPosition: boolean
  error: boolean
  errorCode: number
  suctionCups: DeviceSuctionCupStatus[]
  sampledAtUtc: string
}
export interface DeviceConnectionProbeRequest {
  protocol: string
  host: string
  port: number
  endpointUrl?: string | null | undefined
  timeoutMs?: number | undefined
}

export interface DeviceConnectionProbeResponse {
  success: boolean
  latencyMs: number
  message: string
  details?: string | null | undefined
}

export interface DeviceWritePointPayload {
  deviceId?: string
  pointKey: string
  logicalKey?: string
  value?: unknown
  valueText?: string
  reason?: string | null
}

export interface DevicePointItemDto {
  pointKey: string
  nodeId: string
  category: string
  area: string
  dataType: string
  access: 'ReadOnly' | 'WriteOnly' | 'ReadWrite'
  currentValue: unknown
  sampledAtUtc?: string | null | undefined
}

export interface DevicePointsResponse {
  deviceId: string
  sampledAtUtc: string
  totalCount: number
  points: DevicePointItemDto[]
}

export interface DeviceJogRenewLeaseResponse {
  success: boolean
  deviceId: string
  remainingMs: number
  message: string
}

export interface DeviceReconnectResponse {
  success: boolean
  deviceId: string
  message: string
}
