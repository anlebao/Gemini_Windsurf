import { defineConfig, devices } from '@playwright/test';

// RV (2026-12-13): concierge UX fix `733cd47a` trên timlathay.com — voice
// controls, auto-scroll, clear-chat. Public surface, no auth.
export default defineConfig({
  testDir: './e2e-tests',
  testMatch: 'concierge-ux-rv.spec.ts',
  fullyParallel: false,
  retries: 0,
  workers: 1,
  reporter: [['list']],
  timeout: 240000,
  expect: { timeout: 30000 },
  use: {
    baseURL: 'https://timlathay.com',
    ignoreHTTPSErrors: true,
    screenshot: 'only-on-failure',
    launchOptions: {
      args: [
        '--host-resolver-rules=MAP timlathay.com 136.85.94.119, MAP *.timlathay.com 136.85.94.119, MAP *.khachvip.online 136.85.94.119'
      ]
    }
  },
  projects: [
    { name: 'rv-concierge-ux', use: { ...devices['Desktop Chrome'] } },
  ],
});
