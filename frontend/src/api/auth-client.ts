import { z } from 'zod'
import type {
  AntiforgeryTokenResponse,
  ChangePasswordRequest,
  LoginRequest,
  LoginResponse,
  ReauthenticateRequest,
  ReauthenticateResponse,
  UnlockWorkstationRequest,
} from '@/contracts/auth'
import {
  AntiforgeryTokenResponseSchema,
  ChangePasswordRequestSchema,
  LoginRequestSchema,
  LoginResponseSchema,
  ReauthenticateRequestSchema,
  ReauthenticateResponseSchema,
  UnlockWorkstationRequestSchema,
} from '@/contracts/schemas'
import { SameOriginHttpClient } from './http-client'

export interface AuthPort {
  refreshAntiforgery(): Promise<AntiforgeryTokenResponse>
  login(request: LoginRequest): Promise<LoginResponse>
  changePassword(request: ChangePasswordRequest): Promise<void>
  lockWorkstation(): Promise<void>
  unlockWorkstation(request: UnlockWorkstationRequest): Promise<void>
  reauthenticate(request: ReauthenticateRequest): Promise<ReauthenticateResponse>
  logout(): Promise<void>
}

export class AuthClient implements AuthPort {
  constructor(private readonly http: SameOriginHttpClient) {}

  async refreshAntiforgery(): Promise<AntiforgeryTokenResponse> {
    const token = await this.http.request('/api/v1/security/antiforgery', AntiforgeryTokenResponseSchema)
    this.http.setAntiForgeryToken(token.headerName, token.requestToken)
    return token
  }

  async login(request: LoginRequest): Promise<LoginResponse> {
    const validatedRequest = LoginRequestSchema.parse(request)
    await this.refreshAntiforgery()
    try {
      return await this.http.request('/api/v1/auth/login', LoginResponseSchema, {
        method: 'POST',
        body: JSON.stringify(validatedRequest),
      })
    } finally {
      // The anonymous token may no longer match the authenticated principal.
      this.http.clearAntiForgeryToken()
    }
  }

  async logout(): Promise<void> {
    await this.refreshAntiforgery()
    try {
      await this.http.request('/api/v1/auth/logout', z.undefined(), { method: 'POST' })
    } finally {
      this.http.clearAntiForgeryToken()
    }
  }

  async changePassword(request: ChangePasswordRequest): Promise<void> {
    const validatedRequest = ChangePasswordRequestSchema.parse(request)
    await this.refreshAntiforgery()
    try {
      await this.http.request('/api/v1/auth/change-password', z.undefined(), {
        method: 'POST',
        body: JSON.stringify(validatedRequest),
      })
    } finally {
      // The endpoint refreshes the authentication cookie with updated claims.
      this.http.clearAntiForgeryToken()
    }
  }

  async lockWorkstation(): Promise<void> {
    await this.refreshAntiforgery()
    try {
      await this.http.request('/api/v1/auth/lock', z.undefined(), { method: 'POST' })
    } finally {
      // Lock replaces the authentication ticket and invalidates the current token binding.
      this.http.clearAntiForgeryToken()
    }
  }

  async unlockWorkstation(request: UnlockWorkstationRequest): Promise<void> {
    const validatedRequest = UnlockWorkstationRequestSchema.parse(request)
    await this.refreshAntiforgery()
    try {
      await this.http.request('/api/v1/auth/unlock', z.undefined(), {
        method: 'POST',
        body: JSON.stringify(validatedRequest),
        preserveSessionOnUnauthorized: true,
      })
    } finally {
      // A successful unlock replaces the authentication ticket.
      this.http.clearAntiForgeryToken()
    }
  }

  async reauthenticate(request: ReauthenticateRequest): Promise<ReauthenticateResponse> {
    const validatedRequest = ReauthenticateRequestSchema.parse(request)
    await this.refreshAntiforgery()
    try {
      return await this.http.request('/api/v1/auth/reauthenticate', ReauthenticateResponseSchema, {
        method: 'POST',
        body: JSON.stringify(validatedRequest),
        preserveSessionOnUnauthorized: true,
      })
    } finally {
      // Reauthentication replaces the authentication ticket with a bounded claim.
      this.http.clearAntiForgeryToken()
    }
  }
}
