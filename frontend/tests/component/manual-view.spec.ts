import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { appServicesKey } from '@/app/service-key'
import ManualView from '@/modules/manual/ManualView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { PERMISSIONS } from '@/security/permissions'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'

describe('ManualView Component Interaction & Safety Matrix Tests (Milestone 6 / Feature 18)', () => {
  let pinia: ReturnType<typeof createPinia>
  let mockSubmit: ReturnType<typeof vi.fn>
  let mockQuery: any
  let mockServices: any

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)

    const session = useSessionStore()
    session.replaceUser({
      userId: 'test-eng-1',
      userName: 'engineer',
      displayName: '现场调试工程师',
      roles: ['Engineer'],
      permissions: [
        PERMISSIONS.deviceControl,
        PERMISSIONS.calibrationEdit,
        PERMISSIONS.alarmAcknowledge,
        PERMISSIONS.productionRead,
        PERMISSIONS.palletChange,
      ],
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
      commandId: 'cmd-test-1',
      correlationId: 'cor-1',
      currentState: 'Accepted',
      acceptedAt: new Date().toISOString(),
      version: 1,
      duplicate: false,
    })

    mockQuery = {
      renewJogLease: vi.fn().mockResolvedValue({
        success: true,
        deviceId: 'ROBOT-01',
        remainingMs: 3000,
        message: 'OK',
      }),
      deviceTelemetry: vi.fn().mockResolvedValue({
        deviceId: 'ROBOT-01',
        robotId: 'ROBOT-01',
        actualX: 1250.5,
        actualY: 450.0,
        actualZ: 0.0,
        actualR: 90.0,
        targetX: 1250.5,
        targetY: 450.0,
        targetZ: 0.0,
        targetR: 90.0,
        emergencyStop: false,
        safetyDoorInterlock: true,
        servoEnabled: true,
        flowReset: false,
        materialPresent: false,
        inMotion: false,
        inPosition: true,
        error: false,
        errorCode: 0,
        suctionCups: [
          { cupIndex: 1, suctionActive: false, breakActive: false, vacuumOk: false },
          { cupIndex: 2, suctionActive: false, breakActive: false, vacuumOk: false },
          { cupIndex: 3, suctionActive: false, breakActive: false, vacuumOk: false },
        ],
        sampledAtUtc: new Date().toISOString(),
      }),
      palletStations: vi.fn().mockResolvedValue([]),
    }

    mockServices = {
      commands: {
        submit: mockSubmit,
      },
      query: mockQuery,
    }
  })

  function mountView() {
    return mount(ManualView, {
      global: {
        plugins: [pinia],
        provide: {
          [appServicesKey as symbol]: mockServices,
        },
      },
    })
  }

  it('renders title, zone switcher and initial A-zone axes (X1, Y1, Z1, R1)', async () => {
    const wrapper = mountView()
    await flushPromises()

    expect(wrapper.text()).toContain('手动控制台')
    expect(wrapper.text()).toContain('A区 · 1号机械手')
    expect(wrapper.text()).toContain('B区 · 2号机械手')

    // 默认 A 区显示 X1, Y1, Z1, R1
    expect(wrapper.text()).toContain('X1')
    expect(wrapper.text()).toContain('Y1')
    expect(wrapper.text()).toContain('Z1')
    expect(wrapper.text()).toContain('R1')
  })

  it('switches zone to B: changes axes to X2, Y2, Z2, R2 and robot target to ROBOT-02', async () => {
    const wrapper = mountView()
    await flushPromises()

    const zoneButtons = wrapper.findAll('.zone-btn')
    const bZoneBtn = zoneButtons.find((btn) => btn.text().includes('B区'))
    expect(bZoneBtn).toBeDefined()

    await bZoneBtn!.trigger('click')
    await flushPromises()

    expect(wrapper.text()).toContain('X2')
    expect(wrapper.text()).toContain('Y2')
    expect(wrapper.text()).toContain('Z2')
    expect(wrapper.text()).toContain('R2')
  })

  it('Hold-to-Jog: mousedown triggers StartJog, mouseup/mouseleave triggers StopJog without latching', async () => {
    const wrapper = mountView()
    await flushPromises()

    // 查找 X1 正向点动按键
    const jogBtns = wrapper.findAll('.jog-btn--positive')
    expect(jogBtns.length).toBeGreaterThan(0)
    const xPositiveBtn = jogBtns[0]!

    // 1. mousedown 触发 StartJog
    await xPositiveBtn.trigger('mousedown')
    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.StartJog',
      expect.objectContaining({
        payload: expect.objectContaining({
          robotId: 'ROBOT-01',
          axis: 'X1',
          direction: 'Positive',
          isStepJog: false,
        }),
      }),
      expect.anything(),
    )

    // 2. mouseup 触发 StopJog
    await xPositiveBtn.trigger('mouseup')
    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.StopJog',
      expect.objectContaining({
        payload: expect.objectContaining({
          robotId: 'ROBOT-01',
          axis: 'X1',
        }),
      }),
    )

    // 3. mouseleave 也安全触发 StopJog
    await xPositiveBtn.trigger('mousedown')
    await xPositiveBtn.trigger('mouseleave')
    expect(mockSubmit).toHaveBeenLastCalledWith(
      'Device.StopJog',
      expect.objectContaining({
        payload: expect.objectContaining({
          axis: 'X1',
        }),
      }),
    )
  })

  it('switches between continuous jog and inching step mode, and applies step distance', async () => {
    const wrapper = mountView()
    await flushPromises()

    const inchBtn = wrapper.findAll('.seg-pill-btn').find((btn) => btn.text().includes('寸动步进'))
    expect(inchBtn).toBeDefined()
    await inchBtn!.trigger('click')
    await flushPromises()

    // 验证寸动步长选项出现
    expect(wrapper.text()).toContain('10mm')
    const step10Btn = wrapper.findAll('.step-val-btn').find((btn) => btn.text().includes('10mm'))
    expect(step10Btn).toBeDefined()
    await step10Btn!.trigger('click')

    // 按下点动按键，下发携带 isStepJog = true 及 stepDistanceMm = 10
    const jogBtns = wrapper.findAll('.jog-btn--positive')
    await jogBtns[0]!.trigger('mousedown')
    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.StartJog',
      expect.objectContaining({
        payload: expect.objectContaining({
          isStepJog: true,
          stepDistanceMm: 10,
        }),
      }),
      expect.anything(),
    )
  })

  it('controls 3 suction cups: single, double, full combinations and blowoff release', async () => {
    const wrapper = mountView()
    await flushPromises()

    // 查找单吸盘1组合按钮
    const singleCupBtn = wrapper.findAll('.combo-btn').find((btn) => btn.text().includes('单吸盘 1'))
    expect(singleCupBtn).toBeDefined()
    await singleCupBtn!.trigger('click')
    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.SetSuction',
      expect.objectContaining({
        payload: expect.objectContaining({
          robotId: 'ROBOT-01',
          suctionCups: 1,
          action: 'Vacuum',
        }),
      }),
      expect.anything(),
    )

    // 查找双吸盘1+2
    const doubleCupBtn = wrapper.findAll('.combo-btn').find((btn) => btn.text().includes('双吸盘 1+2'))
    expect(doubleCupBtn).toBeDefined()
    await doubleCupBtn!.trigger('click')
    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.SetSuction',
      expect.objectContaining({
        payload: expect.objectContaining({
          suctionCups: 3,
          action: 'Vacuum',
        }),
      }),
      expect.anything(),
    )

    // 查找三吸盘全开
    const allCupBtn = wrapper.findAll('.combo-btn').find((btn) => btn.text().includes('三吸盘全开'))
    expect(allCupBtn).toBeDefined()
    await allCupBtn!.trigger('click')
    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.SetSuction',
      expect.objectContaining({
        payload: expect.objectContaining({
          suctionCups: 7,
          action: 'Vacuum',
        }),
      }),
      expect.anything(),
    )

    // 查找全组破空释放
    const releaseBtn = wrapper.findAll('.combo-btn').find((btn) => btn.text().includes('全组破空释放'))
    expect(releaseBtn).toBeDefined()
    await releaseBtn!.trigger('click')
    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.SetSuction',
      expect.objectContaining({
        payload: expect.objectContaining({
          suctionCups: 7,
          action: 'Release',
        }),
      }),
      expect.anything(),
    )
  })

  it('executes MDI absolute positioning and safe park actions', async () => {
    const wrapper = mountView()
    await flushPromises()

    // 一键读取当前坐标为目标
    const copyBtn = wrapper.find('.copy-actual-btn')
    expect(copyBtn.exists()).toBe(true)
    await copyBtn.trigger('click')

    // 执行多轴绝对定位
    const execBtn = wrapper.find('.execute-pos-btn')
    expect(execBtn.exists()).toBe(true)
    await execBtn.trigger('click')
    await flushPromises()
    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.ManualPosition',
      expect.objectContaining({
        payload: expect.objectContaining({
          robotId: 'ROBOT-01',
          targetZ: 0,
        }),
      }),
      expect.anything(),
    )

    // 顶栏快捷动作：安全回待料位
    const parkBtn = wrapper.findAll('.head-action-btn').find((btn) => btn.text().includes('安全回待料位'))
    expect(parkBtn).toBeDefined()
    await parkBtn!.trigger('click')
    await flushPromises()
    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.Park',
      expect.objectContaining({
        payload: expect.objectContaining({
          robotId: 'ROBOT-01',
          safeHeightZ: 0,
        }),
      }),
      expect.anything(),
    )

    // 顶栏快捷动作：回机械零点
    const homeBtn = wrapper.findAll('.head-action-btn').find((btn) => btn.text().includes('回机械零点'))
    expect(homeBtn).toBeDefined()
    await homeBtn!.trigger('click')
    await flushPromises()
    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.Home',
      expect.objectContaining({
        payload: expect.objectContaining({
          robotId: 'ROBOT-01',
          safeHeightZ: 0,
        }),
      }),
      expect.anything(),
    )
  })

  it('pallet station grid: provides confirm, offline toggle, and clear with secondary modal', async () => {
    const wrapper = mountView()
    await flushPromises()

    // 工位 A101
    expect(wrapper.text()).toContain('A101')

    // 点击人工清托，弹出二次确认弹窗
    const clearBtn = wrapper.findAll('.st-action-btn--clear')[0]!
    await clearBtn.trigger('click')
    await flushPromises()

    expect(wrapper.find('.clear-modal-box').exists()).toBe(true)
    expect(wrapper.text()).toContain('人工清托二次确认')

    // 点击确认清托
    const confirmClearBtn = wrapper
      .findAll('.industrial-button')
      .find((b) => b.text().includes('确认清托重置'))
    expect(confirmClearBtn).toBeDefined()
    await confirmClearBtn!.trigger('click')
    await flushPromises()

    // 弹窗关闭
    expect(mockSubmit).toHaveBeenCalledWith(
      'Pallet.RequestClear',
      expect.objectContaining({
        payload: expect.objectContaining({
          palletStationId: 'A101',
        }),
        expectedVersion: 1,
        reason: '现场示教微调',
      }),
      expect.objectContaining({
        targetStateEvidence: true,
      }),
    )

    // 弹窗关闭
    expect(wrapper.find('.clear-modal-box').exists()).toBe(false)
  })

  it('triggers StopJog when stop button is clicked', async () => {
    const wrapper = mountView()
    await flushPromises()

    // 点击停止运行
    const stopBtn = wrapper.find('.stop-head-btn')
    await stopBtn.trigger('click')
    await flushPromises()

    // 验证 Device.StopJog 被立即调用平稳刹停
    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.StopJog',
      expect.objectContaining({
        payload: expect.objectContaining({
          robotId: 'ROBOT-01',
        }),
      }),
    )
  })

  it('submits StartJog with session maintenance reason', async () => {
    const wrapper = mountView()
    await flushPromises()

    const jogBtns = wrapper.findAll('.jog-btn--positive')
    await jogBtns[0]!.trigger('mousedown')

    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.StartJog',
      expect.objectContaining({
        reason: '现场示教微调',
        payload: expect.objectContaining({
          axis: 'X1',
          direction: 'Positive',
        }),
      }),
      expect.anything(),
    )
    await jogBtns[0]!.trigger('mouseup')
  })

  it('Hold-to-Jog: emits renew-lease and invokes services.query.renewJogLease during prolonged press', async () => {
    const wrapper = mountView()
    await flushPromises()

    const jogBtns = wrapper.findAll('.jog-btn--positive')
    await jogBtns[0]!.trigger('mousedown')

    const jogPanel = wrapper.findComponent({ name: 'AxisJogPanel' })
    expect(jogPanel.exists()).toBe(true)

    // 触发 renew-lease 事件模拟定时器心跳
    jogPanel.vm.$emit('renew-lease')
    await flushPromises()

    expect(mockQuery.renewJogLease).toHaveBeenCalledWith('ROBOT-01')

    await jogBtns[0]!.trigger('mouseup')
  })

  it('toggles servo axis enable via Device.SetAxisEnable and carries reason', async () => {
    const wrapper = mountView()
    await flushPromises()

    const servoBtn = wrapper.find('.servo-toggle-btn')
    expect(servoBtn.exists()).toBe(true)
    await servoBtn.trigger('click')
    await flushPromises()

    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.SetAxisEnable',
      expect.objectContaining({
        reason: '现场示教微调',
        payload: expect.objectContaining({
          robotId: 'ROBOT-01',
          enabled: false,
        }),
      }),
      expect.anything(),
    )
  })

  it('resets flow sequence via Device.ResetFlow and carries reason', async () => {
    const wrapper = mountView()
    await flushPromises()

    const resetStepBtn = wrapper.find('.reset-step-btn')
    expect(resetStepBtn.exists()).toBe(true)
    await resetStepBtn.trigger('click')
    await flushPromises()

    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.ResetFlow',
      expect.objectContaining({
        reason: '现场示教微调',
        payload: expect.objectContaining({
          robotId: 'ROBOT-01',
        }),
      }),
      expect.anything(),
    )
  })

  it('polls telemetry and reflects material present and real coordinates in UI', async () => {
    mockQuery.deviceTelemetry.mockResolvedValueOnce({
      deviceId: 'ROBOT-01',
      robotId: 'ROBOT-01',
      actualX: 1888.8,
      actualY: 666.6,
      actualZ: 999.9,
      actualR: 45.0,
      targetX: 1888.8,
      targetY: 666.6,
      targetZ: 999.9,
      targetR: 45.0,
      emergencyStop: false,
      safetyDoorInterlock: true,
      servoEnabled: true,
      flowReset: false,
      materialPresent: true,
      inMotion: false,
      inPosition: true,
      error: false,
      errorCode: 0,
      suctionCups: [],
      sampledAtUtc: new Date().toISOString(),
    })

    const wrapper = mountView()
    await flushPromises()

    expect(wrapper.text()).toContain('A区取料位有箱')
    expect(wrapper.text()).toContain('1888.8')
    expect(wrapper.text()).toContain('666.6')
  })

  it('strictly adheres to pure Simplified Chinese and contains ZERO internal version texts', async () => {
    const wrapper = mountView()
    await flushPromises()

    const fullText = wrapper.text()
    // 不应有未经翻译的技术英文标识
    expect(fullText).not.toMatch(/\b(Hold to Jog|Vacuum|Blowoff|Axis)\b/i)
    // 绝无内部乐观锁版本泄露
    expect(fullText).not.toMatch(/(?:实体版本|乐观锁版本|Version|Ver\.)\s*[:：]?\s*\d+/i)
  })

  it('pallet station grid: confirms cleared pallet via Pallet.ConfirmCleared with dual evidence', async () => {
    mockQuery.palletStations.mockResolvedValueOnce([
      {
        palletStationId: 'A101',
        state: 'Clearing',
        stateVersion: 1,
        currentCycle: null,
        blockedReason: null,
        createdAt: new Date().toISOString(),
        updatedAt: new Date().toISOString(),
        routeDomain: 'Upper',
        zoneName: 'A区',
        displayOrder: 1,
        plcIndex: 1,
        isEnabled: true,
        isPalletPresent: true,
        dispatchMode: 'Auto',
        lockedMaterialCode: null,
        observedPalletPresent: false,
      },
    ])
    const wrapper = mountView()
    await flushPromises()

    const confirmBtn = wrapper.findAll('.st-action-btn--confirm')[0]!
    await confirmBtn.trigger('click')
    await flushPromises()

    expect(mockSubmit).toHaveBeenCalledWith(
      'Pallet.ConfirmCleared',
      expect.objectContaining({
        payload: expect.objectContaining({
          palletStationId: 'A101',
          physicalPalletAbsentConfirmed: true,
          plcResult: 'Confirmed',
        }),
        expectedVersion: 1,
        reason: '现场示教微调',
      }),
      expect.objectContaining({
        goodFreshDeviceEvidence: true,
        targetStateEvidence: true,
      }),
    )
  })

  it('teaches and calibrates station datum via Device.Calibrate with modal confirmation', async () => {
    const session = useSessionStore()
    session.replaceUser({
      ...session.user!,
      recentReauthenticationUntil: new Date(Date.now() + 300_000).toISOString(),
    })
    const wrapper = mountView()
    await flushPromises()

    const calibrateBtn = wrapper.find('.calibrate-btn')
    expect(calibrateBtn.exists()).toBe(true)
    await calibrateBtn.trigger('click')
    await flushPromises()

    expect(wrapper.find('.calibrate-modal-box').exists()).toBe(true)
    expect(wrapper.text()).toContain('工位示教基准标定二次确认')

    const confirmBtn = wrapper.find('.confirm-calibrate-btn')
    expect(confirmBtn.exists()).toBe(true)
    await confirmBtn.trigger('click')
    await flushPromises()

    expect(mockSubmit).toHaveBeenCalledWith(
      'Device.Calibrate',
      expect.objectContaining({
        payload: expect.objectContaining({
          robotId: 'ROBOT-01',
          targetStationId: 'A101',
          taughtX: 1250.5,
          taughtY: 450,
          taughtZ: 0,
          taughtR: 90,
          reason: '现场示教微调',
        }),
        reason: '现场示教微调',
      }),
      expect.objectContaining({
        goodFreshDeviceEvidence: true,
        targetStateEvidence: true,
      }),
    )

    expect(wrapper.find('.calibrate-modal-box').exists()).toBe(false)
  })

  it('asynchronous jog safety interlock: triggers compensating StopJog if pointer released before StartJog resolves', async () => {
    let resolveStartJog!: (value: unknown) => void
    const pendingPromise = new Promise((resolve) => {
      resolveStartJog = resolve
    })

    mockSubmit.mockImplementation((cmd) => {
      if (cmd === 'Device.StartJog') {
        return pendingPromise
      }
      return Promise.resolve({
        commandId: 'cmd-test-1',
        correlationId: 'cor-1',
        currentState: 'Accepted',
        acceptedAt: new Date().toISOString(),
        version: 1,
        duplicate: false,
      })
    })

    const wrapper = mountView()
    await flushPromises()

    const xPositiveBtn = wrapper.findAll('.jog-btn--positive')[0]!

    // 1. mousedown 开始点动（此时 StartJog 挂起尚未 resolve）
    await xPositiveBtn.trigger('mousedown')

    // 2. 在 StartJog 尚未 resolve 之前，操作员 mouseup 松开按键
    await xPositiveBtn.trigger('mouseup')

    // 此时只触发了普通 StopJog 1 次
    const stopJogCallsBefore = mockSubmit.mock.calls.filter((c) => c[0] === 'Device.StopJog')
    expect(stopJogCallsBefore.length).toBe(1)

    // 3. 弱网延迟后，StartJog 响应终于到达
    resolveStartJog({
      commandId: 'cmd-start-jog',
      currentState: 'Accepted',
      acceptedAt: new Date().toISOString(),
    })
    await flushPromises()

    // 4. 验证异步补刀机制：自动补发了第二次 Device.StopJog，杜绝悬挂！
    const stopJogCallsAfter = mockSubmit.mock.calls.filter((c) => c[0] === 'Device.StopJog')
    expect(stopJogCallsAfter.length).toBe(2)
  })
})
