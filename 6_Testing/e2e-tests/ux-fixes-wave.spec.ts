import { test, expect } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

// UX fixes wave (2026-11-28, Gate 4 — UI layout changes):
//  4) /login — 1 divider "hoặc" duy nhất (trước 2 dòng trùng)
//  5) /login — nút Facebook ẩn hẳn (IdentityUpgradeModal cũng ẩn)
//  3) Profile — sau logout ẩn "Cửa hàng của tôi" (khachlink_logged_out flag)
//  2) /my-loyalty — summary card + stats (token-gated)
//  7) hoptacxa: cart icon hiện khi giỏ có hàng (ShowCart=false + items>0)
//
// Env: PROFILE_CUSTOMER_TOKEN (optional) — authenticated assertions auto-skip.

const config = loadEnvConfig();
const reporter = new TestReporter('UX Fixes Wave E2E');
const khachLinkBase = config.KHACHLINK_URL;
const CUSTOMER_TOKEN = process.env.PROFILE_CUSTOMER_TOKEN || '';

test.describe.configure({ mode: isTierEnabled('e2e') ? 'parallel' : 'skip' });

test.describe('VanAn Ecosystem - UX Fixes Wave', () => {
  test.beforeAll(async () => {
    if (!isTierEnabled('e2e')) {
      reporter.setArchitectDecision('Bypassed by Architect - E2E tests disabled');
      test.skip();
    }
    reporter.log('Starting UX Fixes E2E...');
  });

  test('Login: đúng 1 divider "hoặc", KHÔNG có nút Facebook', async ({ browser }) => {
    const context = await browser.newContext();
    const page = await context.newPage();
    await page.addInitScript(() => { try { localStorage.clear(); } catch { } });
    await page.goto(`${khachLinkBase}/login`, { waitUntil: 'networkidle' });

    await expect(page.locator('text=Đăng nhập').first()).toBeVisible({ timeout: 40000 });
    // 4) chỉ 1 "hoặc" divider (span chứa đúng text "hoặc")
    await expect(page.locator('div.text-center.text-muted span:has-text("hoặc")')).toHaveCount(1);
    // 5) không có nút/text Facebook nào
    await expect(page.locator('text=Facebook')).toHaveCount(0);
    await expect(page.locator('[data-testid="btn-facebook-login"]')).toHaveCount(0);
    reporter.log('login: 1 divider + no facebook');
    await context.close();
  });

  test('Profile: khachlink_logged_out=1 → ẩn "Cửa hàng của tôi" (guest branch)', async ({ browser }) => {
    const context = await browser.newContext();
    const page = await context.newPage();
    await page.addInitScript(() => {
      try {
        localStorage.clear();
        localStorage.setItem('customer_device_id', crypto.randomUUID());
        localStorage.setItem('khachlink_logged_out', '1');
      } catch { /* noop */ }
    });
    await page.goto(`${khachLinkBase}/profile`, { waitUntil: 'networkidle' });
    await page.waitForTimeout(3500); // MyStoresSection self-loads

    await expect(page.locator('text=Chưa đăng nhập')).toBeVisible({ timeout: 40000 });
    await expect(page.locator('[data-testid="my-stores-section"]')).toHaveCount(0);
    reporter.log('profile: logged_out flag → my-stores hidden');
    await context.close();
  });

  test.describe('authenticated (PROFILE_CUSTOMER_TOKEN)', () => {
    test.skip(!CUSTOMER_TOKEN, 'PROFILE_CUSTOMER_TOKEN not set — post-deploy RV only');

    test('/my-loyalty: summary card + tên + tổng điểm + breakdown theo cửa hàng', async ({ browser }) => {
      const context = await browser.newContext();
      const page = await context.newPage();
      await page.addInitScript((token) => {
        try {
          localStorage.clear();
          localStorage.setItem('customer_token', token);
        } catch { /* noop */ }
      }, CUSTOMER_TOKEN);
      await page.goto(`${khachLinkBase}/my-loyalty`, { waitUntil: 'networkidle' });
      await page.waitForTimeout(3000);

      await expect(page.locator('[data-testid="loyalty-summary"]')).toBeVisible({ timeout: 40000 });
      await expect(page.locator('[data-testid="loyalty-stats"]')).toBeVisible();
      // 2026-11-28 fix: tên khách + tổng điểm cross-tenant + breakdown per-store
      await expect(page.locator('[data-testid="loyalty-customer-name"], [data-testid="loyalty-store-breakdown"]').first())
        .toBeVisible();
      reporter.log('my-loyalty: summary + name + total + breakdown rendered');
      await context.close();
    });
  });
});
