export type OperatingMode = 'Unknown' | 'Manual' | 'Automatic'
export type RuntimeState =
  'Unknown' | 'Initializing' | 'Ready' | 'Paused' | 'Recovery' | 'Faulted' | 'Maintenance' | 'Stopping'
export type DataQuality = 'Unknown' | 'Good' | 'Uncertain' | 'Bad' | 'Stale'
export type FreshnessState = 'Unknown' | 'Fresh' | 'Aging' | 'Stale'
export type ConnectionState = 'Connected' | 'Connecting' | 'Disconnected' | 'Faulted'

export interface VersionedEntity {
  id: string
  version: number
}

export interface ProblemDetails {
  type: string
  title: string
  status: number
  code: string
  detail: string
  instance?: string | undefined
  correlationId: string
  fieldErrors?: Record<string, string[]> | undefined
  disabledReason?: string | undefined
  recoveryHint?: string | undefined
}

export interface PagedResult<T> {
  items: T[]
  page: number
  pageSize: number
  total: number
}
