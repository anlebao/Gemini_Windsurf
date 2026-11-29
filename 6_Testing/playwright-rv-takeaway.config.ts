import { defineConfig, devices } from '@playwright/test';

// CAFE TAKE-AWAY W1+W3 RV production — env TAKEWAY_STORE_URL (storefront URL bất kỳ,
// spec tự mock feature-settings/orders/localStorage nên không cần tenant thật đã bật toggle).
export default defineConfig({
  testDir: './e2e-tests',
  testMatch: 'takeaway-*.spec.ts',
  fullyParallel: false,
  retries: 0,
  workers: 1,
  reporter: [['list']],
  timeout: 120000,
  expect: { timeout: 30000 },
  use: {
    ignoreHTTPSErrors: true,
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
    launchOptions: {
      args: [
        '--host-resolver-rules=MAP diemthuong2.khachvip.online 136.85.94.119, MAP api2.khachvip.online 136.85.94.119'
      ]
    }
  },
  projects: [
    { name: 'rv-takeaway', use: { ...devices['Desktop Chrome'] } },
  ],
});