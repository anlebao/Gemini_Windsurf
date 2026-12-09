import { test, expect } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

// CE-2.4 (Gate 4 — UI layout change): "Hồ sơ gia nhập HTX" (/membership/my) —
// applicant tracking page: status lifecycle (Draft/Submitted/NeedInfo/Approved/Rejected),
// resubmit NeedInfo, submit Draft, re-apply Rejected, benefits link Approved.
// Backend endpoints đã tồn tại (GET /api/membership/applications/my + resubmit)
// nhưng trước CE-2.4 không có UI nào gọi — trang này là phần nối half-built.
//
// Env: PROFILE_CUSTOMER_TOKEN (optional) — authenticated assertions auto-skip.

const config = loadEnvConfig();
const reporter = new TestReporter('My Membership Applications E2E');
const apiBase = process.env.GATEWAY_URL || config.GATEWAY_URL || 'https://api.khachvip.online';
const khachLinkBase = config.KHACHLINK_URL;
const CUSTOMER_TOKEN = process.env.PROFILE_CUSTOMER_TOKEN || '';

test.describe.configure({ mode: isTierEnabled('e2e') ? 'parallel' : 'skip' });

test.describe('VanAn Ecosystem - My Membership Applications (CE-2.4)', () => {
  test.beforeAll(async () => {
    if (!isTierEnabled('e2e')) {
      reporter.setArchitectDecision('Bypassed by Architect - E2E tests disabled');
      test.skip();
    }
    reporter.log('Starting My Membership Applications E2E...');
  });

  test('API: applications/my không có X-Customer-Token → 401', async ({ request }) => {
    const resp = await request.get(`${apiBase}/api/membership/applications/my`, { timeout: 15000 });
    expect(resp.status()).toBe(401);
    reporter.log('applications/my no-token → 401');
  });

  test('API: applications/my với token rác → 401', async ({ request }) => {
    const resp = await request.get(`${apiBase}/api/membership/applications/my`, {
      headers: { 'X-Customer-Token': 'not-a-real-token-zzz' }, timeout: 15000,
    });
    expect(resp.status()).toBe(401);
    reporter.log('applications/my invalid token → 401');
  });

  test('UI guest: /membership/my → login prompt, KHÔNG crash', async ({ browser }) => {
    const context = await browser.newContext();
    const page = await context.newPage();
    await page.addInitScript(() => {
      try { localStorage.clear(); } catch { /* noop */ }
    });
    await page.goto(`${khachLinkBase}/membership/my`, { waitUntil: 'networkidle' });

    await expect(page.locator('[data-testid="myapps-login"]')).toBeVisible({ timeout: 40000 });
    await expect(page.locator('text=Đăng nhập để xem hồ sơ')).toBeVisible();
    await context.close();
    reporter.log('guest /membership/my → login prompt');
  });

  test.describe('authenticated (PROFILE_CUSTOMER_TOKEN)', () => {
    test.skip(!CUSTOMER_TOKEN, 'PROFILE_CUSTOMER_TOKEN not set — post-deploy RV only');

    test('page render: list hoặc empty state đều hợp lệ, không crash', async ({ browser }) => {
      const context = await browser.newContext();
      const page = await context.newPage();
      await page.addInitScript((token) => {
        try {
          localStorage.clear();
          localStorage.setItem('customer_token', token);
        } catch { /* noop */ }
      }, CUSTOMER_TOKEN);
      await page.goto(`${khachLinkBase}/membership/my`, { waitUntil: 'networkidle' });
      await page.waitForTimeout(3000); // applications + cooperatives load sau render

      const list = page.locator('[data-testid="myapps-list"]');
      const empty = page.locator('[data-testid="myapps-empty"]');
      const listCount = await list.count();
      const emptyCount = await empty.count();
      expect(listCount + emptyCount).toBe(1);

      if (listCount === 1) {
        // Mỗi card phải có status badge vi
        const cards = page.locator('[data-testid^="myapp-card-"]');
        const n = await cards.count();
        expect(n).toBeGreaterThanOrEqual(1);
        for (let i = 0; i < n; i++) {
          await expect(cards.nth(i).locator('[data-testid^="myapp-status-"]')).toBeVisible();
        }
        reporter.log(`authed /membership/my → ${n} application cards với status badges`);
      } else {
        reporter.log('authed /membership/my → empty state (user chưa apply — valid)');
      }
      await context.close();
    });
  });
});
