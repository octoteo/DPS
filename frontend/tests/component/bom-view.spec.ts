import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount, VueWrapper } from '@vue/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import { useToast } from '@/app/use-toast'
import type { BomDetailResponse, BomHeaderPageResponse } from '@/contracts/bom'
import BomView from '@/modules/boms/BomView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

describe('BomView - 物料清单（标准头-体架构）组件测试', () => {
  let pinia: ReturnType<typeof createPinia>
  let activeWrapper: VueWrapper | null = null

  beforeEach(() => {
    vi.useFakeTimers()
    useToast().clear()
    pinia = createPinia()
    setActivePinia(pinia)

    const session = useSessionStore()
    session.replaceUser({
      userId: 'bom-user-1',
      userName: 'bom-engineer',
      displayName: '工艺工程师',
      roles: ['ProcessEngineer'],
      permissions: ['Bom.Read', 'Bom.Edit', 'Material.Read'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })

    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = makeBootstrap({
      runtimeState: 'Ready',
      operationalReady: true,
      currentUser: session.user,
    })
    runtime.snapshot = makeSnapshot({
      operatingMode: 'Manual',
      runtimeState: 'Ready',
      operationalReady: true,
    })
  })

  afterEach(() => {
    if (activeWrapper) {
      activeWrapper.unmount()
      activeWrapper = null
    }
    vi.clearAllTimers()
    vi.useRealTimers()
  })

  function buildSampleData(): { page: BomHeaderPageResponse; detail: BomDetailResponse } {
    const header = {
      bomId: '11111111-1111-1111-1111-111111111111',
      bomCode: 'BOM-PKG-540',
      packagingMaterialId: '22222222-2222-2222-2222-222222222222',
      packagingMaterialCode: 'PKG-540',
      packagingMaterialName: '540标准大纸箱',
      packagingMaterialStatus: 'Active',
      lengthMm: 540,
      widthMm: 360,
      heightMm: 465,
      tareWeightKg: 1.2,
      isEnabled: true,
      notes: '主力出口箱',
      enabledItemCount: 1,
      totalItemCount: 1,
      version: 3,
      createdAt: timestamp,
      updatedAt: timestamp,
    }
    return {
      page: {
        items: [header],
        page: 1,
        pageSize: 20,
        total: 1,
        kpi: {
          totalHeaderCount: 1,
          enabledHeaderCount: 1,
          boundFinishedMaterialCount: 1,
          unboundFinishedMaterialCount: 2,
        },
      },
      detail: {
        header,
        items: [
          {
            itemId: '44444444-4444-4444-4444-444444444444',
            bomId: header.bomId,
            finishedMaterialId: '55555555-5555-5555-5555-555555555555',
            finishedMaterialCode: 'FG-101',
            finishedMaterialName: '日丰PPR三通',
            finishedMaterialSpec: 'DN25',
            finishedMaterialStatus: 'Active',
            unitOfMeasure: 'piece',
            packQuantity: 20,
            nominalGrossWeightKg: 12.5,
            nominalNetWeightKg: 11.3,
            isEnabled: true,
            notes: null,
            version: 2,
            createdAt: timestamp,
            updatedAt: timestamp,
          },
        ],
      },
    }
  }

  function mountView(servicesOverride?: Partial<AppServices>) {
    const { page, detail } = buildSampleData()
    const unboundSpy = vi.fn().mockResolvedValue({
      items: [
        {
          materialId: '66666666-6666-6666-6666-666666666666',
          code: 'FG-999',
          name: '未绑成品',
          spec: 'DN32',
          status: 'Active',
          unitOfMeasure: 'piece',
        },
      ],
      page: 1,
      pageSize: 20,
      total: 1,
    })
    const services = {
      query: {
        materials: vi.fn().mockResolvedValue({ items: [], page: 1, pageSize: 200, total: 0 }),
        boms: vi.fn().mockResolvedValue(page),
        bomDetail: vi.fn().mockResolvedValue(detail),
        bomUnboundFinishedMaterials: unboundSpy,
      },
      commands: {
        submit: vi
          .fn()
          .mockResolvedValue({ commandId: 'cmd-1', state: 'Accepted', version: 1, duplicate: false }),
        get: vi.fn().mockResolvedValue({
          commandId: 'cmd-1',
          commandType: 'Bom.CreateHeader',
          state: 'Completed',
          version: 2,
          correlationId: 'corr-1',
          failureCode: null,
          failureDetail: null,
        }),
      },
      auth: {},
      realtime: {},
      coordinator: {},
      ...servicesOverride,
    } as unknown as AppServices

    activeWrapper = mount(BomView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: services,
        },
      },
    })
    return { wrapper: activeWrapper, services, unboundSpy }
  }

  it('渲染纸箱 BOM 头部、成品明细与 KPI，不关联配方且不向界面暴露技术版本号', async () => {
    const { wrapper } = mountView()
    await flushPromises()

    const text = wrapper.text()
    expect(text).toContain('BOM-PKG-540')
    expect(text).toContain('PKG-540')
    expect(text).toContain('FG-101')
    expect(text).toContain('540×360×465 mm')
    expect(text).toContain('20 piece')
    expect(text).toContain('12.500')
    expect(text).not.toContain('Version:')

    const createBtn = wrapper.findAll('button').find((b) => b.text().includes('新建 BOM'))
    expect(createBtn?.attributes('disabled')).toBeUndefined()
    const editHeaderBtn = wrapper.findAll('button').find((b) => b.text().includes('编辑头部'))
    expect(editHeaderBtn?.attributes('disabled')).toBeUndefined()
    const addItemBtn = wrapper.findAll('button').find((b) => b.text().includes('添加成品明细'))
    expect(addItemBtn?.attributes('disabled')).toBeUndefined()
    expect(text).not.toContain('version:')
  })

  it('仅有 Bom.Read 权限时禁用新增与编辑操作按钮', async () => {
    const session = useSessionStore()
    session.replaceUser({
      userId: 'bom-reader',
      userName: 'reader',
      displayName: '只读人员',
      roles: ['Viewer'],
      permissions: ['Bom.Read', 'Material.Read'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })

    const { wrapper } = mountView()
    await flushPromises()

    const createBtn = wrapper.findAll('button').find((b) => b.text().includes('新建 BOM'))
    expect(createBtn?.attributes('disabled')).toBeDefined()
    const addItemBtn = wrapper.findAll('button').find((b) => b.text().includes('添加成品明细'))
    expect(addItemBtn?.attributes('disabled')).toBeDefined()
  })

  it('点击未挂接成品物料卡片会打开排查弹窗并加载未绑定列表', async () => {
    const { wrapper, unboundSpy } = mountView()
    await flushPromises()

    const kpiBtn = wrapper.find('button.kpi-card--clickable')
    await kpiBtn.trigger('click')
    await flushPromises()

    expect(unboundSpy).toHaveBeenCalled()
    expect(wrapper.text()).toContain('FG-999')
  })
})
