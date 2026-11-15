import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { appServicesKey } from '@/app/service-key'
import type { AppServices } from '@/app/services'
import { useSessionStore } from '@/stores/session.store'
import { setSubscriptionQueryClient } from '@/stores/subscription.store'
import SubscriptionManagementTab from '@/modules/devices/subscriptions/SubscriptionManagementTab.vue'
import SubscriptionDetailView from '@/modules/devices/subscriptions/SubscriptionDetailView.vue'
import SubscriptionConfigDialog from '@/modules/devices/subscriptions/SubscriptionConfigDialog.vue'
import SubscriptionDiffDrawer from '@/modules/devices/subscriptions/SubscriptionDiffDrawer.vue'
import type { SubscriptionDetailResponse } from '@/contracts/subscriptions'

function mockServices(queryOverrides: Record<string, unknown> = {}): AppServices {
  return {
    query: {
      subscriptions: vi.fn().mockResolvedValue({
        metrics: { totalPlanned: 1, establishedCount: 1, abnormalCount: 0, unestablishedCount: 0 },
        items: [
          {
            subscriptionId: 'sub-opcua-1',
            subscriptionName: '西门子S7-1500主控 采集订阅',
            endpointUrl: 'opc.tcp://192.168.105.20:4840',
            status: 'NormalCollecting',
            statusText: '正常采集',
            activePointsCount: 238,
            totalPointsCount: 238,
            publishingIntervalMs: 100,
            hasPendingDraft: false,
            associatedDevices: [
              {
                deviceId: 'ROBOT-01',
                deviceName: '码垛机械手 1号',
                deviceType: 'Robot',
                revision: 1,
                activeRevision: 1,
                hasDraft: false,
              },
            ],
          },
        ],
        page: 1,
        pageSize: 20,
        total: 1,
      }),
      subscriptionDetail: vi.fn().mockResolvedValue({
        subscriptionId: 'sub-opcua-1',
        subscriptionName: '西门子S7-1500主控 采集订阅',
        endpointUrl: 'opc.tcp://192.168.105.20:4840',
        status: 'NormalCollecting',
        statusText: '正常采集',
        associatedDevices: [
          {
            deviceId: 'ROBOT-01',
            deviceName: '码垛机械手 1号',
            deviceType: 'Robot',
            revision: 1,
            activeRevision: 1,
            hasDraft: true,
          },
        ],
        activePointsCount: 238,
        totalPointsCount: 238,
        publishingIntervalMs: 100,
        keepAliveCount: 10,
        lifetimeCount: 30,
        maxNotificationsPerPublish: 1000,
        hasPendingDraft: true,
      }),
      subscriptionPoints: vi.fn().mockResolvedValue({
        items: [
          {
            pointId: 'Watchdog.Heartbeat',
            pointName: '上位机在线状态',
            nodeId: 'ns=3;s="Watchdog"."Heartbeat"',
            dataType: 'Int32',
            quality: 'Good',
            qualityText: '良好',
            samplingIntervalMs: 50,
            assignedDevices: ['ROBOT-01'],
            isRequired: true,
            isAbnormal: false,
          },
        ],
        page: 1,
        pageSize: 50,
        total: 1,
      }),
      subscriptionParameters: vi.fn().mockResolvedValue({
        subscriptionId: 'sub-opcua-1',
        parameters: [
          {
            name: 'publishingInterval',
            displayName: '发布周期 (Publishing Interval)',
            activeValue: 100,
            draftValue: 200,
            unit: 'ms',
            description: '推送变更时间间隔',
          },
          {
            name: 'samplingInterval',
            displayName: '采样周期 (Sampling Interval)',
            activeValue: 50,
            draftValue: 50,
            unit: 'ms',
            description: '硬件采样频率',
          },
        ],
      }),
      subscriptionAudits: vi.fn().mockResolvedValue({
        items: [],
        page: 1,
        pageSize: 50,
        total: 0,
      }),
      ...queryOverrides,
    },
    auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
    commands: { submit: vi.fn().mockResolvedValue(undefined) },
    realtime: {},
    coordinator: {},
  } as unknown as AppServices
}

describe('OPC UA 订阅管理前端组件测试 (PRD v0.4.0)', () => {
  let pinia: ReturnType<typeof createPinia>

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    const session = useSessionStore()
    session.replaceUser({
      userId: 'test-op-1',
      userName: 'operator',
      displayName: '调试操作员',
      roles: ['Operator'],
      permissions: ['Device.Read', 'Device.Configure', 'Device.Debug'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })
  })

  it('列表看板正确渲染指标卡片与订阅列表项', async () => {
    const services = mockServices()
    setSubscriptionQueryClient(services.query as any)

    const wrapper = mount(SubscriptionManagementTab, {
      global: {
        plugins: [pinia],
        provide: { [appServicesKey as symbol]: services },
      },
    })

    await flushPromises()

    expect(wrapper.text()).toContain('计划订阅总数')
    expect(wrapper.text()).toContain('西门子S7-1500主控 采集订阅')
    expect(wrapper.text()).toContain('opc.tcp://192.168.105.20:4840')
    expect(wrapper.text()).toContain('正常采集')
  })

  it('详情页正常加载并呈现三大 Tab 页签，不暴露技术内部 Version', async () => {
    const services = mockServices()
    setSubscriptionQueryClient(services.query as any)

    const wrapper = mount(SubscriptionDetailView, {
      props: { subscriptionId: 'sub-opcua-1' },
      global: {
        plugins: [pinia],
        provide: { [appServicesKey as symbol]: services },
      },
    })

    await flushPromises()

    expect(wrapper.text()).toContain('监控点位')
    expect(wrapper.text()).toContain('采集参数')
    expect(wrapper.text()).toContain('操作记录')
    expect(wrapper.text()).toContain('上位机在线状态')

    // 严禁暴露技术内部 Version (Invariant 9)
    expect(wrapper.text()).not.toContain('v1')
    expect(wrapper.text()).not.toContain('v{{')
  })

  it('待生效变更抽屉动态渲染时序参数差异，且无写死的假数据与 Version', async () => {
    const mockDetail: SubscriptionDetailResponse = {
      subscriptionId: 'sub-opcua-1',
      subscriptionName: '西门子S7-1500主控 采集订阅',
      endpointUrl: 'opc.tcp://192.168.105.20:4840',
      status: 'NormalCollecting',
      statusText: '正常采集',
      associatedDevices: [
        {
          deviceId: 'ROBOT-01',
          deviceName: '码垛机械手 1号',
          deviceType: 'Robot',
          revision: 1,
          activeRevision: 1,
          hasDraft: true,
        },
      ],
      activePointsCount: 238,
      totalPointsCount: 238,
      publishingIntervalMs: 100,
      keepAliveCount: 10,
      lifetimeCount: 30,
      maxNotificationsPerPublish: 1000,
      hasPendingDraft: true,
    }

    const wrapper = mount(SubscriptionDiffDrawer, {
      props: {
        open: true,
        subscription: mockDetail,
        parameters: [
          {
            name: 'publishingInterval',
            displayName: '发布周期 (Publishing Interval)',
            activeValue: 100,
            draftValue: 200,
            unit: 'ms',
            description: '推送变更时间间隔',
          },
        ],
      },
      global: { plugins: [pinia] },
    })

    await flushPromises()

    expect(wrapper.text()).toContain('待生效配置变更对比')
    expect(wrapper.text()).toContain('100 ms')
    expect(wrapper.text()).toContain('200 ms')
    expect(wrapper.text()).toContain('草稿待生效调整')
    expect(wrapper.text()).toContain('已激活')

    // 严禁包含暴露的 Version 字段
    expect(wrapper.text()).not.toContain('v1')
    expect(wrapper.text()).not.toContain('v未激活')
  })

  it('配置弹窗正确发射时序参数修改草稿事件', async () => {
    const mockDetail: SubscriptionDetailResponse = {
      subscriptionId: 'sub-opcua-1',
      subscriptionName: '西门子S7-1500主控 采集订阅',
      endpointUrl: 'opc.tcp://192.168.105.20:4840',
      status: 'NormalCollecting',
      statusText: '正常采集',
      associatedDevices: [
        {
          deviceId: 'ROBOT-01',
          deviceName: '码垛机械手 1号',
          deviceType: 'Robot',
          revision: 1,
          activeRevision: 1,
          hasDraft: false,
        },
      ],
      activePointsCount: 238,
      totalPointsCount: 238,
      publishingIntervalMs: 100,
      keepAliveCount: 10,
      lifetimeCount: 30,
      maxNotificationsPerPublish: 1000,
      hasPendingDraft: false,
    }

    const wrapper = mount(SubscriptionConfigDialog, {
      props: { open: true, subscription: mockDetail },
      global: { plugins: [pinia] },
    })

    await flushPromises()

    expect(wrapper.text()).toContain('配置 OPC UA 订阅参数')
    const pubInput = wrapper.find('#pub-interval')
    expect(pubInput.exists()).toBe(true)

    await pubInput.setValue(250)
    const saveBtn = wrapper
      .findAllComponents({ name: 'IndustrialButton' })
      .find((b) => b.text().includes('保存草稿'))
    expect(saveBtn).toBeTruthy()
    await saveBtn!.trigger('click')

    const saveEmits = wrapper.emitted('save')
    expect(saveEmits).toBeTruthy()
    expect(saveEmits![0]![0]).toEqual({
      deviceId: 'ROBOT-01',
      publishIntervalMs: 250,
      samplingIntervalMs: 50,
    })
  })
})
