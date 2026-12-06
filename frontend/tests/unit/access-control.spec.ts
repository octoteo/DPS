import { describe, expect, it } from 'vitest'
import { ALL_PERMISSIONS, PERMISSIONS } from '@/security/permissions'
import { ROUTE_ACCESS, SYSTEM_PAGE_NAMES, routePermission } from '@/security/route-access'

describe('Route and Permission catalog', () => {
  it('contains unique atomic permissions', () => {
    expect(new Set(ALL_PERMISSIONS).size).toBe(ALL_PERMISSIONS.length)
    expect(ALL_PERMISSIONS).toContain(PERMISSIONS.productionRead)
    expect(ALL_PERMISSIONS).toContain(PERMISSIONS.recoveryResolve)
  })

  it('maps route reads to their narrow permission domain', () => {
    expect(routePermission('/production')).toBe(PERMISSIONS.productionRead)
    expect(routePermission('/reports')).toBe(PERMISSIONS.reportRead)
    expect(routePermission('/system/system-info')).toBe(PERMISSIONS.systemRead)
    expect(routePermission('/system/capabilities')).toBe(PERMISSIONS.systemRead)
    expect(routePermission('/system/backups')).toBe(PERMISSIONS.systemRead)
  })

  it('covers every system page with an explicit policy', () => {
    for (const page of SYSTEM_PAGE_NAMES) {
      expect(ROUTE_ACCESS[`/system/${page}`]).toBeDefined()
    }
  })

  it('keeps diagnostics and Recovery available when OperationalReady is false', () => {
    expect(ROUTE_ACCESS['/diagnostics'].allowsOperationalNotReady).toBe(true)
    expect(ROUTE_ACCESS['/system/recovery'].allowsOperationalNotReady).toBe(true)
    expect(ROUTE_ACCESS['/manual'].allowsOperationalNotReady).toBe(false)
  })

  it('classifies the read-only roles page as a real projection', () => {
    expect(ROUTE_ACCESS['/system/roles'].implementation).toBe('ReadProjection')
  })
})
