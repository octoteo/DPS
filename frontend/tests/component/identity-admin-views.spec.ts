import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey as servicesKey } from '@/app/service-key'
import UsersView from '@/modules/system/UsersView.vue'
import RolesView from '@/modules/system/RolesView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

function makeUser(overrides: Record<string, unknown> = {}) {
  return {
    userId: 'u-1',
    userName: 'line-operator',
    displayName: '产线操作员',
    roles: ['Operator'],
    isDisabled: false,
    requiresPasswordChange: false,
    createdAt: timestamp,
    lastLoginAt: null,
    version: 2,
    ...overrides,
  }
}

function makeRole(overrides: Record<string, unknown> = {}) {
  return {
    roleId: 'r-1',
    name: 'shift-lead',
    displayName: '班组长',
    isSystemRole: false,
    permissions: ['Production.Read'],
    userCount: 2,
    rowVersion: 3,
    ...overrides,
  }
}

function servicesWith(query: Record<string, unknown>, commands: Record<string, unknown> = {}) {
  return {
    query,
    auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
    commands: {
      submit: vi.fn().mockResolvedValue({
        commandId: 'cmd-1',
        correlationId: 'corr-1',
        currentState: 'Accepted',
        acceptedAt: timestamp,
        version: 1,
        duplicate: false,
      }),
      get: vi.fn().mockResolvedValue({
        commandId: 'cmd-1',
        commandType: 'User.Create',
        state: 'Completed',
        version: 2,
        createdAt: timestamp,
        updatedAt: timestamp,
        correlationId: 'corr-1',
        failureCode: null,
        failureDetail: null,
      }),
      ...commands,
    },
    realtime: {},
    coordinator: {},
  } as unknown as AppServices
}

describe('identity admin views', () => {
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
      permissions: ['User.Manage', 'Role.Manage'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      // 高风险命令对话框的再认证已有效，确认提交不再走密码再认证分支。
      recentReauthenticationUntil: '2099-01-01T00:05:00.000Z',
    })
    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = makeBootstrap({ currentUser: session.user })
    runtime.snapshot = makeSnapshot({ operatingMode: 'Manual', runtimeState: 'Maintenance' })
  })

  it('users view wires create / assign-roles / reset-password commands', async () => {
    const users = { items: [makeUser()] }
    const roles = { items: [makeRole()], permissionCatalog: ['Production.Read'] }
    const wrapper = mount(UsersView, {
      global: {
        plugins: [pinia],
        provide: {
          [servicesKey as symbol]: servicesWith({
            systemUsers: vi.fn().mockResolvedValue(users),
            systemRoles: vi.fn().mockResolvedValue(roles),
          }),
        },
      },
    })
    await flushPromises()

    expect(wrapper.text()).toContain('line-operator')
    // 三个命令入口均可用（有权限 + Manual/Maintenance + 角色目录可查）。
    const buttons = wrapper.findAll('button')
    for (const label of ['＋ 新增用户', '重置密码', '角色']) {
      const button = buttons.find((candidate) => candidate.text().includes(label))
      if (!button) throw new Error(`Button missing: ${label}`)
      expect(button.attributes('disabled')).toBeUndefined()
    }
  })

  it('users view disables write actions without User.Manage', async () => {
    const session = useSessionStore()
    session.replaceUser({
      userId: 'viewer-1',
      userName: 'viewer',
      displayName: '只读',
      roles: ['Viewer'],
      permissions: ['Trace.Read'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: '2099-01-01T00:05:00.000Z',
    })
    const wrapper = mount(UsersView, {
      global: {
        plugins: [pinia],
        provide: {
          [servicesKey as symbol]: servicesWith({
            systemUsers: vi.fn().mockResolvedValue({ items: [makeUser()] }),
            systemRoles: vi.fn().mockResolvedValue({ items: [], permissionCatalog: [] }),
          }),
        },
      },
    })
    await flushPromises()

    const createButton = wrapper
      .findAll('button')
      .find((candidate) => candidate.text().includes('＋ 新增用户'))
    expect(createButton?.attributes('disabled')).toBeDefined()
    expect(createButton?.attributes('title') ?? '').toContain('User.Manage')
  })

  it('users view submits User.Create with roles and temporary password', async () => {
    const submit = vi.fn().mockResolvedValue({
      commandId: 'cmd-create-1',
      correlationId: 'corr-1',
      currentState: 'Accepted',
      acceptedAt: timestamp,
      version: 1,
      duplicate: false,
    })
    const get = vi.fn().mockResolvedValue({
      commandId: 'cmd-create-1',
      commandType: 'User.Create',
      state: 'Completed',
      version: 2,
      createdAt: timestamp,
      updatedAt: timestamp,
      correlationId: 'corr-1',
      failureCode: null,
      failureDetail: null,
    })
    const wrapper = mount(UsersView, {
      global: {
        plugins: [pinia],
        provide: {
          [servicesKey as symbol]: servicesWith(
            {
              systemUsers: vi.fn().mockResolvedValue({ items: [] }),
              systemRoles: vi.fn().mockResolvedValue({ items: [makeRole()], permissionCatalog: [] }),
            },
            { submit, get },
          ),
        },
      },
    })
    await flushPromises()

    const createButton = wrapper
      .findAll('button')
      .find((candidate) => candidate.text().includes('＋ 新增用户'))
    if (!createButton) throw new Error('Create button missing')
    await createButton.trigger('click')
    const dialog = wrapper.find('.confirm-dialog')
    expect(dialog.exists()).toBe(true)
    const inputs = dialog.findAll('input')
    const [userNameInput, displayNameInput, temporaryPasswordInput] = inputs
    if (!userNameInput || !displayNameInput || !temporaryPasswordInput) {
      throw new Error('Create dialog inputs missing')
    }
    await userNameInput.setValue('new-operator')
    await displayNameInput.setValue('新操作员')
    await temporaryPasswordInput.setValue('Temp-Passw0rd!')
    await dialog.find('input[type="checkbox"]').setValue(true)
    await dialog.find('textarea').setValue('新员工入职')
    const confirm = dialog.findAll('button').find((button) => button.text().includes('确认提交命令'))
    if (!confirm) throw new Error('Confirm button missing')
    await confirm.trigger('click')
    await flushPromises()

    const [commandType, request] = submit.mock.calls[0] as [
      string,
      {
        payload: {
          userName: string
          displayName: string
          temporaryPassword: string
          roleNames: string[]
        }
      },
    ]
    expect(commandType).toBe('User.Create')
    expect(request.payload).toEqual({
      userName: 'new-operator',
      displayName: '新操作员',
      temporaryPassword: 'Temp-Passw0rd!',
      roleNames: ['shift-lead'],
    })
  })

  it('roles view renders catalog and enables grant editor for custom roles', async () => {
    const roles = {
      items: [makeRole()],
      permissionCatalog: ['Production.Read', 'Alarm.Read', 'Alarm.Acknowledge'],
    }
    const wrapper = mount(RolesView, {
      global: {
        plugins: [pinia],
        provide: {
          [servicesKey as symbol]: servicesWith({ systemRoles: vi.fn().mockResolvedValue(roles) }),
        },
      },
    })
    await flushPromises()

    expect(wrapper.text()).toContain('shift-lead')
    expect(wrapper.text()).toContain('原子权限目录（3）')
    const grantButton = wrapper.findAll('button').find((candidate) => candidate.text().includes('授权（v3）'))
    expect(grantButton?.attributes('disabled')).toBeUndefined()
    if (!grantButton) throw new Error('Grant button missing')
    await grantButton.trigger('click')
    const dialog = wrapper.find('.permission-matrix')
    expect(dialog.exists()).toBe(true)
    expect(dialog.text()).toContain('Alarm.Acknowledge')
  })

  it('roles view submits Role.SavePermissions with expectedVersion', async () => {
    const submit = vi.fn().mockResolvedValue({
      commandId: 'cmd-save-1',
      correlationId: 'corr-1',
      currentState: 'Accepted',
      acceptedAt: timestamp,
      version: 1,
      duplicate: false,
    })
    const get = vi.fn().mockResolvedValue({
      commandId: 'cmd-save-1',
      commandType: 'Role.SavePermissions',
      state: 'Completed',
      version: 2,
      createdAt: timestamp,
      updatedAt: timestamp,
      correlationId: 'corr-1',
      failureCode: null,
      failureDetail: null,
    })
    const roles = {
      items: [makeRole()],
      permissionCatalog: ['Production.Read', 'Alarm.Read'],
    }
    const wrapper = mount(RolesView, {
      global: {
        plugins: [pinia],
        provide: {
          [servicesKey as symbol]: servicesWith(
            { systemRoles: vi.fn().mockResolvedValue(roles) },
            { submit, get },
          ),
        },
      },
    })
    await flushPromises()

    const grantButton = wrapper.findAll('button').find((candidate) => candidate.text().includes('授权（v3）'))
    if (!grantButton) throw new Error('Grant button missing')
    await grantButton.trigger('click')
    const dialog = wrapper.find('.confirm-dialog')
    await dialog.find('textarea').setValue('班组权限调整')
    const confirm = dialog.findAll('button').find((button) => button.text().includes('确认提交命令'))
    if (!confirm) throw new Error('Confirm button missing')
    await confirm.trigger('click')
    await flushPromises()

    const [commandType, request] = submit.mock.calls[0] as [
      string,
      { expectedVersion: number; payload: { roleName: string; permissions: string[] } },
    ]
    expect(commandType).toBe('Role.SavePermissions')
    expect(request.expectedVersion).toBe(3)
    expect(request.payload.roleName).toBe('shift-lead')
    expect(request.payload.permissions).toEqual(['Production.Read'])
  })
})
