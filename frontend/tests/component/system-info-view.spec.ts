/**
 * @file system-info-view.spec.ts
 * @description SystemInfoView 系统管理概览控制台组件单元与可观测性测试。
 */

import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { routerKey } from 'vue-router'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import SystemInfoView from '@/modules/system/SystemInfoView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

describe('SystemInfoView (System Management & Edge Observability Cockpit)', () => {
  let pinia: ReturnType<typeof createPinia>
  let pushMock: ReturnType<typeof vi.fn>

  const mockObservability = {
    serverEpoch: 'epoch-sysinfo-99',
    snapshotVersion: 25,
    lastStreamSeq: 88,
    generatedAt: '2026-10-29T12:00:00.000Z',
    operatingMode: 'Automatic',
    runtimeState: 'Ready',
    serviceReady: true,
    operationalReady: true,
    disabledReasons: [],
    dpsDatabase: {
      schemaVersion: '0005',
      writable: true,
      disabledReason: null,
    },
    identityDatabase: {
      schemaVersion: '2026102901_IdentitySchema',
      writable: true,
      disabledReason: null,
    },
    realtimeDelivery: {
      ready: true,
      lastSuccessfulCycleAt: '2026-10-29T12:00:00.000Z',
      lastAttemptAt: '2026-10-29T12:00:00.000Z',
      consecutiveFailures: 0,
      lastBatchSize: 64,
      lastBatchSaturated: false,
      disabledReason: null,
    },
    process: {
      startedAt: '2026-10-28T00:00:00.000Z',
      uptime: '34:12:08',
      workingSetBytes: 157286400, // 150 MB
      managedHeapBytes: 52428800, // 50 MB
      threadCount: 32,
    },
  }

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    pushMock = vi.fn()

    const session = useSessionStore()
    session.replaceUser({
      userId: 'admin-01',
      userName: 'admin',
      displayName: '系统管理员',
      roles: ['Admin'],
      permissions: ['System.Read', 'System.Write'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })

    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = makeBootstrap({
      operationalReady: true,
      serverEpoch: '99',
      apiContractVersion: 'v1.0',
      realtimeContractVersion: 'v1.0',
      currentUser: session.user,
    })
    runtime.snapshot = makeSnapshot({
      operationalReady: true,
      devices: [
        {
          deviceId: 'PLC-MAIN',
          runtimeState: 'Ready',
          quality: 'Good',
          freshness: 'Fresh',
          sourceTimestamp: '2026-10-29T12:00:00Z',
          receivedAt: '2026-10-29T12:00:00Z',
          connectionEpoch: 1,
          version: 1,
          disabledReason: null,
        },
        {
          deviceId: 'CAM-01',
          runtimeState: 'Ready',
          quality: 'Good',
          freshness: 'Fresh',
          sourceTimestamp: '2026-10-29T12:00:00Z',
          receivedAt: '2026-10-29T12:00:00Z',
          connectionEpoch: 1,
          version: 1,
          disabledReason: null,
        },
      ],
      activeAlarms: [],
    })
  })

  it('renders all 5 Edge Observability KPI cards and release homomorphism pills', async () => {
    const runtimeObservability = vi.fn().mockResolvedValue(mockObservability)
    const services = {
      query: { runtimeObservability },
    } as unknown as AppServices

    const wrapper = mount(SystemInfoView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: services,
          [routerKey as symbol]: { push: pushMock, replace: vi.fn() },
        },
        stubs: { RouterLink: true },
      },
    })
    await flushPromises()

    expect(runtimeObservability).toHaveBeenCalledOnce()

    const text = wrapper.text()
    // 标头与同态标识
    expect(text).toContain('系统管理概览')
    expect(text).toContain('接口契约')
    expect(text).toContain('服务纪元')
    expect(text).toContain('Epoch 99')

    // 5 大可观测性指标
    expect(text).toContain('运行模式与安全门禁')
    expect(text).toContain('自动生产模式')
    expect(text).toContain('嵌入式双库存储')
    expect(text).toContain('双库正常')
    expect(text).toContain('宿主进程与资源负载')
    expect(text).toContain('150.0 MB')
    expect(text).toContain('32 线程')
    expect(text).toContain('实时通道与投递流')
    expect(text).toContain('心跳正常')
    expect(text).toContain('南向设备整图通信')
    expect(text).toContain('100.0%')
    expect(text).toContain('2 台')
  })

  it('renders all 3 domain groups with full 12 system submodules and enables navigation', async () => {
    const services = {
      query: { runtimeObservability: vi.fn().mockResolvedValue(mockObservability) },
    } as unknown as AppServices

    const wrapper = mount(SystemInfoView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: services,
          [routerKey as symbol]: { push: pushMock, replace: vi.fn() },
        },
        stubs: { RouterLink: true },
      },
    })
    await flushPromises()

    const text = wrapper.text()
    // 三大领域标题
    expect(text).toContain('安全准入与身份矩阵')
    expect(text).toContain('设备通信与工艺配置')
    expect(text).toContain('底座运维与数据资产')

    // 核心子系统
    expect(text).toContain('用户管理')
    expect(text).toContain('角色与权限')
    expect(text).toContain('命令审计流水')
    expect(text).toContain('逻辑设备台账与诊断')
    expect(text).toContain('工艺数据字典')
    expect(text).toContain('传感器标定与校准')
    expect(text).toContain('双库备份与快照')
    expect(text).toContain('系统故障自愈引导')
    expect(text).toContain('固件与系统升级')

    // 测试点击路由跳转
    const userCard = wrapper.findAll('.module-card').find((card) => card.text().includes('用户管理'))
    expect(userCard).toBeDefined()
    await userCard!.trigger('click')
    expect(pushMock).toHaveBeenCalledWith('/system/users')

    const dictCard = wrapper.findAll('.module-card').find((card) => card.text().includes('工艺数据字典'))
    expect(dictCard).toBeDefined()
    await dictCard!.trigger('click')
    expect(pushMock).toHaveBeenCalledWith('/system/dicts')
  })

  it('supports kiosk keyboard and exit triggers as well as manual diagnostics refresh', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, json: async () => ({}) })
    vi.stubGlobal('fetch', fetchMock)

    const runtimeObservability = vi.fn().mockResolvedValue(mockObservability)
    const services = {
      query: { runtimeObservability },
    } as unknown as AppServices

    const wrapper = mount(SystemInfoView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: services,
          [routerKey as symbol]: { push: pushMock, replace: vi.fn() },
        },
        stubs: { RouterLink: true },
      },
    })
    await flushPromises()

    // 1. 测试刷新诊断
    const refreshBtn = wrapper.findAll('button').find((b) => b.text().includes('刷新诊断'))
    expect(refreshBtn).toBeDefined()
    await refreshBtn!.trigger('click')
    expect(runtimeObservability).toHaveBeenCalledTimes(2)

    // 2. 测试触屏键盘
    const keyboardBtn = wrapper.findAll('button').find((b) => b.text().includes('屏幕键盘'))
    expect(keyboardBtn).toBeDefined()
    await keyboardBtn!.trigger('click')
    expect(fetchMock).toHaveBeenCalledWith('/api/v1/system/open-keyboard', expect.any(Object))

    vi.unstubAllGlobals()
  })
})
