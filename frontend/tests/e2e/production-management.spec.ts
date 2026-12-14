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
  // 页面只承载业务单据：不应出现工位监控入口与视图切换胶囊
  await expect(page.getByRole('button', { name: '工位实时监控' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: '新建码垛单据' })).toBeVisible()
})

test('选中托盘管理数据开单、生成单据编号、清线后单据永久留存并校验视口无溢出', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 800 })
  await page.goto('/production?touch=1')
  await expect(page.getByRole('heading', { name: '生产管理' })).toBeVisible()

  // 模拟器状态只存在内存，page.reload() 会把工位与 runtime store 全部重建。
  // 因此顺序必须是：先 reload 拿到干净初始态 → 再一次性注入 operatingMode 与空盘就绪，
  // 否则预置事实会被刷新吞掉（曾导致「工位下拉里没有 A101」的假故障）。
  await page.reload({ waitUntil: 'networkidle' })
  await expect(page.getByRole('heading', { name: '生产管理' })).toBeVisible()

  // 工位监控界面已从生产管理页移除：本页只承载业务单据，工位物理状态由现场维护。
  // 此处经受控 Command 通道预置 A101 空盘就绪，模拟"现场已放空托盘"的事实。
  //
  // 注意 submit 签名为 (commandType, request)：路线 A 后 Command 通道统一按命令类型路由，
  // 旧的双参数合写法已不再支持（会因读不到 request.commandId 而抛错）。
  await page.evaluate(async () => {
    const store = (
      window as unknown as {
        __dps_runtime_store__: { snapshot: { operatingMode: string } | null }
      }
    ).__dps_runtime_store__
    if (!store.snapshot) throw new Error('模拟运行状态未加载')
    // Automatic 下 startGate 禁止人工开单，会直接把「新建码垛单据」置为禁用。
    store.snapshot.operatingMode = 'Manual'

    const services = (
      window as unknown as {
        __dps_services__?: {
          commands: {
            submit: (commandType: string, request: unknown) => Promise<unknown>
            get: (commandId: string) => Promise<{ state: string }>
          }
          query: { palletStations: () => Promise<{ palletStationId: string; stateVersion: number }[]> }
        }
      }
    ).__dps_services__
    if (!services) throw new Error('模拟服务未暴露到 window.__dps_services__')
    const list = await services.query.palletStations()
    const target = list.find((item) => item.palletStationId === 'A101')
    if (!target) throw new Error('模拟工位 A101 不存在')
    const commandId = crypto.randomUUID()
    await services.commands.submit('Station.SetPalletPresence', {
      commandId,
      expectedVersion: target.stateVersion,
      reason: '模拟现场已放空托盘',
      clientTimestamp: new Date().toISOString(),
      payload: { palletStationId: 'A101', isPalletPresent: true },
    })
    for (let attempt = 0; attempt < 100; attempt++) {
      const status = await services.commands.get(commandId)
      if (status.state === 'Completed') return
      if (status.state === 'Failed' || status.state === 'Unknown') {
        throw new Error(`预置空盘就绪失败：${status.state}`)
      }
      await new Promise((resolve) => setTimeout(resolve, 20))
    }
    throw new Error('预置空盘就绪超时')
  })

  // 不在此处再次 reload：模拟器状态仅存内存，刷新会把刚提交的「空盘就绪」重新清空。
  // 工位列表刷新由页面自身的查询完成（预置后临时切页再回页会丢弃状态，故直接断言）。

  // 校验 1024px 视口下台账筛选控件盒模型（36px±2px，零横向溢出）
  await page.setViewportSize({ width: 1024, height: 768 })
  const ordersLayout = await page.evaluate(() => {
    const dateInput = document.querySelector<HTMLInputElement>('input[type="date"]')
    const select = document.querySelector<HTMLSelectElement>('.filter-card select')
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

  // 路线 A：弹窗已不再出现托盘下拉，托盘由工位绑定关系带出（选工位即带出）。
  // 若仍存在托盘下拉，说明路线 A 被回退，此处会直接失败。
  await expect(createDialog.getByLabel('选择托盘（托盘管理）')).toHaveCount(0)

  await createDialog.getByLabel('放置工位（空盘就绪）').selectOption('A101')

  // 成品已改为可搜索下拉：输入即过滤，且只允许选中候选项。
  const materialInput = createDialog.getByLabel('成品物料')
  await materialInput.fill('SIM-FG-001')
  await createDialog
    .getByRole('option', { name: /SIM-FG-001/ })
    .first()
    .click()

  await createDialog.getByRole('button', { name: '确认开单并开工' }).click()
  await expect(createDialog).toBeHidden()

  // 4. 台账中展示自动生成的单据编号 POyyyyMMddxxxx 与 PLT-1210
  const docButton = page
    .locator('table button')
    .filter({ hasText: /^PO\d{12}$/ })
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
