import type { Permission } from './permissions'
import { PERMISSIONS } from './permissions'

export type RouteImplementation = 'IdentityFlow' | 'ReadProjection' | 'PlaceholderDisabled'

export interface RouteAccessPolicy {
  permission: Permission | null
  requiresAuth: boolean
  allowsOperationalNotReady: boolean
  implementation: RouteImplementation
}

export const ROUTE_ACCESS = {
  '/login': policy(null, false, true, 'IdentityFlow'),
  '/change-password': policy(null, true, true, 'IdentityFlow'),
  '/overview': policy(PERMISSIONS.productionRead, true, true, 'ReadProjection'),
  '/layout': policy(PERMISSIONS.productionRead, true, true, 'ReadProjection'),
  '/materials': policy(PERMISSIONS.materialRead, true, true, 'ReadProjection'),
  '/recipes': policy(PERMISSIONS.recipeRead, true, true, 'ReadProjection'),
  '/pallets': policy(PERMISSIONS.palletRead, true, true, 'ReadProjection'),
  '/batches': policy(PERMISSIONS.batchRead, true, true, 'ReadProjection'),
  '/inspections': policy(PERMISSIONS.inspectionRead, true, true, 'ReadProjection'),
  '/control-authority': policy(PERMISSIONS.productionControl, true, true, 'ReadProjection'),
  '/devices': policy(PERMISSIONS.deviceRead, true, true, 'ReadProjection'),
  '/manual': policy(PERMISSIONS.deviceControl, true, false, 'PlaceholderDisabled'),
  '/diagnostics': policy(PERMISSIONS.deviceDebug, true, true, 'ReadProjection'),
  '/observability': policy(PERMISSIONS.deviceRead, true, true, 'ReadProjection'),
  '/alarms': policy(PERMISSIONS.alarmRead, true, true, 'ReadProjection'),
  '/traceability': policy(PERMISSIONS.traceRead, true, true, 'PlaceholderDisabled'),
  '/reports': policy(PERMISSIONS.reportRead, true, true, 'ReadProjection'),
  '/audit': policy(PERMISSIONS.auditRead, true, true, 'ReadProjection'),
  '/profile': policy(null, true, true, 'PlaceholderDisabled'),
  '/system/users': policy(PERMISSIONS.userManage, true, true, 'PlaceholderDisabled'),
  '/system/roles': policy(PERMISSIONS.roleManage, true, true, 'PlaceholderDisabled'),
  '/system/permissions': policy(PERMISSIONS.roleManage, true, true, 'PlaceholderDisabled'),
  '/system/settings': policy(PERMISSIONS.systemRead, true, true, 'PlaceholderDisabled'),
  '/system/capabilities': policy(PERMISSIONS.systemRead, true, true, 'ReadProjection'),
  '/system/calibration': policy(PERMISSIONS.calibrationRead, true, true, 'PlaceholderDisabled'),
  '/system/backups': policy(PERMISSIONS.systemRead, true, true, 'PlaceholderDisabled'),
  '/system/upgrade': policy(PERMISSIONS.systemRead, true, true, 'PlaceholderDisabled'),
  '/system/recovery': policy(PERMISSIONS.recoveryResolve, true, true, 'ReadProjection'),
  '/system/system-info': policy(PERMISSIONS.systemRead, true, true, 'ReadProjection'),
  '/forbidden': policy(null, true, true, 'IdentityFlow'),
} as const satisfies Record<string, RouteAccessPolicy>

export type SecuredRoutePath = keyof typeof ROUTE_ACCESS

export const SYSTEM_PAGE_NAMES = [
  'users',
  'roles',
  'permissions',
  'settings',
  'capabilities',
  'calibration',
  'backups',
  'upgrade',
  'recovery',
  'system-info',
] as const

export function routeAccess(path: SecuredRoutePath): RouteAccessPolicy {
  return ROUTE_ACCESS[path]
}

export function routePermission(path: SecuredRoutePath): Permission | null {
  return ROUTE_ACCESS[path].permission
}

function policy(
  permission: Permission | null,
  requiresAuth: boolean,
  allowsOperationalNotReady: boolean,
  implementation: RouteImplementation,
): RouteAccessPolicy {
  return { permission, requiresAuth, allowsOperationalNotReady, implementation }
}
