import { defineConfig, devices } from '@playwright/test'

// Real-server E2E: runs against an ALREADY RUNNING DPS server (packaged or
// dev) whose address and seeded install-admin credentials come from env.
// No webServer bootstrap: this config never starts vite or the simulator.
const baseUrl = process.env.E2E_BASE_URL ?? 'http://localhost:5043'

export default defineConfig({
  testDir: './tests/e2e',
  grep: '@real',
  fullyParallel: false,
  retries: 1,
  timeout: 60_000,
  reporter: [['list']],
  use: {
    baseURL: baseUrl,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    colorScheme: 'light',
  },
  projects: [
    { name: 'real-edge-1920', use: { ...devices['Desktop Edge'], viewport: { width: 1920, height: 1080 } } },
  ],
})
