import { createI18n } from 'vue-i18n'

const messages = {
  'zh-CN': {
    nav: {
      overview: '生产总览',
      materials: '物料管理',
      recipes: '码垛配方',
      pallets: '运行托盘',
      batches: '批次',
      devices: '设备与通信',
      alarms: '报警中心',
      traceability: '追溯',
      reports: '报表',
      system: '系统管理',
      systemInfo: '系统概览',
      users: '用户管理',
      roles: '角色权限',
      settings: '系统设置',
      audit: '审计日志',
      capabilities: '设备能力',
    },
  },
  'en-US': {
    nav: {
      overview: 'Production Overview',
      materials: 'Materials',
      recipes: 'Palletizing Recipes',
      pallets: 'Production Pallets',
      batches: 'Batches',
      devices: 'Devices & Communication',
      alarms: 'Alarm Center',
      traceability: 'Traceability',
      reports: 'Reports',
      system: 'System Management',
      systemInfo: 'System Overview',
      users: 'User Management',
      roles: 'Roles & Permissions',
      settings: 'System Settings',
      audit: 'Audit Logs',
      capabilities: 'Capabilities',
    },
  },
}

export const i18n = createI18n({ legacy: false, locale: 'zh-CN', fallbackLocale: 'zh-CN', messages })
