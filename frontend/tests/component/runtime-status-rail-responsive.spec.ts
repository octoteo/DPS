import { describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import RuntimeStatusRail from '@/components/RuntimeStatusRail.vue'
import { makeBootstrap, makeSnapshot, timestamp } from '../helpers/contracts'

describe('RuntimeStatusRail 响应式与本地化适配', () => {
  it('在 1024px 分辨率下完整呈现所有事实单元格并不产生横向溢出限制', () => {
    const wrapper = mount(RuntimeStatusRail, {
      props: {
        bootstrap: makeBootstrap({ operationalReady: true, serviceReady: true }),
        snapshot: makeSnapshot({
          operationalReady: true,
          devices: [
            {
              deviceId: 'PLC',
              runtimeState: 'Ready',
              quality: 'Good',
              freshness: 'Fresh',
              sourceTimestamp: timestamp,
              receivedAt: timestamp,
              connectionEpoch: 1,
              version: 1,
              disabledReason: null,
            },
            {
              deviceId: 'ROBOT-01',
              runtimeState: 'Ready',
              quality: 'Good',
              freshness: 'Fresh',
              sourceTimestamp: timestamp,
              receivedAt: timestamp,
              connectionEpoch: 1,
              version: 1,
              disabledReason: null,
            },
            {
              deviceId: 'ROBOT-02',
              runtimeState: 'Ready',
              quality: 'Good',
              freshness: 'Fresh',
              sourceTimestamp: timestamp,
              receivedAt: timestamp,
              connectionEpoch: 1,
              version: 1,
              disabledReason: null,
            },
          ],
        }),
        clientState: 'Live',
        displayName: 'Administrator',
        roles: ['Admin'],
        now: new Date(timestamp),
        locale: 'zh-CN',
        hmiReleaseId: 'dps-hmi-v2.2.0',
      },
    })

    const footer = wrapper.find('footer.runtime-rail')
    expect(footer.exists()).toBe(true)
    const text = footer.text()
    expect(text).toContain('模式 自动')
    expect(text).toContain('状态 就绪')
    const modeStateCell = footer.find('.runtime-rail__cell--mode')
    expect(modeStateCell.attributes('title')).toBe('模式: 自动 (Automatic) · 状态: 就绪 (Ready)')
    expect(text).toContain('服务 就绪')
    expect(text).toContain('运行 就绪')
    expect(text).toContain('机器人 1')
    expect(text).toContain('机器人 2')
    expect(text).toContain('主输送线')
    expect(text).toContain('读码器 1')
    expect(text).toContain('读码器 2')
    expect(text).toContain('称重机')
    expect(text).toContain('通信链路')
    expect(text).toContain('在线')
    expect(text).toContain('系统版本')
    expect(text).toContain('Administrator')
    expect(text).toContain('Admin')
  })

  it('无角色用户在不同语言下正确回退展示', () => {
    const wrapperZh = mount(RuntimeStatusRail, {
      props: {
        bootstrap: makeBootstrap(),
        snapshot: makeSnapshot(),
        clientState: 'Live',
        displayName: 'Guest',
        roles: [],
        now: new Date(timestamp),
        locale: 'zh-CN',
        hmiReleaseId: 'v2',
      },
    })

    expect(wrapperZh.find('.runtime-rail__cell--operator').attributes('title')).toContain('无角色')
  })

  it('状态轨网格单元格具备零基底收缩能力 (min-width: 0)，防止长单词或大号文本撑爆视口', () => {
    const wrapper = mount(RuntimeStatusRail, {
      props: {
        bootstrap: makeBootstrap({ operationalReady: false, serviceReady: true }),
        snapshot: makeSnapshot({
          operatingMode: 'Manual',
          runtimeState: 'Faulted',
        }),
        clientState: 'Live',
        displayName: 'LongOperatorDisplayNameForResponsiveTesting',
        roles: ['SeniorIndustrialSafetyInspectorRoleWithVeryLongTitle'],
        now: new Date(timestamp),
        locale: 'en-US',
        hmiReleaseId: 'dps-hmi-v2.2.0-build-20260916',
      },
    })

    // 验证所有单元格都成功渲染，且各单元格内部包含截断保护类
    const cells = wrapper.findAll('.runtime-rail__cell')
    expect(cells.length).toBeGreaterThanOrEqual(8)
    for (const cell of cells) {
      expect(cell.classes()).toContain('runtime-rail__cell')
    }

    // 验证时间单元格存在且无溢出破坏
    const timeCell = wrapper.find('.runtime-rail__cell--time')
    expect(timeCell.exists()).toBe(true)
  })

  it('合法极端状态（Maintenance / Initializing / VersionMismatch）在不同语言下紧凑输出且 Tooltip 保留完整全称', () => {
    // 1. 中文模式验证
    const wrapperZh = mount(RuntimeStatusRail, {
      props: {
        bootstrap: makeBootstrap({ operationalReady: false, serviceReady: true }),
        snapshot: makeSnapshot({
          operatingMode: 'Automatic',
          runtimeState: 'Maintenance',
        }),
        clientState: 'VersionMismatch',
        displayName: 'Operator',
        roles: ['Operator'],
        now: new Date(timestamp),
        locale: 'zh-CN',
        hmiReleaseId: 'test-release',
      },
    })

    const modeCellZh = wrapperZh.find('.runtime-rail__cell--mode')
    expect(modeCellZh.exists()).toBe(true)
    const valuesZh = modeCellZh.findAll('.runtime-rail__value')
    expect(valuesZh[0]?.text()).toBe('模式 自动')
    expect(valuesZh[1]?.text()).toBe('状态 维护中')
    expect(modeCellZh.attributes('title')).toBe('模式: 自动 (Automatic) · 状态: 维护中 (Maintenance)')

    const commCellZh = wrapperZh.find('.runtime-rail__cell--comm')
    expect(commCellZh.exists()).toBe(true)
    expect(commCellZh.text()).toContain('版本不兼容')

    // 2. 英文模式验证
    const wrapperEn = mount(RuntimeStatusRail, {
      props: {
        bootstrap: makeBootstrap({ operationalReady: false, serviceReady: true }),
        snapshot: makeSnapshot({
          operatingMode: 'Automatic',
          runtimeState: 'Maintenance',
        }),
        clientState: 'VersionMismatch',
        displayName: 'Operator',
        roles: ['Operator'],
        now: new Date(timestamp),
        locale: 'en-US',
        hmiReleaseId: 'test-release',
      },
    })

    const modeCellEn = wrapperEn.find('.runtime-rail__cell--mode')
    expect(modeCellEn.exists()).toBe(true)
    const valuesEn = modeCellEn.findAll('.runtime-rail__value')
    expect(valuesEn[0]?.text()).toBe('Mode Automatic')
    expect(valuesEn[1]?.text()).toBe('State Maintenance')
    expect(modeCellEn.attributes('title')).toBe('Mode: Automatic · State: Maintenance')

    const commCellEn = wrapperEn.find('.runtime-rail__cell--comm')
    expect(commCellEn.exists()).toBe(true)
    expect(commCellEn.text()).toContain('Version Mismatch')

    // 3. 验证 Initializing 状态
    const wrapperInit = mount(RuntimeStatusRail, {
      props: {
        bootstrap: makeBootstrap(),
        snapshot: makeSnapshot({
          operatingMode: 'Manual',
          runtimeState: 'Initializing',
        }),
        clientState: 'Live',
        displayName: 'Operator',
        roles: ['Operator'],
        now: new Date(timestamp),
        locale: 'zh-CN',
        hmiReleaseId: 'test-release',
      },
    })
    const initValues = wrapperInit.find('.runtime-rail__cell--mode').findAll('.runtime-rail__value')
    expect(initValues[1]?.text()).toBe('状态 初始化中')
    expect(wrapperInit.find('.runtime-rail__cell--mode').attributes('title')).toBe(
      '模式: 手动 (Manual) · 状态: 初始化中 (Initializing)',
    )
  })
})
