import { expect, test } from '@playwright/test'

test('配方画布：真实比例、原点无遮挡、拖拽往返和共享层选择', async ({ page }, testInfo) => {
  await page.goto('/recipes')
  await expect(page.getByRole('button', { name: '新建配方', exact: true })).toBeVisible()
  await page.evaluate(() => {
    const store = (
      window as unknown as {
        __dps_runtime_store__: {
          snapshot: { operatingMode: string; runtimeState: string } | null
          bootstrap: { runtimeState: string } | null
        }
      }
    ).__dps_runtime_store__
    if (!store.snapshot || !store.bootstrap) throw new Error('模拟运行状态未加载')
    store.snapshot.operatingMode = 'Manual'
    store.snapshot.runtimeState = 'Maintenance'
    store.bootstrap.runtimeState = 'Maintenance'
  })
  await page.getByRole('button', { name: '新建配方', exact: true }).click()
  await page.getByRole('button', { name: '+ 添加纸箱', exact: true }).click()
  const svg = page.locator('.pallet-svg-canvas')
  const box = svg.locator('rect.recipe-box').first()
  await expect(box).toBeVisible()
  const metrics = await svg.evaluate((element) => {
    const svg = element as SVGSVGElement
    const box = svg.querySelector('rect.recipe-box')
    const label = svg.querySelector('.coordinate-overlay text')
    const matrix = svg.getScreenCTM()
    const title = svg.querySelector('.box-render-item title')?.textContent
    if (!box || !label || !matrix || !title) throw new Error('画布几何缺失')
    const rect = box.getBoundingClientRect()
    const origin = label.getBoundingClientRect()
    return {
      ratio: rect.width / rect.height,
      overlap:
        rect.left < origin.right &&
        rect.right > origin.left &&
        rect.top < origin.bottom &&
        rect.bottom > origin.top,
      scale: matrix.a,
      x: rect.left + rect.width / 2,
      y: rect.top + rect.height / 2,
      title,
    }
  })
  expect(metrics.ratio).toBeCloseTo(693 / 455, 3)
  expect(metrics.overlap).toBe(false)
  const initial = /坐标: \(([-\d.]+), ([-\d.]+)\)/.exec(metrics.title)
  if (!initial) throw new Error('箱位坐标缺失')
  await page.mouse.move(metrics.x, metrics.y)
  await page.mouse.down()
  await page.mouse.move(metrics.x + 25 * metrics.scale, metrics.y - 10 * metrics.scale, { steps: 5 })
  await page.mouse.up()
  const snappedX = Math.round((Number(initial[1]) + 75) / 10) * 10
  const snappedY = Math.round((Number(initial[2]) + 30) / 10) * 10
  await expect(svg.locator('.box-render-item title').first()).toContainText(
    `坐标: (${String(snappedX)}, ${String(snappedY)})`,
  )
  await page.getByRole('button', { name: '+ 增加层', exact: true }).click()
  const layers = page.locator('.layer-tab')
  await layers.nth(1).click()
  await expect(page.locator('.layer-tab.active')).toHaveCount(1)
  await expect(layers.nth(1)).toHaveClass(/active/)
  await expect(layers.nth(1)).toContainText('主层')
  await expect(page.locator('.shared-pattern-note')).toContainText('第 1、2 层')
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
  await page.getByRole('button', { name: /预设模板/ }).click()
  await page
    .locator('.template-card')
    .filter({ hasText: 'RCP-BASE-A' })
    .getByRole('button', { name: '应用并载入工作区', exact: true })
    .click()
  await expect(svg.locator('rect.recipe-box')).toHaveCount(6)
  await expect(page.locator('.layer-tab')).toHaveCount(5)
  await expect(page.locator('.layer-tab.active')).toHaveCount(1)
  await expect(page.locator('.layer-tab.active')).toContainText('L1')
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
  const panels = await page.locator('.recipe-workspace').evaluate((workspace) => {
    const bounds = workspace.getBoundingClientRect()
    return Array.from(workspace.children).map((panel) => {
      const rect = panel.getBoundingClientRect()
      return {
        className: panel.className,
        left: rect.left - bounds.left,
        right: rect.right - bounds.right,
        overflow: panel.scrollWidth - panel.clientWidth,
      }
    })
  })
  expect(panels).toHaveLength(3)
  for (const panel of panels) {
    expect(panel.left, panel.className).toBeGreaterThanOrEqual(0)
    expect(panel.right, panel.className).toBeLessThanOrEqual(0)
    expect(panel.overflow, panel.className).toBe(0)
  }
  await expect(page.locator('.gap-spec')).toHaveText('工艺间隙下限：待现场确认')
  await page.screenshot({ path: testInfo.outputPath('recipe-base-a.png'), fullPage: true })
  const compact = page.locator('.recipe-inspector .numeric-input--compact .numeric-input__control').first()
  await compact.scrollIntoViewIfNeeded()
  await expect(compact).toBeVisible()
  expect(await compact.evaluate((element) => element.getBoundingClientRect().height)).toBe(36)
  const select = page.locator('.recipe-inspector .form-field select').first()
  expect(await select.evaluate((element) => element.getBoundingClientRect().height)).toBe(36)
  await expect(page.locator('.validation-status-badge')).toHaveText('待服务端校验')
  await page.screenshot({ path: testInfo.outputPath('recipe-inspector.png'), fullPage: true })
})
