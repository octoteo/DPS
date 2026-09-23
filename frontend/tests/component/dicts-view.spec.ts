import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey as servicesKey } from '@/app/service-key'
import DictsView from '@/modules/system/DictsView.vue'
import DictSelect from '@/components/DictSelect.vue'
import DictTag from '@/components/DictTag.vue'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { useDictStore, setDictQueryPort } from '@/stores/dict.store'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'
import type { DictSnapshotResponse, DictTypeResponse } from '@/contracts/production'
import type { QueryPort } from '@/api/query-client'

function makeDictType(overrides: Partial<DictTypeResponse> = {}): DictTypeResponse {
  return {
    code: 'UnitOfMeasure',
    name: '计量单位',
    isClosed: false,
    isSystem: true,
    orderNo: 10,
    typeInstanceId: 'inst-uom-1',
    remark: '系统计量单位',
    version: 3,
    updatedBy: 'admin',
    updatedAt: timestamp,
    ...overrides,
  }
}

function makeClosedType(overrides: Partial<DictTypeResponse> = {}): DictTypeResponse {
  return {
    code: 'MaterialKind',
    name: '物料分类',
    isClosed: true,
    isSystem: true,
    orderNo: 20,
    typeInstanceId: 'inst-kind-1',
    remark: '封闭枚举物料分类',
    version: 2,
    updatedBy: 'admin',
    updatedAt: timestamp,
    ...overrides,
  }
}

function makeUomSnapshot(): DictSnapshotResponse {
  return {
    typeCode: 'UnitOfMeasure',
    typeInstanceId: 'inst-uom-1',
    typeVersion: 3,
    items: [
      {
        id: 'data-uom-piece',
        typeCode: 'UnitOfMeasure',
        typeInstanceId: 'inst-uom-1',
        value: 'piece',
        label: '件/个',
        isEnabled: true,
        isSystem: true,
        isCore: true,
        orderNo: 1,
        remark: '系统核心单位',
        version: 1,
        updatedBy: 'admin',
        updatedAt: timestamp,
      },
      {
        id: 'data-uom-kg',
        typeCode: 'UnitOfMeasure',
        typeInstanceId: 'inst-uom-1',
        value: 'kg',
        label: '千克',
        isEnabled: true,
        isSystem: false,
        isCore: false,
        orderNo: 2,
        remark: '重量单位',
        version: 1,
        updatedBy: 'admin',
        updatedAt: timestamp,
      },
      {
        id: 'data-uom-box',
        typeCode: 'UnitOfMeasure',
        typeInstanceId: 'inst-uom-1',
        value: 'box',
        label: '箱',
        isEnabled: false, // 停用状态
        isSystem: false,
        isCore: false,
        orderNo: 3,
        remark: '包装箱单位',
        version: 2,
        updatedBy: 'admin',
        updatedAt: timestamp,
      },
    ],
  }
}

function makeKindSnapshot(): DictSnapshotResponse {
  return {
    typeCode: 'MaterialKind',
    typeInstanceId: 'inst-kind-1',
    typeVersion: 2,
    items: [
      {
        id: 'data-kind-fg',
        typeCode: 'MaterialKind',
        typeInstanceId: 'inst-kind-1',
        value: 'FinishedGoods',
        label: '产成品',
        isEnabled: true,
        isSystem: true,
        isCore: false,
        orderNo: 1,
        remark: null,
        version: 1,
        updatedBy: 'admin',
        updatedAt: timestamp,
      },
      {
        id: 'data-kind-pkg',
        typeCode: 'MaterialKind',
        typeInstanceId: 'inst-kind-1',
        value: 'Packaging',
        label: '包材辅料',
        isEnabled: true,
        isSystem: true,
        isCore: false,
        orderNo: 2,
        remark: null,
        version: 1,
        updatedBy: 'admin',
        updatedAt: timestamp,
      },
    ],
  }
}

function servicesWith(
  query: Record<string, unknown>,
  commands: Record<string, unknown> = {},
  submitMock = vi.fn().mockResolvedValue({
    commandId: 'cmd-dict-1',
    correlationId: 'corr-dict-1',
    currentState: 'Accepted',
    acceptedAt: timestamp,
    version: 1,
    duplicate: false,
  }),
) {
  return {
    query,
    auth: { refreshAntiforgery: vi.fn().mockResolvedValue(undefined) },
    commands: {
      submit: submitMock,
      get: vi.fn().mockResolvedValue({
        commandId: 'cmd-dict-1',
        commandType: 'DictType.Save',
        state: 'Completed',
        version: 2,
        createdAt: timestamp,
        updatedAt: timestamp,
        correlationId: 'corr-dict-1',
        failureCode: null,
        failureDetail: null,
      }),
      ...commands,
    },
    realtime: {},
    coordinator: {},
  } as unknown as AppServices
}

describe('system dict domain components & store', () => {
  let pinia: ReturnType<typeof createPinia>

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)

    const session = useSessionStore()
    session.replaceUser({
      userId: 'admin-1',
      userName: 'admin',
      displayName: '系统管理员',
      roles: ['Administrator'],
      permissions: ['System.Read', 'System.Configure'],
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

  it('DictsView renders dict types and detail items correctly', async () => {
    const types = [makeDictType(), makeClosedType()]
    const mockQuery = {
      dictTypes: vi.fn().mockResolvedValue({ items: types, page: 1, pageSize: 50, total: 2 }),
      dictSnapshot: vi.fn().mockImplementation((code: string) => {
        if (code === 'UnitOfMeasure') return Promise.resolve(makeUomSnapshot())
        if (code === 'MaterialKind') return Promise.resolve(makeKindSnapshot())
        return Promise.reject(new Error('Unknown dict type'))
      }),
    }
    setDictQueryPort(mockQuery as unknown as QueryPort)

    const wrapper = mount(DictsView, {
      global: {
        plugins: [pinia],
        provide: {
          [servicesKey as symbol]: servicesWith(mockQuery),
        },
      },
    })
    await flushPromises()

    // 验证左侧类型列表渲染
    expect(wrapper.text()).toContain('计量单位')
    expect(wrapper.text()).toContain('物料分类')

    // 默认选中第一个类型 UnitOfMeasure 并加载明细
    expect(wrapper.text()).toContain('件/个')
    expect(wrapper.text()).toContain('千克')
    expect(wrapper.text()).toContain('箱')
  })

  it('DictsView enforces business safety gates (closed enum & core items)', async () => {
    const types = [makeDictType(), makeClosedType()]
    const mockQuery = {
      dictTypes: vi.fn().mockResolvedValue({ items: types, page: 1, pageSize: 50, total: 2 }),
      dictSnapshot: vi.fn().mockImplementation((code: string) => {
        if (code === 'UnitOfMeasure') return Promise.resolve(makeUomSnapshot())
        if (code === 'MaterialKind') return Promise.resolve(makeKindSnapshot())
        return Promise.reject(new Error('Unknown dict type'))
      }),
    }
    setDictQueryPort(mockQuery as unknown as QueryPort)

    const wrapper = mount(DictsView, {
      global: {
        plugins: [pinia],
        provide: {
          [servicesKey as symbol]: servicesWith(mockQuery),
        },
      },
    })
    await flushPromises()

    // 1. 验证核心数据项 (piece)：禁止停用，禁止删除
    const rows = wrapper.findAll('tbody tr')
    expect(rows.length).toBe(3)
    const pieceRow = rows[0]
    expect(pieceRow).toBeDefined()
    if (!pieceRow) throw new Error('Expected pieceRow')
    expect(pieceRow.text()).toContain('件/个')
    expect(pieceRow.text()).toContain('核心')

    // 查找停用按钮并检查是否 disabled
    const disableBtn = pieceRow.findAll('button').find((b) => b.text().includes('停用'))
    expect(disableBtn?.attributes('disabled')).toBeDefined()

    // 查找删除按钮并检查是否 disabled
    const deleteBtn = pieceRow.findAll('button').find((b) => b.text().includes('删除'))
    expect(deleteBtn?.attributes('disabled')).toBeDefined()

    // 2. 切换至封闭类型 MaterialKind
    const kindCard = wrapper.findAll('.dicts-type-card').find((c) => c.text().includes('物料分类'))
    expect(kindCard).toBeDefined()
    if (!kindCard) throw new Error('Expected kindCard')
    await kindCard.trigger('click')
    await flushPromises()

    // 验证封闭枚举提示展示
    expect(wrapper.text()).toContain('当前类型为封闭枚举，禁止新增或物理删除')

    // 验证新增数据项按钮被禁用
    const addDataBtn = wrapper.findAll('button').find((b) => b.text().includes('+ 新增数据项'))
    expect(addDataBtn?.attributes('disabled')).toBeDefined()

    // 验证明细项的删除按钮全被禁用
    const kindRows = wrapper.findAll('tbody tr')
    for (const r of kindRows) {
      const del = r.findAll('button').find((b) => b.text().includes('删除'))
      expect(del?.attributes('disabled')).toBeDefined()
    }
  })

  it('DictSelect correctly handles loading, disabled options, and unknown values', async () => {
    const mockQuery = {
      dictSnapshot: vi.fn().mockResolvedValue(makeUomSnapshot()),
    }
    setDictQueryPort(mockQuery as unknown as QueryPort)

    // 场景 A: 绑定常规项 'kg'
    const wrapper = mount(DictSelect, {
      props: {
        typeCode: 'UnitOfMeasure',
        modelValue: 'kg',
      },
      global: { plugins: [pinia] },
    })
    await flushPromises()

    const select = wrapper.find('select')
    expect(select.element.value).toBe('kg')

    // 场景 B: 绑定已被停用的项 'box'（必须可见且保留在选择器中）
    const wrapperBox = mount(DictSelect, {
      props: {
        typeCode: 'UnitOfMeasure',
        modelValue: 'box',
      },
      global: { plugins: [pinia] },
    })
    await flushPromises()
    expect(wrapperBox.text()).toContain('箱 (已停用)')

    // 场景 C: 绑定未知值 'pallet_unknown'（必须显示未知告警，绝不静默丢失）
    const wrapperUnknown = mount(DictSelect, {
      props: {
        typeCode: 'UnitOfMeasure',
        modelValue: 'pallet_unknown',
      },
      global: { plugins: [pinia] },
    })
    await flushPromises()
    expect(wrapperUnknown.text()).toContain('未知编码: pallet_unknown')
  })

  it('DictTag displays matching styled tags and degrades gracefully on missing values', async () => {
    const mockQuery = {
      dictSnapshot: vi.fn().mockResolvedValue(makeUomSnapshot()),
    }
    setDictQueryPort(mockQuery as unknown as QueryPort)

    // 匹配项 piece (isCore=true) -> 核心项
    const wrapperPiece = mount(DictTag, {
      props: { typeCode: 'UnitOfMeasure', value: 'piece' },
      global: { plugins: [pinia] },
    })
    await flushPromises()
    expect(wrapperPiece.text()).toContain('件/个')

    // 未知编码 -> warning 虚线警示标签
    const wrapperUnknown = mount(DictTag, {
      props: { typeCode: 'UnitOfMeasure', value: 'ton' },
      global: { plugins: [pinia] },
    })
    await flushPromises()
    expect(wrapperUnknown.text()).toContain('ton')
    expect(wrapperUnknown.classes()).toContain('dict-tag--warning')
    expect(wrapperUnknown.classes()).toContain('dict-tag--unmatched')
  })

  it('DictStore prevents ABA and lagging async GET snapshot race conditions', async () => {
    let resolveFirst: (v: DictSnapshotResponse) => void = () => {}
    const firstPromise = new Promise<DictSnapshotResponse>((resolve) => {
      resolveFirst = resolve
    })

    const mockQuery = {
      dictSnapshot: vi
        .fn()
        .mockReturnValueOnce(firstPromise)
        .mockResolvedValueOnce({
          ...makeUomSnapshot(),
          typeVersion: 10,
          items: [{ ...makeUomSnapshot().items[0], label: '最新件' }],
        }),
    }
    setDictQueryPort(mockQuery as unknown as QueryPort)
    const store = useDictStore()

    // 发起第一个慢请求
    const p1 = store.loadSnapshot('UnitOfMeasure', { force: true })
    expect(store.loading['UnitOfMeasure']).toBe(true)

    // 在第一个请求还在网络传输中时，用户/系统触发了第二个更新请求
    const p2 = store.loadSnapshot('UnitOfMeasure', { force: true })
    const r2 = await p2
    expect(r2?.typeVersion).toBe(10)
    expect(store.snapshots['UnitOfMeasure']?.typeVersion).toBe(10)

    // 此时慢请求返回，其世代已过时
    resolveFirst({ ...makeUomSnapshot(), typeVersion: 3 })
    const r1 = await p1
    expect(r1).toBeNull() // 强世代拦截，直接丢弃过时回填

    // 缓存依然保持最新的版本 10，没有被版本 3 倒灌回退！
    expect(store.snapshots['UnitOfMeasure']?.typeVersion).toBe(10)
    expect(store.getLabel('UnitOfMeasure', 'piece')).toBe('最新件')
  })

  it('DictStore invalidates cache upon SignalR SystemDictUpdated event', async () => {
    const mockQuery = {
      dictSnapshot: vi.fn().mockResolvedValue(makeUomSnapshot()),
    }
    setDictQueryPort(mockQuery as unknown as QueryPort)
    const store = useDictStore()

    // 先加载快照
    await store.loadSnapshot('UnitOfMeasure')
    expect(store.snapshots['UnitOfMeasure']).toBeDefined()

    // 模拟接收到 SignalR 广播事件
    mockQuery.dictSnapshot.mockResolvedValueOnce({
      ...makeUomSnapshot(),
      typeVersion: 4,
    })
    store.handleSystemDictUpdated({
      typeCode: 'UnitOfMeasure',
      typeInstanceId: 'inst-uom-1',
      version: 4,
      action: 'Updated',
      occurredAt: timestamp,
    })

    // 验证缓存已被刷新或标记更新
    await flushPromises()
    expect(store.snapshots['UnitOfMeasure']?.typeVersion).toBe(4)
  })

  it('DictsView supports creating, editing, and deleting dictionary types', async () => {
    const customType: DictTypeResponse = {
      code: 'DeviceVendor',
      name: '设备厂商',
      isClosed: false,
      isSystem: false,
      orderNo: 30,
      typeInstanceId: 'inst-vendor-1',
      remark: '自定义设备厂商',
      version: 1,
      updatedBy: 'admin',
      updatedAt: timestamp,
    }
    const types = [makeDictType(), customType]
    const mockQuery = {
      dictTypes: vi.fn().mockResolvedValue({ items: types, page: 1, pageSize: 50, total: 2 }),
      dictSnapshot: vi.fn().mockResolvedValue(makeUomSnapshot()),
    }
    setDictQueryPort(mockQuery as unknown as QueryPort)

    const submitCommand = vi.fn().mockResolvedValue({
      commandId: 'cmd-dict-1',
      correlationId: 'corr-dict-1',
      currentState: 'Accepted',
      acceptedAt: timestamp,
      version: 1,
      duplicate: false,
    })
    const mockServices = servicesWith(mockQuery, {}, submitCommand)
    const wrapper = mount(DictsView, {
      global: {
        plugins: [pinia],
        provide: {
          [servicesKey as symbol]: mockServices,
        },
      },
    })
    await flushPromises()

    // 1. 新增字典类型
    const createTypeBtn = wrapper.findAll('button').find((b) => b.text().includes('新增字典类型'))
    expect(createTypeBtn).toBeDefined()
    await createTypeBtn?.trigger('click')
    await flushPromises()

    expect(wrapper.find('.dps-modal__title').text()).toContain('新增字典类型')
    const codeInput = wrapper.find('.dps-modal input[placeholder*="UnitOfMeasure"]')
    const nameInput = wrapper.find('.dps-modal input[placeholder*="计量单位"]')
    await codeInput.setValue('CustomStatus')
    await nameInput.setValue('自定义状态')

    await wrapper.find('.dps-modal form').trigger('submit.prevent')
    await flushPromises()

    expect(submitCommand).toHaveBeenCalledWith(
      'DictType.Save',
      expect.objectContaining({
        reason: '创建字典类型 [CustomStatus]',
      }),
      { targetStateEvidence: true },
    )
    expect(submitCommand.mock.calls[0]?.[1]).toMatchObject({
      payload: {
        code: 'CustomStatus',
        name: '自定义状态',
        isClosed: false,
        typeInstanceId: null,
      },
    })

    // 2. 编辑字典类型
    const uomCard = wrapper.findAll('.dicts-type-card').find((c) => c.text().includes('计量单位'))
    const editTypeBtn = uomCard?.findAll('button').find((b) => b.attributes('title') === '编辑类型')
    expect(editTypeBtn).toBeDefined()
    await editTypeBtn?.trigger('click')
    await flushPromises()

    expect(wrapper.find('.dps-modal__title').text()).toContain('编辑字典类型')
    const editNameInput = wrapper.find('.dps-modal input[placeholder*="计量单位"]')
    await editNameInput.setValue('修改后计量单位')

    await wrapper.find('.dps-modal form').trigger('submit.prevent')
    await flushPromises()

    expect(submitCommand).toHaveBeenCalledWith(
      'DictType.Save',
      expect.objectContaining({
        reason: '更新字典类型 [UnitOfMeasure]',
        expectedVersion: 3,
      }),
      { targetStateEvidence: true },
    )
    expect(submitCommand.mock.calls[1]?.[1]).toMatchObject({
      payload: {
        code: 'UnitOfMeasure',
        name: '修改后计量单位',
        typeInstanceId: 'inst-uom-1',
      },
    })

    // 3. 删除非系统内置字典类型
    const vendorCard = wrapper.findAll('.dicts-type-card').find((c) => c.text().includes('设备厂商'))
    const delTypeBtn = vendorCard?.findAll('button').find((b) => b.attributes('title') === '删除类型')
    expect(delTypeBtn).toBeDefined()
    await delTypeBtn?.trigger('click')
    await flushPromises()

    // 检查高危删除对话框打开，并确认
    const confirmDialog = wrapper.findComponent(HighRiskConfirmDialog)
    expect(confirmDialog.exists()).toBe(true)
    expect(confirmDialog.props('open')).toBe(true)
    expect(confirmDialog.props('title')).toContain('删除字典类型')

    const confirmBtn = confirmDialog
      .findAll('button')
      .find((b) => b.text().includes('确认') || b.classes().some((c) => c.includes('danger')))
    await confirmBtn?.trigger('click')
    await flushPromises()

    expect(submitCommand).toHaveBeenCalledWith(
      'DictType.Delete',
      expect.objectContaining({
        reason: '删除字典类型 [DeviceVendor]',
        expectedVersion: 1,
        payload: {
          code: 'DeviceVendor',
          typeInstanceId: 'inst-vendor-1',
        },
      }),
      { targetStateEvidence: true },
    )
  })

  it('DictsView supports creating, editing, toggling, and deleting dictionary items', async () => {
    const types = [makeDictType()]
    const mockQuery = {
      dictTypes: vi.fn().mockResolvedValue({ items: types, page: 1, pageSize: 50, total: 1 }),
      dictSnapshot: vi.fn().mockResolvedValue(makeUomSnapshot()),
    }
    setDictQueryPort(mockQuery as unknown as QueryPort)

    const submitCommand = vi.fn().mockResolvedValue({
      commandId: 'cmd-dict-1',
      correlationId: 'corr-dict-1',
      currentState: 'Accepted',
      acceptedAt: timestamp,
      version: 1,
      duplicate: false,
    })
    const mockServices = servicesWith(mockQuery, {}, submitCommand)
    const wrapper = mount(DictsView, {
      global: {
        plugins: [pinia],
        provide: {
          [servicesKey as symbol]: mockServices,
        },
      },
    })
    await flushPromises()

    // 1. 新增字典数据项
    const addDataBtn = wrapper.findAll('button').find((b) => b.text().includes('+ 新增数据项'))
    expect(addDataBtn).toBeDefined()
    await addDataBtn?.trigger('click')
    await flushPromises()

    expect(wrapper.find('.dps-modal__title').text()).toContain('新增字典项')
    const valInput = wrapper.find('.dps-modal input[placeholder*="kg 或 box"]')
    const lblInput = wrapper.find('.dps-modal input[placeholder*="千克 或 箱"]')
    await valInput.setValue('meter')
    await lblInput.setValue('米')

    await wrapper.find('.dps-modal form').trigger('submit.prevent')
    await flushPromises()

    expect(submitCommand).toHaveBeenCalledWith(
      'DictData.Save',
      expect.objectContaining({
        reason: '创建字典项 [UnitOfMeasure:meter]',
      }),
      { targetStateEvidence: true },
    )
    expect(submitCommand.mock.calls[0]?.[1]).toMatchObject({
      payload: {
        typeCode: 'UnitOfMeasure',
        typeInstanceId: 'inst-uom-1',
        value: 'meter',
        label: '米',
        id: null,
      },
    })

    // 2. 编辑字典数据项 (kg)
    const rows = wrapper.findAll('tbody tr')
    const kgRow = rows.find((r) => r.text().includes('千克'))
    expect(kgRow).toBeDefined()
    const editItemBtn = kgRow?.findAll('button').find((b) => b.text().includes('编辑'))
    expect(editItemBtn).toBeDefined()
    await editItemBtn?.trigger('click')
    await flushPromises()

    expect(wrapper.find('.dps-modal__title').text()).toContain('编辑字典项')
    const editLblInput = wrapper.find('.dps-modal input[placeholder*="千克 或 箱"]')
    await editLblInput.setValue('公斤')

    await wrapper.find('.dps-modal form').trigger('submit.prevent')
    await flushPromises()

    expect(submitCommand).toHaveBeenCalledWith(
      'DictData.Save',
      expect.objectContaining({
        reason: '更新字典项 [UnitOfMeasure:kg]',
        expectedVersion: 1,
      }),
      { targetStateEvidence: true },
    )
    expect(submitCommand.mock.calls[1]?.[1]).toMatchObject({
      payload: {
        id: 'data-uom-kg',
        typeCode: 'UnitOfMeasure',
        typeInstanceId: 'inst-uom-1',
        value: 'kg',
        label: '公斤',
      },
    })

    // 3. 启用/停用字典数据项 (box 当前已停用，点击启用)
    const boxRow = rows.find((r) => r.text().includes('箱'))
    expect(boxRow).toBeDefined()
    const toggleBtn = boxRow?.findAll('button').find((b) => b.text().includes('启用'))
    expect(toggleBtn).toBeDefined()
    await toggleBtn?.trigger('click')
    await flushPromises()

    expect(submitCommand).toHaveBeenCalledWith(
      'DictData.Save',
      expect.objectContaining({
        reason: '启用字典项 [box]',
        expectedVersion: 2,
      }),
      { targetStateEvidence: true },
    )
    expect(submitCommand.mock.calls[2]?.[1]).toMatchObject({
      payload: {
        id: 'data-uom-box',
        typeCode: 'UnitOfMeasure',
        typeInstanceId: 'inst-uom-1',
        value: 'box',
        isEnabled: true,
      },
    })

    // 4. 删除非核心字典数据项 (kg)
    const delItemBtn = kgRow?.findAll('button').find((b) => b.text().includes('删除'))
    expect(delItemBtn).toBeDefined()
    await delItemBtn?.trigger('click')
    await flushPromises()

    const confirmDialog = wrapper.findComponent(HighRiskConfirmDialog)
    expect(confirmDialog.exists()).toBe(true)
    expect(confirmDialog.props('open')).toBe(true)
    expect(confirmDialog.props('title')).toContain('删除字典项')

    const confirmBtn = confirmDialog
      .findAll('button')
      .find((b) => b.text().includes('确认') || b.classes().some((c) => c.includes('danger')))
    await confirmBtn?.trigger('click')
    await flushPromises()

    expect(submitCommand).toHaveBeenCalledWith(
      'DictData.Delete',
      expect.objectContaining({
        reason: '删除字典项 [UnitOfMeasure:千克]',
        expectedVersion: 1,
        payload: {
          id: 'data-uom-kg',
          typeCode: 'UnitOfMeasure',
          typeInstanceId: 'inst-uom-1',
          value: 'kg',
        },
      }),
      { targetStateEvidence: true },
    )
  })
})
