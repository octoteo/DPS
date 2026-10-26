import { createPinia, setActivePinia } from 'pinia'
import { mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it } from 'vitest'
import UpgradeView from '@/modules/system/UpgradeView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { makeBootstrap } from '../helpers/contracts'

describe('UpgradeView Component Tests', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
  })

  it('renders gracefully when bootstrap is offline', () => {
    const wrapper = mount(UpgradeView)

    expect(wrapper.text()).toContain('系统升级与维护')
    expect(wrapper.text()).toContain('受控离线维护策略')
    expect(wrapper.text()).toContain('待联机获取')
    expect(wrapper.text()).toContain('工业高可用更新保障机制')
    expect(wrapper.text()).toContain('离线升级与维护操作指引')
  })

  it('projects runtime bootstrap versions accurately without exposing technical internal row versions', async () => {
    const runtime = useRuntimeStore()
    runtime.acceptBootstrap(
      makeBootstrap({
        serverReleaseId: '2.7.0',
        hmiReleaseId: '2.7.0',
        apiContractVersion: '3.1.0',
        realtimeContractVersion: '3.1.0',
        schemaVersions: { dps: '16', identity: '4' },
        serviceReady: true,
        operationalReady: true,
      }),
    )
    runtime.markLive()

    const wrapper = mount(UpgradeView)

    // 验证各部件版本号准确投影
    expect(wrapper.text()).toContain('2.7.0')
    expect(wrapper.text()).toContain('3.1.0')
    expect(wrapper.text()).toContain('v16')
    expect(wrapper.text()).toContain('v4')

    // 验证版本一致性与就绪徽标
    expect(wrapper.text()).toContain('前后端版本一致')
    expect(wrapper.text()).toContain('数据库正常')

    // 验证严格遵循 AGENTS.md 规则 9：严禁暴露内部乐观并发版本标签
    expect(wrapper.text()).not.toContain('RowVersion')
    expect(wrapper.text()).not.toContain('row_version')
    expect(wrapper.text()).not.toContain('entityVersion')
  })

  it('warns operator when server and HMI releases mismatch', async () => {
    const runtime = useRuntimeStore()
    runtime.bootstrap = makeBootstrap({
      serverReleaseId: '2.8.0',
      hmiReleaseId: '2.7.0',
    })

    const wrapper = mount(UpgradeView)

    expect(wrapper.text()).toContain('版本存在偏差')
    expect(wrapper.text()).toContain('2.8.0')
    expect(wrapper.text()).toContain('2.7.0')
  })

  it('renders the 4 defense pillars and SOP command instructions in pure Chinese', () => {
    const wrapper = mount(UpgradeView)

    expect(wrapper.text()).toContain('排他锁与在途阻断')
    expect(wrapper.text()).toContain('双库原子预备份')
    expect(wrapper.text()).toContain('持久化日志与崩溃自愈')
    expect(wrapper.text()).toContain('同卷原子目录切换')

    expect(wrapper.text()).toContain('sc.exe stop "Domec DPS Server"')
    expect(wrapper.text()).toContain('verify-upgrade-package')
    expect(wrapper.text()).toContain('sc.exe start "Domec DPS Server"')
  })
})
