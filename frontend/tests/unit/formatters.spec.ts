import { describe, expect, it } from 'vitest'
import {
  formatDimensionPolicy,
  formatCapabilityScope,
  formatCapabilityLifecycle,
  formatCommandState,
  formatClientRuntimeState,
  formatDeviceQuality,
  formatDeviceFreshness,
  formatProblemCode,
  formatCommandFailure,
  formatOperatingMode,
  formatOperatingState,
  formatRailOperatingMode,
  formatRailOperatingState,
  formatRailClientState,
  formatCommandUnknownOutcome,
  formatCommandErrorInfo,
  formatQueryErrorInfo,
} from '@/utils/formatters'
import { messages } from '@/i18n'

describe('formatters 领域术语与错误码格式化管道', () => {
  describe('formatDimensionPolicy 尺寸策略', () => {
    it('应准确映射 NormalizedHorizontalSides', () => {
      expect(formatDimensionPolicy('NormalizedHorizontalSides', 'zh-CN')).toBe(
        '水平边长短归一 (NormalizedHorizontalSides)',
      )
      expect(formatDimensionPolicy('NormalizedHorizontalSides', 'en-US')).toBe('Normalized Horizontal Sides')
    })

    it('应准确映射 AxisLocked', () => {
      expect(formatDimensionPolicy('AxisLocked', 'zh-CN')).toBe('长宽轴向固定 (AxisLocked)')
      expect(formatDimensionPolicy('AxisLocked', 'en-US')).toBe('Axis-Locked')
    })

    it('应对未配置值安全降级', () => {
      expect(formatDimensionPolicy(null, 'zh-CN')).toBe('未配置 (Unconfigured)')
      expect(formatDimensionPolicy(undefined, 'en-US')).toBe('Unconfigured')
    })
  })

  describe('formatCapabilityScope 设备能力作用域', () => {
    it('应准确映射 Mechanical 与 Operational', () => {
      expect(formatCapabilityScope('Mechanical', 'zh-CN')).toBe('机械极限 (Mechanical)')
      expect(formatCapabilityScope('Mechanical', 'en-US')).toBe('Mechanical Limit')
      expect(formatCapabilityScope('Operational', 'zh-CN')).toBe('运行工艺包络 (Operational)')
      expect(formatCapabilityScope('Operational', 'en-US')).toBe('Operational Envelope')
    })
  })

  describe('formatCapabilityLifecycle 生命周期', () => {
    it('应准确映射 Draft, Active, Superseded', () => {
      expect(formatCapabilityLifecycle('Draft', 'zh-CN')).toBe('草稿 (Draft)')
      expect(formatCapabilityLifecycle('Active', 'zh-CN')).toBe('已生效 (Active)')
      expect(formatCapabilityLifecycle('Superseded', 'zh-CN')).toBe('已废弃 (Superseded)')

      expect(formatCapabilityLifecycle('Draft', 'en-US')).toBe('Draft')
      expect(formatCapabilityLifecycle('Active', 'en-US')).toBe('Active')
      expect(formatCapabilityLifecycle('Superseded', 'en-US')).toBe('Superseded')
    })
  })

  describe('formatCommandState 命令状态', () => {
    it('遵照 PRD 准确映射 Unknown 为结果未知 / Outcome Unknown', () => {
      expect(formatCommandState('Unknown', 'zh-CN')).toBe('结果未知 (Unknown)')
      expect(formatCommandState('Unknown', 'en-US')).toBe('Outcome Unknown')
    })

    it('应准确映射 Completed, Executing, Failed, TimedOut', () => {
      expect(formatCommandState('Completed', 'zh-CN')).toBe('已完成 (Completed)')
      expect(formatCommandState('Failed', 'zh-CN')).toBe('失败 (Failed)')
      expect(formatCommandState('TimedOut', 'en-US')).toBe('Timed Out')
    })
  })

  describe('formatClientRuntimeState 运行时连接状态', () => {
    it('应映射 Live, Resyncing, Disconnected', () => {
      expect(formatClientRuntimeState('Live', 'zh-CN')).toBe('实时在线 (Live)')
      expect(formatClientRuntimeState('Resyncing', 'zh-CN')).toBe('数据重同步中 (Resyncing)')
      expect(formatClientRuntimeState('Live', 'en-US')).toBe('Live')
      expect(formatClientRuntimeState('Disconnected', 'en-US')).toBe('Disconnected')
    })
  })

  describe('formatDeviceQuality & Freshness', () => {
    it('应映射设备品质与新鲜度', () => {
      expect(formatDeviceQuality('Good', 'zh-CN')).toBe('良好 (Good)')
      expect(formatDeviceQuality('Bad', 'zh-CN')).toBe('故障 (Bad)')
      expect(formatDeviceFreshness('Fresh', 'zh-CN')).toBe('即时 (Fresh)')
      expect(formatDeviceFreshness('Stale', 'zh-CN')).toBe('陈旧 (Stale)')
    })
  })

  describe('formatProblemCode 错误码管道与事实保真', () => {
    it('应对已知 ProblemCode 提供双语简述并保留原始详情与代码', () => {
      const problem = {
        code: 'RecentReauthenticationRequired',
        title: 'Reauth Required',
        detail: 'Admin password reauthentication is required.',
      }
      expect(formatProblemCode(problem, 'zh-CN')).toBe(
        '[需要重新验证管理员密码以完成提权]：Admin password reauthentication is required. (RecentReauthenticationRequired)',
      )
      expect(formatProblemCode(problem, 'en-US')).toBe(
        '[Re-authentication required with current administrator password]: Admin password reauthentication is required. (RecentReauthenticationRequired)',
      )
    })

    it('应对未知 ProblemCode 提供优雅回退并保留详情与代码', () => {
      const unknownProblem = {
        code: 'CustomHardwareError',
        title: 'Hardware Error',
        detail: 'Motor driver 0x4F faulted',
      }
      expect(formatProblemCode(unknownProblem, 'zh-CN')).toBe(
        '[操作未成功]：Motor driver 0x4F faulted (CustomHardwareError)',
      )
      expect(formatProblemCode(unknownProblem, 'en-US')).toBe(
        '[Operation Failed]: Motor driver 0x4F faulted (CustomHardwareError)',
      )
    })

    it('应对无 detail 的错误正常格式化', () => {
      const problem = { code: 'InvalidCredentials', title: 'Unauthorized' }
      expect(formatProblemCode(problem, 'zh-CN')).toBe('[账号或密码错误]：Unauthorized (InvalidCredentials)')
    })

    it('应对常见的纯英文认证报错自动转换为规范中文处置指引', () => {
      const problem = {
        code: 'InvalidCredentials',
        title: 'Authentication failed',
        detail: 'The credentials are invalid or the account is unavailable.',
      }
      expect(formatProblemCode(problem, 'zh-CN')).toBe(
        '[账号或密码错误]：用户名或密码错误，或该账号处于不可用状态。请核对大小写及账号拼写后重试。 (InvalidCredentials)',
      )
      expect(formatProblemCode(problem, 'en-US')).toBe(
        '[Invalid account or password]: The credentials are invalid or the account is unavailable. (InvalidCredentials)',
      )
    })
  })

  describe('formatCommandFailure 命令终态失败事实保真管道', () => {
    it('Completed 状态或空命令返回空字符串', () => {
      expect(formatCommandFailure(null, 'zh-CN')).toBe('')
      expect(formatCommandFailure(undefined, 'en-US')).toBe('')
      expect(formatCommandFailure({ state: 'Completed' }, 'zh-CN')).toBe('')
    })

    it('含有 failureCode 时保留终态并接入 formatProblemCode 管道', () => {
      const failedCommand = {
        commandType: 'SystemConfig.Save',
        state: 'Failed',
        failureCode: 'PackagingDimensionsOutsideOperationalCapability',
        failureDetail: 'Length exceeds 500mm',
      }
      expect(formatCommandFailure(failedCommand, 'zh-CN')).toBe(
        'SystemConfig.Save 失败 (Failed) · [包装箱尺寸超出当前生效的运行工艺包络 (Operational Envelope)]：Length exceeds 500mm (PackagingDimensionsOutsideOperationalCapability)',
      )
      expect(formatCommandFailure(failedCommand, 'en-US')).toBe(
        'SystemConfig.Save Failed · [Packaging dimensions outside active operational capability envelope]: Length exceeds 500mm (PackagingDimensionsOutsideOperationalCapability)',
      )
    })

    it('服务端返回 state: Unknown 时必须保留终态且显式包含人工对账警示，严禁误报为 Operation Failed', () => {
      const unknownCommand = {
        commandType: 'SystemConfig.Save',
        state: 'Unknown',
        failureCode: 'DeviceTimeout',
        failureDetail: 'Gateway unreachable',
      }
      const zh = formatCommandFailure(unknownCommand, 'zh-CN')
      expect(zh).toContain('SystemConfig.Save 结果未知 (Unknown)')
      expect(zh).toContain('请勿重复提交，请核对审计日志或联系运维人工对账。')
      expect(zh).toContain('Gateway unreachable (DeviceTimeout)')
      expect(zh).not.toContain('操作未成功')

      const en = formatCommandFailure(unknownCommand, 'en-US')
      expect(en).toContain('SystemConfig.Save Outcome Unknown')
      expect(en).toContain('Outcome is Unknown. Do not resubmit; verify audit log or reconcile manually.')
      expect(en).toContain('Gateway unreachable (DeviceTimeout)')
      expect(en).not.toContain('Operation Failed')
    })

    it('无 failureCode 时保真呈现 commandType、state 与 failureDetail', () => {
      const rejectedCommand = {
        commandType: 'User.Create',
        state: 'Rejected',
        failureCode: null,
        failureDetail: 'Gateway refused execution',
      }
      expect(formatCommandFailure(rejectedCommand, 'zh-CN')).toBe(
        'User.Create 已拒绝 (Rejected)：Gateway refused execution',
      )
      expect(formatCommandFailure(rejectedCommand, 'en-US')).toBe(
        'User.Create Rejected: Gateway refused execution',
      )
    })
  })

  describe('formatCommandErrorInfo 与 formatQueryErrorInfo 响应式结构化适配', () => {
    it('formatCommandErrorInfo 能正确格式化 terminal、exception 与 unknownOutcome', () => {
      expect(
        formatCommandErrorInfo(
          {
            kind: 'terminal',
            command: {
              commandType: 'User.Disable',
              state: 'Failed',
              failureCode: 'CannotDisableSelf',
              failureDetail: null,
            },
          },
          'zh-CN',
        ),
      ).toContain('User.Disable 失败 (Failed)')

      expect(
        formatCommandErrorInfo(
          {
            kind: 'exception',
            commandType: 'User.Create',
            cause: new Error('Network error'),
          },
          'en-US',
        ),
      ).toBe('User.Create Failed: Network error')

      expect(
        formatCommandErrorInfo(
          {
            kind: 'unknownOutcome',
            commandType: 'SystemConfig.Save',
            commandId: 'cmd-999',
            reason: 'reconcile-timeout',
          },
          'en-US',
        ),
      ).toContain('Outcome is Unknown')
    })

    it('formatQueryErrorInfo 能正确格式化 key 与 cause', () => {
      const mockT = (key: string) => (key === 'system.queryFailedUsers' ? '用户查询失败' : key)
      expect(formatQueryErrorInfo({ key: 'system.queryFailedUsers' }, 'zh-CN', mockT)).toBe('用户查询失败')

      expect(
        formatQueryErrorInfo(
          { cause: new Error('DB busy'), fallbackKey: 'system.queryFailed' },
          'en-US',
          () => 'Query failed',
        ),
      ).toBe('Query failed: DB busy')
    })

    it('formatQueryErrorInfo 默认 fallbackKey 使用真实字典中的 system.queryFailed', () => {
      const createRealT = (loc: 'zh-CN' | 'en-US') => (key: string) => {
        const parts = key.split('.')
        const ns = parts[0] ?? ''
        const k = parts[1] ?? ''
        return (messages[loc] as Record<string, Record<string, string>>)[ns]?.[k] ?? key
      }

      expect(formatQueryErrorInfo({ cause: new Error('DB busy') }, 'zh-CN', createRealT('zh-CN'))).toBe(
        '系统查询失败: DB busy',
      )

      expect(formatQueryErrorInfo({ cause: new Error('DB busy') }, 'en-US', createRealT('en-US'))).toBe(
        'System query failed: DB busy',
      )
    })

    it('capabilities.unknownOutcome 与 system.declaredPermissions 在双语字典中均对齐', () => {
      const zhUnknown = messages['zh-CN'].capabilities.unknownOutcome
      const enUnknown = messages['en-US'].capabilities.unknownOutcome
      expect(zhUnknown).toContain('{type}')
      expect(zhUnknown).toContain('{id}')
      expect(enUnknown).toContain('{type}')
      expect(enUnknown).toContain('{id}')

      const zhDeclared = messages['zh-CN'].system.declaredPermissions
      const enDeclared = messages['en-US'].system.declaredPermissions
      expect(zhDeclared).toBe('已声明 {count} 项 · v{version}')
      expect(enDeclared).toBe('{count} declared · v{version}')
    })
  })

  describe('formatRailClientState 状态指示轨紧凑客户端连接状态', () => {
    it('应精确映射契约 ClientRuntimeState 枚举（Offline、Stale 等）', () => {
      expect(formatRailClientState('Offline', 'zh-CN')).toBe('离线')
      expect(formatRailClientState('Offline', 'en-US')).toBe('Offline')
      expect(formatRailClientState('Stale', 'zh-CN')).toBe('数据滞后')
      expect(formatRailClientState('Stale', 'en-US')).toBe('Stale')
      expect(formatRailClientState('Live', 'zh-CN')).toBe('在线')
      expect(formatRailClientState('Live', 'en-US')).toBe('Live')
      expect(formatRailClientState('VersionMismatch', 'zh-CN')).toBe('版本不兼容')
      expect(formatRailClientState('VersionMismatch', 'en-US')).toBe('Version Mismatch')
      expect(formatRailClientState(null, 'zh-CN')).toBe('离线')
      expect(formatRailClientState(undefined, 'en-US')).toBe('Offline')
    })
  })

  describe('formatOperatingMode 运行模式本地化', () => {
    it('应覆盖契约 OperatingMode 枚举（Automatic, Manual, Unknown）', () => {
      expect(formatOperatingMode('Automatic', 'zh-CN')).toBe('自动 (Automatic)')
      expect(formatOperatingMode('Manual', 'zh-CN')).toBe('手动 (Manual)')
      expect(formatOperatingMode('Unknown', 'zh-CN')).toBe('未知 (Unknown)')
      expect(formatOperatingMode('Automatic', 'en-US')).toBe('Automatic')
      expect(formatOperatingMode(null, 'zh-CN')).toBe('未知 (Unknown)')
    })
  })

  describe('formatOperatingState 运行时状态本地化', () => {
    it('应覆盖契约 RuntimeState 枚举（Initializing, Ready, Running, Paused, Recovery, Faulted, Maintenance, Stopping, Unknown）', () => {
      expect(formatOperatingState('Initializing', 'zh-CN')).toBe('初始化中 (Initializing)')
      expect(formatOperatingState('Ready', 'zh-CN')).toBe('就绪 (Ready)')
      expect(formatOperatingState('Running', 'zh-CN')).toBe('运行中 (Running)')
      expect(formatOperatingState('Paused', 'zh-CN')).toBe('暂停 (Paused)')
      expect(formatOperatingState('Recovery', 'zh-CN')).toBe('恢复中 (Recovery)')
      expect(formatOperatingState('Faulted', 'zh-CN')).toBe('故障 (Faulted)')
      expect(formatOperatingState('Maintenance', 'zh-CN')).toBe('维护中 (Maintenance)')
      expect(formatOperatingState('Stopping', 'zh-CN')).toBe('停止中 (Stopping)')
      expect(formatOperatingState('Unknown', 'zh-CN')).toBe('未知 (Unknown)')
      expect(formatOperatingState('Ready', 'en-US')).toBe('Ready')
      expect(formatOperatingState(null, 'zh-CN')).toBe('未知 (Unknown)')
    })
  })

  describe('formatRailOperatingMode 状态轨紧凑运行模式（防视口截断）', () => {
    it('中文模式下紧凑纯中文输出无英文全称括号（仅 2 字符 ~48px）', () => {
      expect(formatRailOperatingMode('Automatic', 'zh-CN')).toBe('自动')
      expect(formatRailOperatingMode('Manual', 'zh-CN')).toBe('手动')
      expect(formatRailOperatingMode('Unknown', 'zh-CN')).toBe('未知')
      expect(formatRailOperatingMode(null, 'zh-CN')).toBe('未知')
      expect(formatRailOperatingMode(undefined, 'zh-CN')).toBe('未知')
    })

    it('英文模式下精确对应英文枚举', () => {
      expect(formatRailOperatingMode('Automatic', 'en-US')).toBe('Automatic')
      expect(formatRailOperatingMode('Manual', 'en-US')).toBe('Manual')
      expect(formatRailOperatingMode('Unknown', 'en-US')).toBe('Unknown')
    })
  })

  describe('formatRailOperatingState 状态轨紧凑运行时状态（防视口截断）', () => {
    it('中文模式下紧凑纯中文输出无英文全称括号（仅 2-4 字符 ~56px）', () => {
      expect(formatRailOperatingState('Initializing', 'zh-CN')).toBe('初始化中')
      expect(formatRailOperatingState('Ready', 'zh-CN')).toBe('就绪')
      expect(formatRailOperatingState('Running', 'zh-CN')).toBe('运行中')
      expect(formatRailOperatingState('Paused', 'zh-CN')).toBe('暂停')
      expect(formatRailOperatingState('Recovery', 'zh-CN')).toBe('恢复中')
      expect(formatRailOperatingState('Faulted', 'zh-CN')).toBe('故障')
      expect(formatRailOperatingState('Maintenance', 'zh-CN')).toBe('维护中')
      expect(formatRailOperatingState('Stopping', 'zh-CN')).toBe('停止中')
      expect(formatRailOperatingState('Unknown', 'zh-CN')).toBe('未知')
      expect(formatRailOperatingState(null, 'zh-CN')).toBe('未知')
      expect(formatRailOperatingState(undefined, 'zh-CN')).toBe('未知')
    })

    it('英文模式下精确对应英文枚举', () => {
      expect(formatRailOperatingState('Maintenance', 'en-US')).toBe('Maintenance')
      expect(formatRailOperatingState('Ready', 'en-US')).toBe('Ready')
      expect(formatRailOperatingState('Running', 'en-US')).toBe('Running')
    })
  })

  describe('formatCommandUnknownOutcome 未知结果双语告警', () => {
    it('支持提交回执未确认场景（receipt-unconfirmed），保留 commandId 并警告不可重复提交', () => {
      const zh = formatCommandUnknownOutcome('SystemConfig.Save', 'cmd-rec-1', 'zh-CN', 'receipt-unconfirmed')
      expect(zh).toContain('SystemConfig.Save 已尝试提交（ID: cmd-rec-1）')
      expect(zh).toContain('提交回执未确认')
      expect(zh).toContain('未知 (Unknown)')
      expect(zh).toContain('请勿重复提交')

      const en = formatCommandUnknownOutcome('SystemConfig.Save', 'cmd-rec-1', 'en-US', 'receipt-unconfirmed')
      expect(en).toContain('SystemConfig.Save submission attempted (ID: cmd-rec-1)')
      expect(en).toContain('receipt confirmation was lost or timed out')
      expect(en).toContain('Outcome is Unknown')
      expect(en).toContain('Do not resubmit')
    })

    it('支持受理后对账超时场景（reconcile-timeout），保留 commandId 并警告不可重复提交', () => {
      const zh = formatCommandUnknownOutcome('User.Disable', 'cmd-rec-2', 'zh-CN', 'reconcile-timeout')
      expect(zh).toContain('User.Disable 已受理（ID: cmd-rec-2）')
      expect(zh).toContain('状态对账超时/网络查询中断')
      expect(zh).toContain('未知 (Unknown)')
      expect(zh).toContain('请勿重复提交')

      const en = formatCommandUnknownOutcome('User.Disable', 'cmd-rec-2', 'en-US', 'reconcile-timeout')
      expect(en).toContain('User.Disable accepted (ID: cmd-rec-2)')
      expect(en).toContain('reconciliation query timed out or failed')
      expect(en).toContain('Outcome is Unknown')
      expect(en).toContain('Do not resubmit')
    })
  })
})
