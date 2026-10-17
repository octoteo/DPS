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

test('交错层视图下排布主从自动同步，从交错层切回单层后无孤儿图层残留可正常提交发布', async ({ page }) => {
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

  // 1. 点击新建配方
  await page.getByRole('button', { name: '新建配方', exact: true }).click()

  // 2. 选择基础物料与规格
  const pkgSelect = page.getByRole('combobox', { name: /包装纸箱规格/ })
  await expect(pkgSelect).toBeEnabled()
  const pkgOption = await pkgSelect.evaluate((select: HTMLSelectElement) => {
    const opt = Array.from(select.options).find(
      (o) => o.text.includes('SIM-PKG-001') || o.text.includes('450'),
    )
    return opt ? opt.value : null
  })
  if (pkgOption) {
    await pkgSelect.selectOption(pkgOption)
  }

  // 3. 将层排布规则设置为【奇偶层交替】
  const layerRuleSelect = page.locator('select[aria-label="Layer Rule"]')
  await expect(layerRuleSelect).toBeVisible()
  await layerRuleSelect.selectOption('Alternating')

  // 增加层数至 2 层以展示交错层标签页
  await page.getByRole('button', { name: '+ 增加层', exact: true }).click()

  // 4. 切换到交错层（L2，即 ALTERNATE）
  const layerTabs = page.locator('.layer-tab')
  await expect(layerTabs).toHaveCount(2)
  await layerTabs.nth(1).click() // 切换到第 2 层 (交错层)
  await expect(layerTabs.nth(1)).toHaveClass(/active/)

  // 5. 在交错层视图下点击右侧检视面板中的【智能求解】
  const autoLayoutBtn = page.getByRole('button', { name: /智能求解/ })
  await expect(autoLayoutBtn).toBeVisible()
  await autoLayoutBtn.click()

  // 6. 验证：候选排布方案卡片出现并应用
  const candidateCards = page.locator('.candidate-btn')
  await expect(candidateCards.first()).toBeVisible()
  await candidateCards.first().click()

  // 7. 验证：主图层与交错图层均已同步获得箱位且无重叠干涉
  const boxes = page.locator('rect.recipe-box')
  await expect(boxes).toHaveCount(8)
  const overlappingBoxes = page.locator('rect.recipe-box.overlapping')
  await expect(overlappingBoxes).toHaveCount(0)

  // 切换回主层 L1，验证主层同样成功更新为 8 箱且无重叠
  await layerTabs.nth(0).click()
  await expect(boxes).toHaveCount(8)
  await expect(overlappingBoxes).toHaveCount(0)

  // 8. 将层排布规则切回【单层重复】(SinglePatternRepeat)
  await layerRuleSelect.selectOption('SinglePatternRepeat')

  // 9. 验证：孤儿图层被清理，仅保留单主图层，无残留图层冲突
  const banner = page.locator('.material-conflict-banner')
  await expect(banner).not.toBeVisible()

  // 10. 验证发布校验状态正常通过（无孤儿图层阻断死锁）
  const validationStatus = page.locator('.validation-status-badge')
  await expect(validationStatus).toBeVisible()
  await expect(validationStatus).not.toContainText('存在阻断项')
})
