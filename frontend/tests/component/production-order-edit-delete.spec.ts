import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import type { Pallet } from '@/contracts/domain'
import type { PalletCycle } from '@/contracts/production'
import ProductionView from '@/modules/production/ProductionView.vue'
import { useDictStore } from '@/stores/dict.store'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

const BOUND_PALLET_ID = '00000000-0000-0000-0000-000000000299'
const OTHER_PALLET_ID = '00000000-0000-0000-0000-000000000300'
const RECENT_REAUTH_UNTIL = '2099-01-01T00:00:00.000Z'

describe('生产单据编辑与删除交互', () => {
  it('编辑单据仅展示工位当前绑定的启用托盘，并携带目标状态证据提交修改', async () => {
    const order = makeCycle('cycle-1')
    const { wrapper, submit, refreshAntiforgery } = await mountProductionView({ orders: [order] })

    const editButton = wrapper.findAll('button').find((button) => button.text().trim() === '编辑')
    expect(editButton, '应渲染编辑按钮').toBeDefined()
    await editButton?.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('[role="dialog"][aria-label="编辑生产单据"]')
    expect(dialog.exists()).toBe(true)
    const palletSelect = dialog.find('select')
    expect(palletSelect.findAll('option').map((option) => option.attributes('value'))).toEqual([
      '',
      BOUND_PALLET_ID,
    ])
    expect(palletSelect.findAll('option').some((option) => option.text().includes('PLT-OTHER'))).toBe(false)

    await dialog.find('input[placeholder="可填写改产原因等说明"]').setValue('更正备注')
    await dialog.trigger('submit')
    await flushPromises()

    expect(refreshAntiforgery).toHaveBeenCalled()
    expect(submit).toHaveBeenCalledTimes(1)
    expect(submit).toHaveBeenCalledWith(
      'Pallet.UpdateOrder',
      expect.objectContaining({
        commandId: expect.any(String),
        expectedVersion: 1,
        payload: { palletCycleId: 'cycle-1', remark: '更正备注' },
      }),
      { targetStateEvidence: true },
    )
    expect(wrapper.find('[role="dialog"][aria-label="编辑生产单据"]').exists()).toBe(false)
  })

  it('编辑单据在工位缺失、未绑定或绑定托盘不在启用列表时不回退展示其他托盘', async () => {
    const boundActivePallet = makePallet(BOUND_PALLET_ID, 'PLT-1412')
    const otherPallet = makePallet(OTHER_PALLET_ID, 'PLT-OTHER')
    const order = makeCycle('cycle-1')
    const scenarios = [
      { name: '工位不存在', stations: [] as unknown[], activePallets: [boundActivePallet, otherPallet] },
      {
        name: '工位未绑定托盘',
        stations: [makeStation({ palletId: null, currentCycle: order })],
        activePallets: [boundActivePallet, otherPallet],
      },
      {
        name: '绑定托盘不在启用列表',
        stations: [makeStation({ palletId: BOUND_PALLET_ID, currentCycle: order })],
        activePallets: [otherPallet],
      },
    ]

    for (const scenario of scenarios) {
      const { wrapper } = await mountProductionView({
        orders: [order],
        stations: scenario.stations,
        activePallets: scenario.activePallets,
      })
      const editButton = wrapper.findAll('button').find((button) => button.text().trim() === '编辑')
      expect(editButton, `${scenario.name}：应渲染编辑按钮`).toBeDefined()
      await editButton?.trigger('click')
      await flushPromises()

      const dialog = wrapper.find('[role="dialog"][aria-label="编辑生产单据"]')
      expect(dialog.exists(), `${scenario.name}：应打开编辑弹窗`).toBe(true)
      const palletSelect = dialog.find('select')
      expect(palletSelect.findAll('option').map((option) => option.attributes('value'))).toEqual([''])
      expect(palletSelect.attributes('disabled'), `${scenario.name}：托盘下拉应禁用`).toBeDefined()
      expect(dialog.text()).toContain('没有可用的已绑定启用托盘')
      wrapper.unmount()
    }
  })

  it('删除单据的确认弹窗在再认证失效时要求输入密码并展示必填原因', async () => {
    const order = makeCycle('cycle-1')
    const { wrapper, submit } = await mountProductionView({ orders: [order], reauthUntil: null })

    const deleteButton = wrapper.findAll('button').find((button) => button.text().trim() === '删除')
    expect(deleteButton, '应渲染删除按钮').toBeDefined()
    await deleteButton?.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('[role="dialog"][aria-label="软删除生产单据"]')
    expect(dialog.exists()).toBe(true)
    expect((dialog.find('textarea').element as HTMLTextAreaElement).value).toBe('删除生产单据')
    expect(dialog.find('input[name="password"]').exists(), '再认证失效时必须要求输入密码').toBe(true)
    expect(dialog.text()).toContain('操作原因')
    expect(submit).not.toHaveBeenCalled()
  })

  it('单条删除提交携带当前版本、原因与目标状态证据，并强制校验原因', async () => {
    const order = makeCycle('cycle-1')
    const { wrapper, submit, refreshAntiforgery, reauthenticate } = await mountProductionView({
      orders: [order],
      reauthUntil: RECENT_REAUTH_UNTIL,
    })

    const deleteButton = wrapper.findAll('button').find((button) => button.text().trim() === '删除')
    expect(deleteButton, '应渲染删除按钮').toBeDefined()
    await deleteButton?.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('[role="dialog"][aria-label="软删除生产单据"]')
    expect(dialog.exists()).toBe(true)
    expect(dialog.find('input[name="password"]').exists()).toBe(false)
    expect(dialog.text()).toContain('近期再认证仍有效')
    const confirmButton = dialog.findAll('button').find((button) => button.text().includes('确认提交命令'))
    expect(confirmButton, '应渲染确认提交按钮').toBeDefined()

    await dialog.find('textarea').setValue('  ')
    await confirmButton?.trigger('click')
    await flushPromises()
    expect(submit).not.toHaveBeenCalled()

    await dialog.find('textarea').setValue('清理误开单据')
    await confirmButton?.trigger('click')
    await flushPromises()
    await flushPromises()

    expect(reauthenticate).not.toHaveBeenCalled()
    expect(refreshAntiforgery).toHaveBeenCalled()
    expect(submit).toHaveBeenCalledTimes(1)
    expect(submit).toHaveBeenCalledWith(
      'Pallet.DeleteOrder',
      expect.objectContaining({
        commandId: expect.any(String),
        expectedVersion: 1,
        reason: '清理误开单据',
        payload: {
          palletCycleId: 'cycle-1',
          physicalDelete: false,
          reason: '清理误开单据',
        },
      }),
      { targetStateEvidence: true },
    )
    expect(wrapper.find('[role="dialog"][aria-label="软删除生产单据"]').exists()).toBe(false)
  })

  it('真实 Teleport 下完成近期再认证后仍能提交单条删除并携带目标状态证据', async () => {
    const order = makeCycle('cycle-1')
    const { wrapper, submit, reauthenticate } = await mountProductionView({
      orders: [order],
      reauthUntil: null,
      attachToBody: true,
    })
    try {
      const deleteButton = wrapper.findAll('button').find((button) => button.text().trim() === '删除')
      await deleteButton?.trigger('click')
      await flushPromises()

      const dialog = document.body.querySelector<HTMLElement>('[role="dialog"][aria-label="软删除生产单据"]')
      expect(dialog).not.toBeNull()
      const password = dialog?.querySelector<HTMLInputElement>('input[name="password"]')
      expect(password).not.toBeNull()
      password!.value = 'operator-password'
      password!.dispatchEvent(new Event('input', { bubbles: true }))
      const textarea = dialog?.querySelector<HTMLTextAreaElement>('textarea')
      expect(textarea?.value).toBe('删除生产单据')
      await flushPromises()

      const currentDialog = document.body.querySelector<HTMLElement>(
        '[role="dialog"][aria-label="软删除生产单据"]',
      )
      const confirmButton = Array.from(currentDialog?.querySelectorAll('button') ?? []).find((button) =>
        button.textContent.includes('确认提交命令'),
      )
      expect(confirmButton).toBeDefined()
      confirmButton!.click()
      await vi.waitFor(() => expect(submit).toHaveBeenCalledTimes(1), { timeout: 2000 })

      expect(reauthenticate).toHaveBeenCalledWith({ password: 'operator-password' })
      expect(submit).toHaveBeenCalledWith(
        'Pallet.DeleteOrder',
        expect.objectContaining({
          expectedVersion: 1,
          reason: '删除生产单据',
          payload: {
            palletCycleId: 'cycle-1',
            physicalDelete: false,
            reason: '删除生产单据',
          },
        }),
        { targetStateEvidence: true },
      )
    } finally {
      wrapper.unmount()
    }
  })

  it('批量删除不要求顶层版本，携带每条单据版本、原因与目标状态证据提交', async () => {
    const first = makeCycle('cycle-1', { version: 3, documentNo: 'PO202612140001' })
    const second = makeCycle('cycle-2', { version: 5, documentNo: 'PO202612140002' })
    const { wrapper, submit } = await mountProductionView({
      orders: [first, second],
      reauthUntil: RECENT_REAUTH_UNTIL,
    })

    const rowCheckboxes = wrapper.findAll('tbody input[type="checkbox"]')
    expect(rowCheckboxes).toHaveLength(2)
    await rowCheckboxes[0]?.trigger('change')
    await rowCheckboxes[1]?.trigger('change')
    await flushPromises()
    expect(wrapper.text()).toContain('已选 2 张单据')

    const batchButton = wrapper.findAll('button').find((button) => button.text().trim() === '批量删除')
    expect(batchButton, '应渲染批量删除按钮').toBeDefined()
    await batchButton?.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('[role="dialog"][aria-label="软删除生产单据"]')
    expect(dialog.exists()).toBe(true)
    expect(dialog.find('input[name="password"]').exists()).toBe(false)
    await dialog.find('textarea').setValue('批量清理误开单据')
    const confirmButton = dialog.findAll('button').find((button) => button.text().includes('确认提交命令'))
    expect(confirmButton, '应渲染确认提交按钮').toBeDefined()
    await confirmButton?.trigger('click')
    await flushPromises()
    await flushPromises()

    expect(submit).toHaveBeenCalledTimes(1)
    expect(submit).toHaveBeenCalledWith(
      'Pallet.BatchDeleteOrders',
      expect.objectContaining({
        commandId: expect.any(String),
        reason: '批量清理误开单据',
        payload: {
          orders: [
            { palletCycleId: 'cycle-1', expectedVersion: 3 },
            { palletCycleId: 'cycle-2', expectedVersion: 5 },
          ],
          physicalDelete: false,
          reason: '批量清理误开单据',
        },
      }),
      { targetStateEvidence: true },
    )
    const request = submit.mock.calls[0]?.[1] as Record<string, unknown>
    expect(request).not.toHaveProperty('expectedVersion')
  })
})

interface MountProductionViewOptions {
  orders?: PalletCycle[]
  stations?: unknown[]
  activePallets?: Pallet[]
  reauthUntil?: string | null
  attachToBody?: boolean
}

async function mountProductionView(options: MountProductionViewOptions = {}) {
  const orders = options.orders ?? [makeCycle('cycle-1')]
  const stations = options.stations ?? [
    makeStation({ palletId: BOUND_PALLET_ID, currentCycle: orders[0] ?? null }),
  ]
  const activePallets = options.activePallets ?? [
    makePallet(BOUND_PALLET_ID, 'PLT-1412'),
    makePallet(OTHER_PALLET_ID, 'PLT-OTHER'),
  ]
  const reauthUntil = options.reauthUntil ?? null

  const pinia = createPinia()
  setActivePinia(pinia)
  const session = useSessionStore()
  session.replaceUser({
    userId: 'operator-1',
    userName: 'operator',
    displayName: 'Operator',
    roles: ['Operator'],
    permissions: ['Production.Read', 'Pallet.Read', 'Pallet.Change', 'Recipe.Read', 'Label.Edit'],
    requiresPasswordChange: false,
    sessionLocked: false,
    sessionExpiresAt: null,
    recentReauthenticationUntil: reauthUntil,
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

  const submit = vi.fn().mockImplementation((commandType: string, request: { commandId: string }) =>
    Promise.resolve({
      commandId: request.commandId,
      commandType,
      currentState: 'Accepted',
      acceptedAt: timestamp,
      correlationId: 'corr-order-1',
      replayed: false,
      version: 1,
    }),
  )
  const refreshAntiforgery = vi.fn()
  const reauthenticate = vi.fn().mockResolvedValue({ validUntil: RECENT_REAUTH_UNTIL })
  const services = {
    query: {
      palletStations: vi.fn().mockResolvedValue(stations),
      productionOrders: vi.fn().mockResolvedValue({
        items: orders,
        page: 1,
        pageSize: 20,
        total: orders.length,
        summary: {
          totalOrders: orders.length,
          activeOrders: orders.filter((cycle) => cycle.status === 'Active').length,
          completedOrders: orders.filter((cycle) => cycle.status === 'Completed').length,
          totalBoxes: 0,
        },
      }),
      productionOrder: vi.fn().mockResolvedValue(orders[0]),
      pallets: vi.fn().mockResolvedValue({
        items: activePallets,
        page: 1,
        pageSize: 200,
        total: activePallets.length,
      }),
      orderableFinishedMaterials: vi.fn().mockResolvedValue({ items: [], total: 0 }),
    },
    auth: { refreshAntiforgery, reauthenticate },
    commands: { submit },
    realtime: {},
    coordinator: {},
  } as unknown as AppServices

  const wrapper = mount(ProductionView, {
    ...(options.attachToBody ? { attachTo: document.body } : {}),
    global: {
      plugins: [pinia],
      provide: { [appServicesKey as symbol]: services },
      ...(options.attachToBody ? {} : { stubs: { Teleport: true } }),
    },
  })
  await flushPromises()
  return { wrapper, submit, refreshAntiforgery, reauthenticate, session }
}

function makeCycle(id: string, overrides: Partial<PalletCycle> = {}): PalletCycle {
  return {
    palletCycleId: id,
    palletStationId: 'A101',
    finishedMaterialCode: 'SIM-FG-001',
    finishedMaterialName: '模拟成品',
    recipeVersionId: 'rv-1',
    recipe: {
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
    },
    status: 'Active',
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
    palletId: BOUND_PALLET_ID,
    palletCode: 'PLT-1412',
    palletName: '标准木托盘',
    palletLengthMm: 1200,
    palletWidthMm: 1000,
    palletHeightMm: 150,
    palletMaxLoadKg: 1500,
    remark: null,
    deletedAt: null,
    deletedBy: null,
    deleteReason: null,
    ...overrides,
  }
}

function makeStation(options: { palletId: string | null; currentCycle: PalletCycle | null }) {
  return {
    palletStationId: 'A101',
    state: 'Active',
    stateVersion: 31,
    currentCycle: options.currentCycle,
    routeDomain: 'Upper',
    zoneName: 'A区',
    displayOrder: 1,
    plcIndex: 1,
    isEnabled: true,
    isPalletPresent: true,
    dispatchMode: 'Auto',
    lockedMaterialCode: null,
    blockedReason: null,
    pallet: options.palletId
      ? {
          palletId: options.palletId,
          code: 'PLT-1412',
          name: '标准木托盘',
          area: 'A',
          lengthMm: 1200,
          widthMm: 1000,
          heightMm: 150,
          maxLoadKg: 1500,
        }
      : null,
    createdAt: timestamp,
    updatedAt: timestamp,
  }
}

function makePallet(id: string, code: string): Pallet {
  return {
    id,
    code,
    name: `${code} 托盘`,
    area: 'A',
    status: 'Active',
    dimensionsMm: null,
    lengthMm: 1200,
    widthMm: 1000,
    heightMm: 150,
    maxStackHeightMm: 2000,
    maxLoadKg: 1500,
    notes: null,
    version: 1,
    createdAt: timestamp,
    updatedAt: timestamp,
  }
}
