import { expect, test } from '@playwright/test'

/**
 * 本次改动的专项 UI 验证（不依赖既有清线流程约定）：
 *
 * 覆盖点：
 * 1. 新建码垛单据弹窗不再出现托盘下拉（路线 A：托盘由工位绑定带出）；
 * 2. 成品改为可搜索下拉，输入即过滤，且只允许选中候选；
 * 3. 1024×768 与 1280×800 双视口零横向溢出，表单控件保持 36px 高度阶梯；
 * 4. 弹窗内不出现任何内部技术 Version 字样。
 *
 * 说明：本用例不执行提交，仅验证表单交互与布局。开工成功的端到端链路由
 * production-management.spec.ts 覆盖（该用例断言单据编号生成）。
 */
test('新建码垛单据表单：无托盘下拉、成品可搜索、双视口零溢出', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 800 })
  await page.goto('/production?touch=1')
  await expect(page.getByRole('heading', { name: '生产管理' })).toBeVisible()

  // 预置 A101 空盘就绪，使工位下拉可用
  await page.evaluate(async () => {
    const services = (
      window as unknown as {
        __dps_services__?: {
          commands: { submit: (commandType: string, request: unknown) => Promise<unknown> }
          query: { palletStations: () => Promise<{ palletStationId: string; stateVersion: number }[]> }
        }
      }
    ).__dps_services__
    if (!services) throw new Error('模拟服务未暴露到 window.__dps_services__')
    const list = await services.query.palletStations()
    const target = list.find((item) => item.palletStationId === 'A101')
    if (!target) throw new Error('模拟工位 A101 不存在')
    await services.commands.submit('Station.SetPalletPresence', {
      commandId: crypto.randomUUID(),
      payload: { palletStationId: 'A101', isPalletPresent: true },
      clientTimestamp: new Date().toISOString(),
      expectedVersion: target.stateVersion,
    })
  })
  await page.reload({ waitUntil: 'networkidle' })

  // reload 后切 Manual，解锁「新建码垛单据」
  await page.evaluate(() => {
    const store = (
      window as unknown as {
        __dps_runtime_store__: { snapshot: { operatingMode: string } | null }
      }
    ).__dps_runtime_store__
    if (!store.snapshot) throw new Error('模拟运行状态未加载')
    store.snapshot.operatingMode = 'Manual'
  })
  await expect(page.getByRole('button', { name: '新建码垛单据' })).toBeEnabled()
  await page.getByRole('button', { name: '新建码垛单据' }).click()

  const dialog = page.getByRole('dialog', { name: '新建码垛单据' })
  await expect(dialog).toBeVisible()

  // 1. 托盘下拉必须已移除（路线 A）
  await expect(dialog.getByLabel('选择托盘（托盘管理）')).toHaveCount(0)
  await expect(dialog.locator('select')).toHaveCount(1)

  // 2. 成品为可搜索下拉：输入即过滤
  const materialInput = dialog.getByRole('combobox', { name: '成品物料' })
  await expect(materialInput).toBeVisible()
  await materialInput.click()
  await materialInput.fill('SIM-FG')

  const options = dialog.locator('.searchable-select__option')
  await expect(options.first()).toBeVisible()
  const optionText = (await options.first().textContent()) ?? ''
  expect(optionText).toContain('SIM-FG-001')

  // 只允许选中候选：点击后输入框回显标签
  await options.first().click()
  await expect(materialInput).toHaveValue(/SIM-FG-001/)

  // 3. 双视口布局校验
  for (const viewport of [
    { width: 1280, height: 800 },
    { width: 1024, height: 768 },
  ]) {
    await page.setViewportSize(viewport)
    const metrics = await page.evaluate(() => {
      const form = document.querySelector('.station-editor')
      const select = form?.querySelector('select')
      const input = form?.querySelector('.searchable-select__input')
      return {
        overflow: document.documentElement.scrollWidth > document.documentElement.clientWidth,
        selectHeight: select?.getBoundingClientRect().height ?? 0,
        inputHeight: input?.getBoundingClientRect().height ?? 0,
      }
    })
    expect(metrics.overflow, `${String(viewport.width)}px 视口出现横向溢出`).toBe(false)
    // DESIGN.md §4.3：同行控件统一 36px 高度阶梯
    expect(metrics.selectHeight).toBeGreaterThanOrEqual(34)
    expect(metrics.selectHeight).toBeLessThanOrEqual(38)
    expect(metrics.inputHeight).toBeGreaterThanOrEqual(34)
    expect(metrics.inputHeight).toBeLessThanOrEqual(38)
  }

  // 4. 不得向操作员暴露内部技术 Version
  const dialogText = (await dialog.textContent()) ?? ''
  expect(dialogText).not.toMatch(/stateVersion|state_version|版本号\s*[:：]\s*\d+/i)
})
