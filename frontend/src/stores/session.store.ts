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
  },
  actions: {
    replaceUser(user: SessionUser | null): void {
      this.user = user
      this.status = user ? 'Authenticated' : 'Anonymous'
      if (!user) this.locked = false
    },
    expire(): void {
      this.user = null
      this.locked = false
      this.status = 'Anonymous'
    },
    lock(): void {
      if (this.user) this.locked = true
    },
    unlock(): void {
      this.locked = false
    },
  },
})
