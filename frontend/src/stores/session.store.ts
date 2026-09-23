import { defineStore } from 'pinia'
import type { SessionUser } from '@/contracts/auth'

interface SessionState {
  user: SessionUser | null
  locked: boolean
  status: 'Unknown' | 'Anonymous' | 'Authenticated'
}

export const useSessionStore = defineStore('session', {
  state: (): SessionState => ({ user: null, locked: false, status: 'Unknown' }),
  getters: {
    authenticated: (state) => state.status === 'Authenticated' && state.user !== null,
    hasPermission: (state) => (permission: string) => state.user?.permissions.includes(permission) ?? false,
    hasRecentReauthentication: (state) => (atMilliseconds?: number) => {
      const user = state.user
      if (user) {
        const isSuperAdminRole = user.roles.some(
          (r) => {
            const role = r.toLowerCase()
            return role === 'superadmin' || role === 'superadministrator'
          },
        )
        const isSuperAdminUser =
          user.userName.toLowerCase() === 'superadmin' ||
          user.userName.toLowerCase() === 'root'
        if (isSuperAdminRole || isSuperAdminUser) {
          return true
        }
      }
      const validUntil = user?.recentReauthenticationUntil
      const at = atMilliseconds ?? Date.now()
      return validUntil !== null && validUntil !== undefined && Date.parse(validUntil) > at
    },
  },
  actions: {
    replaceUser(user: SessionUser | null): void {
      this.user = user
      this.status = user ? 'Authenticated' : 'Anonymous'
      this.locked = user?.sessionLocked ?? false
    },
    expire(): void {
      this.user = null
      this.locked = false
      this.status = 'Anonymous'
    },
    lock(): void {
      if (this.user) {
        this.locked = true
        this.user.sessionLocked = true
        this.user.recentReauthenticationUntil = null
      }
    },
    unlock(): void {
      this.locked = false
      if (this.user) this.user.sessionLocked = false
    },
    markReauthenticated(validUntil: string): void {
      if (this.user) this.user.recentReauthenticationUntil = validUntil
    },
  },
})
