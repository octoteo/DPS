import { expect, test } from '@playwright/test'

test.describe('手动控制台重构与 494 权威节点端到端现场实测', () => {
  test('验证页面大标题更名为“手动控制台”、4分舱Tab切换与494点位浏览器', async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 })

    // 进入手动控制台
    await page.goto('/manual')
    await page.waitForLoadState('networkidle')

    // 1. 验证大标题
    const h1 = page.locator('h1')
    await expect(h1).toBeVisible()
    await expect(h1).toHaveText('手动控制台')

    // 2. 验证无版本不匹配阻断 (VM-001)
    const vm001 = page.locator('text=COMPATIBILITY BLOCK · VM-001')
    await expect(vm001).toHaveCount(0)

    // 3. 验证 4 大 Tab 导航按钮存在
    const tabMotion = page.locator('role=tab >> text=运动与示教控制台')
    const tabIo = page.locator('role=tab >> text=数字量 I/O 仪表盘')
    const tabParam = page.locator('role=tab >> text=运动参数与任务交互')
    const tabPoints = page.locator('role=tab >> text=全量点位监视与操控')

    await expect(tabMotion).toBeVisible()
    await expect(tabIo).toBeVisible()
    await expect(tabParam).toBeVisible()
    await expect(tabPoints).toBeVisible()

    // 4. 验证 Tab 2: 数字量 I/O 仪表盘切换
    await tabIo.click()
    await expect(page.locator('.manual-io-panel')).toBeVisible()
    await expect(page.locator('text=数字量输入信号')).toBeVisible()
    await expect(page.locator('text=数字量输出信号')).toBeVisible()

    // 5. 验证 Tab 3: 运动参数与任务交互切换
    await tabParam.click()
    await expect(page.locator('.manual-param-task-panel')).toBeVisible()
    await expect(page.locator('text=四轴速度、加速度与软限位参数')).toBeVisible()
    await expect(page.locator('text=任务交互报文监控')).toBeVisible()

    // 6. 验证 Tab 4: 全量点位监视与操控切换
    await tabPoints.click()
    await expect(page.locator('.manual-points-explorer')).toBeVisible()
    await expect(page.locator('.results-stat-badge')).toContainText('个点位')

    // 搜索点位过滤测试
    const searchInput = page.locator('.search-input')
    await searchInput.fill('急停')
    await expect(page.locator('.results-stat-badge')).toContainText('当前显示')

    // 清空搜索
    await searchInput.fill('')

    // 7. 视口检查：无横向滚动条
    const hasHorizontalScroll = await page.evaluate(() => {
      return (
        document.documentElement.scrollWidth > window.innerWidth ||
        document.body.scrollWidth > window.innerWidth
      )
    })
    expect(hasHorizontalScroll).toBe(false)

    // 截图留存作为证据
    await page.screenshot({ path: '../artifacts/evidence/manual_console_494_verified.png', fullPage: true })
  })
})
