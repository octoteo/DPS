import { createRouter, createWebHistory, type RouteRecordRaw, type RouterHistory } from 'vue-router'
import { useSessionStore } from '@/stores/session.store'
import { resolvePostAuthRedirect } from './post-auth-redirect'

declare module 'vue-router' {
  interface RouteMeta {
    title?: string
    permission?: string
    secondary?: boolean
    requiresAuth?: boolean
  }
}

const routes: RouteRecordRaw[] = [
  { path: '/', redirect: '/overview' },
  { path: '/login', component: () => import('@/modules/auth/LoginView.vue'), meta: { title: '登录' } },
  {
    path: '/change-password',
    component: () => import('@/modules/auth/ChangePasswordView.vue'),
    meta: { title: '首次修改密码', requiresAuth: true },
  },
  {
    path: '/overview',
    component: () => import('@/modules/overview/OverviewView.vue'),
    meta: { title: '生产总览', permission: 'Production.Read' },
  },
  {
    path: '/layout',
    component: () => import('@/modules/plant-layout/PlantLayoutView.vue'),
    meta: { title: '全线布局', permission: 'Production.Read', secondary: true },
  },
  {
    path: '/materials',
    component: () => import('@/modules/materials/MaterialsView.vue'),
    meta: { title: '物料管理', permission: 'Material.Read' },
  },
  {
    path: '/recipes',
    component: () => import('@/modules/recipes/RecipesView.vue'),
    meta: { title: '码垛配方', permission: 'Recipe.Read' },
  },
  {
    path: '/pallets',
    component: () => import('@/modules/pallets/PalletsView.vue'),
    meta: { title: '运行托盘', permission: 'Pallet.Read' },
  },
  {
    path: '/batches',
    component: () => import('@/modules/common/ProjectionTableView.vue'),
    props: { module: 'batches' },
    meta: { title: '批次', permission: 'Production.Read' },
  },
  {
    path: '/devices',
    component: () => import('@/modules/devices/DevicesView.vue'),
    meta: { title: '设备与通信', permission: 'Device.Read' },
  },
  {
    path: '/manual',
    component: () => import('@/modules/manual/ManualView.vue'),
    meta: { title: '手动控制', permission: 'Device.Control', secondary: true },
  },
  {
    path: '/diagnostics',
    component: () => import('@/modules/devices/DiagnosticsView.vue'),
    meta: { title: '设备诊断', permission: 'Device.Debug', secondary: true },
  },
  {
    path: '/observability',
    component: () => import('@/modules/devices/ObservabilityView.vue'),
    meta: { title: '通信观测', permission: 'Device.Read', secondary: true },
  },
  {
    path: '/alarms',
    component: () => import('@/modules/alarms/AlarmsView.vue'),
    meta: { title: '报警中心', permission: 'Alarm.Read' },
  },
  {
    path: '/traceability',
    component: () => import('@/modules/common/ProjectionTableView.vue'),
    props: { module: 'traceability' },
    meta: { title: '追溯', permission: 'Trace.Read' },
  },
  {
    path: '/reports',
    component: () => import('@/modules/reports/ReportsView.vue'),
    meta: { title: '生产报表', permission: 'Production.Read' },
  },
  {
    path: '/audit',
    component: () => import('@/modules/common/ProjectionTableView.vue'),
    props: { module: 'audit' },
    meta: { title: '审计日志', permission: 'Audit.Read', secondary: true },
  },
  {
    path: '/profile',
    component: () => import('@/modules/system/SystemPageView.vue'),
    props: { page: 'profile' },
    meta: { title: '个人中心', secondary: true, requiresAuth: true },
  },
  ...[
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
  ].map(
    (page) =>
      ({
        path: `/system/${page}`,
        component: () => import('@/modules/system/SystemPageView.vue'),
        props: { page },
        meta: { title: page, permission: systemPermission(page), secondary: true },
      }) satisfies RouteRecordRaw,
  ),
  {
    path: '/forbidden',
    component: () => import('@/modules/auth/ForbiddenView.vue'),
    meta: { title: '无权限', requiresAuth: true },
  },
  { path: '/:pathMatch(.*)*', redirect: '/overview' },
]

function systemPermission(page: string): string {
  const permissions: Record<string, string> = {
    users: 'User.Manage',
    roles: 'Role.Manage',
    permissions: 'Role.Manage',
    settings: 'System.Configure',
    capabilities: 'Capability.Activate',
    calibration: 'Calibration.Read',
    backups: 'Backup.Create',
    upgrade: 'Upgrade.Install',
    recovery: 'Recovery.Resolve',
    'system-info': 'Device.Read',
  }
  return permissions[page] ?? 'System.Configure'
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
