import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import ProductionView from '@/modules/production/ProductionView.vue'
import { useDictStore } from '@/stores/dict.store'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

/**
 * P1-04 回归：历史单据不得操作当前正在生产的托盘周期。
 *
 * 背景（Why）：工位编号在时间上会被多个托盘周期复用
 * （A101 完成单据 001 → 换托盘 → A101 生产单据 002）。
 * 若清线入口只按 palletStationId 匹配工位，查看历史单据 001 时会解析到
 * 工位当前状态（属于 002）并展示「申请出垛清线」；操作员点击后就会以工位
 * 最新 stateVersion 对单据 002 发起清线，造成现场实物与单据错位。
 *
 * 本文件用真实组件渲染验证：历史单据不出现清线按钮，且明确给出只读原因。
 */
describe('生产单据清线的托盘周期归属校验', () => {
  let pinia: ReturnType<typeof createPinia>

  const recipe = {
    recipeVersionId: 'rv-1',
    recipeId: 'r-1',
    recipeRevision: 1,
    recipeVersion: 1,
    recipeCode: 'SIM-RCP-001',
    recipeName: '模拟配方',
    finishedMaterialId: 'fm-1',
    finishedMaterialVersion: 1,
    finishedMaterialCode: 'SIM-FG-001',
    packagingMaterialId: 'pm-1',
    packagingMaterialVersion: 1,
    packagingMaterialCode: 'SIM-PKG-001',
    layerCount: 2,
    totalBoxes: 4,
    nominalPackedUnitWeightKg: 10,
    contentHash: 'a'.repeat(64),
    ruleSetVersion: 'recipe-rules/2.0.0',
    positions: [],
    packagingMaterialLengthMm: 400,
    packagingMaterialWidthMm: 300,
    packagingMaterialHeightMm: 250,
    finishedMaterialName: '模拟成品',
  }

  function makeCycle(id: string, status: string) {
    return {
      palletCycleId: id,
      palletStationId: 'A101',
      finishedMaterialCode: 'SIM-FG-001',
      finishedMaterialName: '模拟成品',
      recipeVersionId: 'rv-1',
      recipe,
      status,
      totalPlacedCount: 0,
      currentLayer: 1,
      currentLayerCount: 2,
      placements: [],
      startedBy: 'operator',
      clearReason: null,
      clearedBy: null,
      clearDeviceResult: null,
      version: 1,
      startedAt: timestamp,
      updatedAt: timestamp,
      endedAt: null,
      clearedAt: null,
      documentNo: 'PO202612140001',
      businessDate: '2026-12-14',
      palletId: '00000000-0000-0000-0000-000000000299',
      palletCode: 'PLT-1412',
      palletName: '标准木托盘',
      palletLengthMm: 1200,
      palletWidthMm: 1000,
      palletHeightMm: 150,
      palletMaxLoadKg: 1500,
    }
  }

  function makeStation(currentCycle: unknown) {
    return {
      palletStationId: 'A101',
      state: 'Active',
      stateVersion: 31,
      currentCycle,
      routeDomain: 'Upper',
      zoneName: 'A区',
      displayOrder: 1,
      plcIndex: 1,
      isEnabled: true,
      isPalletPresent: true,
      dispatchMode: 'Auto',
      lockedMaterialCode: null,
      blockedReason: null,
      pallet: {
        palletId: '00000000-0000-0000-0000-000000000299',
        code: 'PLT-1412',
        name: '标准木托盘',
        area: 'A',
        lengthMm: 1200,
        widthMm: 1000,
        heightMm: 150,
        maxLoadKg: 1500,
      },
      createdAt: timestamp,
      updatedAt: timestamp,
    }
  }

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    const session = useSessionStore()
    session.replaceUser({
      userId: 'operator-1',
      userName: 'operator',
      displayName: 'Operator',
      roles: ['Operator'],
      permissions: ['Production.Read', 'Production.Operate', 'Pallet.Read'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })
    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = makeBootstrap({
      runtimeState: 'Maintenance',
      operationalReady: false,
      operationalDisabledReasons: ['TODO_SITE_CONFIRMATION'],
      currentUser: session.user,
    })
    runtime.snapshot = makeSnapshot({
      operatingMode: 'Manual',
      runtimeState: 'Maintenance',
      operationalReady: false,
      operationalDisabledReasons: ['TODO_SITE_CONFIRMATION'],
    })
    const dictStore = useDictStore()
    dictStore.snapshots.PalletArea = {
      typeCode: 'PalletArea',
      typeInstanceId: 'dict-type-area',
      typeVersion: 1,
      items: [],
    }
    dictStore.snapshots.PalletStatus = {
      typeCode: 'PalletStatus',
      typeInstanceId: 'dict-type-status',
      typeVersion: 1,
      items: [],
    }
  })

  async function mountWith(oldCycle: unknown, newCycle: unknown) {
    const currentCycle = makeCycle('cycle-new', 'Active')
    const station = makeStation(currentCycle)
    const services = {
      query: {
        palletStations: vi.fn().mockResolvedValue([station]),
        productionOrders: vi.fn().mockResolvedValue({
          items: [oldCycle],
          page: 1,
          pageSize: 20,
          total: 1,
          summary: { totalOrders: 1, activeOrders: 0, completedOrders: 1, totalBoxes: 0 },
        }),
        // 打开详情时返回的是历史单据（已完工）
        productionOrder: vi.fn().mockResolvedValue(oldCycle),
        pallets: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
        orderableFinishedMaterials: vi.fn().mockResolvedValue({ items: [], total: 0 }),
      },
      auth: {},
      commands: { submit: vi.fn() },
      realtime: {},
      coordinator: {},
    } as unknown as AppServices

    const wrapper = mount(ProductionView, {
      global: {
        plugins: [pinia],
        provide: { [appServicesKey as symbol]: services },
        stubs: { Teleport: true },
      },
    })
    await flushPromises()
    return { wrapper, services, station, currentCycle, newCycle }
  }

  it('查看已完工的历史单据时不展示清线按钮，并提示仅可查看', async () => {
    // 历史单据：A101 上已完工的 001；工位当前承载的是 002（cycle-new）
    const historical = makeCycle('cycle-old', 'Completed')
    const { wrapper } = await mountWith(historical, null)

    // 打开台账中的单据详情（仅单据编号列是可点击的按钮，其余 mono 只是文本）
    const docButton = wrapper.find('button.mono')
    expect(docButton.exists()).toBe(true)
    await docButton.trigger('click')
    await flushPromises()

    const text = wrapper.text()
    // 关键断言：历史单据不得出现任何清线入口
    expect(text).not.toContain('申请出垛清线')
    expect(text).not.toContain('确认托盘离位')
    // 必须给出可理解的中文原因，而不是静默隐藏按钮
    expect(text).toContain('该单据所属托盘周期已结束')
    expect(text).toContain('仅可查看')
  })

  it('查看工位当前正在生产的单据时保留清线按钮', async () => {
    // 正向对照：详情单据与工位当前周期一致（cycle-new）
    const current = makeCycle('cycle-new', 'Active')
    const { wrapper } = await mountWith(current, null)

    const docButton = wrapper.find('button.mono')
    await docButton.trigger('click')
    await flushPromises()

    const text = wrapper.text()
    expect(text).toContain('申请出垛清线')
    expect(text).not.toContain('该单据所属托盘周期已结束')
  })
})
