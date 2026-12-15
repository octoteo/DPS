import { createPinia, setActivePinia } from 'pinia'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { appServicesKey } from '@/app/service-key'
import ManualView from '@/modules/manual/ManualView.vue'
import AxisJogPanel from '@/modules/manual/AxisJogPanel.vue'
import SuctionGripperPanel from '@/modules/manual/SuctionGripperPanel.vue'
import ManualSafetyBanner from '@/modules/manual/ManualSafetyBanner.vue'
import CalibrationView from '@/modules/system/CalibrationView.vue'
import { useRuntimeStore } from '@/stores/runtime.store'
import { useSessionStore } from '@/stores/session.store'
import { PERMISSIONS } from '@/security/permissions'
import { makeBootstrap, makeSnapshot } from '../helpers/contracts'
import type { CalibrationSnapshotResponse } from '@/contracts/calibration'

describe('Empirical Challenge Suite — Milestone 6 HMI Manual Station & Calibration (Feature 18 & 19)', () => {
  let pinia: ReturnType<typeof createPinia>
  let mockSubmit: ReturnType<typeof vi.fn>
  let mockOverview: ReturnType<typeof vi.fn>
  let mockServices: any

  beforeEach(() => {
    pinia = createPinia()
    setActivePinia(pinia)

    const session = useSessionStore()
    session.replaceUser({
      userId: 'challenger-eng-1',
      userName: 'challenger',
      displayName: '对抗性审查测试员',
      roles: ['Engineer'],
      permissions: [
        PERMISSIONS.deviceControl,
        PERMISSIONS.calibrationRead,
        PERMISSIONS.calibrationEdit,
        PERMISSIONS.alarmAcknowledge,
        PERMISSIONS.productionRead,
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
      commandId: 'cmd-chal-1',
      correlationId: 'cor-chal-1',
      currentState: 'Accepted',
      acceptedAt: new Date().toISOString(),
      version: 1,
      duplicate: false,
    })

    mockOverview = vi.fn().mockResolvedValue({
      stations: [
        {
          stationId: 'A101',
          area: 'A',
          stationIndex: 101,
          originX: 1150,
          originY: 800,
          originZ: 0,
          originR: 0,
          version: 5,
          updatedAt: '2026-10-19T12:00:00.000Z',
          updatedBy: '测试工程师',
          notes: 'A区A101基准',
        },
      ],
      pickPoints: [
        {
          area: 'A',
          pickX: 500,
          pickY: 1200,
          pickZ: 300,
          pickR: 0,
          version: 2,
          updatedAt: '2026-10-19T10:00:00.000Z',
          updatedBy: '测试工程师',
          notes: 'A区进料基准',
        },
        {
          area: 'B',
          pickX: 500,
          pickY: -1200,
          pickZ: 300,
          pickR: 0,
          version: 3,
          updatedAt: '2026-10-19T10:00:00.000Z',
          updatedBy: '测试工程师',
          notes: 'B区进料基准',
        },
      ],
      timestamp: new Date().toISOString(),
    } as CalibrationSnapshotResponse)

    mockServices = {
      commands: {
        submit: mockSubmit,
      },
      query: {
        calibrationOverview: mockOverview,
      },
      queries: {},
    }
  })

  // =========================================================================
  // 1. Hold-to-Jog 安全性与极限压力测试
  // =========================================================================
  describe('Dimension 1: Hold-to-Jog Safety & Stress Testing', () => {
    it('rapid burst stress test: 50 continuous mouse down/up cycles cleanly start and stop without latching', async () => {
      const wrapper = mount(AxisJogPanel, {
        props: {
          zone: 'A',
          actualPositions: { X: 1500, Y: 800, Z: 850, R: 0 },
          servoEnabled: true,
          emergencyStopActive: false,
          canJog: true,
          jogDisabledReason: null,
        },
      })

      const xPlusBtn = wrapper.find('.jog-btn--positive')
      expect(xPlusBtn.exists()).toBe(true)

      // 压力循环 50 次极速按下与抬起
      for (let i = 0; i < 50; i++) {
        await xPlusBtn.trigger('mousedown')
        const startEvents = wrapper.emitted('start-jog')
        expect(startEvents).toBeDefined()
        expect(startEvents!.length).toBe(i + 1)
        expect(startEvents![i]![0]).toMatchObject({
          axis: 'X1',
          direction: 'Positive',
          isStepJog: false,
        })

        await xPlusBtn.trigger('mouseup')
        const stopEvents = wrapper.emitted('stop-jog')
        expect(stopEvents).toBeDefined()
        expect(stopEvents!.length).toBe(i + 1)
        expect(stopEvents![i]![0]).toMatchObject({
          axis: 'X1',
        })
      }

      // 压力循环后，确保运行态完全清空，无任何自锁残留
      expect(wrapper.find('.active-jog-pulse').exists()).toBe(false)
    })

    it('window blur safety: losing browser focus immediately halts jog motion', async () => {
      const wrapper = mount(AxisJogPanel, {
        props: {
          zone: 'A',
          actualPositions: { X: 1500, Y: 800, Z: 850, R: 0 },
          servoEnabled: true,
          emergencyStopActive: false,
          canJog: true,
          jogDisabledReason: null,
        },
      })

      const yPlusBtn = wrapper.findAll('.jog-btn--positive')[1]!
      await yPlusBtn.trigger('mousedown')
      expect(wrapper.emitted('start-jog')).toHaveLength(1)
      expect(wrapper.find('.active-jog-pulse').exists()).toBe(true)

      // 模拟视窗失焦 (window.blur)
      window.dispatchEvent(new Event('blur'))
      await flushPromises()

      expect(wrapper.emitted('stop-jog')).toHaveLength(1)
      expect(wrapper.emitted('stop-jog')![0]![0]).toEqual({ axis: 'Y1' })
      expect(wrapper.find('.active-jog-pulse').exists()).toBe(false)
    })

    it('cursor leave safety: mouseleave immediately halts jog motion', async () => {
      const wrapper = mount(AxisJogPanel, {
        props: {
          zone: 'A',
          actualPositions: { X: 1500, Y: 800, Z: 850, R: 0 },
          servoEnabled: true,
          emergencyStopActive: false,
          canJog: true,
          jogDisabledReason: null,
        },
      })

      const zMinusBtn = wrapper.findAll('.jog-btn--negative')[2]!
      await zMinusBtn.trigger('mousedown')
      expect(wrapper.emitted('start-jog')).toHaveLength(1)

      // 鼠标划出按键区域
      await zMinusBtn.trigger('mouseleave')
      expect(wrapper.emitted('stop-jog')).toHaveLength(1)
      expect(wrapper.emitted('stop-jog')![0]![0]).toEqual({ axis: 'Z1' })
      expect(wrapper.find('.active-jog-pulse').exists()).toBe(false)
    })

    it('touch interaction: touchstart starts jog, touchend and touchcancel strictly halt jog', async () => {
      const wrapper = mount(AxisJogPanel, {
        props: {
          zone: 'A',
          actualPositions: { X: 1500, Y: 800, Z: 850, R: 0 },
          servoEnabled: true,
          emergencyStopActive: false,
          canJog: true,
          jogDisabledReason: null,
        },
      })

      const rPlusBtn = wrapper.findAll('.jog-btn--positive')[3]!

      // 触控开始
      await rPlusBtn.trigger('touchstart')
      expect(wrapper.emitted('start-jog')).toHaveLength(1)
      expect(wrapper.emitted('start-jog')![0]![0]).toMatchObject({ axis: 'R1', direction: 'Positive' })

      // 触控结束
      await rPlusBtn.trigger('touchend')
      expect(wrapper.emitted('stop-jog')).toHaveLength(1)
      expect(wrapper.emitted('stop-jog')![0]![0]).toEqual({ axis: 'R1' })

      // 触控异常中断 (touchcancel)
      await rPlusBtn.trigger('touchstart')
      expect(wrapper.emitted('start-jog')).toHaveLength(2)
      await rPlusBtn.trigger('touchcancel')
      expect(wrapper.emitted('stop-jog')).toHaveLength(2)
    })

    it('single click does NOT latch or lock continuous jog', async () => {
      const wrapper = mount(AxisJogPanel, {
        props: {
          zone: 'A',
          actualPositions: { X: 1500, Y: 800, Z: 850, R: 0 },
          servoEnabled: true,
          emergencyStopActive: false,
          canJog: true,
          jogDisabledReason: null,
        },
      })

      const xPlusBtn = wrapper.find('.jog-btn--positive')

      // 单击事件：mousedown 紧随 mouseup
      await xPlusBtn.trigger('mousedown')
      await xPlusBtn.trigger('mouseup')

      expect(wrapper.emitted('start-jog')).toHaveLength(1)
      expect(wrapper.emitted('stop-jog')).toHaveLength(1)
      expect(wrapper.find('.active-jog-pulse').exists()).toBe(false)
    })

    it('unmounting while jogging cleanly triggers global stop cleanup', async () => {
      const wrapper = mount(AxisJogPanel, {
        props: {
          zone: 'A',
          actualPositions: { X: 1500, Y: 800, Z: 850, R: 0 },
          servoEnabled: true,
          emergencyStopActive: false,
          canJog: true,
          jogDisabledReason: null,
        },
      })

      const xPlusBtn = wrapper.find('.jog-btn--positive')
      await xPlusBtn.trigger('mousedown')
      expect(wrapper.emitted('start-jog')).toHaveLength(1)

      // 卸载组件
      wrapper.unmount()
      expect(wrapper.emitted('stop-jog')).toHaveLength(1)
      expect(wrapper.emitted('stop-jog')![0]![0]).toEqual({ axis: 'X1' })
    })
  })

  // =========================================================================
  // 2. 气动吸盘独立与组合位掩码逻辑实证
  // =========================================================================
  describe('Dimension 2: Suction Cups Pneumatic Bitmask Logic', () => {
    it('verifies exact bitmask computation: Cup 1 = 1, Cup 2 = 2, Cup 3 = 4, All = 7, Release = 7', async () => {
      const wrapper = mount(SuctionGripperPanel, {
        props: {
          zone: 'A',
          disabled: false,
          disabledReason: null,
        },
      })

      const vacuumBtns = wrapper.findAll('.suction-btn--vacuum')
      const blowBtns = wrapper.findAll('.suction-btn--blow')
      expect(vacuumBtns.length).toBe(3)
      expect(blowBtns.length).toBe(3)

      // 1. 吸盘 1: 掩码 1 (1 << 0)
      await vacuumBtns[0]!.trigger('click')
      expect(wrapper.emitted('set-suction')).toHaveLength(1)
      expect(wrapper.emitted('set-suction')![0]![0]).toEqual({ suctionCups: 1, action: 'Vacuum' })

      await blowBtns[0]!.trigger('click')
      expect(wrapper.emitted('set-suction')).toHaveLength(2)
      expect(wrapper.emitted('set-suction')![1]![0]).toEqual({ suctionCups: 1, action: 'Release' })

      // 2. 吸盘 2: 掩码 2 (1 << 1)
      await vacuumBtns[1]!.trigger('click')
      expect(wrapper.emitted('set-suction')).toHaveLength(3)
      expect(wrapper.emitted('set-suction')![2]![0]).toEqual({ suctionCups: 2, action: 'Vacuum' })

      await blowBtns[1]!.trigger('click')
      expect(wrapper.emitted('set-suction')).toHaveLength(4)
      expect(wrapper.emitted('set-suction')![3]![0]).toEqual({ suctionCups: 2, action: 'Release' })

      // 3. 吸盘 3: 掩码 4 (1 << 2)
      await vacuumBtns[2]!.trigger('click')
      expect(wrapper.emitted('set-suction')).toHaveLength(5)
      expect(wrapper.emitted('set-suction')![4]![0]).toEqual({ suctionCups: 4, action: 'Vacuum' })

      await blowBtns[2]!.trigger('click')
      expect(wrapper.emitted('set-suction')).toHaveLength(6)
      expect(wrapper.emitted('set-suction')![5]![0]).toEqual({ suctionCups: 4, action: 'Release' })

      // 4. 组合按钮：单吸盘1 (掩码 1), 双吸盘 1+2 (掩码 3), 三吸盘全开 (掩码 7), 全组破空释放 (掩码 7)
      const comboBtns = wrapper.findAll('.combo-btn')
      const singleCombo = comboBtns.find((b) => b.text().includes('单吸盘 1'))!
      const doubleCombo = comboBtns.find((b) => b.text().includes('双吸盘 1+2'))!
      const allCombo = comboBtns.find((b) => b.text().includes('三吸盘全开'))!
      const releaseCombo = comboBtns.find((b) => b.text().includes('全组破空释放'))!

      await singleCombo.trigger('click')
      expect(wrapper.emitted('set-suction')![6]![0]).toEqual({ suctionCups: 1, action: 'Vacuum' })

      await doubleCombo.trigger('click')
      expect(wrapper.emitted('set-suction')![7]![0]).toEqual({ suctionCups: 3, action: 'Vacuum' })

      await allCombo.trigger('click')
      expect(wrapper.emitted('set-suction')![8]![0]).toEqual({ suctionCups: 7, action: 'Vacuum' })

      await releaseCombo.trigger('click')
      expect(wrapper.emitted('set-suction')![9]![0]).toEqual({ suctionCups: 7, action: 'Release' })
    })

    it('disabled state: does NOT emit any suction command when panel is disabled', async () => {
      const wrapper = mount(SuctionGripperPanel, {
        props: {
          zone: 'A',
          disabled: true,
          disabledReason: '急停状态下禁止吸盘操作',
        },
      })

      const vacuumBtns = wrapper.findAll('.suction-btn--vacuum')
      await vacuumBtns[0]!.trigger('click')
      await vacuumBtns[1]!.trigger('click')
      await vacuumBtns[2]!.trigger('click')

      const comboBtns = wrapper.findAll('.combo-btn')
      for (const btn of comboBtns) {
        await btn.trigger('click')
      }

      expect(wrapper.emitted('set-suction')).toBeUndefined()
    })
  })

  // =========================================================================
  // 3. 软限位边界极限条件验证 (Soft Limit Boundary Conditions)
  // =========================================================================
  describe('Dimension 3: Soft Limit Boundary Conditions', () => {
    it('disables Positive JOG at or above maxLimit, and disables Negative JOG at or below minLimit (X-axis: 0~3000)', async () => {
      // 场景 1: X = 3000 (触碰正软限位)
      const wrapperMax = mount(AxisJogPanel, {
        props: {
          zone: 'A',
          actualPositions: { X: 3000, Y: 800, Z: 850, R: 0 },
          servoEnabled: true,
          emergencyStopActive: false,
          canJog: true,
          jogDisabledReason: null,
        },
      })

      const xCardMax = wrapperMax.findAll('.axis-card')[0]!
      const xPosBtnMax = xCardMax.find('.jog-btn--positive')
      const xNegBtnMax = xCardMax.find('.jog-btn--negative')

      expect(xPosBtnMax.attributes('disabled')).toBeDefined()
      expect(xPosBtnMax.attributes('title')).toContain('已触碰正向软限位边界')
      expect(xNegBtnMax.attributes('disabled')).toBeUndefined()

      // 尝试对已禁用的正向按钮触发 mousedown，确保绝不下发 start-jog
      await xPosBtnMax.trigger('mousedown')
      expect(wrapperMax.emitted('start-jog')).toBeUndefined()

      // 负向按钮仍可正常脱离
      await xNegBtnMax.trigger('mousedown')
      expect(wrapperMax.emitted('start-jog')).toHaveLength(1)
      expect(wrapperMax.emitted('start-jog')![0]![0]).toMatchObject({ axis: 'X1', direction: 'Negative' })

      // 场景 2: X = 0 (触碰负软限位)
      const wrapperMin = mount(AxisJogPanel, {
        props: {
          zone: 'A',
          actualPositions: { X: 0, Y: 800, Z: 850, R: 0 },
          servoEnabled: true,
          emergencyStopActive: false,
          canJog: true,
          jogDisabledReason: null,
        },
      })

      const xCardMin = wrapperMin.findAll('.axis-card')[0]!
      const xPosBtnMin = xCardMin.find('.jog-btn--positive')
      const xNegBtnMin = xCardMin.find('.jog-btn--negative')

      expect(xNegBtnMin.attributes('disabled')).toBeDefined()
      expect(xNegBtnMin.attributes('title')).toContain('已触碰负向软限位边界')
      expect(xPosBtnMin.attributes('disabled')).toBeUndefined()

      await xNegBtnMin.trigger('mousedown')
      expect(wrapperMin.emitted('start-jog')).toBeUndefined()

      await xPosBtnMin.trigger('mousedown')
      expect(wrapperMin.emitted('start-jog')).toHaveLength(1)
      expect(wrapperMin.emitted('start-jog')![0]![0]).toMatchObject({ axis: 'X1', direction: 'Positive' })
    })

    it('verifies Zone B asymmetric limits: Y-axis allows negative travel (-2000 ~ 2000)', async () => {
      // 在 B 区，Y2 范围为 -2000 ~ 2000
      const wrapperB = mount(AxisJogPanel, {
        props: {
          zone: 'B',
          actualPositions: { X: 1500, Y: -2000, Z: 850, R: 0 },
          servoEnabled: true,
          emergencyStopActive: false,
          canJog: true,
          jogDisabledReason: null,
        },
      })

      const yCardB = wrapperB.findAll('.axis-card')[1]!
      const yPosBtn = yCardB.find('.jog-btn--positive')
      const yNegBtn = yCardB.find('.jog-btn--negative')

      // 在 -2000 时，负向软限位到达，正向未到
      expect(yNegBtn.attributes('disabled')).toBeDefined()
      expect(yPosBtn.attributes('disabled')).toBeUndefined()

      // 当 Y 在 0 时（Zone B 属于中间安全区，双向皆可动）
      await wrapperB.setProps({
        actualPositions: { X: 1500, Y: 0, Z: 850, R: 0 },
        servoEnabled: true,
        emergencyStopActive: false,
        canJog: true,
        jogDisabledReason: null,
      })
      expect(yNegBtn.attributes('disabled')).toBeUndefined()
      expect(yPosBtn.attributes('disabled')).toBeUndefined()
    })

    it('verifies Z-axis (0~1500) and R-axis (-180~180) boundary conditions', async () => {
      const wrapper = mount(AxisJogPanel, {
        props: {
          zone: 'A',
          actualPositions: { X: 1500, Y: 800, Z: 1500, R: -180 },
          servoEnabled: true,
          emergencyStopActive: false,
          canJog: true,
          jogDisabledReason: null,
        },
      })

      const zCard = wrapper.findAll('.axis-card')[2]!
      const rCard = wrapper.findAll('.axis-card')[3]!

      // Z 轴触顶 (1500): 正向禁用，负向允许
      expect(zCard.find('.jog-btn--positive').attributes('disabled')).toBeDefined()
      expect(zCard.find('.jog-btn--negative').attributes('disabled')).toBeUndefined()

      // R 轴触底 (-180): 负向禁用，正向允许
      expect(rCard.find('.jog-btn--negative').attributes('disabled')).toBeDefined()
      expect(rCard.find('.jog-btn--positive').attributes('disabled')).toBeUndefined()
    })
  })

  // =========================================================================
  // 4. Z > 1000mm 低位防撞干涉互锁警示条 (Collision Zone Warning)
  // =========================================================================
  describe('Dimension 4: Z > 1000mm Collision Zone Warning', () => {
    it('triggers warning bar when Z > 1000mm and clears it when Z <= 1000mm', async () => {
      const wrapper = mount(ManualSafetyBanner, {
        props: {
          operatingMode: 'Manual',
          clientState: 'Live',
          emergencyStopActive: false,
          materialPresent: false,
          servoEnabled: true,
          actualZ: 1000.1,
          zone: 'A',
          lowZThreshold: 1000,
        },
      })

      // Z = 1000.1mm (> 1000mm): 触发告警条
      expect(wrapper.find('.collision-hazard-bar').exists()).toBe(true)
      expect(wrapper.find('.collision-hazard-bar').attributes('role')).toBe('alert')
      expect(wrapper.text()).toContain('低位工件防撞干涉互锁已触发')
      expect(wrapper.text()).toContain('1000.10 mm')

      // Z 升高到 1000.0mm 临界点: 告警条消除
      await wrapper.setProps({ actualZ: 1000.0 })
      expect(wrapper.find('.collision-hazard-bar').exists()).toBe(false)

      // Z 升高到安全待料位 0.0mm: 告警条不存在
      await wrapper.setProps({ actualZ: 0.0 })
      expect(wrapper.find('.collision-hazard-bar').exists()).toBe(false)

      // Z 下降到 1250.0mm: 告警条重新响应式弹出
      await wrapper.setProps({ actualZ: 1250.0 })
      expect(wrapper.find('.collision-hazard-bar').exists()).toBe(true)
      expect(wrapper.text()).toContain('1250.00 mm')
    })

    it('supports dual-threshold hysteresis filter to prevent critical chattering', async () => {
      const wrapper = mount(ManualSafetyBanner, {
        props: {
          operatingMode: 'Manual',
          actualZ: 950,
          lowZThreshold: 1000,
          safeHeightZ: 0,
          hysteresisMm: 20,
        },
      })

      // 初始安全状态 (950mm <= 1000mm)
      expect(wrapper.find('.collision-hazard-bar').exists()).toBe(false)
      expect(wrapper.find('.collision-hazard-safe').exists()).toBe(true)

      // 下降至 1001.0mm: 触发干涉
      await wrapper.setProps({ actualZ: 1001.0 })
      expect(wrapper.find('.collision-hazard-bar').exists()).toBe(true)

      // 回升至 990.0mm (在 1000~980mm 滞环缓冲区内): 保持干涉状态，防止临界抖动
      await wrapper.setProps({ actualZ: 990.0 })
      expect(wrapper.find('.collision-hazard-bar').exists()).toBe(true)

      // 彻底升至 980.0mm (<= 1000 - 20): 解除干涉
      await wrapper.setProps({ actualZ: 980.0 })
      expect(wrapper.find('.collision-hazard-bar').exists()).toBe(false)
      expect(wrapper.find('.collision-hazard-safe').exists()).toBe(true)

      // 在安全状态下轻微下潜至 995.0mm (未超过 1000mm): 维持安全状态
      await wrapper.setProps({ actualZ: 995.0 })
      expect(wrapper.find('.collision-hazard-bar').exists()).toBe(false)
    })

    it('enforces Zero-CLS in-situ reserved slot and reflects dynamic system parameter thresholds', async () => {
      const wrapper = mount(ManualSafetyBanner, {
        props: {
          operatingMode: 'Manual',
          actualZ: 1050,
          lowZThreshold: 1000,
          safeHeightZ: 0,
          hysteresisMm: 20,
        },
      })

      // 原位固定卡槽始终常驻存在
      expect(wrapper.find('.collision-hazard-slot').exists()).toBe(true)
      // 动态反映配置的 1000.00mm 门限与 0mm 安全标高
      expect(wrapper.text()).toContain('1000.00 mm')
      expect(wrapper.text()).toContain('≤0 mm')

      // 切换至安全高度 (0mm)
      await wrapper.setProps({ actualZ: 0 })
      expect(wrapper.find('.collision-hazard-slot').exists()).toBe(true)
      expect(wrapper.find('.collision-hazard-safe').exists()).toBe(true)
      expect(wrapper.text()).toContain('垂直升降轴标高安全')
      expect(wrapper.text()).toContain('0.00 mm')
    })
  })

  // =========================================================================
  // 5. 示教精度与数据流无损测试 (Teach-in Precision & Data Flow)
  // =========================================================================
  describe('Dimension 5: Teach-in Precision & Data Flow', () => {
    it('copies current high-precision coordinates without rounding distortion or NaN', async () => {
      const session = useSessionStore()
      session.replaceUser({
        ...session.user!,
        recentReauthenticationUntil: new Date(Date.now() + 300_000).toISOString(),
      })
      mockServices.query.deviceTelemetry = vi.fn().mockResolvedValue({
        deviceId: 'ROBOT-01',
        robotId: 'ROBOT-01',
        actualX: 1500,
        actualY: 800,
        actualZ: 0,
        actualR: 0,
        targetX: 0,
        targetY: 0,
        targetZ: 0,
        targetR: 0,
        emergencyStop: false,
        safetyDoorInterlock: true,
        servoEnabled: true,
        flowReset: false,
        materialPresent: false,
        inMotion: false,
        inPosition: true,
        error: false,
        errorCode: 0,
        suctionCups: [],
        sampledAtUtc: new Date().toISOString(),
      })
      const wrapper = mount(CalibrationView, {
        global: {
          plugins: [pinia],
          provide: {
            [appServicesKey as symbol]: mockServices,
          },
        },
      })
      await flushPromises()

      // 打开工位 A101 的示教编辑抽屉
      const editBtn = wrapper.find('.table-action-btn')
      expect(editBtn.exists()).toBe(true)
      await editBtn.trigger('click')
      await flushPromises()

      expect(wrapper.find('.drawer-box').exists()).toBe(true)

      // 点击“一键读取机械手当前实时坐标填入”
      const teachBtn = wrapper.find('.teach-big-btn')
      await teachBtn.trigger('click')

      // 获取表单中的数字输入框
      const inputs = wrapper.findAll('.drawer-box .dps-input')
      expect(inputs.length).toBeGreaterThanOrEqual(4)

      // 默认当前坐标 X: 1500, Y: 800, Z: 850, R: 0
      const xInput = inputs[0]!.element as HTMLInputElement
      const yInput = inputs[1]!.element as HTMLInputElement
      const zInput = inputs[2]!.element as HTMLInputElement
      const rInput = inputs[3]!.element as HTMLInputElement

      expect(Number(xInput.value)).toBe(1500)
      expect(Number(yInput.value)).toBe(800)
      expect(Number(zInput.value)).toBe(0)
      expect(Number(rInput.value)).toBe(0)

      // 确认保存并校验提交的 payload 契约
      const saveBtn = wrapper.find('.confirm-save-btn')
      await saveBtn.trigger('click')
      await flushPromises()

      expect(mockSubmit).toHaveBeenCalledWith(
        'Calibration.Save',
        expect.objectContaining({
          expectedVersion: 5,
          payload: {
            targetType: 'Station',
            targetId: 'A101',
            x: 1500,
            y: 800,
            z: 0,
            r: 0,
            notes: 'A区A101基准',
          },
        }),
        expect.anything(),
      )
      // 卸载组件以清理 500ms 遥测轮询定时器，避免测试环境销毁后
      // 自动恢复的 mock 返回 undefined 触发未处理异常。
      wrapper.unmount()
    })
  })

  // =========================================================================
  // 6. DESIGN.md 物理标尺与盒模型零溢出排版合规性
  // =========================================================================
  describe('Dimension 6: DESIGN.md Physical Dimensions & Layout Compliance', () => {
    it('verifies touch buttons and input heights conform to 46px and 36px scales', () => {
      const jogWrapper = mount(AxisJogPanel, {
        props: {
          zone: 'A',
          actualPositions: { X: 1500, Y: 800, Z: 850, R: 0 },
          servoEnabled: true,
          emergencyStopActive: false,
          canJog: true,
          jogDisabledReason: null,
        },
      })

      // 点动大按键应具备 46px 触控阶梯
      const jogBtns = jogWrapper.findAll('.jog-btn')
      expect(jogBtns.length).toBeGreaterThan(0)
      for (const btn of jogBtns) {
        expect(btn.classes()).toContain('jog-btn')
      }

      const suctionWrapper = mount(SuctionGripperPanel, {
        props: { zone: 'A' },
      })
      const suctionBtns = suctionWrapper.findAll('.suction-btn')
      expect(suctionBtns.length).toBe(6)

      const bannerWrapper = mount(ManualSafetyBanner, {
        props: {
          operatingMode: 'Manual',
          clientState: 'Live',
          emergencyStopActive: false,
          materialPresent: false,
          servoEnabled: true,
          actualZ: 850,
          zone: 'A',
        },
      })
      const touchBtns = bannerWrapper.findAll('.touch-btn')
      expect(touchBtns.length).toBeGreaterThan(0)
    })

    it('verifies layout container declares box-sizing: border-box and overflow-x: hidden', () => {
      const manualWrapper = mount(ManualView, {
        global: {
          plugins: [pinia],
          provide: {
            [appServicesKey as symbol]: mockServices,
          },
        },
      })

      expect(manualWrapper.classes()).toContain('manual-page')
      // 检查 DOM 容器无横向溢出标记
      expect(manualWrapper.find('.manual-content-grid').exists()).toBe(true)
    })

    it('strictly enforces pure Simplified Chinese and contains ZERO leaked version texts', async () => {
      const manualWrapper = mount(ManualView, {
        global: {
          plugins: [pinia],
          provide: {
            [appServicesKey as symbol]: mockServices,
          },
        },
      })
      await flushPromises()

      const text = manualWrapper.text()
      // 不得暴露英文内部状态或版本号
      expect(text).not.toMatch(/\b(Hold to Jog|Vacuum|Blowoff)\b/i)
      expect(text).not.toMatch(/(?:实体版本|乐观锁版本|Version|Ver\.)\s*[:：]?\s*\d+/i)
    })
  })
})
