import { expect, test, type Page } from '@playwright/test'

async function confirmStationAction(page: Page, title: string, reason: string) {
  const dialog = page.getByRole('dialog', { name: title })
  await dialog.getByLabel('操作原因').fill(reason)
  const password = dialog.locator('input[type="password"]')
  if (await password.isVisible()) await password.fill('模拟验证')
  await expect(page.getByRole('region', { name: '工控触控屏幕键盘' })).toBeVisible()
  await dialog.locator('header').click()
  await expect(page.getByRole('region', { name: '工控触控屏幕键盘' })).toBeHidden()
  await dialog.getByRole('button', { name: '确认提交命令' }).click()
  await expect(dialog).toBeHidden()
}

test('从侧栏打开生产管理', async ({ page }) => {
  await page.goto('/overview')
  await page.getByRole('link', { name: '生产管理', exact: true }).click()
  await expect(page).toHaveURL(/\/production$/)
  await expect(page.getByRole('heading', { name: '生产管理' })).toBeVisible()
  await expect(page.getByRole('button', { name: '码垛单据台账' })).toHaveAttribute('aria-pressed', 'true')
})

test('选中托盘管理数据开单、生成单据编号、清线后单据永久留存并校验视口无溢出', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 800 })
  await page.goto('/production?touch=1')
  await expect(page.getByRole('heading', { name: '生产管理' })).toBeVisible()
  await page.evaluate(() => {
    const store = (
      window as unknown as {
        __dps_runtime_store__: { snapshot: { operatingMode: string } | null }
      }
    ).__dps_runtime_store__
    if (!store.snapshot) throw new Error('模拟运行状态未加载')
    store.snapshot.operatingMode = 'Manual'
  })

  // 1. 切换到工位实时监控，登记扩展工位 C101 并关联托盘管理中的启用托盘 PLT-1210
  await page.getByRole('button', { name: '工位实时监控' }).click()
  await expect(page.locator('.station-card').first()).toBeVisible()
  await page.getByRole('button', { name: '新增扩展工位' }).click()
  const editor = page.getByRole('dialog', { name: '新增扩展工位' })
  await editor.getByLabel('工位号').fill('C101')
  await editor.getByLabel('工区', { exact: true }).fill('人工码垛区')
  await editor.getByLabel('默认关联托盘（托盘管理）').selectOption('00000000-0000-0000-0000-000000000299')
  await editor.getByRole('button', { name: '保存', exact: true }).click()
  await expect(editor).toBeHidden()
  await expect(page.locator('.station-card').filter({ hasText: 'C101' })).toContainText('PLT-1210')

  // 2. 在工位详情确认空盘就绪，检查 1024px 视口无横向滚动条
  await page.setViewportSize({ width: 1024, height: 768 })
  await page.getByRole('button', { name: '高密度列表' }).click()
  await page.getByRole('button', { name: 'C101', exact: true }).click()
  const drawer = page.getByRole('dialog', { name: '工位详情' })
  await expect(drawer).toContainText('未放盘')
  const overflow = await drawer.evaluate(
    (element) =>
      document.documentElement.scrollWidth > document.documentElement.clientWidth ||
      element.scrollWidth > element.clientWidth,
  )
  expect(overflow).toBe(false)

  await drawer.getByRole('button', { name: '确认空盘就绪' }).click()
  await confirmStationAction(page, '确认空盘状态', '核对模拟空盘在位')
  await drawer.getByRole('button', { name: '关闭' }).click()

  // 3. 回到码垛单据台账，验证 1024px 视口下主台账与筛选控件盒模型（36px±2px，零横向溢出），并新建单据
  await page.getByRole('button', { name: '码垛单据台账' }).click()
  const ordersLayout = await page.evaluate(() => {
    const dateInput = document.querySelector<HTMLInputElement>('input[type="date"]')
    const select = document.querySelector<HTMLSelectElement>('.production-toolbar select')
    return {
      overflow: document.documentElement.scrollWidth > document.documentElement.clientWidth,
      dateHeight: dateInput?.getBoundingClientRect().height ?? 0,
      selectHeight: select?.getBoundingClientRect().height ?? 0,
    }
  })
  expect(ordersLayout.overflow).toBe(false)
  expect(ordersLayout.dateHeight).toBeGreaterThanOrEqual(34)
  expect(ordersLayout.dateHeight).toBeLessThanOrEqual(38)
  expect(ordersLayout.selectHeight).toBeGreaterThanOrEqual(34)
  expect(ordersLayout.selectHeight).toBeLessThanOrEqual(38)

  await page.getByRole('button', { name: '新建码垛单据' }).click()
  const createDialog = page.getByRole('dialog', { name: '新建码垛单据' })
  await createDialog.getByLabel('选择托盘（托盘管理）').selectOption('00000000-0000-0000-0000-000000000299')
  await createDialog.getByLabel('放置工位（空盘就绪）').selectOption('C101')
  await createDialog.getByLabel('成品物料编码').fill('SIM-FG-001')
  await createDialog.getByRole('button', { name: '确认开单并开工' }).click()
  await expect(createDialog).toBeHidden()

  // 4. 台账中展示自动生成的单据编号 PRD-YYYYMMDD-xxxx 与 PLT-1210
  const docButton = page
    .locator('table button')
    .filter({ hasText: /^PRD-\d{8}-\d{4}$/ })
    .first()
  await expect(docButton).toBeVisible()
  const docNo = (await docButton.textContent())?.trim() ?? ''
  await expect(page.locator('table')).toContainText('PLT-1210')

  // 5. 打开单据详情抽屉，确认层排布并执行清线离位
  await docButton.click()
  const orderDrawer = page.getByRole('dialog', { name: '生产单据详情' })
  await expect(orderDrawer).toContainText(docNo)
  await expect(orderDrawer).toContainText('PLT-1210')
  await expect(orderDrawer).toContainText('SIM-RCP-001')
  await expect(orderDrawer.getByRole('cell', { name: '待码放', exact: true })).toBeVisible()

  await orderDrawer.getByRole('button', { name: '申请出垛清线' }).click()
  await confirmStationAction(page, '申请出垛清线', '模拟提前结垛')
  await orderDrawer.getByRole('button', { name: '确认托盘离位' }).click()
  await confirmStationAction(page, '确认托盘离位', '模拟叉车移走托盘')
  await orderDrawer.getByRole('button', { name: '关闭' }).click()

  // 6. 验证清线完成后该单据在生产管理台账中依然永久保留且状态变为提前结垛
  await expect(page.locator('table')).toContainText(docNo)
  await expect(page.locator('table')).toContainText('提前结垛')
})
