import { mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import PalletStationGrid from '@/modules/manual/PalletStationGrid.vue'
import type { PalletStation } from '@/contracts/production'

function station(overrides: Partial<PalletStation> = {}): PalletStation {
  return {
    palletStationId: 'A101',
    state: 'Empty',
    stateVersion: 1,
    currentCycle: null,
    blockedReason: null,
    createdAt: '2026-12-16T00:00:00Z',
    updatedAt: '2026-12-16T00:00:00Z',
    routeDomain: 'Upper',
    zoneName: 'A区',
    displayOrder: 1,
    plcIndex: 1,
    isEnabled: true,
    isPalletPresent: true,
    dispatchMode: 'Auto',
    lockedMaterialCode: null,
    observedPalletPresent: true,
    ...overrides,
  }
}

describe('PalletStationGrid 现场垛状态观察', () => {
  it('空盘已确认在位即使尚无码垛周期也显示托盘在位', () => {
    const wrapper = mount(PalletStationGrid, {
      props: { zone: 'A', stationsData: [station()] },
    })

    expect(wrapper.findAll('.sensor-chip')[0]?.text()).toBe('托盘在位')
  })

  it('托盘在位按垛状态二值显示，业务周期存在也不能推导在位', () => {
    const wrapper = mount(PalletStationGrid, {
      props: {
        zone: 'A',
        stationsData: [
          station({ observedPalletPresent: null }),
          station({ palletStationId: 'A102', observedPalletPresent: false, state: 'Active' }),
        ],
      },
    })

    expect(wrapper.findAll('.sensor-chip')[0]?.text()).toBe('托盘不在位')
    expect(wrapper.findAll('.sensor-chip')[1]?.text()).toBe('托盘不在位')
  })

  it('恢复人工确认按钮的原文案和可用范围', async () => {
    const wrapper = mount(PalletStationGrid, {
      props: {
        zone: 'A',
        stationsData: [
          station({ observedPalletPresent: false }),
          station({ palletStationId: 'A102', state: 'Clearing', observedPalletPresent: false }),
        ],
      },
    })

    const buttons = wrapper.findAll('.st-action-btn--confirm')
    expect(buttons[0]?.attributes('disabled')).toBeUndefined()
    expect(buttons[0]?.text()).toBe('人工确认')
    expect(buttons[0]?.attributes('title')).toBe('模拟按下现场工位确认按钮')
    expect(buttons[1]?.attributes('disabled')).toBeUndefined()

    await buttons[1]?.trigger('click')
    expect(wrapper.emitted('confirm-station')?.[0]).toEqual(['A102'])
  })
})
