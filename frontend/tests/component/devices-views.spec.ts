import { describe, expect, it, vi, beforeEach } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import DevicesView from '@/modules/devices/DevicesView.vue'
import DiagnosticsView from '@/modules/devices/DiagnosticsView.vue'
import type {
  DeviceLedgerItem,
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
})
