import { defineConfig, devices } from '@playwright/test';

// Task AI-P12 RV (2026-12-13): platform-ai + tenant-ai knowledge 4-tab UX on prod.
// storageStates: auth/rv-platformai-admin.json (sysadmin) + auth/rv-tenantai-admin.json
// (impersonate An Tâm) — minted by rv-platformai-auth.cjs (rv-sysadmin disposable acct).
export default defineConfig({
  testDir: './e2e-tests',
  testMatch: 'platform-ai-knowledge-rv.spec.ts',
  fullyParallel: false,
  retries: 0,
  workers: 1,
  reporter: [['list']],
  timeout: 180000,
  expect: { timeout: 30000 },
  use: {
    baseURL: 'https://app2.khachvip.online',
    ignoreHTTPSErrors: true,
    screenshot: 'only-on-failure',
    launchOptions: {
      args: [
        '--host-resolver-rules=MAP app2.khachvip.online 136.85.94.119, MAP api2.khachvip.online 136.85.94.119, MAP api.khachvip.online 136.85.94.119, MAP khachvip.online 136.85.94.119, MAP www2.khachvip.online 136.85.94.119'
      ]
    }
  },
  projects: [
    { name: 'rv-platformai', use: { ...devices['Desktop Chrome'] } },
  ],
});
