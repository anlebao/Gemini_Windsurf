import { defineConfig, devices } from '@playwright/test';

// RV production 2026-12-02 — Customer Context CC-W1/W2 (ShopERP).
// - storageState: auth/rv-booking.json (sysadmin impersonate Test HKD — rv-booking-auth.cjs)
// - host-resolver-rules: map vhost → gateway IP (sandbox egress không tới CDN).
export default defineConfig({
  testDir: './e2e-tests',
  testMatch: /customer-arrival-v6b\.spec\.ts/,
  fullyParallel: false,
  retries: 0,
  workers: 1,
  reporter: [['list']],
  timeout: 180000,
  expect: { timeout: 20000 },
  use: {
    baseURL: 'https://app2.khachvip.online',
    storageState: 'auth/rv-customer-context.json',
    ignoreHTTPSErrors: true,
    trace: 'on-first-retry',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
    launchOptions: {
      args: [
        '--host-resolver-rules=MAP app2.khachvip.online 136.85.94.119, MAP api2.khachvip.online 136.85.94.119, MAP api.khachvip.online 136.85.94.119, MAP khachvip.online 136.85.94.119, MAP www2.khachvip.online 136.85.94.119'
      ]
    }
  },
  projects: [
    {
      name: 'rv-customer-arrival-v6b',
      use: { ...devices['Desktop Chrome'] },
    },
  ],
});
