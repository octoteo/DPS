export interface LoginRequest {
  userName: string
  password: string
  rememberMe: boolean
}

export interface LoginResponse {
  userId: string
  userName: string
  displayName: string
  requiresPasswordChange: boolean
  sessionExpiresAt: string | null
}

export interface AntiforgeryTokenResponse {
  headerName: string
  requestToken: string
}

export interface ChangePasswordRequest {
  currentPassword: string
  newPassword: string
}

export interface CurrentUserResponse {
  userId: string
  userName: string
  displayName: string
  roles: string[]
  permissions: string[]
  requiresPasswordChange: boolean
  sessionExpiresAt: string | null
  recentReauthenticationUntil: string | null
}

export type SessionUser = CurrentUserResponse
