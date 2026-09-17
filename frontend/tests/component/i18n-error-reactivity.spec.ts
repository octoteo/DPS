import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey as servicesKey } from '@/app/service-key'
import { i18n } from '@/i18n'
import SettingsView from '@/modules/system/SettingsView.vue'
import UsersView from '@/modules/system/UsersView.vue'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { ApplicationError } from '@/api/http-client'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

describe('前端国际化自适应与命令错误事实保真闭环测试', () => {
  let pinia: ReturnType<typeof createPinia>

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    // 默认恢复中文环境
    i18n.global.locale.value = 'zh-CN'

    const session = useSessionStore()
    session.replaceUser({
      userId: 'admin-test',
      userName: 'admin',
      displayName: '系统管理员',
      roles: ['Administrator'],
      permissions: ['System.Read', 'System.Configure', 'System.Manage', 'User.Manage', 'Role.Manage'],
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

  it('P1: 服务端返回 state: Unknown 时保留终态，提供对账警告，且绝对不显示 Operation Failed', async () => {
    const submit = vi.fn().mockResolvedValue({
      commandId: 'cmd-unknown-1',
      correlationId: 'corr-unknown-1',
      currentState: 'Accepted',
      acceptedAt: timestamp,
      version: 1,
    })
    const get = vi.fn().mockResolvedValue({
      commandId: 'cmd-unknown-1',
      commandType: 'SystemConfig.Save',
      state: 'Unknown',
      version: 1,
      createdAt: timestamp,
      updatedAt: timestamp,
      correlationId: 'corr-unknown-1',
      failureCode: 'DeviceTimeout',
      failureDetail: 'Gateway connection timed out',
    })
    const systemConfigs = vi.fn().mockResolvedValue({
      items: [
        {
          code: 'test.param',
          name: '测试参数',
          value: '1',
          groupCode: 'test',
          isSystem: false,
          orderNo: 1,
          remark: '',
          version: 1,
          updatedBy: 'admin',
          updatedAt: timestamp,
        },
      ],
      page: 1,
      pageSize: 50,
      total: 1,
    })

    const services = {
      query: {
        systemConfigs,
        deploymentSettings: vi.fn().mockResolvedValue({ siteConstraints: [] }),
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit, get },
      realtime: {},
      coordinator: {},
    } as unknown as AppServices

    // 1. 中文环境下提交
    const wrapper = mount(SettingsView, {
      global: {
        plugins: [pinia, i18n],
        provide: { [servicesKey as symbol]: services },
      },
    })
    await flushPromises()

    const rows = wrapper.findAll('tbody tr')
    const editBtn = rows[0]?.findAll('button').find((b) => b.text().includes('编辑'))
    if (!editBtn) throw new Error('Edit button missing')
    await editBtn.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('.confirm-dialog')
    const textarea = dialog.find('textarea')
    if (textarea.exists()) {
      await textarea.setValue('operator-edit-reason')
    }
    const confirmBtn = dialog.findAll('button').find((b) => b.text().includes('确认提交命令'))
    if (!confirmBtn) throw new Error('Confirm button missing')
    await confirmBtn.trigger('click')
    await flushPromises()

    const alertEl = wrapper.find('.inline-alert')
    expect(alertEl.exists()).toBe(true)
    const zhText = alertEl.text()
    // 必须包含结果未知终态
    expect(zhText).toContain('SystemConfig.Save 结果未知 (Unknown)')
    // 必须包含对账警告
    expect(zhText).toContain('请勿重复提交，请核对审计日志或联系运维人工对账。')
    // 必须保真包含 failureCode 与 failureDetail
    expect(zhText).toContain('Gateway connection timed out (DeviceTimeout)')
    // 严禁误报为常规操作失败
    expect(zhText).not.toContain('操作未成功')

    // 2. 动态切换至英文环境 (验证 P2 与 P1 协同)
    i18n.global.locale.value = 'en-US'
    await flushPromises()

    const enText = alertEl.text()
    // 英文下必须自适应更新
    expect(enText).toContain('SystemConfig.Save Outcome Unknown')
    expect(enText).toContain('Outcome is Unknown. Do not resubmit; verify audit log or reconcile manually.')
    expect(enText).toContain('Gateway connection timed out (DeviceTimeout)')
    expect(enText).not.toContain('Operation Failed')
  })

  it('P2: 已显示的错误（包括业务拒绝与列表查询异常）会随语言切换响应式更新', async () => {
    const users = {
      items: [
        {
          userId: 'target-1',
          userName: 'test-user',
          displayName: '测试用户',
          roles: ['Operator'],
          isDisabled: false,
          requiresPasswordChange: false,
          createdAt: timestamp,
          lastLoginAt: null,
          version: 1,
        },
      ],
    }
    const roles = { items: [], permissionCatalog: [] }

    const submit = vi.fn().mockRejectedValue(
      new ApplicationError({
        type: 'urn:problem:CannotDisableSelf',
        title: 'Forbidden',
        status: 400,
        detail: 'Administrator cannot disable self account',
        code: 'CannotDisableSelf',
        instance: '/api/v1/commands/User.Disable',
        correlationId: 'corr-test-1',
      }),
    )

    const services = {
      query: {
        systemUsers: vi.fn().mockResolvedValue(users),
        systemRoles: vi.fn().mockResolvedValue(roles),
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit, get: vi.fn() },
      realtime: {},
      coordinator: {},
    } as unknown as AppServices

    const wrapper = mount(UsersView, {
      global: {
        plugins: [pinia, i18n],
        provide: { [servicesKey as symbol]: services },
      },
    })
    await flushPromises()

    // 点击禁用
    const disableBtn = wrapper.findAll('tbody tr button').find((b) => b.text().includes('禁用'))
    if (!disableBtn) throw new Error('Disable button missing')
    await disableBtn.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('.confirm-dialog')
    const confirmBtn = dialog.findAll('button').find((b) => b.text().includes('确认提交命令'))
    if (!confirmBtn) throw new Error('Confirm button missing')
    await confirmBtn.trigger('click')
    await flushPromises()

    const alertEl = wrapper.find('.inline-alert')
    expect(alertEl.exists()).toBe(true)
    // 中文下断言
    expect(alertEl.text()).toContain('当前管理员不能禁用自身账号')

    // 动态切换为英文
    i18n.global.locale.value = 'en-US'
    await flushPromises()

    // 错误信息随语言切换自动重绘为英文
    expect(alertEl.text()).toContain('Administrator cannot disable self account')
    expect(alertEl.text()).not.toContain('当前管理员不能禁用自身账号')
  })

  it('P3: 禁用用户的高风险弹窗在英文环境下完整呈现英文风险说明与操作指引', async () => {
    // 切换至英文环境
    i18n.global.locale.value = 'en-US'

    const users = {
      items: [
        {
          userId: 'user-to-disable',
          userName: 'operator-1',
          displayName: 'Line Operator 1',
          roles: ['Operator'],
          isDisabled: false,
          requiresPasswordChange: false,
          createdAt: timestamp,
          lastLoginAt: null,
          version: 2,
        },
      ],
    }

    const services = {
      query: {
        systemUsers: vi.fn().mockResolvedValue(users),
        systemRoles: vi.fn().mockResolvedValue({ items: [], permissionCatalog: [] }),
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: { submit: vi.fn(), get: vi.fn() },
      realtime: {},
      coordinator: {},
    } as unknown as AppServices

    const wrapper = mount(UsersView, {
      global: {
        plugins: [pinia, i18n],
        provide: { [servicesKey as symbol]: services },
      },
    })
    await flushPromises()

    // 打开禁用弹窗
    const disableBtn = wrapper.findAll('tbody tr button').find((b) => b.text().includes('Disable'))
    if (!disableBtn) throw new Error('Disable button missing')
    await disableBtn.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('.confirm-dialog')
    expect(dialog.exists()).toBe(true)

    // 验证标题为英文
    expect(dialog.find('header strong').text()).toBe('Disable User Account')

    // 验证影响说明为英文
    const ddElements = dialog.findAll('dd')
    const impactText = ddElements[2]?.text()
    expect(impactText).toContain('The account will be disabled unidirectionally')
    expect(impactText).not.toContain('账号将被单向禁用')

    // 验证当前状态为英文
    const stateText = ddElements[1]?.text()
    expect(stateText).toBe('Enabled')

    // 验证默认原因为英文
    const reasonTextarea = dialog.find('textarea')
    expect((reasonTextarea.element as HTMLTextAreaElement).value).toBe(
      'Production line role change or account deactivation',
    )
  })

  it('HighRiskConfirmDialog: 内部再认证错误响应式自适应语言切换', async () => {
    i18n.global.locale.value = 'zh-CN'
    const session = useSessionStore()
    if (session.user) {
      session.replaceUser({
        ...session.user,
        recentReauthenticationUntil: null,
      })
    }

    const reauthenticate = vi.fn().mockRejectedValue(
      new ApplicationError({
        type: 'urn:problem:InvalidCredentials',
        title: 'Unauthorized',
        status: 401,
        detail: 'Unauthorized',
        code: 'InvalidCredentials',
        instance: '/api/v1/auth/reauthenticate',
        correlationId: 'corr-test-2',
      }),
    )

    const services = {
      auth: {
        reauthenticate,
        refreshAntiforgery: vi.fn().mockResolvedValue(undefined),
      },
    } as unknown as AppServices

    const wrapper = mount(HighRiskConfirmDialog, {
      props: {
        open: true,
        title: '测试高风险操作',
        target: 'Test Target',
        currentState: 'Active',
        impact: 'Impact description',
        requiresReason: true,
        requiresReauthentication: true,
        defaultReason: '测试操作原因',
      },
      global: {
        plugins: [pinia, i18n],
        provide: { [servicesKey as symbol]: services },
      },
    })
    await flushPromises()

    const passwordInput = wrapper.find('input[type="password"]')
    await passwordInput.setValue('wrong-password')

    const submitBtn = wrapper.findAll('footer button').find((b) => b.text().includes('确认提交命令'))
    if (!submitBtn) throw new Error('Submit button missing')
    await submitBtn.trigger('click')
    await flushPromises()

    const errorEl = wrapper.find('.confirm-error')
    expect(errorEl.exists()).toBe(true)
    expect(errorEl.text()).toContain('账号或密码错误')

    // 切换语言为英文
    i18n.global.locale.value = 'en-US'
    await flushPromises()

    expect(errorEl.text()).toContain('Invalid account or password')
    expect(errorEl.text()).not.toContain('账号或密码错误')
  })
})
