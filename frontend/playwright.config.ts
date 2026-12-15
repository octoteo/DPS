import { defineConfig, devices } from '@playwright/test'

export default defineConfig({
  testDir: './tests/e2e',
  fullyParallel: false,
  workers: process.env.CI ? 4 : undefined,
  retries: 1,
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    baseURL: 'http://127.0.0.1:4173',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    colorScheme: 'light',
    hasTouch: false,
  },
  expect: {
    toHaveScreenshot: { threshold: 0.15, maxDiffPixelRatio: 0.002 },
  },
  projects: [
    { name: 'edge-1024', use: { ...devices['Desktop Edge'], viewport: { width: 1024, height: 768 } } },
    { name: 'edge-1280', use: { ...devices['Desktop Edge'], viewport: { width: 1280, height: 800 } } },
    { name: 'edge-1366', use: { ...devices['Desktop Edge'], viewport: { width: 1366, height: 768 } } },
    { name: 'edge-1920', use: { ...devices['Desktop Edge HiDPI'], viewport: { width: 1920, height: 1080 } } },
  ],
  webServer: {
    // 固定使用仓库 packageManager 指定的 pnpm，避免全局 pnpm 版本较新时
    // Playwright 子进程被 packageManager 校验拒绝，导致 E2E 无法启动。
    command: 'corepack pnpm@10.26.1 dev:mock',
    url: 'http://127.0.0.1:4173',
    reuseExistingServer: !process.env.CI,
    env: { VITE_ENABLE_CONTRACT_SIMULATOR: 'true' },
  },
})
