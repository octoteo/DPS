import { describe, expect, it, vi, beforeEach } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import DevicesView from '@/modules/devices/DevicesView.vue'
import DiagnosticsView from '@/modules/devices/DiagnosticsView.vue'
import DeviceEditorDialog from '@/modules/devices/DeviceEditorDialog.vue'
import DeviceDetailDrawer from '@/modules/devices/DeviceDetailDrawer.vue'
import type {
  DeviceLedgerItem,
  DeviceLedgerSavePayload,
  DeviceProfilesResponse,
  DeviceDiagnosticsResponse,
} from '@/contracts/production'

const mockDevices: DeviceLedgerItem[] = [
  {
    deviceId: 'ROBOT-01',
    name: '1号码垛机器人',
    deviceType: 'Robot',
    deviceProfile: 'GantryRobot.V1',
    protocol: 'OpcUa',
    connectionProfile: '{"host":"192.168.1.10","port":4840}',
    bindingProfile: '{"profileId":"GantryRobot.V1.OpcUa"}',
    timingProfile: null,
    enabled: true,
    criticality: 'Critical',
    revision: 2,
    activeRevision: 2,
    configurationSha256: 'sha-01',
    activationPhase: 'None',
    createdAtUtc: '2026-09-29T10:00:00.000Z',
    updatedAtUtc: '2026-09-29T10:00:00.000Z',
  },
  {
    deviceId: 'CONVEYOR-01',
    name: '主进料输送线',
    deviceType: 'Conveyor',
    deviceProfile: 'Conveyor.V1',
    protocol: 'OpcUa',
    connectionProfile: '{"host":"192.168.1.20","port":4840}',
    bindingProfile: '{"profileId":"Conveyor.V1.OpcUa"}',
    timingProfile: null,
    enabled: true,
    criticality: 'Normal',
    revision: 3,
    activeRevision: 2, // 有草稿待生效
    configurationSha256: 'sha-02',
    activationPhase: 'None',
    createdAtUtc: '2026-09-29T10:00:00.000Z',
    updatedAtUtc: '2026-09-29T10:00:00.000Z',
  },
]

const mockProfiles: DeviceProfilesResponse = {
  profiles: [
    {
      profileId: 'GantryRobot.V1',
      displayName: '龙门码垛机器人',
      supportedProtocols: ['OpcUa'],
      defaultConnectionProfileJson: '{"host":"127.0.0.1","port":4840}',
      defaultBindingProfileJson: '{"profileId":"GantryRobot.V1.OpcUa"}',
      defaultTimingProfileJson: null,
    },
  ],
}

const mockDiagnostics: DeviceDiagnosticsResponse = {
  deviceId: 'ROBOT-01',
  name: '1号码垛机器人',
  deviceType: 'Robot',
  protocol: 'OpcUa',
  activeRevision: 2,
  configurationSha256: 'sha-01',
  runtimeState: 'Ready',
  quality: 'Good',
  freshness: 'Fresh',
  connected: true,
  reconnectCount: 1,
  consecutiveFailures: 0,
  lastHeartbeatUtc: '2026-09-29T10:00:00.000Z',
  latencyMs: 8.5,
  lastError: null,
  isSuspended: false,
  latestWriteAudits: [
    {
      auditId: 'audit-001',
      deviceId: 'ROBOT-01',
      operationKind: 'WritePoint',
      logicalKey: 'Speed',
      valueSummary: '{"speed": 1.5}',
      resultTransportStatus: 'Success',
      protocolStatus: 'Good',
      requestedAtUtc: '2026-09-29T10:00:00.000Z',
      durationMs: 10,
    },
  ],
}

describe('Devices Views', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
  })

  it('DevicesView renders device list with total count and without exposing version numbers', async () => {
    const pinia = createPinia()
    const deviceLedger = vi.fn().mockResolvedValue({
      items: mockDevices,
      page: 1,
      pageSize: 50,
      total: 100, // 服务端 total 为 100
    })
    const deviceProfiles = vi.fn().mockResolvedValue(mockProfiles)

    const wrapper = mount(DevicesView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: {
            query: { deviceLedger, deviceProfiles },
            commands: { submit: vi.fn() },
          } as unknown as AppServices,
        },
        stubs: {
          RouterLink: true,
        },
      },
    })

    await flushPromises()

    expect(deviceLedger).toHaveBeenCalled()
    const text = wrapper.text()

    // 统计卡片必须呈现服务端返回的 total（100）
    expect(text).toContain('100')
    expect(text).toContain('ROBOT-01')
    expect(text).toContain('1号码垛机器人')
    expect(text).toContain('CONVEYOR-01')
    expect(text).toContain('主进料输送线')
    expect(text).toContain('有新草稿待生效')
    expect(text).toContain('已生效运行')

    // 严禁暴露内部技术版本号标签
    expect(text).not.toContain('Revision 2')
    expect(text).not.toContain('ActiveRevision')
    expect(text).not.toContain('snapshotVersion')
    expect(text).not.toContain('Version 2')

    // 验证分页组件布局位置：严禁位于顶部搜索栏，必须位于主表格底部 footer.pager
    expect(wrapper.find('.filter-card .industrial-pagination').exists()).toBe(false)
    expect(wrapper.find('.table-card footer.pager .industrial-pagination').exists()).toBe(true)
  })

  it('DiagnosticsView renders diagnostics details and write audit table with pure Chinese labels', async () => {
    const pinia = createPinia()
    const deviceLedger = vi.fn().mockResolvedValue({
      items: mockDevices,
      page: 1,
      pageSize: 100,
      total: 2,
    })
    const deviceDiagnostics = vi.fn().mockResolvedValue(mockDiagnostics)

    const wrapper = mount(DiagnosticsView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: {
            query: { deviceLedger, deviceDiagnostics },
          } as unknown as AppServices,
        },
        stubs: {
          RouterLink: true,
        },
      },
    })

    await flushPromises()

    expect(deviceDiagnostics).toHaveBeenCalled()
    const text = wrapper.text()

    // 检查核心指标和中文化
    expect(text).toContain('通信已建立')
    expect(text).toContain('8.5 毫秒')
    expect(text).toContain('Speed')
    expect(text).toContain('WritePoint')
    expect(text).toContain('最近写操作与控制审计记录')
    expect(text).toContain('刷新诊断')
    expect(text).toContain('逻辑点位通信配置与状态监控')
    expect(text).not.toContain('写入调试')
    expect(text).not.toContain('activeRevision: 2')
  })

  it('DevicesView provides detail drawer and diagnostic navigation actions', async () => {
    const pinia = createPinia()
    const deviceLedger = vi.fn().mockResolvedValue({
      items: mockDevices,
      page: 1,
      pageSize: 50,
      total: 2,
    })
    const deviceProfiles = vi.fn().mockResolvedValue(mockProfiles)

    const wrapper = mount(DevicesView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: {
            query: { deviceLedger, deviceProfiles },
            commands: { submit: vi.fn() },
          } as unknown as AppServices,
        },
        stubs: {
          RouterLink: true,
        },
      },
    })

    await flushPromises()

    const text = wrapper.text()
    expect(text).toContain('查看配置')
    expect(text).toContain('工程诊断')
    expect(text).toContain('编辑草稿')

    // 点击第一行的「查看配置」
    const viewButtons = wrapper.findAll('button').filter((b) => b.text() === '查看配置')
    expect(viewButtons.length).toBeGreaterThan(0)
    await viewButtons[0]?.trigger('click')
    await flushPromises()

    // 抽屉展开并渲染设备配置详情
    expect(wrapper.text()).toContain('设备配置详情')
    expect(wrapper.text()).toContain('基础台账主数据')
    expect(wrapper.text()).toContain('物理通信连接参数')
  })

  it('DeviceEditorDialog: editing name preserves null timingProfile and protocol defaults', async () => {
    const targetDevice = mockDevices[0] ?? null
    const wrapper = mount(DeviceEditorDialog, {
      props: {
        open: true,
        device: targetDevice, // timingProfile 为 null
        profiles: mockProfiles.profiles,
        saving: false,
        error: null,
      },
    })
    await flushPromises()

    // 仅修改名称
    const nameInput = wrapper.find('#name')
    await nameInput.setValue('重命名码垛机器人')

    // 触发保存
    const allButtons = wrapper.findAll('button')
    const saveBtn = allButtons.find((b) => b.text().includes('保存设备草稿') || b.text().includes('保存'))
    expect(saveBtn).toBeDefined()
    if (saveBtn) {
      await saveBtn.trigger('click')
    }
    await flushPromises()

    expect(wrapper.emitted('save')).toBeTruthy()
    const saveEvent = wrapper.emitted('save')?.[0]?.[0] as {
      payload: DeviceLedgerSavePayload
      reason: string
    }
    expect(saveEvent.payload.name).toBe('重命名码垛机器人')
    expect(saveEvent.payload.timingProfile).toBeNull()
  })

  it('DeviceEditorDialog: clearing optional timing profile fields does not send empty strings or corrupt nulls', async () => {
    const baseDevice = mockDevices[0]
    if (!baseDevice) throw new Error('baseDevice not found')
    const deviceWithTiming: DeviceLedgerItem = {
      ...baseDevice,
      timingProfile: JSON.stringify({
        publishingIntervalMs: 200,
        samplingIntervalMs: 100,
        pollIntervalMs: 500,
        requestTimeoutMs: 3000,
      }),
    }
    const wrapper = mount(DeviceEditorDialog, {
      props: {
        open: true,
        device: deviceWithTiming,
        profiles: mockProfiles.profiles,
        saving: false,
        error: null,
      },
    })
    await flushPromises()

    // 切换到时序 Tab 并清空字段
    const tabBtns = wrapper.findAll('.dialog-tabs .tab-btn')
    const timingTab = tabBtns[2]
    if (timingTab) {
      await timingTab.trigger('click')
    }
    await flushPromises()

    // 清空输入框
    await wrapper.find('#publishInterval').setValue('')
    await wrapper.find('#samplingInterval').setValue('')
    await wrapper.find('#pollInterval').setValue('')
    await wrapper.find('#requestTimeout').setValue('')

    const saveBtn = wrapper.findAll('button').find((b) => b.text().includes('保存'))
    expect(saveBtn).toBeDefined()
    if (saveBtn) {
      await saveBtn.trigger('click')
    }
    await flushPromises()

    expect(wrapper.emitted('save')).toBeTruthy()
    const saveEvent = wrapper.emitted('save')?.[0]?.[0] as {
      payload: DeviceLedgerSavePayload
      reason: string
    }
    if (saveEvent.payload.timingProfile) {
      for (const [, v] of Object.entries(saveEvent.payload.timingProfile)) {
        expect(typeof v).not.toBe('string')
        expect(v).not.toBe('')
      }
    }
  })

  it('DiagnosticsView: switching device discards lagging manual refresh response', async () => {
    const pinia = createPinia()
    let resolveDeviceA: (val: unknown) => void = () => {}
    const pendingA = new Promise((resolve) => {
      resolveDeviceA = resolve
    })

    const deviceDiagnostics = vi.fn().mockImplementation((deviceId: string) => {
      if (deviceId === 'ROBOT-01') {
        return pendingA
      }
      return Promise.resolve({
        ...mockDiagnostics,
        deviceId: 'CONVEYOR-01',
        name: '主进料输送线',
        runtimeState: 'Ready',
        consecutiveFailures: 0,
      })
    })

    const deviceLedger = vi.fn().mockResolvedValue({
      items: mockDevices,
      page: 1,
      pageSize: 100,
      total: 2,
    })

    const wrapper = mount(DiagnosticsView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: {
            query: { deviceLedger, deviceDiagnostics },
          } as unknown as AppServices,
        },
        stubs: {
          RouterLink: true,
        },
      },
    })

    await flushPromises()

    // 当前默认选中 ROBOT-01，触发一次手动刷新（此时处于 pending）
    const refreshBtn = wrapper.findAll('button').find((b) => b.text().includes('刷新诊断'))
    await refreshBtn?.trigger('click')

    // 此时切换到 CONVEYOR-01 设备
    const deviceItems = wrapper.findAll('.device-item')
    expect(deviceItems.length).toBeGreaterThanOrEqual(2)
    const secondDevice = deviceItems[1]
    if (secondDevice) {
      await secondDevice.trigger('click')
    }
    await flushPromises()

    // 此时主视图应该展示 CONVEYOR-01
    expect(wrapper.text()).toContain('主进料输送线')

    // 延迟让 ROBOT-01 的旧刷新 promise resolve，附带旧数据
    resolveDeviceA({
      ...mockDiagnostics,
      deviceId: 'ROBOT-01',
      name: '旧机器人数据-延迟覆盖',
      runtimeState: 'Faulted',
      consecutiveFailures: 999,
    })
    await flushPromises()

    // 验证当前主视图仍然是 CONVEYOR-01，没有被 ROBOT-01 覆盖！
    expect(wrapper.text()).toContain('主进料输送线')
    expect(wrapper.text()).not.toContain('旧机器人数据-延迟覆盖')
    expect(wrapper.text()).not.toContain('999')
  })

  it('DevicesView: activation filter applies before pagination, showing matching item on page 1 and correct total', async () => {
    const pinia = createPinia()
    // 构造 51 台设备，前 50 台已生效（revision === activeRevision），第 51 台有草稿（revision: 2, activeRevision: 1）
    const manyDevices: DeviceLedgerItem[] = Array.from({ length: 51 }, (_, i) => ({
      deviceId: `DEV-${String(i + 1).padStart(3, '0')}`,
      name: `设备-${String(i + 1)}`,
      deviceType: 'Robot',
      deviceProfile: 'GantryRobot.V1',
      protocol: 'OpcUa',
      connectionProfile: '{"host":"127.0.0.1","port":4840}',
      bindingProfile: '{"profileId":"GantryRobot.V1.OpcUa"}',
      timingProfile: null,
      enabled: true,
      criticality: 'Normal',
      revision: i === 50 ? 2 : 1,
      activeRevision: 1, // 第 51 台 revision(2) != activeRevision(1) 有新草稿待生效
      configurationSha256: `sha-${String(i)}`,
      activationPhase: 'None',
      createdAtUtc: '2026-09-29T10:00:00.000Z',
      updatedAtUtc: '2026-09-29T10:00:00.000Z',
    }))

    const deviceLedger = vi.fn().mockImplementation((query?: { page?: number; pageSize?: number }) => {
      const page = query?.page ?? 1
      const pageSize = query?.pageSize ?? 50
      const start = (page - 1) * pageSize
      return Promise.resolve({
        items: manyDevices.slice(start, start + pageSize),
        page,
        pageSize,
        total: 51,
      })
    })

    const deviceProfiles = vi.fn().mockResolvedValue(mockProfiles)

    const wrapper = mount(DevicesView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: {
            query: { deviceLedger, deviceProfiles },
            commands: { submit: vi.fn() },
          } as unknown as AppServices,
        },
        stubs: {
          RouterLink: true,
        },
      },
    })

    await flushPromises()

    // 初始全量状态：第 1 页有 50 台，总计 51
    expect(wrapper.text()).toContain('51')

    // 切换筛选为“包含新草稿待生效” (pendingDraft)
    const filterSelect = wrapper.findAll('select').find((s) => s.html().includes('包含新草稿待生效'))
    expect(filterSelect).toBeDefined()
    if (filterSelect) {
      await filterSelect.setValue('pendingDraft')
    }
    await flushPromises()

    // 关键验证：筛选后第 1 页直接展示 DEV-051，总数为 1
    const text = wrapper.text()
    expect(text).toContain('DEV-051')
    expect(text).toContain('设备-51')
    // 列表里不应包含第 1 页原来的 DEV-001
    expect(text).not.toContain('DEV-001')
    // 列表表格只有 1 行数据
    expect(wrapper.findAll('.data-table tbody tr').length).toBe(1)
  })

  it('DiagnosticsView: switching device resets refreshing button state and keeps it enabled on the new device', async () => {
    const pinia = createPinia()
    let resolveRefreshA: (val: unknown) => void = () => {}
    const refreshPendingA = new Promise((resolve) => {
      resolveRefreshA = resolve
    })

    let isManualRefreshA = false
    const deviceDiagnostics = vi.fn().mockImplementation((deviceId: string) => {
      if (deviceId === 'ROBOT-01') {
        if (isManualRefreshA) {
          return refreshPendingA
        }
        return Promise.resolve(mockDiagnostics)
      }
      return Promise.resolve({
        ...mockDiagnostics,
        deviceId: 'CONVEYOR-01',
        name: '主进料输送线',
        runtimeState: 'Ready',
        consecutiveFailures: 0,
      })
    })

    const deviceLedger = vi.fn().mockResolvedValue({
      items: mockDevices,
      page: 1,
      pageSize: 100,
      total: 2,
    })

    const wrapper = mount(DiagnosticsView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: {
            query: { deviceLedger, deviceDiagnostics },
          } as unknown as AppServices,
        },
        stubs: {
          RouterLink: true,
        },
      },
    })

    await flushPromises()

    // 默认选中 ROBOT-01 并初始加载完成，点击刷新诊断
    const refreshBtn = wrapper.findAll('button').find((b) => b.text().includes('刷新诊断'))
    expect(refreshBtn).toBeDefined()
    isManualRefreshA = true
    await refreshBtn?.trigger('click')

    // 切换到 CONVEYOR-01
    const deviceItems = wrapper.findAll('.device-item')
    expect(deviceItems.length).toBeGreaterThanOrEqual(2)
    await deviceItems[1]?.trigger('click')
    await flushPromises()

    // 切换后，CONVEYOR-01 的刷新按钮必须立即可用（非 disabled，非 busy）
    const refreshBtnAfterSwitch = wrapper.findAll('button').find((b) => b.text().includes('刷新诊断'))
    expect(refreshBtnAfterSwitch).toBeDefined()
    expect(refreshBtnAfterSwitch?.attributes('disabled')).toBeUndefined()
    expect(refreshBtnAfterSwitch?.classes()).not.toContain('is-busy')

    // 此时即使 A 延迟返回
    resolveRefreshA({
      ...mockDiagnostics,
      deviceId: 'ROBOT-01',
      name: '旧机器人数据',
      runtimeState: 'Faulted',
      consecutiveFailures: 1,
    })
    await flushPromises()

    // B 的刷新按钮依然可用
    expect(refreshBtnAfterSwitch?.attributes('disabled')).toBeUndefined()
    expect(refreshBtnAfterSwitch?.classes()).not.toContain('is-busy')
  })

  it('DeviceEditorDialog: renders accurate metadata for PlcHandshake profile without guessing, and unknown points show as unspecified', async () => {
    const baseDevice = mockDevices[0]
    if (!baseDevice) throw new Error('mock device missing')
    const plcDevice: DeviceLedgerItem = {
      ...baseDevice,
      deviceId: 'PLC-01',
      name: '产线握手PLC',
      deviceProfile: 'PlcHandshake.V1',
      bindingProfile: JSON.stringify({
        points: {
          'Inspection.ScaleBarcode': { nodeId: 'ns=2;s=Inspection.ScaleBarcode' },
          'Response.QrBarcode': { nodeId: 'ns=2;s=Response.QrBarcode' },
          'Custom.UnknownField': { nodeId: 'ns=2;s=Custom.Unknown' },
        },
      }),
    }

    const wrapper = mount(DeviceEditorDialog, {
      props: {
        open: true,
        device: plcDevice,
        profiles: [
          ...mockProfiles.profiles,
          {
            profileId: 'PlcHandshake.V1',
            displayName: 'PLC握手协议',
            supportedProtocols: ['OpcUa'],
            defaultConnectionProfileJson: '{"host":"127.0.0.1","port":4840}',
            defaultBindingProfileJson: '{"points":{}}',
            defaultTimingProfileJson: null,
          },
        ],
        saving: false,
        error: null,
      },
    })
    await flushPromises()

    // 切换到「点位映射与操作 (Binding)」标签页
    const tabs = wrapper.findAll('.dialog-tabs button')
    const bindingTab = tabs.find((t) => t.text().includes('Binding') || t.text().includes('点位映射'))
    expect(bindingTab).toBeDefined()
    await bindingTab?.trigger('click')
    await flushPromises()

    const rows = wrapper.findAll('.visual-table tbody tr')
    expect(rows.length).toBe(3)

    // 1. Inspection.ScaleBarcode: String / 只读
    const scaleBarcodeRow = rows.find((r) => r.text().includes('Inspection.ScaleBarcode'))
    expect(scaleBarcodeRow).toBeDefined()
    expect((scaleBarcodeRow?.find('.type-select').element as HTMLSelectElement).value).toBe('String')
    expect((scaleBarcodeRow?.find('.mode-select').element as HTMLSelectElement).value).toBe('ReadOnly')

    // 2. Response.QrBarcode: String / 仅写
    const qrBarcodeRow = rows.find((r) => r.text().includes('Response.QrBarcode'))
    expect(qrBarcodeRow).toBeDefined()
    expect((qrBarcodeRow?.find('.type-select').element as HTMLSelectElement).value).toBe('String')
    expect((qrBarcodeRow?.find('.mode-select').element as HTMLSelectElement).value).toBe('WriteOnly')

    // 3. Custom.UnknownField: 未指定 / 未指定
    const unknownRow = rows.find((r) => r.text().includes('Custom.UnknownField'))
    expect(unknownRow).toBeDefined()
    expect((unknownRow?.find('.type-select').element as HTMLSelectElement).value).toBe('未指定')
    expect((unknownRow?.find('.mode-select').element as HTMLSelectElement).value).toBe('Unspecified')
  })

  it('DeviceEditorDialog: timing profile has no queueSize field in UI and payload', async () => {
    const targetDevice = mockDevices[0] ?? null
    const wrapper = mount(DeviceEditorDialog, {
      props: {
        open: true,
        device: targetDevice,
        profiles: mockProfiles.profiles,
        saving: false,
        error: null,
      },
    })
    await flushPromises()

    // 切换到「采集与时序」标签页
    const tabs = wrapper.findAll('.dialog-tabs button')
    const timingTab = tabs.find((t) => t.text().includes('时序') || t.text().includes('采集'))
    expect(timingTab).toBeDefined()
    await timingTab?.trigger('click')
    await flushPromises()

    // 验证 UI 中不存在通知队列深度输入框
    expect(wrapper.find('#queueSizeInput').exists()).toBe(false)
    expect(wrapper.text()).not.toContain('通知队列深度')

    // 输入发布周期并保存
    await wrapper.find('#publishInterval').setValue(250)
    const saveBtn = wrapper.findAll('button').find((b) => b.text().includes('保存'))
    expect(saveBtn).toBeDefined()
    await saveBtn?.trigger('click')
    await flushPromises()

    expect(wrapper.emitted('save')).toBeTruthy()
    const saveEvent = wrapper.emitted('save')?.[0]?.[0] as {
      payload: DeviceLedgerSavePayload
      reason: string
    }
    const timing = saveEvent.payload.timingProfile as Record<string, unknown>
    expect(timing).toBeDefined()
    expect(timing.publishingIntervalMs).toBe(250)
    expect(timing.queueSize).toBeUndefined()
    expect(timing.QueueSize).toBeUndefined()
  })

  it('DiagnosticsView: completing stale refresh of previous device does not unlock active refresh of new device or overwrite data', async () => {
    let resolveA: (v: unknown) => void = () => {}
    const pendingA = new Promise((r) => {
      resolveA = r
    })
    let resolveB1: (v: unknown) => void = () => {}
    const pendingB1 = new Promise((r) => {
      resolveB1 = r
    })

    let bRefreshes = 0
    const snapshotData = (id: string, latencyMs = 100) => ({
      deviceId: id,
      name: id,
      deviceType: 'Robot',
      protocol: 'OpcUa',
      activeRevision: 1,
      configurationSha256: 'sha-01',
      runtimeState: 'Ready',
      quality: 'Good',
      freshness: 'Fresh',
      connected: true,
      reconnectCount: 0,
      consecutiveFailures: 0,
      lastHeartbeatUtc: null,
      latencyMs,
      lastError: null,
      isSuspended: false,
      latestWriteAudits: [],
    })

    const deviceDiagnostics = vi.fn((id: string, limit?: number) => {
      if (limit !== 5) return Promise.resolve(snapshotData(id))
      if (id === 'ROBOT-01') return pendingA
      bRefreshes++
      return pendingB1
    })

    const pinia = createPinia()
    const wrapper = mount(DiagnosticsView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: {
            query: {
              deviceLedger: vi.fn().mockResolvedValue({
                items: mockDevices,
                total: 2,
              }),
              deviceDiagnostics,
            },
          } as unknown as AppServices,
        },
        stubs: { RouterLink: true },
      },
    })
    await flushPromises()

    const getRefreshBtn = () => {
      const btn = wrapper.findAll('button').find((b) => b.text() === '刷新诊断')
      if (!btn) throw new Error('refresh button missing')
      return btn
    }

    // 1. 在 ROBOT-01 上点击手动刷新
    await getRefreshBtn().trigger('click')
    expect(deviceDiagnostics).toHaveBeenCalledWith('ROBOT-01', 5)

    // 2. 切换到 CONV-01
    const devItems = wrapper.findAll('.device-item')
    expect(devItems.length).toBeGreaterThanOrEqual(2)
    await devItems[1]?.trigger('click')
    await flushPromises()

    // 3. 在 CONV-01 上发起刷新 B1
    await getRefreshBtn().trigger('click')
    expect(bRefreshes).toBe(1)
    expect(getRefreshBtn().attributes('disabled')).toBeDefined()

    // 4. ROBOT-01 的旧请求 A 完成返回
    resolveA(snapshotData('ROBOT-01', 111))
    await flushPromises()

    // 5. 关键断言：旧请求 A 的完成绝不能解除 CONV-01 正在进行的刷新锁
    expect(getRefreshBtn().attributes('disabled')).toBeDefined()

    // 6. CONV-01 的 B1 终于返回
    resolveB1(snapshotData('CONV-01', 333))
    await flushPromises()

    // 7. 此时刷新完成，按钮恢复可用，且展示 CONV-01 的数据
    expect(getRefreshBtn().attributes('disabled')).toBeUndefined()
    expect(wrapper.text()).toContain('333.0 毫秒')
    expect(wrapper.text()).not.toContain('111.0 毫秒')
  })

  it('DeviceEditorDialog & DiagnosticsView: CodeReader.V1 and PlcHandshake.V1 Int64 sequence metadata are rendered correctly', async () => {
    const baseDevice = mockDevices[0]
    if (!baseDevice) throw new Error('mock device missing')

    // 1. CodeReader.V1 在 DeviceEditorDialog 中应匹配到 String/DateTime 元数据，而不是未指定
    const codeReaderDevice: DeviceLedgerItem = {
      ...baseDevice,
      deviceId: 'CR-01',
      name: '读码器01',
      deviceProfile: 'CodeReader.V1',
      bindingProfile: JSON.stringify({
        points: {
          'Data.LastCode': { kind: 'Point', source: 'Code' },
          'Data.LastReadTime': { kind: 'Point', source: 'ReadTime' },
        },
      }),
    }
    const crEditor = mount(DeviceEditorDialog, {
      props: {
        open: true,
        device: codeReaderDevice,
        profiles: mockProfiles.profiles,
        saving: false,
        error: null,
      },
    })
    await flushPromises()
    const crTabs = crEditor.findAll('.dialog-tabs button')
    const crBindingTab = crTabs.find((t) => t.text().includes('Binding') || t.text().includes('点位映射'))
    await crBindingTab?.trigger('click')
    await flushPromises()
    const crRows = crEditor.findAll('.visual-table tbody tr')
    expect((crRows[0]?.find('.type-select').element as HTMLSelectElement).value).toBe('String')
    expect((crRows[0]?.find('.type-select').element as HTMLSelectElement).value).not.toBe('未指定')
    expect((crRows[1]?.find('.type-select').element as HTMLSelectElement).value).toBe('DateTime')
    expect((crRows[1]?.find('.type-select').element as HTMLSelectElement).value).not.toBe('未指定')
    crEditor.unmount()

    // 2. PlcHandshake.V1 的序号点位在 DeviceEditorDialog 和 DiagnosticsView 中均应渲染为 Int64
    const plcDevice: DeviceLedgerItem = {
      ...baseDevice,
      deviceId: 'PLC-02',
      name: '握手PLC02',
      deviceProfile: 'PlcHandshake.V1',
      bindingProfile: JSON.stringify({
        points: {
          'Inspection.QrReqSeq': { kind: 'Point', nodeId: 'ns=2;s=Inspection.QrReqSeq' },
          'Response.QrResultSeq': { kind: 'Point', nodeId: 'ns=2;s=Response.QrResultSeq' },
        },
      }),
    }
    const plcEditor = mount(DeviceEditorDialog, {
      props: {
        open: true,
        device: plcDevice,
        profiles: mockProfiles.profiles,
        saving: false,
        error: null,
      },
    })
    await flushPromises()
    const plcTabs = plcEditor.findAll('.dialog-tabs button')
    const plcBindingTab = plcTabs.find((t) => t.text().includes('Binding') || t.text().includes('点位映射'))
    await plcBindingTab?.trigger('click')
    await flushPromises()
    const plcRows = plcEditor.findAll('.visual-table tbody tr')
    expect((plcRows[0]?.find('.type-select').element as HTMLSelectElement).value).toBe('Int64')
    expect((plcRows[0]?.find('.type-select').element as HTMLSelectElement).value).not.toBe('UInt32')
    expect((plcRows[1]?.find('.type-select').element as HTMLSelectElement).value).toBe('Int64')
    expect((plcRows[1]?.find('.type-select').element as HTMLSelectElement).value).not.toBe('UInt32')
    plcEditor.unmount()

    // 检查 DiagnosticsView 中也渲染为 Int64
    const pinia = createPinia()
    const diagnosticsWrapper = mount(DiagnosticsView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: {
            query: {
              deviceLedger: vi.fn().mockResolvedValue({
                items: [plcDevice],
                total: 1,
              }),
              deviceDiagnostics: vi.fn().mockResolvedValue({
                deviceId: 'PLC-02',
                name: '握手PLC02',
                deviceType: 'PLC',
                protocol: 'OpcUa',
                activeRevision: 1,
                configurationSha256: 'sha-01',
                runtimeState: 'Ready',
                quality: 'Good',
                freshness: 'Fresh',
                connected: true,
                reconnectCount: 0,
                consecutiveFailures: 0,
                lastHeartbeatUtc: null,
                latencyMs: 12,
                lastError: null,
                isSuspended: false,
                latestWriteAudits: [],
              }),
            },
          } as unknown as AppServices,
        },
        stubs: { RouterLink: true },
      },
    })
    await flushPromises()
    const diagRows = diagnosticsWrapper.findAll('.dps-table tbody tr')
    expect(diagRows[0]?.text()).toContain('Int64')
    expect(diagRows[0]?.text()).not.toContain('UInt32')
    expect(diagRows[1]?.text()).toContain('Int64')
    expect(diagRows[1]?.text()).not.toContain('UInt32')
    diagnosticsWrapper.unmount()
  })

  it('正确识别并展示 PalletizerRobot.V1 码垛机专有四轴与双区任务点位元数据', async () => {
    const palletizerDevice: DeviceLedgerItem = {
      deviceId: 'PALLETIZER-01',
      name: '四轴双区码垛机械手',
      deviceType: 'Robot',
      deviceProfile: 'PalletizerRobot.V1',
      protocol: 'OpcUa',
      connectionProfile: '{"host":"192.168.1.10","port":4840}',
      bindingProfile: JSON.stringify({
        profileId: 'PalletizerRobot.V1.OpcUa',
        protocol: 'OpcUa',
        points: {
          'Task.A.Request': { nodeId: 'ns=2;s=A区命令发送.PC发送命令请求' },
          'Task.A.PickCoordX': { nodeId: 'ns=2;s=A区命令发送.发送X轴取料位坐标' },
          'Task.A.ReplyRequest': { nodeId: 'ns=2;s=A区命令回复.PLC回复命令请求' },
          'Task.A.TaskStatus': { nodeId: 'ns=2;s=A区命令回复.PLC回复任务状态' },
          'Position.A.ActualX': { nodeId: 'ns=2;s=PLC状态变量.读取A区变量.X轴当前坐标' },
          'Alarm.A.ConfirmBtn': { nodeId: 'ns=2;s=PLC状态变量.A区报警弹窗是按钮' },
          'Alarm.A.StopAlarms': { nodeId: 'ns=2;s=PLC状态变量.A区停机报警' },
          'IO.A.Input.Start': { nodeId: 'ns=2;s=A区输入IO.A区启动按钮' },
          'IO.A.Output.GreenLight': { nodeId: 'ns=2;s=A区输出IO.A区绿灯' },
          'Param.X1.FastSpeed': { nodeId: 'ns=2;s=参数变量.X1轴定位快速' },
          'Manual.X1.Forward': { nodeId: 'ns=2;s=手动变量.X1轴正转' },
        },
      }),
      timingProfile: null,
      enabled: true,
      criticality: 'Critical',
      revision: 1,
      activeRevision: 1,
      configurationSha256: 'sha-pal-01',
      activationPhase: 'None',
      createdAtUtc: '2026-10-09T10:00:00.000Z',
      updatedAtUtc: '2026-10-09T10:00:00.000Z',
    }

    // 1. 在 DeviceEditorDialog 中验证
    const editorWrapper = mount(DeviceEditorDialog, {
      props: {
        open: true,
        device: palletizerDevice,
        profiles: [
          {
            profileId: 'PalletizerRobot.V1',
            displayName: '四轴双区码垛机械手',
            supportedProtocols: ['OpcUa'],
            defaultConnectionProfileJson: '{"host":"192.168.1.10","port":4840}',
            defaultBindingProfileJson: '{"profileId":"PalletizerRobot.V1.OpcUa"}',
            defaultTimingProfileJson: null,
          },
        ],
        saving: false,
        error: null,
      },
    })
    await flushPromises()

    const tabs = editorWrapper.findAll('.dialog-tabs button')
    const bindingTab = tabs.find((t) => t.text().includes('Binding') || t.text().includes('点位映射'))
    await bindingTab?.trigger('click')
    await flushPromises()

    const pointRows = editorWrapper.findAll('.visual-table tbody tr')
    expect(pointRows.length).toBe(11)

    // Task.A.Request -> Boolean, 仅写
    const reqRow = pointRows.find((r) => r.text().includes('Task.A.Request'))
    expect((reqRow?.find('.type-select').element as HTMLSelectElement).value).toBe('Boolean')
    expect((reqRow?.find('.mode-select').element as HTMLSelectElement).value).toBe('WriteOnly')

    // Task.A.PickCoordX -> Double, 仅写
    const pickRow = pointRows.find((r) => r.text().includes('Task.A.PickCoordX'))
    expect((pickRow?.find('.type-select').element as HTMLSelectElement).value).toBe('Double')
    expect((pickRow?.find('.mode-select').element as HTMLSelectElement).value).toBe('WriteOnly')

    // Task.A.ReplyRequest -> Boolean, 只读
    const replyReqRow = pointRows.find((r) => r.text().includes('Task.A.ReplyRequest'))
    expect((replyReqRow?.find('.type-select').element as HTMLSelectElement).value).toBe('Boolean')
    expect((replyReqRow?.find('.mode-select').element as HTMLSelectElement).value).toBe('ReadOnly')

    // Alarm.A.ConfirmBtn -> Boolean, 读写
    const confirmBtnRow = pointRows.find((r) => r.text().includes('Alarm.A.ConfirmBtn'))
    expect((confirmBtnRow?.find('.type-select').element as HTMLSelectElement).value).toBe('Boolean')
    expect((confirmBtnRow?.find('.mode-select').element as HTMLSelectElement).value).toBe('ReadWrite')

    // Alarm.A.StopAlarms -> Boolean[], 只读
    const stopAlarmsRow = pointRows.find((r) => r.text().includes('Alarm.A.StopAlarms'))
    expect((stopAlarmsRow?.find('.type-select').element as HTMLSelectElement).value).toBe('Boolean[]')
    expect((stopAlarmsRow?.find('.mode-select').element as HTMLSelectElement).value).toBe('ReadOnly')

    // IO.A.Input.Start -> Boolean, 只读
    const ioInputRow = pointRows.find((r) => r.text().includes('IO.A.Input.Start'))
    expect((ioInputRow?.find('.type-select').element as HTMLSelectElement).value).toBe('Boolean')
    expect((ioInputRow?.find('.mode-select').element as HTMLSelectElement).value).toBe('ReadOnly')

    // IO.A.Output.GreenLight -> Boolean, 读写
    const ioOutputRow = pointRows.find((r) => r.text().includes('IO.A.Output.GreenLight'))
    expect((ioOutputRow?.find('.type-select').element as HTMLSelectElement).value).toBe('Boolean')
    expect((ioOutputRow?.find('.mode-select').element as HTMLSelectElement).value).toBe('ReadWrite')

    // Param.X1.FastSpeed -> Double, 读写
    const paramRow = pointRows.find((r) => r.text().includes('Param.X1.FastSpeed'))
    expect((paramRow?.find('.type-select').element as HTMLSelectElement).value).toBe('Double')
    expect((paramRow?.find('.mode-select').element as HTMLSelectElement).value).toBe('ReadWrite')

    // Manual.X1.Forward -> Boolean, 读写
    const manualRow = pointRows.find((r) => r.text().includes('Manual.X1.Forward'))
    expect((manualRow?.find('.type-select').element as HTMLSelectElement).value).toBe('Boolean')
    expect((manualRow?.find('.mode-select').element as HTMLSelectElement).value).toBe('ReadWrite')

    editorWrapper.unmount()

    // 2. 在 DiagnosticsView 中验证
    const pinia = createPinia()
    const diagnosticsWrapper = mount(DiagnosticsView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: {
            query: {
              deviceLedger: vi.fn().mockResolvedValue({
                items: [palletizerDevice],
                total: 1,
              }),
              deviceDiagnostics: vi.fn().mockResolvedValue({
                deviceId: 'PALLETIZER-01',
                name: '四轴双区码垛机械手',
                deviceType: 'Robot',
                protocol: 'OpcUa',
                activeRevision: 1,
                configurationSha256: 'sha-pal-01',
                runtimeState: 'Ready',
                quality: 'Good',
                freshness: 'Fresh',
                connected: true,
                reconnectCount: 0,
                consecutiveFailures: 0,
                lastHeartbeatUtc: null,
                latencyMs: 15,
                lastError: null,
                isSuspended: false,
                latestWriteAudits: [],
              }),
            },
          } as unknown as AppServices,
        },
        stubs: { RouterLink: true },
      },
    })
    await flushPromises()

    const diagRows = diagnosticsWrapper.findAll('.dps-table tbody tr')
    expect(diagRows.length).toBe(11)
    expect(diagRows[0]?.text()).toContain('Boolean')
    expect(diagRows[0]?.text()).toContain('仅写')
    expect(diagRows[1]?.text()).toContain('Double')
    expect(diagRows[1]?.text()).toContain('仅写')

    diagnosticsWrapper.unmount()
  })

  it('DeviceEditorDialog: 支持点位物理映射结构化列表行内直接编辑并双向同步至底层JSON与保存Payload', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)

    const onSave = vi.fn().mockResolvedValue(undefined)
    const firstDevice = mockDevices[0]
    if (!firstDevice) throw new Error('测试设备不能为空')
    const testDevice: DeviceLedgerItem = {
      ...firstDevice,
      bindingProfile: JSON.stringify({
        profileId: 'GantryRobot.V1.OpcUa',
        points: {
          'Status.Ready': { kind: 'Point', nodeId: 'ns=2;s=Device.Ready' },
          'Position.X': { kind: 'Point', nodeId: 'ns=2;s=Device.PosX' },
          'Position.Y': { kind: 'Point', nodeId: 'ns=2;s=Device.PosY' },
        },
      }),
    }

    const wrapper = mount(DeviceEditorDialog, {
      props: {
        open: true,
        device: testDevice,
        profiles: mockProfiles.profiles,
        saving: false,
        error: null,
      },
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: {
            commands: {
              deviceLedgerSave: onSave,
            },
          } as unknown as AppServices,
        },
      },
    })
    await flushPromises()

    // 1. 切换到 Tab 2（点位与操作映射）
    const tabs = wrapper.findAll('.dialog-tabs button')
    const bindingTab = tabs.find((t) => t.text().includes('Binding') || t.text().includes('点位映射'))
    expect(bindingTab).toBeDefined()
    await bindingTab?.trigger('click')
    await flushPromises()

    // 2. 验证点位结构化列表展示并包含搜索工具栏与添加按钮
    const searchInput = wrapper.find('.visual-toolbar input')
    expect(searchInput.exists()).toBe(true)
    const addBtn = wrapper.findAll('.visual-toolbar button').find((b) => b.text().includes('添加点位'))
    expect(addBtn?.exists()).toBe(true)
    const tableRows = wrapper.findAll('.visual-table tbody tr')
    expect(tableRows.length).toBe(3)

    // 3. 验证全字段行内编辑输入框与下拉框存在
    const firstRowKeyInput = tableRows[0]?.find('.key-input')
    const firstRowNameInput = tableRows[0]?.find('.name-input')
    const firstRowAddrInput = tableRows[0]?.find('.address-input')
    const firstRowTypeSelect = tableRows[0]?.find('.type-select')
    const firstRowModeSelect = tableRows[0]?.find('.mode-select')

    expect(firstRowKeyInput?.exists()).toBe(true)
    expect(firstRowNameInput?.exists()).toBe(true)
    expect(firstRowAddrInput?.exists()).toBe(true)
    expect(firstRowTypeSelect?.exists()).toBe(true)
    expect(firstRowModeSelect?.exists()).toBe(true)

    // 修改点位名称、物理地址、数据类型与访问模式
    await firstRowNameInput?.setValue('就绪信号-现场定制')
    await firstRowAddrInput?.setValue('ns=2;s=Customized.Point.Node01')
    await firstRowTypeSelect?.setValue('Int16')
    await firstRowModeSelect?.setValue('ReadWrite')
    await flushPromises()

    // 4. 切换到专家级 JSON 模式，验证底层 JSON 已经自动无损同步
    const jsonModeBtn = wrapper.findAll('.mode-switch .mode-btn')[1]
    expect(jsonModeBtn?.exists()).toBe(true)
    await jsonModeBtn?.trigger('click')
    await flushPromises()

    const jsonTextarea = wrapper.find('.json-editor-wrap textarea')
    expect(jsonTextarea.exists()).toBe(true)
    const jsonContent = (jsonTextarea.element as HTMLTextAreaElement).value
    expect(jsonContent).toContain('就绪信号-现场定制')
    expect(jsonContent).toContain('ns=2;s=Customized.Point.Node01')
    expect(jsonContent).toContain('"dataType": "Int16"')
    expect(jsonContent).toContain('"accessMode": "ReadWrite"')

    // 5. 切回列表，测试新增点位与删除点位
    const visualModeBtn = wrapper.findAll('.mode-switch .mode-btn')[0]
    await visualModeBtn?.trigger('click')
    await flushPromises()

    // 点击添加点位
    await addBtn?.trigger('click')
    await flushPromises()
    expect(wrapper.findAll('.visual-table tbody tr').length).toBe(4)

    // 验证新添加的点位默认数据
    const newRow = wrapper.findAll('.visual-table tbody tr')[3]
    expect(newRow?.find('.name-input').exists()).toBe(true)
    expect((newRow?.find('.type-select').element as HTMLSelectElement).value).toBe('Int32')

    // 删除刚添加的点位
    const deleteBtn = newRow?.find('.row-delete-btn')
    expect(deleteBtn?.exists()).toBe(true)
    await deleteBtn?.trigger('click')
    await flushPromises()
    expect(wrapper.findAll('.visual-table tbody tr').length).toBe(3)

    // 6. 验证按中文点位名称即时搜索
    await searchInput.setValue('就绪信号')
    await flushPromises()
    const filteredRows = wrapper.findAll('.visual-table tbody tr')
    expect(filteredRows.length).toBe(1)
    expect((filteredRows[0]?.find('.name-input').element as HTMLInputElement).value).toBe('就绪信号-现场定制')

    // 7. 验证点位标识重命名及同步
    const renameKeyInput = filteredRows[0]?.find('.key-input')
    await renameKeyInput?.setValue('Status.CustomReady')
    await renameKeyInput?.trigger('change')
    await flushPromises()

    await jsonModeBtn?.trigger('click')
    await flushPromises()
    const currentJsonTextarea = wrapper.find('.json-editor-wrap textarea')
    expect((currentJsonTextarea.element as HTMLTextAreaElement).value).toContain('Status.CustomReady')

    // 8. 清空搜索后恢复全量展示
    await visualModeBtn?.trigger('click')
    await flushPromises()
    const clearBtn = wrapper.find('.clear-search-btn')
    expect(clearBtn.exists()).toBe(true)
    await clearBtn.trigger('click')
    await flushPromises()
    expect(wrapper.findAll('.visual-table tbody tr').length).toBe(3)

    wrapper.unmount()
  })

  it('点位名称全量中文化：DeviceEditorDialog、DiagnosticsView 与 DeviceDetailDrawer 均正确展示中文点位名称并支持中文搜索', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)

    const palletizerTestDevice: DeviceLedgerItem = {
      deviceId: 'ROBOT-01',
      name: '1号码垛机器人',
      deviceType: 'Robot',
      deviceProfile: 'PalletizerRobot.V1',
      protocol: 'OpcUa',
      connectionProfile: '{"host":"127.0.0.1","port":48410}',
      bindingProfile: JSON.stringify({
        profileId: 'PalletizerRobot.V1.OpcUa',
        points: {
          'Task.A.Request': 'ns=2;s=Device.TaskA.Request',
          'Task.A.PickCoordX': 'ns=2;s=Device.TaskA.PickX',
          'Watchdog.Heartbeat': 'ns=2;s=Device.Heartbeat',
          'Position.A.ActualX': 'ns=2;s=Device.ActualX',
          'IO.A.Input.Start': 'ns=2;s=Device.IO.Start',
        },
      }),
      timingProfile: null,
      enabled: true,
      criticality: 'Critical',
      revision: 1,
      activeRevision: 1,
      activationPhase: 'Active',
      configurationSha256: 'sha-pal-01',
      createdAtUtc: '2026-10-09T00:00:00Z',
      updatedAtUtc: '2026-10-09T00:00:00Z',
    }

    // 1. 验证 DeviceEditorDialog 打开时，未配置自定义 name 的点位自动初始化为规范中文名称
    const editor = mount(DeviceEditorDialog, {
      props: {
        open: true,
        device: palletizerTestDevice,
        profiles: mockProfiles.profiles,
        saving: false,
        error: null,
        onClose: vi.fn(),
        onSave: vi.fn(),
      },
    })
    await flushPromises()

    // 切换到点位配置 Tab
    const bindingTabBtn = editor.findAll('.tab-btn')[1]
    await bindingTabBtn?.trigger('click')
    await flushPromises()

    const rows = editor.findAll('.visual-table tbody tr')
    expect(rows.length).toBe(5)

    // 验证各点位的规范中文名称解析
    const nameInputs = editor.findAll('.name-input')
    const names = nameInputs.map((input) => (input.element as HTMLInputElement).value)
    expect(names).toContain('A区任务-请求')
    expect(names).toContain('A区任务-取料位X坐标')
    expect(names).toContain('上位机心跳看门狗')
    expect(names).toContain('A区X轴当前实际坐标')
    expect(names).toContain('A区输入-启动按钮')

    // 验证中文搜索过滤
    const searchInput = editor.find('.search-input-wrap input')
    await searchInput.setValue('上位机')
    await flushPromises()
    const filteredRows = editor.findAll('.visual-table tbody tr')
    expect(filteredRows.length).toBe(1)
    expect((filteredRows[0]?.find('.name-input').element as HTMLInputElement).value).toBe('上位机心跳看门狗')

    editor.unmount()

    // 2. 验证 DiagnosticsView 中点位表格包含“点位名称”列与中文业务名称
    const diag = mount(DiagnosticsView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: {
            query: {
              deviceLedger: vi.fn().mockResolvedValue({
                items: [palletizerTestDevice],
                total: 1,
              }),
              deviceDiagnostics: vi.fn().mockResolvedValue({
                deviceId: 'ROBOT-01',
                name: '1号码垛机器人',
                deviceType: 'Robot',
                protocol: 'OpcUa',
                activeRevision: 1,
                configurationSha256: 'sha-pal-01',
                runtimeState: 'Ready',
                quality: 'Good',
                freshness: 'Fresh',
                connected: true,
                reconnectCount: 0,
                consecutiveFailures: 0,
                lastHeartbeatUtc: null,
                latencyMs: 10,
                lastError: null,
                isSuspended: false,
                latestWriteAudits: [],
              }),
            },
          } as unknown as AppServices,
        },
        stubs: { RouterLink: true },
      },
    })
    await flushPromises()

    const diagTableThs = diag.findAll('.dps-table thead th').map((th) => th.text())
    expect(diagTableThs).toContain('点位名称')
    expect(diagTableThs).toContain('点位标识')

    const diagPointRows = diag.findAll('.dps-table tbody tr')
    expect(diagPointRows.length).toBe(5)
    expect(diagPointRows.some((r) => r.text().includes('A区任务-取料位X坐标'))).toBe(true)

    // 验证 DiagnosticsView 中按中文名称搜索
    const diagSearch = diag.find('.search-input')
    await diagSearch.setValue('看门狗')
    await flushPromises()
    const diagFiltered = diag.findAll('.dps-table tbody tr')
    expect(diagFiltered.length).toBe(1)
    expect(diagFiltered[0]?.text()).toContain('上位机心跳看门狗')

    diag.unmount()

    // 3. 验证 DeviceDetailDrawer 中点位芯片标签展示规范中文名称
    const drawer = mount(DeviceDetailDrawer, {
      props: {
        open: true,
        device: palletizerTestDevice,
        profiles: mockProfiles.profiles,
      },
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: {
            query: {
              deviceLedger: vi.fn().mockResolvedValue({
                items: [palletizerTestDevice],
                total: 1,
              }),
            },
          } as unknown as AppServices,
        },
      },
    })
    await flushPromises()

    const chips = drawer.findAll('.chip--point').map((c) => c.text())
    expect(chips.some((text) => text.includes('A区任务-请求'))).toBe(true)
    expect(chips.some((text) => text.includes('上位机心跳看门狗'))).toBe(true)

    drawer.unmount()
  })
})
