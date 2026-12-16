import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import RolesView from '@/modules/system/RolesView.vue'
import UsersView from '@/modules/system/UsersView.vue'
import ReportsView from '@/modules/reports/ReportsView.vue'
import TraceView from '@/modules/trace/TraceView.vue'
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

describe('R12 prototype-parity views', () => {
  let pinia: ReturnType<typeof createPinia>

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)
    const session = useSessionStore()
    session.replaceUser({
      userId: 'user-1',
      userName: 'verify-admin',
      displayName: '验证管理员',
      roles: ['VerifyAdmin'],
      permissions: ['Trace.Read', 'Role.Manage', 'User.Manage', 'Report.Read'],
      requiresPasswordChange: false,
      sessionLocked: false,
      sessionExpiresAt: null,
      recentReauthenticationUntil: null,
    })
    const runtime = useRuntimeStore()
    runtime.clientState = 'Live'
    runtime.bootstrap = makeBootstrap({ currentUser: session.user })
    runtime.snapshot = makeSnapshot()
  })

  it('trace view searches a barcode and renders flow plus task projections', async () => {
    const traceDetail = vi.fn().mockResolvedValue({
      label: {
        barcode: 'BOX-TR-1',
        source: 'LineScan',
        status: 'Completed',
        id: 'BOX-TR-1',
        recipe: {
          recipeVersionId: 'rv-1',
          recipeId: 'r-1',
          recipeRevision: 1,
          recipeVersion: 1,
          recipeCode: 'RCP-1',
          recipeName: '配方1',
          finishedMaterialId: 'f-1',
          finishedMaterialVersion: 1,
          finishedMaterialCode: 'FG-1',
          packagingMaterialId: 'p-1',
          packagingMaterialVersion: 1,
          packagingMaterialCode: 'PKG-1',
          layerCount: 2,
          totalBoxes: 2,
          nominalPackedUnitWeightKg: 10,
          contentHash: 'HASH-1',
          ruleSetVersion: 'recipe-rules/1',
          positions: [],
        },
        lineStage: 'Placed',
        version: 9,
        qrReqSeq: 1,
        qrResultSeq: 2,
        scaleReqSeq: 3,
        weightResultSeq: 4,
        routingReqSeq: 5,
        route: 'Upper',
        routingPolicyVersion: 'RoutingPolicy-V1',
        routeResultSeq: 6,
        routedAt: '2026-08-30T00:00:01.000Z',
        weightKg: 10.1,
        weightUnit: 'kg',
        weightQuality: 'Good',
        weightFreshness: 'Fresh',
        weightStable: true,
        weightObservedAt: null,
        nominalPackedUnitWeightKg: 10,
        deviationKg: 0.1,
        deviationPercent: 1,
        verdict: 'Continue',
        judgmentReason: null,
        policyVersion: 'WeightPolicy-V1',
        blockedReason: null,
        blockDetail: null,
        reservedPalletStationId: null,
        targetBoxSequence: null,
        pickStationBlockDetail: null,
        pickStationBlockReason: null,
        identifiedAt: '2026-08-30T00:00:00.000Z',
        updatedAt: '2026-08-30T00:00:02.000Z',
        endedAt: null,
      },
      pickTasks: [
        {
          taskId: 't-1',
          barcode: 'BOX-TR-1',
          area: 'Upper',
          robotId: 'Robot1',
          pickReqSeq: 7,
          taskSeq: 1,
          status: 'Done',
          failureDetail: null,
          version: 3,
          createdAt: '2026-08-30T00:00:00.000Z',
          updatedAt: '2026-08-30T00:00:01.000Z',
          finishedAt: '2026-08-30T00:00:01.000Z',
        },
      ],
      placeTasks: [],
    })
    const wrapper = mount(TraceView, {
      global: {
        plugins: [pinia],
        provide: { [appServicesKey as symbol]: servicesWith({ traceDetail }) },
        stubs: { RouterLink: true },
      },
    })

    await wrapper.find('input[type="text"]').setValue('BOX-TR-1')
    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(traceDetail).toHaveBeenCalledWith('BOX-TR-1')
    expect(wrapper.text()).toContain('Placed')
    expect(wrapper.text()).toContain('Robot1')
    expect(wrapper.text()).toContain('Pick 任务（1）')
  })

  it('roles view renders the read-only role projection with fail-closed actions', async () => {
    const roles = {
      items: [
        {
          roleId: 'r-1',
          name: 'VerifyAdmin',
          displayName: '本地验证管理员',
          isSystemRole: true,
          permissions: ['Trace.Read', 'Role.Manage'],
          userCount: 1,
          rowVersion: 1,
        },
      ],
      permissionCatalog: ['Trace.Read', 'Role.Manage'],
    }
    const wrapper = mount(RolesView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: servicesWith({ systemRoles: vi.fn().mockResolvedValue(roles) }),
        },
      },
    })
    await flushPromises()

    expect(wrapper.text()).toContain('VerifyAdmin')
    expect(wrapper.text()).toContain('Trace.Read')
    // 系统角色权限集冻结，授权入口被禁用并给出原因。
    expect(wrapper.text()).toContain('系统角色')
    const grantButton = wrapper.findAll('button').find((button) => button.text().includes('授权'))
    expect(grantButton?.attributes('disabled')).toBeDefined()
    const buttons = wrapper.findAll('button').map((button) => button.text())
    expect(buttons.some((text) => text.includes('＋ 新增角色'))).toBe(true)
  })

  it('renders the completed pallet page and server-side material totals', async () => {
    const query = vi.fn().mockResolvedValue({
      items: [
        {
          palletCycleId: 'pc-1',
          palletStationId: 'A101',
          finishedMaterialCode: 'FG-1',
          finishedMaterialName: '成品一',
          recipe: { recipeCode: 'RCP-1', totalBoxes: 4 },
          totalPlacedCount: 4,
          status: 'Completed',
          endedAt: '2026-08-30T00:00:00.000Z',
        },
      ],
      page: 1,
      pageSize: 20,
      total: 1,
      materialTotals: [
        { finishedMaterialCode: 'FG-1', finishedMaterialName: '成品一', pallets: 1, boxes: 4 },
      ],
    })
    const wrapper = mount(ReportsView, {
      global: {
        plugins: [pinia],
        provide: { [appServicesKey as symbol]: servicesWith({ completedPalletCycles: query }) },
      },
    })
    await flushPromises()
    expect(query).toHaveBeenCalledWith({ page: 1, pageSize: 20 })
    expect(wrapper.text()).toContain('1 托 · 4 箱')
    expect(wrapper.text()).toContain('满垛完成')
    expect(wrapper.text()).toContain('RCP-1')
  })

  it('users view keeps unfinished actions disabled and exposes the active disable command', async () => {
    const users = {
      items: [
        {
          userId: 'u-2',
          userName: 'line-operator',
          displayName: '产线操作员',
          roles: ['VerifyAdmin'],
          isDisabled: false,
          requiresPasswordChange: false,
          createdAt: '2026-08-30T00:00:00.000Z',
          lastLoginAt: null,
          version: 1,
        },
      ],
    }
    const wrapper = mount(UsersView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: servicesWith({ systemUsers: vi.fn().mockResolvedValue(users) }),
        },
      },
    })
    await flushPromises()

    expect(wrapper.text()).toContain('line-operator')
    expect(wrapper.text()).toContain('VerifyAdmin')
    const disabledButtons = wrapper.findAll('button[disabled]')
    expect(disabledButtons.length).toBeGreaterThan(0)
    const disableButton = wrapper.findAll('button').find((button) => button.text().includes('禁用'))
    expect(disableButton).toBeDefined()
    expect(disableButton?.attributes('disabled')).toBeUndefined()
    await disableButton?.trigger('click')
    expect(wrapper.get('[role="dialog"]').text()).toContain('所有持久化 Session 被撤销')
  })
})
