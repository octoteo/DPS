import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia, type Pinia } from 'pinia'
import type { AppServices } from '@/app/services'
import { appServicesKey } from '@/app/service-key'
import HighRiskConfirmDialog from '@/components/HighRiskConfirmDialog.vue'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap } from '../helpers/contracts'

function createServices(
  reauthenticate: AppServices['auth']['reauthenticate'],
  refreshAntiforgery: AppServices['auth']['refreshAntiforgery'] = vi.fn(),
): AppServices {
  return {
    auth: {
      refreshAntiforgery,
      login: vi.fn(),
      changePassword: vi.fn(),
      lockWorkstation: vi.fn(),
      unlockWorkstation: vi.fn(),
      reauthenticate,
      logout: vi.fn(),
    },
    query: {} as AppServices['query'],
    commands: {} as AppServices['commands'],
    realtime: {} as AppServices['realtime'],
    coordinator: {} as AppServices['coordinator'],
  }
}

describe('HighRiskConfirmDialog', () => {
  let pinia: Pinia

  beforeEach(() => {
    vi.useRealTimers()
    pinia = createPinia()
    setActivePinia(pinia)
    const currentUser = makeBootstrap().currentUser
    if (!currentUser) throw new Error('Test Bootstrap must have a user.')
    useSessionStore().replaceUser(currentUser)
  })

  it('submits no command intent until Server reauthentication succeeds', async () => {
    const reauthenticate = vi.fn().mockResolvedValue({ validUntil: '2099-01-01T00:05:00.000Z' })
    const refreshAntiforgery = vi.fn()
    const services = createServices(reauthenticate, refreshAntiforgery)
    const wrapper = mount(HighRiskConfirmDialog, {
      props: {
        open: true,
        title: '发布配方',
        target: 'RCP-001 v3',
        currentState: 'Approved',
        impact: '切换为 Published immutable version',
        requiresReason: true,
        requiresReauthentication: true,
      },
      global: {
        plugins: [pinia],
        provide: { [appServicesKey as symbol]: services },
      },
    })

    await wrapper.get('textarea').setValue('Approved production change')
    await wrapper.get('input[type="password"]').setValue('Current-Passw0rd!')
    const confirmButton = wrapper.findAll('button').find((button) => button.text().includes('确认提交命令'))
    if (!confirmButton) throw new Error('Confirm button was not rendered.')
    await confirmButton.trigger('click')
    await flushPromises()

    expect(reauthenticate).toHaveBeenCalledWith({ password: 'Current-Passw0rd!' })
    expect(refreshAntiforgery).toHaveBeenCalledOnce()
    expect(wrapper.emitted('confirm')).toEqual([['Approved production change']])
    expect(useSessionStore().hasRecentReauthentication()).toBe(true)
    expect(wrapper.find('input[type="password"]').exists()).toBe(false)
    wrapper.unmount()
  })

  it('uses an existing bounded reauthentication claim without asking for the password again', async () => {
    const reauthenticate = vi.fn()
    const refreshAntiforgery = vi.fn()
    const services = createServices(reauthenticate, refreshAntiforgery)
    useSessionStore().markReauthenticated('2099-01-01T00:05:00.000Z')
    const wrapper = mount(HighRiskConfirmDialog, {
      props: {
        open: true,
        title: '恢复系统',
        target: 'DPS Runtime',
        currentState: 'Recovery',
        impact: '提交对账处置',
        requiresReauthentication: true,
      },
      global: {
        plugins: [pinia],
        provide: { [appServicesKey as symbol]: services },
      },
    })

    expect(wrapper.find('input[type="password"]').exists()).toBe(false)
    expect(wrapper.text()).toContain('近期再认证仍有效')
    const confirmButton = wrapper.findAll('button').find((button) => button.text().includes('确认提交命令'))
    if (!confirmButton) throw new Error('Confirm button was not rendered.')
    await confirmButton.trigger('click')
    await flushPromises()

    expect(reauthenticate).not.toHaveBeenCalled()
    expect(refreshAntiforgery).toHaveBeenCalledOnce()
    expect(wrapper.emitted('confirm')).toEqual([['']])
    wrapper.unmount()
  })

  it('requires the password again when the bounded claim expires while the dialog stays open', async () => {
    vi.useFakeTimers()
    vi.setSystemTime(new Date('2026-08-11T00:00:00.000Z'))
    useSessionStore().markReauthenticated('2026-08-11T00:00:01.000Z')
    const wrapper = mount(HighRiskConfirmDialog, {
      props: {
        open: true,
        title: '安装升级',
        target: 'DPS release',
        currentState: 'Ready',
        impact: '进入升级生命周期',
        requiresReauthentication: true,
      },
      global: {
        plugins: [pinia],
        provide: { [appServicesKey as symbol]: createServices(vi.fn()) },
      },
    })

    expect(wrapper.find('input[type="password"]').exists()).toBe(false)
    await vi.advanceTimersByTimeAsync(1_100)
    expect(wrapper.find('input[type="password"]').exists()).toBe(true)

    wrapper.unmount()
    vi.useRealTimers()
  })
})
