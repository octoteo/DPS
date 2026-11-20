import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey as servicesKey } from '@/app/service-key'
import SettingsView from '@/modules/system/SettingsView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import type { DeploymentSettings, SystemConfig, SystemConfigs } from '@/contracts/production'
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

function makeDeploymentSettings(overrides: Partial<DeploymentSettings> = {}): DeploymentSettings {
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
    siteConstraints: [
      { key: 'MaxPalletHeightMm', value: '1800' },
      { key: 'AllowedLabelFaces', value: 'Side,Front' },
    ],
    ...overrides,
  }
}

function createSampleConfigs(): SystemConfigs {
  return {
    items: [
      makeConfig({
        code: 'security.session.lifetimeMinutes',
        name: '会话时长（分钟）',
        value: '480',
        groupCode: 'security',
        isSystem: true,
      }),
      makeConfig({
        code: 'hmi.custom.pageSize',
        name: 'HMI分页大小',
        value: '50',
        groupCode: 'hmi',
        isSystem: false,
      }),
    ],
    page: 1,
    pageSize: 200,
    total: 2,
  }
}

describe('SettingsView component tests', () => {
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
      permissions: ['System.Configure', 'System.Read'],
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

  it('renders system configs table and deployment settings sections', async () => {
    const querySystemConfigs = vi.fn().mockResolvedValue(createSampleConfigs())
    const queryDeployment = vi.fn().mockResolvedValue(makeDeploymentSettings())
    const services = {
      query: {
        systemConfigs: querySystemConfigs,
        deploymentSettings: queryDeployment,
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: {
        submit: vi.fn(),
        get: vi.fn(),
      },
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

    expect(wrapper.text()).toContain('security.session.lifetimeMinutes')
    expect(wrapper.text()).toContain('会话时长（分钟）')
    expect(wrapper.text()).toContain('hmi.custom.pageSize')
    expect(wrapper.text()).toContain('HMI分页大小')

    expect(wrapper.text()).toContain('内置')
    expect(wrapper.text()).toContain('自定义')

    expect(wrapper.text()).toContain('安全与会话')
    expect(wrapper.text()).toContain('运行时队列')
    expect(wrapper.text()).toContain('现场工艺约束')
    expect(wrapper.text()).toContain('MaxPalletHeightMm')

    const inputs = wrapper.findAll('.setting-field input')
    const has1800 = inputs.some((input) => (input.element as HTMLInputElement).value === '1800')
    expect(has1800).toBe(true)
  })

  it('disables delete button for built-in configs and allows for custom configs', async () => {
    const querySystemConfigs = vi.fn().mockResolvedValue(createSampleConfigs())
    const queryDeployment = vi.fn().mockResolvedValue(makeDeploymentSettings())
    const services = {
      query: {
        systemConfigs: querySystemConfigs,
        deploymentSettings: queryDeployment,
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: {
        submit: vi.fn(),
        get: vi.fn(),
      },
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

    const rows = wrapper.findAll('tbody tr')
    expect(rows.length).toBe(2)

    const firstRow = rows[0]
    if (!firstRow) throw new Error('First row missing')
    const builtInDeleteBtn = firstRow.findAll('button').find((b) => b.text().includes('删除'))
    expect(builtInDeleteBtn).toBeDefined()
    expect(builtInDeleteBtn?.attributes('disabled')).toBeDefined()
    expect(builtInDeleteBtn?.attributes('data-disabled-reason')).toBe('内置参数不可删除，可清空其值')

    const secondRow = rows[1]
    if (!secondRow) throw new Error('Second row missing')
    const customDeleteBtn = secondRow.findAll('button').find((b) => b.text().includes('删除'))
    expect(customDeleteBtn).toBeDefined()
    expect(customDeleteBtn?.attributes('disabled')).toBeUndefined()
  })

  it('invokes query with filters when group or search is supplied', async () => {
    const querySystemConfigs = vi.fn().mockResolvedValue(createSampleConfigs())
    const queryDeployment = vi.fn().mockResolvedValue(makeDeploymentSettings())
    const services = {
      query: {
        systemConfigs: querySystemConfigs,
        deploymentSettings: queryDeployment,
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: {
        submit: vi.fn(),
        get: vi.fn(),
      },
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

    const inputs = wrapper.findAll('.filter-input')
    const searchInput = inputs[1]
    if (!searchInput) throw new Error('Search input missing')

    await searchInput.setValue('custom')
    await searchInput.trigger('change')
    await flushPromises()

    expect(querySystemConfigs).toHaveBeenCalledWith(
      expect.objectContaining({
        search: 'custom',
      }),
    )
  })

  it('opens edit dialog when edit button is clicked on a config', async () => {
    const querySystemConfigs = vi.fn().mockResolvedValue(createSampleConfigs())
    const queryDeployment = vi.fn().mockResolvedValue(makeDeploymentSettings())
    const services = {
      query: {
        systemConfigs: querySystemConfigs,
        deploymentSettings: queryDeployment,
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: {
        submit: vi.fn(),
        get: vi.fn(),
      },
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

    const rows = wrapper.findAll('tbody tr')
    const firstRow = rows[0]
    if (!firstRow) throw new Error('First row missing')
    const editBtn = firstRow.findAll('button').find((b) => b.text().includes('编辑'))
    if (!editBtn) throw new Error('Edit button missing')

    await editBtn.trigger('click')
    await flushPromises()

    expect(wrapper.text()).toContain('编辑系统参数')
  })

  it('opens create dialog when clicking add button', async () => {
    const querySystemConfigs = vi.fn().mockResolvedValue(createSampleConfigs())
    const queryDeployment = vi.fn().mockResolvedValue(makeDeploymentSettings())
    const services = {
      query: {
        systemConfigs: querySystemConfigs,
        deploymentSettings: queryDeployment,
      },
      auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
      commands: {
        submit: vi.fn(),
        get: vi.fn(),
      },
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

    const addBtn = wrapper.find('.page-actions button')
    expect(addBtn.text()).toContain('新增参数')
    expect(addBtn.attributes('disabled')).toBeUndefined()

    await addBtn.trigger('click')
    await flushPromises()

    expect(wrapper.text()).toContain('新增系统参数')
  })

  it('submits edit command when confirmed in dialog and reloads configs', async () => {
    const querySystemConfigs = vi.fn().mockResolvedValue(createSampleConfigs())
    const queryDeployment = vi.fn().mockResolvedValue(makeDeploymentSettings())
    const submit = vi.fn().mockResolvedValue({
      commandId: 'cmd-cfg-1',
      correlationId: 'corr-cfg-1',
      currentState: 'Accepted',
      acceptedAt: timestamp,
      version: 1,
      duplicate: false,
    })
    const get = vi.fn().mockResolvedValue({
      commandId: 'cmd-cfg-1',
      commandType: 'SystemConfig.Save',
      state: 'Completed',
      version: 2,
      createdAt: timestamp,
      updatedAt: timestamp,
      correlationId: 'corr-cfg-1',
      failureCode: null,
      failureDetail: null,
    })

    const services = {
      query: {
        systemConfigs: querySystemConfigs,
        deploymentSettings: queryDeployment,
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

    const rows = wrapper.findAll('tbody tr')
    const secondRow = rows[1]
    if (!secondRow) throw new Error('Second row missing')
    const editBtn = secondRow.findAll('button').find((b) => b.text().includes('编辑'))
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

    const call = submit.mock.calls[0] as unknown as [
      string,
      {
        reason: string
        expectedVersion?: number
        payload: { code: string }
      },
      { targetStateEvidence?: boolean },
    ]
    expect(call[0]).toBe('SystemConfig.Save')
    expect(call[1].reason).toBe('operator-edit-reason')
    expect(call[1].expectedVersion).toBe(1)
    expect(call[1].payload.code).toBe('hmi.custom.pageSize')
    expect(call[2].targetStateEvidence).toBe(true)
    expect(querySystemConfigs).toHaveBeenCalledTimes(2)
  })

  it('renders process.carton.defaultTareWeightKg in process-benchmark benchmark card', async () => {
    const systemConfigs = vi.fn().mockResolvedValue({
      items: [
        makeConfig({
          code: 'process.carton.defaultTareWeightKg',
          name: '纸箱默认标称皮重',
          value: '1.0',
          groupCode: 'process',
          orderNo: 65,
        }),
      ],
      total: 1,
      page: 1,
      pageSize: 20,
    })

    const services = {
      query: {
        systemConfigs,
        deploymentSettings: vi.fn().mockResolvedValue(makeDeploymentSettings()),
      },
      command: { submit: vi.fn() },
      coordinator: {},
    } as unknown as AppServices

    const wrapper = mount(SettingsView, {
      global: {
        plugins: [pinia],
        provide: { [servicesKey as symbol]: services },
      },
    })
    await flushPromises()

    expect(wrapper.text()).toContain('纸箱默认标称皮重')
    const input = wrapper.find<HTMLInputElement>('input#input-process\\.carton\\.defaultTareWeightKg')
    expect(input.exists()).toBe(true)
    expect(input.element.value).toBe('1.0')
  })
})
