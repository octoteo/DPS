import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { appServicesKey } from '@/app/service-key'
import CalibrationView from '@/modules/system/CalibrationView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { PERMISSIONS } from '@/security/permissions'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'
import type {
  CalibrationSnapshotResponse,
  PalletStationCalibrationResponse,
  PickPointCalibrationResponse,
} from '@/contracts/calibration'

describe('CalibrationView Component & Teach-in Protocol Tests (Milestone 6 / Feature 19)', () => {
  let pinia: ReturnType<typeof createPinia>
  let mockSubmit: ReturnType<typeof vi.fn>
  let mockOverview: ReturnType<typeof vi.fn>
  let mockServices: any

  const testStations: PalletStationCalibrationResponse[] = Array.from({ length: 20 }, (_, idx) => {
    const isA = idx < 10
    const area = isA ? 'A' : 'B'
    const num = (idx % 10) + 1
    const stationId = `${area}1${String(num).padStart(2, '0')}`
    return {
      stationId,
      area,
      stationIndex: 100 + num,
      originX: isA ? 1000 + num * 150 : 2500 + num * 150,
      originY: isA ? 800 : -800,
      originZ: 0,
      originR: 0,
      version: 3, // 内部技术版本号为 3
      updatedAt: '2026-10-19T12:00:00.000Z',
      updatedBy: '测试工程师',
      notes: `${area}区${stationId}物理标定基准`,
    }
  })

  const testPickPoints: PickPointCalibrationResponse[] = [
    {
      area: 'A',
      pickX: 500,
      pickY: 1200,
      pickZ: 300,
      pickR: 0,
      version: 2, // 内部技术版本号为 2
      updatedAt: '2026-10-19T10:00:00.000Z',
      updatedBy: '测试工程师',
      notes: 'A区进料线基准点',
    },
    {
      area: 'B',
      pickX: 500,
      pickY: -1200,
      pickZ: 300,
      pickR: 0,
      version: 4,
      updatedAt: '2026-10-19T11:00:00.000Z',
      updatedBy: '测试工程师',
      notes: 'B区进料线基准点',
    },
  ]

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)

    const session = useSessionStore()
    session.replaceUser({
      userId: 'test-eng-1',
      userName: 'engineer',
      displayName: '现场调试工程师',
      roles: ['Engineer'],
      permissions: [PERMISSIONS.calibrationRead, PERMISSIONS.calibrationEdit, PERMISSIONS.deviceControl],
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

    mockSubmit = vi.fn().mockResolvedValue({
      commandId: 'cmd-cal-1',
      correlationId: 'cor-cal-1',
      currentState: 'Accepted',
      acceptedAt: new Date().toISOString(),
      version: 4,
      duplicate: false,
    })

    mockOverview = vi.fn().mockResolvedValue({
      stations: testStations,
      pickPoints: testPickPoints,
      timestamp: new Date().toISOString(),
    } as CalibrationSnapshotResponse)

    mockServices = {
      commands: {
        submit: mockSubmit,
      },
      query: {
        calibrationOverview: mockOverview,
      },
    }
  })

  function mountView() {
    return mount(CalibrationView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: mockServices,
        },
      },
    })
  }

  it('loads and renders 20 pallet stations and 2 pick baseline cards', async () => {
    const wrapper = mountView()
    await flushPromises()

    expect(mockOverview).toHaveBeenCalled()
    expect(wrapper.text()).toContain('码垛机械手与工位标定管理台')

    // 抓取基准卡片
    expect(wrapper.text()).toContain('A 区来料抓取基准')
    expect(wrapper.text()).toContain('B 区来料抓取基准')

    // 20 工位列表（包含 A101, B101 等）
    expect(wrapper.text()).toContain('A101')
    expect(wrapper.text()).toContain('A110')
    expect(wrapper.text()).toContain('B101')
    expect(wrapper.text()).toContain('B110')
  })

  it('filters stations by area (All, A-Zone, B-Zone)', async () => {
    const wrapper = mountView()
    await flushPromises()

    const pillBtns = wrapper.findAll('.seg-pill-btn')
    const aZoneBtn = pillBtns.find((b) => b.text().includes('A区工位'))
    expect(aZoneBtn).toBeDefined()
    await aZoneBtn!.trigger('click')
    await flushPromises()

    // A 区工位在表格中存在，B 区工位不在当前过滤行中
    expect(wrapper.text()).toContain('A101')
    const tableRows = wrapper.findAll('.dps-table tbody tr')
    expect(tableRows.length).toBe(10)

    // 切换到 B 区
    const bZoneBtn = pillBtns.find((b) => b.text().includes('B区工位'))
    await bZoneBtn!.trigger('click')
    await flushPromises()
    expect(wrapper.text()).toContain('B101')
    expect(wrapper.findAll('.dps-table tbody tr').length).toBe(10)
  })

  it('Pick point teach-in: copies current coordinates and saves with expectedVersion', async () => {
    const wrapper = mountView()
    await flushPromises()

    // 点击 A 区“示教当前坐标填入”
    const teachBtns = wrapper.findAll('.teach-in-btn')
    expect(teachBtns.length).toBeGreaterThan(0)
    await teachBtns[0]!.trigger('click')

    // 点击“保存 A 区抓取基准”
    const savePickBtns = wrapper.findAll('.save-pick-btn')
    expect(savePickBtns.length).toBeGreaterThan(0)
    await savePickBtns[0]!.trigger('click')
    await flushPromises()

    expect(mockSubmit).toHaveBeenCalledWith(
      'Calibration.Save',
      expect.objectContaining({
        expectedVersion: 2, // 来自 testPickPoints[0].version
        payload: expect.objectContaining({
          targetType: 'PickPoint',
          targetId: 'A',
          x: 1500,
          y: 800,
          z: 850,
          r: 0,
        }),
      }),
      expect.anything(),
    )
  })

  it('Station origin teach-in & edit drawer: populates current coordinates and saves with expectedVersion', async () => {
    const wrapper = mountView()
    await flushPromises()

    // 点击第一行的“示教/编辑”
    const editBtns = wrapper.findAll('.table-action-btn')
    expect(editBtns.length).toBeGreaterThan(0)
    await editBtns[0]!.trigger('click')
    await flushPromises()

    // 验证抽屉/弹窗弹出
    expect(wrapper.find('.drawer-box').exists()).toBe(true)
    expect(wrapper.text()).toContain('A101 物理世界原点偏置标定')

    // 点击“一键读取机械手当前实时坐标填入”
    const bigTeachBtn = wrapper.find('.teach-big-btn')
    expect(bigTeachBtn.exists()).toBe(true)
    await bigTeachBtn.trigger('click')

    // 点击“确认保存工位偏置”
    const confirmSaveBtn = wrapper.find('.confirm-save-btn')
    expect(confirmSaveBtn.exists()).toBe(true)
    await confirmSaveBtn.trigger('click')
    await flushPromises()

    expect(mockSubmit).toHaveBeenCalledWith(
      'Calibration.Save',
      expect.objectContaining({
        expectedVersion: 3, // 来自 testStations[0].version
        payload: expect.objectContaining({
          targetType: 'Station',
          targetId: 'A101',
          x: 1500,
          y: 800,
          z: 850,
          r: 0,
        }),
      }),
      expect.anything(),
    )

    // 抽屉已关闭
    expect(wrapper.find('.drawer-box').exists()).toBe(false)
  })

  it('strictly adheres to pure Simplified Chinese and contains ZERO internal version texts', async () => {
    const wrapper = mountView()
    await flushPromises()

    const fullText = wrapper.text()
    // 界面文案必须纯正中文
    expect(fullText).not.toMatch(/\b(Teach In|Origin Offset|Calibration|Pick Point)\b/i)
    // 绝无内部乐观锁版本号泄漏 (例如 Version: 3, 乐观锁版本: 2 等)
    expect(fullText).not.toMatch(/(?:实体版本|乐观锁版本|Version|Ver\.)\s*[:：]?\s*\d+/i)
  })
})
