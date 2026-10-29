import { beforeEach, describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { nextTick } from 'vue'
import AlarmBanner from '@/components/AlarmBanner.vue'
import RecoveryBanner from '@/components/RecoveryBanner.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

const routerLinkStub = {
  template: '<a><slot /></a>',
}

describe('Industrial state banners', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('renders VersionMismatch as the highest-priority compatibility block', () => {
    const runtime = useRuntimeStore()
    const session = useSessionStore()
    const bootstrap = makeBootstrap({ runtimeState: 'Recovery', operationalReady: false })
    session.replaceUser(
      bootstrap.currentUser
        ? { ...bootstrap.currentUser, permissions: ['System.Read', 'Recovery.Resolve'] }
        : null,
    )
    runtime.$patch({
      clientState: 'VersionMismatch',
      bootstrap,
      snapshot: makeSnapshot({ runtimeState: 'Recovery', operationalReady: false }),
      resyncReason: 'ReleaseId mismatch',
    })

    const wrapper = mount(RecoveryBanner, {
      global: { stubs: { RouterLink: routerLinkStub } },
    })

    expect(wrapper.attributes('data-priority')).toBe('100')
    expect(wrapper.attributes('role')).toBe('alert')
    expect(wrapper.text()).toContain('COMPATIBILITY BLOCK')
    expect(wrapper.text()).toContain('ReleaseId mismatch')
    expect(wrapper.text()).toContain('查看系统信息')
  })

  it('shows authoritative recovery evidence only to an allowed operator', () => {
    const runtime = useRuntimeStore()
    const session = useSessionStore()
    const bootstrap = makeBootstrap({ runtimeState: 'Recovery', operationalReady: false })
    session.replaceUser(
      bootstrap.currentUser
        ? { ...bootstrap.currentUser, permissions: ['Production.Read', 'Recovery.Resolve'] }
        : null,
    )
    runtime.$patch({
      clientState: 'Live',
      bootstrap,
      snapshot: makeSnapshot({
        runtimeState: 'Recovery',
        operationalReady: false,
        operationalDisabledReasons: ['PLC evidence requires reconciliation'],
      }),
    })

    const wrapper = mount(RecoveryBanner, {
      global: { stubs: { RouterLink: routerLinkStub } },
    })

    expect(wrapper.attributes('data-priority')).toBe('70')
    expect(wrapper.text()).toContain('RECOVERY REQUIRED')
    expect(wrapper.text()).toContain('PLC evidence requires reconciliation')
    expect(wrapper.text()).toContain('打开恢复证据')
  })

  it('distinguishes Server Offline from a ServiceReady dependency block', () => {
    const runtime = useRuntimeStore()
    const session = useSessionStore()
    const bootstrap = makeBootstrap()
    session.replaceUser(bootstrap.currentUser)
    runtime.$patch({
      clientState: 'Offline',
      bootstrap,
      snapshot: makeSnapshot(),
      lastError: 'SignalR reconnect attempts exhausted',
    })
    const offline = mount(RecoveryBanner, {
      global: { stubs: { RouterLink: routerLinkStub } },
    })
    expect(offline.attributes('data-priority')).toBe('90')
    expect(offline.text()).toContain('SERVER / SIGNALR OFFLINE')
    expect(offline.text()).toContain('SignalR reconnect attempts exhausted')

    runtime.$patch({
      clientState: 'Live',
      bootstrap: makeBootstrap({
        serviceReady: false,
        operationalReady: false,
        operationalDisabledReasons: ['RealtimeDeliveryReadFailed'],
      }),
      snapshot: makeSnapshot({
        serviceReady: false,
        operationalReady: false,
        operationalDisabledReasons: ['RealtimeDeliveryReadFailed'],
      }),
      lastError: null,
    })
    const blocked = mount(RecoveryBanner, {
      global: { stubs: { RouterLink: routerLinkStub } },
    })
    expect(blocked.attributes('data-priority')).toBe('60')
    expect(blocked.text()).toContain('SERVICE NOT READY')
    expect(blocked.text()).toContain('RealtimeDeliveryReadFailed')
  })

  it('is absent when Runtime and Operational readiness are healthy', () => {
    const runtime = useRuntimeStore()
    runtime.$patch({
      clientState: 'Live',
      bootstrap: makeBootstrap(),
      snapshot: makeSnapshot(),
    })

    expect(
      mount(RecoveryBanner, {
        global: { stubs: { RouterLink: routerLinkStub } },
      }).html(),
    ).toBe('<!--v-if-->')
  })

  it('never presents a stale Critical Alarm as current', async () => {
    const runtime = useRuntimeStore()
    runtime.$patch({
      clientState: 'Live',
      bootstrap: makeBootstrap(),
      snapshot: makeSnapshot({
        activeAlarms: [
          {
            alarmId: 'ALARM-1',
            severity: 'Critical',
            code: 'ROB-E-STOP',
            message: 'Robot emergency stop active',
            raisedAt: '2026-08-11T01:02:03.000Z',
            acknowledged: false,
            source: 'ROBOT-01',
            version: 1,
          },
        ],
      }),
    })
    const wrapper = mount(AlarmBanner, {
      global: { stubs: { RouterLink: routerLinkStub } },
    })

    expect(wrapper.attributes('data-priority')).toBe('40')
    expect(wrapper.text()).toContain('ROB-E-STOP')
    expect(wrapper.text()).toContain('Robot emergency stop active')

    runtime.clientState = 'Stale'
    await nextTick()

    expect(wrapper.html()).toBe('<!--v-if-->')
  })
  it('toggles safety drawer on pill click and displays detailed reason codes', async () => {
    const runtime = useRuntimeStore()
    const session = useSessionStore()
    const bootstrap = makeBootstrap({
      operationalReady: false,
      operationalDisabledReasons: ['SIMULATOR_NOT_PRODUCTION', 'SITE-022: Interlock not frozen'],
    })
    session.replaceUser(
      bootstrap.currentUser
        ? { ...bootstrap.currentUser, permissions: ['Recovery.Resolve'] }
        : null,
    )
    runtime.$patch({
      clientState: 'Live',
      bootstrap,
      snapshot: makeSnapshot({
        operationalReady: false,
        operationalDisabledReasons: ['SIMULATOR_NOT_PRODUCTION', 'SITE-022: Interlock not frozen'],
      }),
    })

    const wrapper = mount(RecoveryBanner, {
      global: {
        stubs: {
          RouterLink: routerLinkStub,
          Teleport: true,
        },
      },
    })

    expect(wrapper.attributes('data-priority')).toBe('50')
    expect(wrapper.text()).toContain('OPERATIONAL BLOCK')
    expect(wrapper.text()).toContain('生产条件未就绪')

    // 初始状态下抽屉未打开
    expect(wrapper.find('.safety-drawer-panel').exists()).toBe(false)

    // 点击安全胶囊展开抽屉
    await wrapper.trigger('click')
    await nextTick()

    const drawer = wrapper.find('.safety-drawer-panel')
    expect(drawer.exists()).toBe(true)
    expect(drawer.text()).toContain('未消除事实原因清单')
    expect(drawer.text()).toContain('SIMULATOR_NOT_PRODUCTION')
    expect(drawer.text()).toContain('SITE-022')
    expect(drawer.text()).toContain('打开恢复证据')

    // 点击关闭按钮收起抽屉
    await wrapper.find('.drawer-close-btn').trigger('click')
    await nextTick()
    expect(wrapper.find('.safety-drawer-panel').exists()).toBe(false)
  })
});
