import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import BatchesView from '@/modules/batches/BatchesView.vue'
import PalletsView from '@/modules/pallets/PalletsView.vue'
import type { PalletStation } from '@/contracts/production'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

describe('Batch and Pallet production projections', () => {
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

  it('renders all 20 PalletStation projections in 2D and keeps physical clear confirmation blocked', async () => {
    const stations = Array.from({ length: 20 }, (_, index) => station(index + 1))
    stations[0] = station(1, 'Clearing')
    const services = servicesWith({
      palletStations: vi.fn().mockResolvedValue(stations),
      batches: vi.fn().mockResolvedValue({ items: [batch()], page: 1, pageSize: 20, total: 1 }),
      recipes: vi.fn().mockResolvedValue({ items: [recipeSummary()], page: 1, pageSize: 200, total: 1 }),
    })
    const wrapper = mount(PalletsView, {
      global: { plugins: [pinia], provide: { [appServicesKey as symbol]: services } },
    })
    await flushPromises()

    expect(wrapper.findAll('.station-card')).toHaveLength(20)
    expect(wrapper.text()).toContain('P01 权威投影')
    expect(wrapper.text()).toContain('Device Evidence Required')
    const confirmButton = wrapper.findAll('button').find((button) => button.text().includes('确认已清托'))
    expect(confirmButton?.attributes('disabled')).toBeDefined()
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

function station(number: number, state: PalletStation['state'] = 'Empty'): PalletStation {
  const id = `P${String(number).padStart(2, '0')}`
  return {
    palletStationId: id,
    state,
    stateVersion: state === 'Empty' ? 1 : 3,
    currentCycle:
      state === 'Empty'
        ? null
        : {
            palletCycleId: `cycle-${id}`,
            palletStationId: id,
            batchId: 'batch-1',
            recipeVersionId: 'recipe-version-1',
            recipe: productionRecipe(),
            status: state === 'Clearing' ? 'Clearing' : 'Active',
            totalPlacedCount: 2,
            currentLayer: 1,
            currentLayerCount: 2,
            placements: [],
            startedBy: 'operator-1',
            clearReason: state === 'Clearing' ? 'change pallet' : null,
            clearedBy: state === 'Clearing' ? 'operator-1' : null,
            clearDeviceResult: null,
            version: 3,
            startedAt: timestamp,
            updatedAt: timestamp,
            endedAt: null,
            clearedAt: null,
          },
    blockedReason: null,
    createdAt: timestamp,
    updatedAt: timestamp,
  }
}
