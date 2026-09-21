import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey as servicesKey } from '@/app/service-key'
import SettingsView from '@/modules/system/SettingsView.vue'
import UsersView from '@/modules/system/UsersView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import type { DeploymentSettings, SystemConfig, SystemConfigs } from '@/contracts/production'
import { ApplicationError } from '@/api/http-client'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

function makeConfig(overrides: Partial<SystemConfig> = {}): SystemConfig {
  return {
    code: 'test.custom.key',
    name: '测试自定义参数',
    value: '100',
    groupCode: 'test',
    isSystem: false,
    orderNo: 10,
    remark: '测试备注',
    version: 1,
    updatedBy: 'admin',
    updatedAt: timestamp,
    ...overrides,
  }
}

function makeDeploymentSettings(): DeploymentSettings {
  return {
    transportMode: 'HttpLan',
    sessionLifetimeMinutesDefault: 480,
    runtimeQueueCapacity: 256,
    executionQueueCapacity: 64,
    outboxBatchSize: 128,
    outboxPollIntervalMilliseconds: 50,
    communicationDefaultTimeoutMs: 5000,
    communicationReconnectMinMs: 1000,
    communicationReconnectMaxMs: 30000,
    persistenceBusyTimeoutSeconds: 5,
    serverReleaseId: 'test-server-release',
    hmiReleaseId: 'test-hmi-release',
    apiContractVersion: '2.1.0',
    realtimeContractVersion: '2.1.0',
    siteConstraints: [],
  }
}

describe('CQRS 错误管道解耦：命令终态失败不被后续投影查询冲刷', () => {
  let pinia: ReturnType<typeof createPinia>

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    const session = useSessionStore()
    session.replaceUser({
      userId: 'admin-1',
      userName: 'admin',
      displayName: '管理员',
      roles: ['Administrator'],
      permissions: ['System.Read', 'System.Configure', 'System.Manage', 'User.Manage'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: '2099-01-01T00:05:00.000Z',
    })
    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = makeBootstrap({ currentUser: session.user })
    runtime.snapshot = makeSnapshot({ operatingMode: 'Manual', runtimeState: 'Maintenance' })
  })

  it('SettingsView: SystemConfig.Save 失败后，随后 loadConfigs 成功，命令失败信息依然稳固展示', async () => {
    const configs: SystemConfigs = { items: [makeConfig()], page: 1, pageSize: 50, total: 1 }
    const deployment = makeDeploymentSettings()
    const submit = vi.fn().mockResolvedValue({
      commandId: 'cmd-fail-1',
      correlationId: 'corr-fail-1',
      currentState: 'Accepted',
      acceptedAt: timestamp,
      version: 1,
    })
    const get = vi.fn().mockResolvedValue({
      commandId: 'cmd-fail-1',
      commandType: 'SystemConfig.Save',
      state: 'Rejected',
      version: 1,
      createdAt: timestamp,
      updatedAt: timestamp,
      correlationId: 'corr-fail-1',
      failureCode: 'RecentReauthenticationRequired',
      failureDetail: 'Session escalation expired',
    })
    const systemConfigs = vi.fn().mockResolvedValue(configs)

    const services = {
      query: {
        systemConfigs,
        deploymentSettings: vi.fn().mockResolvedValue(deployment),
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit, get },
      realtime: {},
      coordinator: {},
    } as unknown as AppServices

    const wrapper = mount(SettingsView, {
      global: {
        plugins: [pinia],
        provide: { [servicesKey as symbol]: services },
      },
    })
    await flushPromises()

    // 打开编辑弹窗
    const rows = wrapper.findAll('tbody tr')
    const editBtn = rows[0]?.findAll('button').find((b) => b.text().includes('编辑'))
    if (!editBtn) throw new Error('Edit button missing')
    await editBtn.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('.confirm-dialog')
    expect(dialog.exists()).toBe(true)

    const reasonTextarea = dialog.find('textarea')
    if (reasonTextarea.exists()) {
      await reasonTextarea.setValue('operator-edit-reason')
    }

    const confirmBtn = dialog.findAll('button').find((button) => button.text().includes('确认提交命令'))
    if (!confirmBtn) throw new Error('Confirm button missing')
    await confirmBtn.trigger('click')
    await flushPromises()

    // 验证命令已被执行，且 loadConfigs 被触发重载
    expect(submit).toHaveBeenCalled()
    expect(systemConfigs).toHaveBeenCalledTimes(2) // 初始化 1 次 + 命令完成后 1 次

    // 关键断言：错误警报元素依然存在，且包含格式化后的错误码与详情，未被 loadConfigs 的成功清空！
    const alert = wrapper.find('.inline-alert')
    expect(alert.exists()).toBe(true)
    expect(alert.text()).toContain('RecentReauthenticationRequired')
    expect(alert.text()).toContain('Session escalation expired')
  })

  it('UsersView: User.Disable 失败后，随后 loadUsers 成功，命令失败信息依然稳固展示', async () => {
    const users = {
      items: [
        {
          userId: 'u-target',
          userName: 'target-operator',
          displayName: '目标操作员',
          roles: ['Operator'],
          isDisabled: false,
          requiresPasswordChange: false,
          createdAt: timestamp,
          lastLoginAt: null,
          version: 2,
        },
      ],
    }
    const roles = { items: [], permissionCatalog: [] }
    const submit = vi.fn().mockResolvedValue({
      commandId: 'cmd-user-fail',
      correlationId: 'corr-user-fail',
      currentState: 'Accepted',
      acceptedAt: timestamp,
      version: 1,
    })
    const get = vi.fn().mockResolvedValue({
      commandId: 'cmd-user-fail',
      commandType: 'User.Disable',
      state: 'Failed',
      version: 1,
      createdAt: timestamp,
      updatedAt: timestamp,
      correlationId: 'corr-user-fail',
      failureCode: 'ConcurrencyConflict',
      failureDetail: 'User version already updated',
    })
    const systemUsers = vi.fn().mockResolvedValue(users)

    const services = {
      query: {
        systemUsers,
        systemRoles: vi.fn().mockResolvedValue(roles),
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit, get },
      realtime: {},
      coordinator: {},
    } as unknown as AppServices

    const wrapper = mount(UsersView, {
      global: {
        plugins: [pinia],
        provide: { [servicesKey as symbol]: services },
      },
    })
    await flushPromises()

    // 点击禁用按钮
    const disableButton = wrapper
      .findAll('.user-table tbody tr button')
      .find((b) => b.text().includes('禁用'))
    if (!disableButton) throw new Error('Disable button missing')
    await disableButton.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('.confirm-dialog')
    expect(dialog.exists()).toBe(true)

    const reasonTextarea = dialog.find('textarea')
    if (reasonTextarea.exists()) {
      await reasonTextarea.setValue('operator-disable-reason')
    }

    const confirmBtn = dialog.findAll('button').find((button) => button.text().includes('确认提交命令'))
    if (!confirmBtn) throw new Error('Confirm button missing')
    await confirmBtn.trigger('click')
    await flushPromises()

    expect(submit).toHaveBeenCalled()
    expect(systemUsers).toHaveBeenCalledTimes(2)

    // 关键断言：错误警报依然存在
    const alert = wrapper.find('.inline-alert')
    expect(alert.exists()).toBe(true)
    expect(alert.text()).toContain('ConcurrencyConflict')
    expect(alert.text()).toContain('User version already updated')
  })

  it('SettingsView: 命令受理后轮询超时抛出异常，状态保持为 Unknown 且保留 commandId，显示警示文案', async () => {
    const configs: SystemConfigs = { items: [makeConfig()], page: 1, pageSize: 50, total: 1 }
    const deployment = makeDeploymentSettings()
    const submit = vi.fn().mockResolvedValue({
      commandId: 'cmd-timeout-123',
      correlationId: 'corr-timeout-123',
      currentState: 'Accepted',
      acceptedAt: timestamp,
      version: 1,
    })
    // 模拟受理后轮询阶段发生网络中断或对账异常
    const get = vi.fn().mockRejectedValue(new Error('Command reconciliation network interrupted'))
    const systemConfigs = vi.fn().mockResolvedValue(configs)

    const services = {
      query: {
        systemConfigs,
        deploymentSettings: vi.fn().mockResolvedValue(deployment),
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit, get },
      realtime: {},
      coordinator: {},
    } as unknown as AppServices

    const wrapper = mount(SettingsView, {
      global: {
        plugins: [pinia],
        provide: { [servicesKey as symbol]: services },
      },
    })
    await flushPromises()

    // 打开编辑弹窗
    const rows = wrapper.findAll('tbody tr')
    const editBtn = rows[0]?.findAll('button').find((b) => b.text().includes('编辑'))
    if (!editBtn) throw new Error('Edit button missing')
    await editBtn.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('.confirm-dialog')
    expect(dialog.exists()).toBe(true)

    const reasonTextarea = dialog.find('textarea')
    if (reasonTextarea.exists()) {
      await reasonTextarea.setValue('operator-edit-reason')
    }

    const confirmBtn = dialog.findAll('button').find((button) => button.text().includes('确认提交命令'))
    if (!confirmBtn) throw new Error('Confirm button missing')

    // 触发提交
    await confirmBtn.trigger('click')
    await flushPromises()

    // 关键断言：不能显示为 Failed，而必须是 Unknown 并包含 commandId 且警告不可重复提交
    const alert = wrapper.find('.inline-alert')
    expect(alert.exists()).toBe(true)
    const alertText = alert.text()
    expect(alertText).toContain('Unknown')
    expect(alertText).toContain('cmd-timeout-123')
    expect(alertText).toContain('请勿重复提交')
  })

  it('SettingsView: 提交阶段断网丢失回执，预生成的 commandId 被保全且状态进入 Unknown 警告不可重复提交', async () => {
    const configs: SystemConfigs = { items: [makeConfig()], page: 1, pageSize: 50, total: 1 }
    const deployment = makeDeploymentSettings()
    // 模拟在 submit 阶段网络中断或服务端未及时响应
    const submit = vi.fn().mockRejectedValue(new Error('NetworkError: Failed to fetch receipt'))
    const get = vi.fn()
    const systemConfigs = vi.fn().mockResolvedValue(configs)

    const services = {
      query: {
        systemConfigs,
        deploymentSettings: vi.fn().mockResolvedValue(deployment),
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit, get },
      realtime: {},
      coordinator: {},
    } as unknown as AppServices

    const wrapper = mount(SettingsView, {
      global: {
        plugins: [pinia],
        provide: { [servicesKey as symbol]: services },
      },
    })
    await flushPromises()

    // 打开编辑弹窗并提交
    const rows = wrapper.findAll('tbody tr')
    const editBtn = rows[0]?.findAll('button').find((b) => b.text().includes('编辑'))
    if (!editBtn) throw new Error('Edit button missing')
    await editBtn.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('.confirm-dialog')
    const reasonTextarea = dialog.find('textarea')
    if (reasonTextarea.exists()) {
      await reasonTextarea.setValue('operator-reason')
    }
    const confirmBtn = dialog.findAll('button').find((button) => button.text().includes('确认提交命令'))
    if (!confirmBtn) throw new Error('Confirm button missing')

    await confirmBtn.trigger('click')
    await flushPromises()

    // 关键断言：决不能误判为 Failed，必须是 Unknown，必须提示“提交回执未确认”与“请勿重复提交”，且保留有 UUID
    const alert = wrapper.find('.inline-alert')
    expect(alert.exists()).toBe(true)
    const alertText = alert.text()
    expect(alertText).toContain('Unknown')
    expect(alertText).toContain('提交回执未确认')
    expect(alertText).toContain('请勿重复提交')
    // 确保保留了生成的 commandId（包含标准的 UUID 模式）
    expect(alertText).toMatch(/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/i)
  })

  it('SettingsView: 前端安全门禁阻断（409 ApplicationError 明确拒绝），正确判定为拒绝受理并不误判为 Unknown', async () => {
    const configs: SystemConfigs = { items: [makeConfig()], page: 1, pageSize: 50, total: 1 }
    const deployment = makeDeploymentSettings()
    // 模拟服务端或前端门禁返回 409 明确拒绝
    const submit = vi.fn().mockRejectedValue(
      new ApplicationError({
        type: 'about:blank',
        title: 'Command 被 HMI 安全门禁阻断',
        status: 409,
        code: 'CommandGateRejected',
        detail: 'Line is not in Maintenance mode.',
        correlationId: 'client',
      }),
    )
    const get = vi.fn()
    const systemConfigs = vi.fn().mockResolvedValue(configs)

    const services = {
      query: {
        systemConfigs,
        deploymentSettings: vi.fn().mockResolvedValue(deployment),
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit, get },
      realtime: {},
      coordinator: {},
    } as unknown as AppServices

    const wrapper = mount(SettingsView, {
      global: {
        plugins: [pinia],
        provide: { [servicesKey as symbol]: services },
      },
    })
    await flushPromises()

    // 打开编辑弹窗并提交
    const rows = wrapper.findAll('tbody tr')
    const editBtn = rows[0]?.findAll('button').find((b) => b.text().includes('编辑'))
    if (!editBtn) throw new Error('Edit button missing')
    await editBtn.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('.confirm-dialog')
    const reasonTextarea = dialog.find('textarea')
    if (reasonTextarea.exists()) {
      await reasonTextarea.setValue('operator-reason')
    }
    const confirmBtn = dialog.findAll('button').find((button) => button.text().includes('确认提交命令'))
    if (!confirmBtn) throw new Error('Confirm button missing')

    await confirmBtn.trigger('click')
    await flushPromises()

    // 关键断言：此时明确拒绝受理，必须明确展示拒绝信息，决不能误判为 Unknown，也不提示不可重复提交
    const alert = wrapper.find('.inline-alert')
    expect(alert.exists()).toBe(true)
    const alertText = alert.text()
    expect(alertText).not.toContain('Unknown')
    expect(alertText).not.toContain('请勿重复提交')
    expect(alertText).toContain('CommandGateRejected')
    expect(alertText).toContain('Line is not in Maintenance mode.')
  })

  it('SettingsView: 受理后轮询查询抛出 403 权限降级，决不能误判为写命令被拒绝，必须判定为 Unknown 并保留 Command ID', async () => {
    const configs: SystemConfigs = { items: [makeConfig()], page: 1, pageSize: 50, total: 1 }
    const deployment = makeDeploymentSettings()
    // 模拟服务端返回受理 202
    const submit = vi.fn().mockResolvedValue({
      commandId: 'cmd-reconcile-403-uuid',
      correlationId: 'corr-reconcile-403',
      currentState: 'Accepted',
      acceptedAt: timestamp,
      version: 1,
    })
    // 模拟后续查询因操作员权限在轮询期间被收回而返回 403 Forbidden
    const get = vi.fn().mockRejectedValue(
      new ApplicationError({
        type: 'about:blank',
        title: 'Forbidden',
        status: 403,
        code: 'Forbidden',
        detail: 'Operator permission downgraded during reconcile polling.',
        correlationId: 'reconcile-poll',
      }),
    )
    const systemConfigs = vi.fn().mockResolvedValue(configs)

    const services = {
      query: {
        systemConfigs,
        deploymentSettings: vi.fn().mockResolvedValue(deployment),
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit, get },
      realtime: {},
      coordinator: {},
    } as unknown as AppServices

    const wrapper = mount(SettingsView, {
      global: {
        plugins: [pinia],
        provide: { [servicesKey as symbol]: services },
      },
    })
    await flushPromises()

    // 打开编辑弹窗并提交
    const rows = wrapper.findAll('tbody tr')
    const editBtn = rows[0]?.findAll('button').find((b) => b.text().includes('编辑'))
    if (!editBtn) throw new Error('Edit button missing')
    await editBtn.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('.confirm-dialog')
    const reasonTextarea = dialog.find('textarea')
    if (reasonTextarea.exists()) {
      await reasonTextarea.setValue('operator-edit-reconcile')
    }
    const confirmBtn = dialog.findAll('button').find((button) => button.text().includes('确认提交命令'))
    if (!confirmBtn) throw new Error('Confirm button missing')

    await confirmBtn.trigger('click')
    await flushPromises()

    // 核心断言：
    // 1. 查询被拒绝绝不能等同于写命令被拒绝，必须判定为 Unknown
    // 2. 必须显式展示未知提示和请勿重复提交
    // 3. 必须保留并展示 accepted 阶段的 commandId
    const alert = wrapper.find('.inline-alert')
    expect(alert.exists()).toBe(true)
    const alertText = alert.text()
    expect(alertText).toContain('Unknown')
    expect(alertText).toContain('请勿重复提交')
    expect(alertText).toContain('cmd-reconcile-403-uuid')
    expect(alertText).toContain('状态对账超时/网络查询中断')
  })

  it('SettingsView: 写命令成功执行完成后，随后的后台列表刷新 loadConfigs 失败，写命令终态保持 Completed，不被反向污染', async () => {
    const configs: SystemConfigs = { items: [makeConfig()], page: 1, pageSize: 50, total: 1 }
    const deployment = makeDeploymentSettings()
    // 模拟写命令顺利完成
    const submit = vi.fn().mockResolvedValue({
      commandId: 'cmd-completed-ok',
      correlationId: 'corr-ok',
      currentState: 'Accepted',
      acceptedAt: timestamp,
      version: 1,
    })
    const get = vi.fn().mockResolvedValue({
      commandId: 'cmd-completed-ok',
      commandType: 'SystemConfig.Save',
      state: 'Completed',
      version: 2,
      createdAt: timestamp,
      updatedAt: timestamp,
      correlationId: 'corr-ok',
      failureCode: null,
      failureDetail: null,
    })
    // 模拟初始化查询成功，但保存成功后的后台 loadConfigs 发生网络故障
    const systemConfigs = vi
      .fn()
      .mockResolvedValueOnce(configs)
      .mockRejectedValueOnce(new Error('Background network drop during configs refresh'))

    const services = {
      query: {
        systemConfigs,
        deploymentSettings: vi.fn().mockResolvedValue(deployment),
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit, get },
      realtime: {},
      coordinator: {},
    } as unknown as AppServices

    const wrapper = mount(SettingsView, {
      global: {
        plugins: [pinia],
        provide: { [servicesKey as symbol]: services },
      },
    })
    await flushPromises()

    // 打开编辑弹窗并提交
    const rows = wrapper.findAll('tbody tr')
    const editBtn = rows[0]?.findAll('button').find((b) => b.text().includes('编辑'))
    if (!editBtn) throw new Error('Edit button missing')
    await editBtn.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('.confirm-dialog')
    const reasonTextarea = dialog.find('textarea')
    if (reasonTextarea.exists()) {
      await reasonTextarea.setValue('operator-save')
    }
    const confirmBtn = dialog.findAll('button').find((button) => button.text().includes('确认提交命令'))
    if (!confirmBtn) throw new Error('Confirm button missing')

    await confirmBtn.trigger('click')
    await flushPromises()

    // 核心断言：
    // 1. 写命令自身已成功执行，处于 Completed 状态（commandError 为 null）
    // 2. 错误警报展示的只是后台数据查询失败的提示，绝不宣称写命令失败或 Unknown
    const alert = wrapper.find('.inline-alert')
    expect(alert.exists()).toBe(true)
    const alertText = alert.text()
    expect(alertText).toContain('系统参数查询失败')
    expect(alertText).toContain('cmd-completed-ok')
    expect(alertText).not.toContain('Unknown')
    expect(alertText).not.toContain('请勿重复提交')
  })
})
