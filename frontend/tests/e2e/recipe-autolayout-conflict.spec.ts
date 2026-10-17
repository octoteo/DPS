import { expect, test } from '@playwright/test'

test('配方物料变更引发干涉后，一键推荐排布能自适应生成合规方案并消除横幅', async ({ page }) => {
  await page.goto('/recipes')

  // 初始化 runtime store 处于维护模式允许编辑
  await page.evaluate(() => {
    const store = (
      window as unknown as {
        __dps_runtime_store__: {
          snapshot: { operatingMode: string; runtimeState: string } | null
          bootstrap: { runtimeState: string } | null
        }
      }
    ).__dps_runtime_store__
    if (store.snapshot && store.bootstrap) {
      store.snapshot.operatingMode = 'Manual'
      store.snapshot.runtimeState = 'Maintenance'
      store.bootstrap.runtimeState = 'Maintenance'
    }
  })

  // 1. 应用预设模板 RCP-BASE-B (九箱)
  await page.getByRole('button', { name: /预设模板/ }).click()
  await page
    .locator('.template-card')
    .filter({ hasText: 'RCP-BASE-B' })
    .getByRole('button', { name: '应用并载入工作区', exact: true })
    .click()

  // 2. 将包装纸箱规格切换为包含 SIM-PKG-001 (450×320×260) 的大尺寸物料
  const pkgSelect = page.locator('.section-card select').nth(1)
  const optionValue = await pkgSelect.evaluate((select: HTMLSelectElement) => {
    const opt = Array.from(select.options).find(
      (o) => o.text.includes('SIM-PKG-001') || o.text.includes('450'),
    )
    return opt ? opt.value : null
  })
  expect(optionValue).toBeTruthy()
  if (optionValue) {
    await pkgSelect.selectOption(optionValue)
  }

  // 3. 检查是否出现干涉横幅 (防呆报警生效)
  const banner = page.locator('.material-conflict-banner')
  await expect(banner).toBeVisible()

  // 4. 点击【一键推荐排布】
  const autoFixBtn = banner.getByRole('button', { name: '一键推荐排布' })
  await autoFixBtn.click()

  // 5. 验证：一键推荐排布后，干涉消除，黄色预警横幅自动消失
  await expect(banner).not.toBeVisible()

  // 6. 验证：画布上的箱数正确求解为当前物理极限 9 箱，且无任何重叠箱
  const boxes = page.locator('rect.recipe-box')
  await expect(boxes).toHaveCount(9)
  const overlappingBoxes = page.locator('rect.recipe-box.overlapping')
  await expect(overlappingBoxes).toHaveCount(0)
})
