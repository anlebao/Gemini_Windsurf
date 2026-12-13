import { defineConfig, devices } from '@playwright/test';

// Task W3f RV (2026-12-13): TTS speak modes (off/summary/full + persist +
// stop) trên An Tâm hosted page /a/an-tam — no-auth surface (KhachLink).
export default defineConfig({
  testDir: './e2e-tests',
  testMatch: 'tts-speak-modes-rv.spec.ts',
  fullyParallel: false,
  retries: 0,
  workers: 1,
  reporter: [['list']],
  timeout: 180000,
  expect: { timeout: 30000 },
  use: {
    baseURL: 'https://shopai.timlathay.com',
    ignoreHTTPSErrors: true,
    screenshot: 'only-on-failure',
    launchOptions: {
      args: [
        '--host-resolver-rules=MAP shopai.timlathay.com 136.85.94.119, MAP api2.khachvip.online 136.85.94.119, MAP api.khachvip.online 136.85.94.119, MAP khachvip.online 136.85.94.119, MAP *.khachvip.online 136.85.94.119'
      ]
    }
  },
  projects: [
    { name: 'rv-tts-modes', use: { ...devices['Desktop Chrome'] } },
  ],
});
