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
} from '@/utils/formatters'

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
  })

  describe('formatCommandFailure 命令终态失败事实保真管道', () => {
    it('Completed 状态或空命令返回空字符串', () => {
      expect(formatCommandFailure(null, 'zh-CN')).toBe('')
      expect(formatCommandFailure(undefined, 'en-US')).toBe('')
      expect(formatCommandFailure({ state: 'Completed' }, 'zh-CN')).toBe('')
    })

    it('含有 failureCode 时接入 formatProblemCode 管道', () => {
      const failedCommand = {
        commandType: 'SystemConfig.Save',
        state: 'Failed',
        failureCode: 'PackagingDimensionsOutsideOperationalCapability',
        failureDetail: 'Length exceeds 500mm',
      }
      expect(formatCommandFailure(failedCommand, 'zh-CN')).toBe(
        '[包装箱尺寸超出当前生效的运行工艺包络 (Operational Envelope)]：Length exceeds 500mm (PackagingDimensionsOutsideOperationalCapability)',
      )
      expect(formatCommandFailure(failedCommand, 'en-US')).toBe(
        '[Packaging dimensions outside active operational capability envelope]: Length exceeds 500mm (PackagingDimensionsOutsideOperationalCapability)',
      )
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
})
