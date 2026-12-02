import { defineConfig, devices } from '@playwright/test';

// RV sign-aware balance display (2026-12-02, hotfix/so-cai-sign-aware):
//   Quét các surface hiển thị số dư để phát hiện raw negative trên TK dư Có.
//   Bug class: summary "Dư đầu/cuối kỳ: -112.559.000" trên TK 511 (credit-normal)
//   — đúng phải hiển thị dương theo bên Dư Có; âm quỹ chỉ có nghĩa trên TK dư Nợ.
// Production qua app2.khachvip.online — tenant Vạn An Cafe HKD (00000000-...-001,
//   TK 511 không bao giờ kết chuyển nên dư Có lũy kế — surface test lý tưởng).
// Auth: in-test sysadmin login → impersonate (pattern rv-w1-auth.cjs — không cần storageState).
export default defineConfig({
  testDir: './e2e-tests',
  testMatch: 'rv-ledger-sign-aware.spec.ts',
  fullyParallel: false,
  retries: 0,
  workers: 1,
  reporter: [['list']],
  timeout: 240000,
  expect: { timeout: 25000 },
  use: {
    baseURL: 'https://app2.khachvip.online',
    ignoreHTTPSErrors: true,
    trace: 'on-first-retry',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
    launchOptions: {
      args: [
        '--host-resolver-rules=MAP app2.khachvip.online 136.85.94.119, MAP api2.khachvip.online 136.85.94.119, MAP api.khachvip.online 136.85.94.119, MAP khachvip.online 136.85.94.119, MAP www2.khachvip.online 136.85.94.119',
      ],
    },
  },
  projects: [
    { name: 'sign-aware', use: { ...devices['Desktop Chrome'] } },
  ],
});
