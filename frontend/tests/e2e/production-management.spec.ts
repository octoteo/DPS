import { expect, test, type Page } from '@playwright/test'

async function confirmStationAction(page: Page, title: string, reason: string) {
  const dialog = page.getByRole('dialog', { name: title })
  await dialog.getByLabel('操作原因').fill(reason)
  const password = dialog.locator('input[type="password"]')
  if (await password.isVisible()) await password.fill('模拟验证')
  await expect(page.getByRole('region', { name: '工控触控屏幕键盘' })).toBeVisible()
  await dialog.getByRole('button', { name: '确认提交命令' }).click()
  await expect(dialog).toBeHidden()
}

test('从侧栏打开生产管理', async ({ page }) => {
  await page.goto('/overview')
  await page.getByRole('link', { name: '生产管理', exact: true }).click()
  await expect(page).toHaveURL(/\/production$/)
  await expect(page.getByRole('heading', { name: '生产管理' })).toBeVisible()
})

test('登记扩展工位、确认空盘、开工、清线并查看托盘完工记录', async ({ page }) => {
  await page.goto('/production?touch=1')
  await expect(page.getByRole('heading', { name: '生产管理' })).toBeVisible()
  await expect(page.locator('.station-card').first()).toBeVisible()
  await page.evaluate(() => {
    const store = (
      window as unknown as {
        __dps_runtime_store__: { snapshot: { operatingMode: string } | null }
      }
    ).__dps_runtime_store__
    if (!store.snapshot) throw new Error('模拟运行状态未加载')
    store.snapshot.operatingMode = 'Manual'
  })

  await page.getByRole('button', { name: '新增扩展工位' }).click()
  const editor = page.getByRole('dialog', { name: '新增扩展工位' })
  await editor.getByLabel('工位号').fill('C101')
  await editor.getByLabel('工区', { exact: true }).fill('人工码垛区')
  await editor.getByRole('button', { name: '保存', exact: true }).click()
  await expect(editor).toBeHidden()
  await expect(page.locator('.station-card').filter({ hasText: 'C101' })).toContainText('未放盘')
  await page.getByRole('button', { name: '高密度列表' }).click()
  await page.getByRole('button', { name: 'C101', exact: true }).click()
  const drawer = page.getByRole('dialog', { name: '工位详情' })
  await expect(drawer).toContainText('未放盘')
  await expect(drawer.getByRole('button', { name: '指定成品开工' })).toHaveCount(0)
  const overflow = await drawer.evaluate(
    (element) =>
      document.documentElement.scrollWidth > document.documentElement.clientWidth ||
      element.scrollWidth > element.clientWidth,
  )
  expect(overflow).toBe(false)

  await drawer.getByRole('button', { name: '确认空盘就绪' }).click()
  await confirmStationAction(page, '确认空盘状态', '核对模拟空盘在位')
  await drawer.getByLabel('成品编码').fill('SIM-FG-001')
  await drawer.getByRole('button', { name: '指定成品开工' }).click()
  await expect(drawer.getByText('SIM-RCP-001', { exact: true })).toBeVisible()
  await expect(drawer.getByRole('cell', { name: '待码放', exact: true })).toBeVisible()
  await drawer.getByRole('button', { name: '申请出垛清线' }).click()
  await confirmStationAction(page, '申请出垛清线', '模拟提前结垛')
  await drawer.getByRole('button', { name: '确认托盘离位' }).click()
  await confirmStationAction(page, '确认托盘离位', '核对模拟托盘离位')
  await expect(drawer).toContainText('未放盘')
  await drawer.getByRole('button', { name: '关闭', exact: true }).click()

  await page.getByRole('link', { name: '报表', exact: true }).click()
  const report = page.getByRole('region', { name: '托盘完工记录' })
  await expect(report.getByRole('row').filter({ hasText: 'C101' })).toContainText('提前结垛')
})
