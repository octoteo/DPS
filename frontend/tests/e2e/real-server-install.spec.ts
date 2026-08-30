import { expect, test } from '@playwright/test'

// @real — 首次安装体验闭环（对真实 DPS Server）：
// 种子管理员登录 → 强制改密（SEC-001）→ 进入生产总览 → 核心投影页面可达。
// 需要 env：E2E_BASE_URL、E2E_USER、E2E_PASSWORD（种子临时密码）；
// 可选 env：E2E_NEW_PASSWORD（默认 Changed-2026-Passw0rd!）。

const baseUrl = process.env.E2E_BASE_URL ?? 'http://localhost:5043'
const user = process.env.E2E_USER ?? 'install-admin'
const tempPassword = process.env.E2E_PASSWORD ?? 'First-Login-Change-Me!2026'
const newPassword = process.env.E2E_NEW_PASSWORD ?? 'Changed-2026-Passw0rd!'

test.skip(
  !process.env.E2E_BASE_URL,
  'real-server install smoke requires E2E_BASE_URL to a running DPS server.',
)

test.describe.configure({ mode: 'serial' })

test('@real first login forces the password change, then reaches production overview', async ({ page }) => {
  await page.goto(`${baseUrl}/login`)

  const loginInputs = page.locator('input[autocomplete="username"], input[autocomplete="current-password"]')
  await loginInputs.nth(0).fill(user)
  await loginInputs.nth(1).fill(tempPassword)
  await page.getByRole('button', { name: '安全登录' }).click()

  // SEC-001：requiresPasswordChange=true 的账号被路由到首次改密页。
  await expect(page).toHaveURL(/change-password/)

  const changeInputs = page.locator('input[type="password"]')
  await changeInputs.nth(0).fill(tempPassword)
  await changeInputs.nth(1).fill(newPassword)
  await changeInputs.nth(2).fill(newPassword)
  await page.getByRole('button', { name: '修改密码并继续' }).click()

  await expect(page).toHaveURL(/overview/, { timeout: 20_000 })
  await expect(page.getByText('生产总览').first()).toBeVisible()
})

test('@real core projections are reachable after install', async ({ page }) => {
  await page.goto(`${baseUrl}/login`)
  const secondLoginInputs = page.locator(
    'input[autocomplete="username"], input[autocomplete="current-password"]',
  )
  await secondLoginInputs.nth(0).fill(user)
  await secondLoginInputs.nth(1).fill(newPassword)
  await page.getByRole('button', { name: /登录/ }).click()
  await expect(page).toHaveURL(/overview/, { timeout: 20_000 })

  await page.goto(`${baseUrl}/control-authority`)
  await expect(page.getByText('终端控制权').first()).toBeVisible()

  await page.goto(`${baseUrl}/system/permissions`)
  await expect(page.getByText('权限管理').first()).toBeVisible()

  await page.goto(`${baseUrl}/reports`)
  await expect(page.getByText('生产报表').first()).toBeVisible()
})
