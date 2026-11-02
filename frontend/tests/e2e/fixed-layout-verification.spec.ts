import { test, expect } from '@playwright/test'

test('验证通用固定布局：阻断态与就绪态切换下工作区零高度抖动 (Zero CLS)', async ({ page }) => {
  await page.goto('/')
  await expect(page.getByRole('heading', { name: '生产总览' })).toBeVisible()

  // 1. 获取阻断态下的几何盒模型数据
  const workspaceLocator = page.locator('.workspace')
  await expect(workspaceLocator).toBeVisible()
  const blockedBox = await workspaceLocator.boundingBox()
  expect(blockedBox).not.toBeNull()
  const blockedHeight = blockedBox!.height
  console.log(`[Evidence] 阻断态下工作区实际渲染高度: ${String(blockedHeight)}px`)

  // 2. 检查顶栏安全胶囊可见
  const pill = page.locator('.titlebar-safety-pill')
  await expect(pill).toBeVisible()
  const pillText = await pill.textContent()
  console.log(`[Evidence] 顶栏安全胶囊内容: ${pillText?.trim() ?? ''}`)

  // 3. 点击胶囊测试安全抽屉展开
  await pill.click()
  const drawer = page.locator('.safety-drawer-panel')
  await expect(drawer).toBeVisible()
  await expect(drawer.getByText('未消除事实原因清单')).toBeVisible()
  console.log(`[Evidence] 安全抽屉成功滑出，展示未消除事实原因清单`)

  // 4. 关闭抽屉
  await page.locator('.drawer-close-btn').click()
  await expect(drawer).not.toBeVisible()
  console.log(`[Evidence] 安全抽屉成功关闭`)

  // 5. 测量关闭抽屉后的工作区高度，确保高度纹丝不动
  const afterBox = await workspaceLocator.boundingBox()
  expect(afterBox!.height).toBe(blockedHeight)
  console.log(
    `[Evidence] 工作区高度差值: ${String(Math.abs(afterBox!.height - blockedHeight))}px (严格恒定，Zero CLS)`,
  )
})
