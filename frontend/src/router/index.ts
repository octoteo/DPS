import {
  createRouter,
  createWebHistory,
  type RouteMeta,
  type RouteRecordRaw,
  type RouterHistory,
} from 'vue-router'
import { useSessionStore } from '@/stores/session.store'
import type { Permission } from '@/security/permissions'
import { routeAccess, SYSTEM_PAGE_NAMES, type SecuredRoutePath } from '@/security/route-access'
import { resolvePostAuthRedirect } from './post-auth-redirect'

declare module 'vue-router' {
  interface RouteMeta {
    title?: string
    permission?: Permission
    secondary?: boolean
    requiresAuth?: boolean
  }
}

const routes: RouteRecordRaw[] = [
  { path: '/', redirect: '/overview' },
  {
    path: '/login',
    component: () => import('@/modules/auth/LoginView.vue'),
    meta: accessMeta('/login', '登录'),
  },
  {
    path: '/change-password',
    component: () => import('@/modules/auth/ChangePasswordView.vue'),
    meta: accessMeta('/change-password', '首次修改密码'),
  },
  {
    path: '/overview',
    component: () => import('@/modules/overview/OverviewView.vue'),
    meta: accessMeta('/overview', '生产总览'),
  },
  {
    path: '/layout',
    component: () => import('@/modules/plant-layout/PlantLayoutView.vue'),
    meta: accessMeta('/layout', '全线布局', true),
  },
  {
    path: '/materials',
    component: () => import('@/modules/materials/MaterialsView.vue'),
    meta: accessMeta('/materials', '物料管理'),
  },
  {
    path: '/boms',
    component: () => import('@/modules/boms/BomView.vue'),
    meta: accessMeta('/boms', '物料清单'),
  },
  {
    path: '/recipes',
    component: () => import('@/modules/recipes/RecipesView.vue'),
    meta: accessMeta('/recipes', '码垛配方'),
  },
  {
    path: '/pallets',
    component: () => import('@/modules/pallets/PalletsView.vue'),
    meta: accessMeta('/pallets', '托盘管理'),
  },
  {
    path: '/production',
    component: () => import('@/modules/production/ProductionView.vue'),
    meta: accessMeta('/production', '生产管理'),
  },
  {
    path: '/inspections',
    component: () => import('@/modules/inspection/InspectionsView.vue'),
    meta: accessMeta('/inspections', 'S1 检测'),
  },
  {
    path: '/labels',
    component: () => import('@/modules/labels/LabelsView.vue'),
    meta: accessMeta('/labels', '条码标签'),
  },
  {
    path: '/control-authority',
    component: () => import('@/modules/control/ControlAuthorityView.vue'),
    meta: accessMeta('/control-authority', '终端控制权'),
  },
  {
    path: '/devices',
    component: () => import('@/modules/devices/DevicesView.vue'),
    meta: accessMeta('/devices', '设备管理'),
  },
  {
    path: '/manual',
    component: () => import('@/modules/manual/ManualView.vue'),
    meta: accessMeta('/manual', '手动控制', true),
  },
  {
    path: '/diagnostics',
    component: () => import('@/modules/devices/DiagnosticsView.vue'),
    meta: accessMeta('/diagnostics', '设备诊断', true),
  },
  {
    path: '/observability',
    component: () => import('@/modules/devices/ObservabilityView.vue'),
    meta: accessMeta('/observability', '通信观测', true),
  },
  {
    path: '/device-logs',
    component: () => import('@/modules/devices/DeviceLogsView.vue'),
    meta: accessMeta('/device-logs', '设备日志', true),
  },
  {
    path: '/alarms',
    component: () => import('@/modules/alarms/AlarmsView.vue'),
    meta: accessMeta('/alarms', '报警中心'),
  },
  {
    path: '/traceability',
    component: () => import('@/modules/trace/TraceView.vue'),
    meta: accessMeta('/traceability', '追溯'),
  },
  {
    path: '/reports',
    component: () => import('@/modules/reports/ReportsView.vue'),
    meta: accessMeta('/reports', '生产报表'),
  },
  {
    path: '/audit',
    component: () => import('@/modules/audit/AuditView.vue'),
    meta: accessMeta('/audit', '审计日志', true),
  },
  {
    path: '/profile',
    component: () => import('@/modules/system/ProfileView.vue'),
    meta: accessMeta('/profile', '个人中心', true),
  },
  ...SYSTEM_PAGE_NAMES.map((page) => {
    const path: `/system/${typeof page}` = `/system/${page}`
    return {
      path,
      component:
        page === 'capabilities'
          ? () => import('@/modules/system/CapabilitiesView.vue')
          : page === 'recovery'
            ? () => import('@/modules/recovery/RecoveryView.vue')
            : page === 'permissions'
              ? () => import('@/modules/system/RolesView.vue')
              : page === 'users'
                ? () => import('@/modules/system/UsersView.vue')
                : page === 'settings'
                  ? () => import('@/modules/system/SettingsView.vue')
                  : page === 'calibration'
                    ? () => import('@/modules/system/CalibrationView.vue')
                    : page === 'backups'
                      ? () => import('@/modules/system/BackupsView.vue')
                      : page === 'upgrade'
                        ? () => import('@/modules/system/UpgradeView.vue')
                        : page === 'dicts'
                          ? () => import('@/modules/system/DictsView.vue')
                          : page === 'system-info'
                            ? () => import('@/modules/system/SystemInfoView.vue')
                            : () => import('@/modules/system/SystemPageView.vue'),
      props: { page },
      meta: accessMeta(path, page, true),
    } satisfies RouteRecordRaw
  }),
  {
    path: '/forbidden',
    component: () => import('@/modules/auth/ForbiddenView.vue'),
    meta: accessMeta('/forbidden', '无权限'),
  },
  { path: '/:pathMatch(.*)*', redirect: '/overview' },
]

function accessMeta(path: SecuredRoutePath, title: string, secondary = false): RouteMeta {
  const access = routeAccess(path)
  const meta: RouteMeta = {
    title,
    requiresAuth: access.requiresAuth,
    secondary,
  }
  if (access.permission !== null) meta.permission = access.permission
  return meta
}

export function createDpsRouter(history: RouterHistory = createWebHistory()) {
  const appRouter = createRouter({ history, routes })
  appRouter.beforeEach((to) => {
    const session = useSessionStore()
    const requiresPasswordChange = session.user?.requiresPasswordChange === true

    if (to.path === '/change-password') {
      if (!session.authenticated) {
        return {
          path: '/login',
          query: { redirect: resolvePostAuthRedirect(to.query.redirect) },
        }
      }
      return requiresPasswordChange ? true : resolvePostAuthRedirect(to.query.redirect)
    }

    if (to.path === '/login') {
      if (requiresPasswordChange) {
        return {
          path: '/change-password',
          query: { redirect: resolvePostAuthRedirect(to.query.redirect) },
        }
      }
      return session.authenticated ? resolvePostAuthRedirect(to.query.redirect) : true
    }

    if (requiresPasswordChange) {
      return { path: '/change-password', query: { redirect: resolvePostAuthRedirect(to.fullPath) } }
    }

    const permission = to.meta.permission
    if ((permission || to.meta.requiresAuth) && !session.authenticated) {
      return { path: '/login', query: { redirect: to.fullPath } }
    }
    if (!permission) return true
    return session.hasPermission(permission) ? true : '/forbidden'
  })
  return appRouter
}

export const router = createDpsRouter()
