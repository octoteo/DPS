import { expect, test } from '@playwright/test'
import fs from 'node:fs'
import path from 'node:path'

const baseUrl = process.env.E2E_BASE_URL ?? 'http://127.0.0.1:5180'
const user = process.env.E2E_USER ?? 'admin'
const password = process.env.E2E_PASSWORD ?? 'Current-Passw0rd!'

test('@real-probe 真实设备配置草稿中【测试连通性】按钮实时探测与反馈验证', async ({ page }) => {
  const evidenceDir = path.resolve('..', 'artifacts', 'evidence')
  if (!fs.existsSync(evidenceDir)) {
    fs.mkdirSync(evidenceDir, { recursive: true })
  }

  // 1. 登录
  await page.goto(`${baseUrl}/login`)
  await page.locator('input[autocomplete="username"]').fill(user)
  await page.locator('input[autocomplete="current-password"]').fill(password)
  const loginBtn = page.getByRole('button', { name: /登录/ })
  await expect(loginBtn).toBeEnabled({ timeout: 5_000 })
  await loginBtn.click()

  // 等待登录完成跳转
  await page.waitForURL((url) => !url.pathname.includes('/login'), { timeout: 15_000 })

  // 2. 导航至设备台账页面
  await page.goto(`${baseUrl}/devices`)
  await expect(page.getByText('设备台账与通信管理').first()).toBeVisible({ timeout: 15_000 })

  // 确认不存在 VM-001 兼容性阻断
  const vmBlock = page.locator('.industrial-banner-danger')
  await expect(vmBlock).not.toBeVisible()

  // 3. 点击 ROBOT-01 的编辑设备配置草稿
  const robotRow = page.locator('tr').filter({ hasText: 'ROBOT-01' })
  await robotRow.getByRole('button', { name: '编辑草稿' }).click()

  // 4. 确认弹窗弹出，且存在【测试连通性】按钮
  const dialog = page.getByRole('dialog')
  await expect(dialog).toBeVisible()
  const probeButton = dialog.getByRole('button', { name: /测试连通性/ })
  await expect(probeButton).toBeVisible()

  // 5. 点击【测试连通性】（当前 ROBOT-01 保存的端口即为用户之前测试的 48412，未开启端口）
  await probeButton.click()

  // 等待探测结果呈现（红色失败徽章，3秒内瞬态返回积极拒绝，绝非30秒沙箱超时卡顿）
  const errorBadge = dialog.locator('.probe-feedback-badge--error')
  await expect(errorBadge).toBeVisible({ timeout: 10_000 })
  await expect(errorBadge).toContainText('连通性测试未通过')
  await expect(dialog.getByText(/积极拒绝/)).toBeVisible()

  // 截图证据 A：连通性探测失败与清晰原因反馈
  await page.screenshot({ path: path.join(evidenceDir, 'probe_live_failed.png'), fullPage: true })

  // 6. 将端口改为 48410（EdgeLink 真实运行中的 OPC UA 端口）
  const portInput = dialog.locator('#port')
  await portInput.fill('48410')

  // 参数修改后，原测试结果应被自动清空
  await expect(errorBadge).not.toBeVisible()

  // 7. 再次点击【测试连通性】
  await probeButton.click()

  // 等待探测结果呈现（绿色徽章）
  const successBadge = dialog.locator('.probe-feedback-badge--success')
  await expect(successBadge).toBeVisible({ timeout: 10_000 })
  await expect(successBadge).toContainText('连通性测试通过')
  await expect(dialog.getByText(/端点协议握手成功/)).toBeVisible()

  // 截图证据 B：连通性探测成功
  await page.screenshot({ path: path.join(evidenceDir, 'probe_live_success.png'), fullPage: true })
})
