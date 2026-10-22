import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { routerKey } from 'vue-router'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import OverviewView from '@/modules/overview/OverviewView.vue'
import MiniConveyorLine from '@/modules/overview/MiniConveyorLine.vue'
import type { PalletStation } from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

function servicesWith(query: Record<string, unknown>): AppServices {
  return {
    query,
    auth: {},
    commands: {},
    realtime: {},
    coordinator: {},
  } as unknown as AppServices
}

function mockStation(id: string, state: PalletStation['state'] = 'Empty', done = 0): PalletStation {
  return {
    palletStationId: id,
    state,
    stateVersion: 1,
    currentCycle:
      done > 0
        ? {
            palletCycleId: `cycle-${id}`,
            palletStationId: id,
            batchId: 'BATCH-2026',
            recipeVersionId: 'rv-1',
            recipe: {
              recipeVersionId: 'rv-1',
              recipeId: 'r-1',
              recipeRevision: 1,
              recipeVersion: 1,
              recipeCode: 'RCP-600',
              recipeName: '600A 标准交错垛',
              finishedMaterialId: 'fm-1',
              finishedMaterialVersion: 1,
              finishedMaterialCode: 'DM-600A',
              packagingMaterialId: 'pm-1',
              packagingMaterialVersion: 1,
              packagingMaterialCode: 'BOX-600',
              layerCount: 4,
              totalBoxes: 48,
              nominalPackedUnitWeightKg: 15.2,
              contentHash: 'hash-600',
              ruleSetVersion: 'v1',
              positions: [],
            },
            status: 'Active',
            totalPlacedCount: done,
            currentLayer: Math.ceil(done / 12),
            currentLayerCount: done % 12,
            placements: [],
            startedBy: 'operator',
            clearReason: null,
            clearedBy: null,
            clearDeviceResult: null,
            version: 1,
            startedAt: '2026-09-08T08:00:00Z',
            updatedAt: '2026-09-08T08:30:00Z',
            endedAt: null,
            clearedAt: null,
          }
        : null,
    blockedReason: null,
    createdAt: '2026-09-08T00:00:00Z',
    updatedAt: '2026-09-08T08:30:00Z',
  }
}

describe('OverviewView and MiniConveyorLine production dashboard', () => {
  let pinia: ReturnType<typeof createPinia>

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    const session = useSessionStore()
    session.replaceUser({
      userId: 'operator-1',
      userName: 'operator',
      displayName: '当班操作员',
      roles: ['Operator'],
      permissions: ['Overview.Read'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })
    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = makeBootstrap({
      operationalReady: true,
      currentUser: session.user,
    })
    runtime.snapshot = makeSnapshot({
      operationalReady: true,
      devices: [
        {
          deviceId: 'RobotA',
          runtimeState: 'Ready',
          quality: 'Good',
          freshness: 'Fresh',
          sourceTimestamp: '2026-09-08T08:00:00Z',
          receivedAt: '2026-09-08T08:00:00Z',
          connectionEpoch: 1,
          version: 1,
          disabledReason: null,
        },
        {
          deviceId: 'RobotB',
          runtimeState: 'Ready',
          quality: 'Good',
          freshness: 'Fresh',
          sourceTimestamp: '2026-09-08T08:00:00Z',
          receivedAt: '2026-09-08T08:00:00Z',
          connectionEpoch: 1,
          version: 1,
          disabledReason: null,
        },
      ],
      activeAlarms: [
        {
          alarmId: 'ALM-1',
          severity: 'Warning',
          code: 'W-1001',
          message: '托盘离位预警',
          raisedAt: '2026-09-08T08:20:00Z',
          acknowledged: false,
          source: 'ROBOT-01',
          version: 1,
        },
      ],
    })
  })

  it('renders all 5 core operational KPI cards and 4-stage flow strip with proper units', async () => {
    const s0 = mockStation('A01', 'Active', 24)
    if (!s0.currentCycle) throw new Error('Expected currentCycle to be present')
    const stations = [s0, mockStation('R07', 'Full', 48)]
    const services = servicesWith({
      palletStations: vi.fn().mockResolvedValue(stations),
      batches: vi.fn().mockResolvedValue({
        items: [
          {
            batchId: 'B-01',
            code: 'BATCH-20260908',
            recipe: s0.currentCycle.recipe,
            plannedQuantity: 1000,
            actualQuantity: 72,
            source: 'HMI',
            status: 'Active',
            version: 1,
            createdAt: '2026-09-08T08:00:00Z',
            updatedAt: '2026-09-08T08:30:00Z',
            startedAt: '2026-09-08T08:00:00Z',
            completedAt: null,
          },
        ],
        page: 1,
        pageSize: 10,
        total: 1,
      }),
    })

    const wrapper = mount(OverviewView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: services,
          [routerKey as symbol]: { push: vi.fn(), replace: vi.fn() },
        },
        stubs: { RouterLink: true },
      },
    })
    await flushPromises()

    const text = wrapper.text()
    expect(text).toContain('今日产量')
    expect(text).toContain('运行托盘')
    expect(text).toContain('有效码放节拍')
    expect(text).toContain('设备通信')
    expect(text).toContain('活动报警')

    expect(text).toContain('72') // 实际产量
    expect(text).toContain('1,000 箱') // 计划产量
    expect(text).toContain('1条') // 报警数

    // 4 阶段分流卡片条
    const stageStrip = wrapper.find('.rc2-stage-strip')
    expect(stageStrip.exists()).toBe(true)
    expect(stageStrip.text()).toContain('S1 · 质量分流')
    expect(stageStrip.text()).toContain('S2 · 物流分流')
    expect(stageStrip.text()).toContain('最终抓取点')
    expect(stageStrip.text()).toContain('机械手执行')
  })

  it('renders MiniConveyorLine with 20 stations and dual robot arms', async () => {
    const stations = [mockStation('A01', 'Active', 12), mockStation('A05', 'Full', 48)]
    const services = servicesWith({
      palletStations: vi.fn().mockResolvedValue(stations),
      batches: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 10, total: 0 }),
    })

    const wrapper = mount(OverviewView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: services,
          [routerKey as symbol]: { push: vi.fn(), replace: vi.fn() },
        },
        stubs: { RouterLink: true },
      },
    })
    await flushPromises()

    const miniLine = wrapper.findComponent(MiniConveyorLine)
    expect(miniLine.exists()).toBe(true)

    // Check SVG elements
    const svgText = miniLine.text()
    expect(svgText).toContain('A01')
    expect(svgText).toContain('B10')
    expect(svgText).toContain('1号机械手')
    expect(svgText).toContain('2号机械手')
    expect(svgText).toContain('抓取点 1')
    expect(svgText).toContain('抓取点 2')
  })

  it('can toggle the diagnostic drawer to inspect runtime evidence and device health', async () => {
    const services = servicesWith({
      palletStations: vi.fn().mockResolvedValue([]),
      batches: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 10, total: 0 }),
    })

    const wrapper = mount(OverviewView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: services,
          [routerKey as symbol]: { push: vi.fn(), replace: vi.fn() },
        },
        stubs: { RouterLink: true, CommandProgressPanel: true, ConnectionBadge: true },
      },
    })
    await flushPromises()

    const drawer = wrapper.find('details.diagnostic-drawer')
    expect(drawer.exists()).toBe(true)
    expect(drawer.text()).toContain('底层运行证据与设备健康诊断')

    const summary = wrapper.find('summary.diagnostic-summary')
    await summary.trigger('click')

    expect(wrapper.text()).toContain('Runtime Ready 证据快照')
    expect(wrapper.text()).toContain('逻辑设备通信链路')
  })
})
