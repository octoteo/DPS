import { test, expect } from '@playwright/test'

test.describe('系统管理概览控制台 (System Overview Cockpit) 真实视口与盒模型验证', () => {
  test('在 1280x800 工控主流视口下验证可观测性指标、模块矩阵与无横向滚动条', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 800 })
    await page.goto('/system/system-info')

    // 1. 验证主标题与页面可访问性
    const title = page.locator('.page-title')
    await expect(title).toBeVisible()
    await expect(title).toHaveText('系统管理概览')

    // 2. 验证同态发布胶囊
    const releaseStrip = page.locator('.release-homomorphism-strip')
    await expect(releaseStrip).toBeVisible()
    await expect(releaseStrip).toContainText('系统版本')
    await expect(releaseStrip).toContainText('接口契约')

    // 3. 验证 5 大边缘可观测性指标卡片
    const kpiCards = page.locator('.observability-kpi-grid .kpi-card')
    await expect(kpiCards).toHaveCount(5)
    await expect(kpiCards.nth(0)).toContainText('运行模式与安全门禁')
    await expect(kpiCards.nth(1)).toContainText('嵌入式双库存储')
    await expect(kpiCards.nth(2)).toContainText('宿主进程与资源负载')
    await expect(kpiCards.nth(3)).toContainText('实时通道与投递流')
    await expect(kpiCards.nth(4)).toContainText('南向设备整图通信')

    // 4. 验证三大领域功能矩阵完整渲染
    const domainSections = page.locator('.management-hub .domain-section')
    await expect(domainSections).toHaveCount(3)
    await expect(domainSections.nth(0)).toContainText('安全准入与身份矩阵')
    await expect(domainSections.nth(1)).toContainText('设备通信与工艺配置')
    await expect(domainSections.nth(2)).toContainText('底座运维与数据资产')

    // 验证 12 个功能模块卡片全部在 DOM 中渲染且宽度大于 0
    const moduleCards = page.locator('.module-card')
    await expect(moduleCards).toHaveCount(12)
    const firstCardBox = await moduleCards.first().boundingBox()
    expect(firstCardBox).not.toBeNull()
    expect(firstCardBox!.width).toBeGreaterThan(200)

    // 5. 盒模型契约：断言绝对无横向滚动条
    const overflowCheck = await page.evaluate(() => {
      const doc = document.documentElement
      return {
        clientWidth: doc.clientWidth,
        scrollWidth: doc.scrollWidth,
        hasHorizontalOverflow: doc.scrollWidth > doc.clientWidth,
      }
    })
    console.log('[Evidence] 1280x800 视口宽度检查:', overflowCheck)
    expect(overflowCheck.hasHorizontalOverflow).toBe(false)
  })

  test('在 1024x768 最小基线工控视口下自适应排版无横向溢出', async ({ page }) => {
    await page.setViewportSize({ width: 1024, height: 768 })
    await page.goto('/system/system-info')

    await expect(page.locator('.page-title')).toHaveText('系统管理概览')

    // 盒模型契约：断言 1024 下绝对无横向溢出
    const overflowCheck = await page.evaluate(() => {
      const doc = document.documentElement
      return {
        clientWidth: doc.clientWidth,
        scrollWidth: doc.scrollWidth,
        hasHorizontalOverflow: doc.scrollWidth > doc.clientWidth,
      }
    })
    console.log('[Evidence] 1024x768 视口宽度检查:', overflowCheck)
    expect(overflowCheck.hasHorizontalOverflow).toBe(false)
  })
})
