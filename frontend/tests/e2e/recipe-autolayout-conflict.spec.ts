import { expect, test } from '@playwright/test'

test('配方物料变更引发干涉后，一键推荐排布能自适应生成合规方案并消除横幅', async ({ page }) => {
  await page.goto('/recipes')
  await expect(page.getByRole('button', { name: '新建配方', exact: true })).toBeVisible()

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
    if (store?.snapshot && store?.bootstrap) {
      store.snapshot.operatingMode = 'Manual'
      store.snapshot.runtimeState = 'Maintenance'
      store.bootstrap.runtimeState = 'Maintenance'
    }
  })

  // 1. 点击新建配方重置为干净的草稿环境
  await page.getByRole('button', { name: '新建配方', exact: true }).click()

  // 2. 应用预设模板 RCP-BASE-B (九箱)
  await page.getByRole('button', { name: /预设模板/ }).click()
  const templateModal = page.locator('.template-dialog-backdrop')
  await expect(templateModal).toBeVisible()
  const rcpBCard = templateModal.locator('.template-card').filter({ hasText: 'RCP-BASE-B' })
  await expect(rcpBCard).toBeVisible()
  await rcpBCard.getByRole('button', { name: '应用并载入工作区', exact: true }).click()
  await expect(templateModal).not.toBeVisible()

  // 3. 将包装纸箱规格切换为包含 SIM-PKG-001 (450×320×260) 的大尺寸物料
  const pkgSelect = page.getByRole('combobox', { name: /包装纸箱规格/ })
  await expect(pkgSelect).toBeEnabled()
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

  // 4. 检查是否出现干涉横幅 (防呆报警生效)
  const banner = page.locator('.material-conflict-banner')
  await expect(banner).toBeVisible()

  // 5. 点击【一键推荐排布】
  const autoFixBtn = banner.getByRole('button', { name: '一键推荐排布' })
  await autoFixBtn.click()

  // 6. 验证：一键推荐排布后，干涉消除，黄色预警横幅自动消失
  await expect(banner).not.toBeVisible()

  // 7. 验证：首选方案优先应用 0 缺陷 100% 标签全朝外方案 (8 箱纵向矩阵)
  const boxes = page.locator('rect.recipe-box')
  await expect(boxes).toHaveCount(8)
  const overlappingBoxes = page.locator('rect.recipe-box.overlapping')
  await expect(overlappingBoxes).toHaveCount(0)

  // 8. 验证：右侧备选卡片包含 9 箱标准横向矩阵，点击后可自主切换为高装载率排布
  const grid0Card = page.locator('.candidate-btn').filter({ hasText: '标准横向矩阵' })
  await expect(grid0Card).toBeVisible()
  await grid0Card.scrollIntoViewIfNeeded()
  await grid0Card.click()
  await expect(boxes).toHaveCount(9)
})
