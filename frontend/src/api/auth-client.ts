import { z } from 'zod'
import type {
  AntiforgeryTokenResponse,
  ChangePasswordRequest,
  LoginRequest,
  LoginResponse,
} from '@/contracts/auth'
import {
  AntiforgeryTokenResponseSchema,
  ChangePasswordRequestSchema,
  LoginRequestSchema,
  LoginResponseSchema,
} from '@/contracts/schemas'
import { SameOriginHttpClient } from './http-client'

export interface AuthPort {
  refreshAntiforgery(): Promise<AntiforgeryTokenResponse>
  login(request: LoginRequest): Promise<LoginResponse>
  changePassword(request: ChangePasswordRequest): Promise<void>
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
}
