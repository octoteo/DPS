import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import BatchesView from '@/modules/batches/BatchesView.vue'
import PalletsView from '@/modules/pallets/PalletsView.vue'
import type { Pallet } from '@/contracts/domain'
import { useDictStore } from '@/stores/dict.store'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

describe('Batch and Pallet views', () => {
  let pinia: ReturnType<typeof createPinia>

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    const session = useSessionStore()
    session.replaceUser({
      userId: 'operator-1',
      userName: 'operator',
      displayName: 'Operator',
      roles: ['Operator'],
      permissions: ['Batch.Read', 'Batch.Edit', 'Pallet.Read', 'Pallet.Change', 'Recipe.Read'],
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
      items: [
        {
          id: 'area-a',
          typeCode: 'PalletArea',
          typeInstanceId: 'dict-type-area',
          label: 'A区',
          value: 'A',
          orderNo: 10,
          isEnabled: true,
          isSystem: true,
          isCore: true,
          version: 1,
          remark: null,
          updatedBy: 'system',
          updatedAt: timestamp,
        },
        {
          id: 'area-b',
          typeCode: 'PalletArea',
          typeInstanceId: 'dict-type-area',
          label: 'B区',
          value: 'B',
          orderNo: 20,
          isEnabled: true,
          isSystem: true,
          isCore: true,
          version: 1,
          remark: null,
          updatedBy: 'system',
          updatedAt: timestamp,
        },
      ],
    }
    dictStore.snapshots.PalletStatus = {
      typeCode: 'PalletStatus',
      typeInstanceId: 'dict-type-status',
      typeVersion: 1,
      items: [
        {
          id: 'status-active',
          typeCode: 'PalletStatus',
          typeInstanceId: 'dict-type-status',
          label: '启用',
          value: 'Active',
          orderNo: 10,
          isEnabled: true,
          isSystem: true,
          isCore: true,
          version: 1,
          remark: null,
          updatedBy: 'system',
          updatedAt: timestamp,
        },
        {
          id: 'status-inactive',
          typeCode: 'PalletStatus',
          typeInstanceId: 'dict-type-status',
          label: '停用',
          value: 'Inactive',
          orderNo: 20,
          isEnabled: true,
          isSystem: true,
          isCore: true,
          version: 1,
          remark: null,
          updatedBy: 'system',
          updatedAt: timestamp,
        },
      ],
    }
  })

  it('renders the exact Batch recipe snapshot and eligibility boundary from Server queries', async () => {
    const services = servicesWith({
      batches: vi.fn().mockResolvedValue({ items: [batch()], page: 1, pageSize: 200, total: 1 }),
      recipes: vi.fn().mockResolvedValue({ items: [recipeSummary()], page: 1, pageSize: 200, total: 1 }),
    })
    const wrapper = mount(BatchesView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    expect(wrapper.text()).toContain('BATCH-01')
    expect(wrapper.text()).toContain('RCP-01 · r1 / v4')
    expect(wrapper.text()).toContain('HASH-RCP-01')
    expect(wrapper.find('option[value="recipe-version-1"]').exists()).toBe(true)
  })

  it('renders 20 pallet master data records without exposing version and enforces Chinese error feedback', async () => {
    const items = Array.from({ length: 20 }, (_, index) => palletItem(index + 1))
    const submitMock = vi.fn().mockResolvedValue({
      commandId: 'cmd-pallet-save-1',
      commandType: 'Pallet.Save',
      currentState: 'Accepted',
      acceptedAt: timestamp,
      correlationId: 'corr-1',
      replayed: false,
      version: 1,
    })
    const getMock = vi.fn().mockResolvedValue({
      commandId: 'cmd-pallet-save-1',
      commandType: 'Pallet.Save',
      state: 'Rejected',
      version: 2,
      createdAt: timestamp,
      updatedAt: timestamp,
      correlationId: 'corr-1',
      failureCode: 'DuplicatePalletCode',
      failureDetail: 'Pallet code already exists in database.',
    })
    const services: AppServices = {
      query: {
        pallets: vi.fn().mockResolvedValue({ items, page: 1, pageSize: 50, total: 20 }),
      },
      auth: {
        refreshAntiforgery: vi.fn().mockResolvedValue(undefined),
      },
      commands: {
        submit: submitMock,
        get: getMock,
      },
      realtime: {},
      coordinator: {},
    } as unknown as AppServices

    const wrapper = mount(PalletsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    // 验证列表渲染 20 条初始记录且未暴露内部 version
    expect(wrapper.text()).toContain('A01')
    expect(wrapper.text()).toContain('B10')
    expect(wrapper.text()).toContain('待配置')
    expect(wrapper.text()).toContain('第 1–20 条 / 共 20 条')
    expect(wrapper.text()).not.toContain('v4')

    // 未补齐正数尺寸与载重的停用记录点击“启用”时拦截并提示中文
    const enableButtons = wrapper.findAll('button').filter((button) => button.text().trim() === '启用')
    expect(enableButtons.length).toBeGreaterThan(0)
    await enableButtons[0]?.trigger('click')
    await flushPromises()
    expect(wrapper.text()).toContain('启用托盘前必须补齐完整的正数尺寸与最大载重')

    // 打开新建弹窗，提交后后端返回 Rejected(DuplicatePalletCode)，前端映射为纯正简体中文且不关闭弹窗、不暴露英文详情
    const createButton = wrapper.findAll('button').find((button) => button.text().includes('新建托盘'))
    await createButton?.trigger('click')
    await flushPromises()

    const dialog = wrapper.find('[role="dialog"]')
    expect(dialog.exists()).toBe(true)
    await dialog.find('input[name="pallet-code"]').setValue('A01')
    await dialog.find('input[name="pallet-name"]').setValue('重复编码测试托盘')
    await dialog.find('input[aria-label="长 (毫米)"]').setValue('1200')
    await dialog.find('input[aria-label="宽 (毫米)"]').setValue('1000')
    await dialog.find('input[aria-label="高 (毫米)"]').setValue('150')
    await dialog.find('input[aria-label="千克 (kg)"]').setValue('1500')
    const saveButton = dialog.findAll('button').find((button) => button.text().includes('保存托盘资料'))
    await saveButton?.trigger('click')
    await flushPromises()

    expect(submitMock).toHaveBeenCalledTimes(1)
    const submittedEnvelope = submitMock.mock.calls[0]?.[1] as
      | {
          payload: {
            code: string
            lengthMm: number | null
            widthMm: number | null
            heightMm: number | null
            maxLoadKg: number | null
          }
        }
      | undefined
    expect(submittedEnvelope?.payload).toMatchObject({
      code: 'A01',
      lengthMm: 1200,
      widthMm: 1000,
      heightMm: 150,
      maxLoadKg: 1500,
    })
    expect(wrapper.find('[role="dialog"]').exists()).toBe(true)
    expect(wrapper.text()).toContain('托盘编码已存在，请更换编码。')
    expect(wrapper.text()).not.toContain('DuplicatePalletCode')
    expect(wrapper.text()).not.toContain('Pallet code already exists in database.')
  })

  it('PalletsView 默认以 pageSize=20 查询，且支持切换每页条数并重置页码', async () => {
    const palletsMock = vi.fn().mockResolvedValue({
      items: [palletItem(1)],
      page: 1,
      pageSize: 20,
      total: 20,
    })
    const services = servicesWith({ pallets: palletsMock })
    const wrapper = mount(PalletsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    expect(palletsMock).toHaveBeenCalledWith(expect.objectContaining({ page: 1, pageSize: 20 }))

    const pagination = wrapper.findComponent({ name: 'IndustrialPagination' })
    expect(pagination.exists()).toBe(true)
    expect(pagination.props('pageSize')).toBe(20)

    await pagination.vm.$emit('update:pageSize', 10)
    await flushPromises()

    expect(palletsMock).toHaveBeenCalledWith(expect.objectContaining({ page: 1, pageSize: 10 }))
  })
})

function servicesWith(query: Record<string, unknown>): AppServices {
  return {
    query,
    auth: {},
    commands: {},
    realtime: {},
    coordinator: {},
  } as unknown as AppServices
}

function productionRecipe() {
  return {
    recipeVersionId: 'recipe-version-1',
    recipeId: 'recipe-1',
    recipeRevision: 1,
    recipeVersion: 4,
    recipeCode: 'RCP-01',
    recipeName: 'Recipe',
    finishedMaterialId: 'finished-1',
    finishedMaterialVersion: 2,
    finishedMaterialCode: 'FG-01',
    packagingMaterialId: 'packaging-1',
    packagingMaterialVersion: 3,
    packagingMaterialCode: 'PKG-01',
    layerCount: 2,
    totalBoxes: 4,
    nominalPackedUnitWeightKg: 2,
    contentHash: 'HASH-RCP-01',
    ruleSetVersion: 'DPS-RECIPE-RULES-1',
    positions: [],
  }
}

function batch() {
  return {
    batchId: 'batch-1',
    code: 'BATCH-01',
    recipe: productionRecipe(),
    plannedQuantity: 40,
    actualQuantity: 0,
    source: 'HMI',
    status: 'Active' as const,
    version: 2,
    createdAt: timestamp,
    updatedAt: timestamp,
    startedAt: timestamp,
    completedAt: null,
  }
}

function recipeSummary() {
  return {
    id: 'recipe-version-1',
    recipeId: 'recipe-1',
    revision: 1,
    version: 4,
    code: 'RCP-01',
    name: 'Recipe',
    lifecycle: 'Published' as const,
    finishedMaterialCode: 'FG-01',
    packagingMaterialCode: 'PKG-01',
    layerCount: 2,
    boxesPerLayer: 2,
    totalBoxes: 4,
    nominalPackedUnitWeightKg: 2,
    productionEligibility: { status: 'Eligible' as const, reasonCodes: [] },
    contentHash: 'HASH-RCP-01',
    updatedAt: timestamp,
  }
}

function palletItem(number: number): Pallet {
  const area = number <= 10 ? 'A' : 'B'
  const index = number <= 10 ? number : number - 10
  const seq = String(index).padStart(2, '0')
  const code = `${area}${seq}`
  return {
    id: `00000000-0000-0000-0022-${String(number).padStart(12, '0')}`,
    code,
    name: `${area}区${seq}号托盘`,
    area,
    status: 'Inactive',
    lengthMm: null,
    widthMm: null,
    heightMm: null,
    dimensionsMm: null,
    maxLoadKg: null,
    notes: null,
    version: 4,
    createdAt: timestamp,
    updatedAt: timestamp,
  }
}
