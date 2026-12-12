import { test, expect } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

// SF-W3 (Gate 4, task_sf_w3_ui_consistency): storefront đồng nhất —
// không placeholder rỗng, section rỗng tự ẩn, combo card theo design tokens,
// footer tiếng Việt, fabs gọn trên mobile.
//
// Public render tests — không cần auth/seed. Self-gating theo tier như combo-flow.

const config = loadEnvConfig();
const reporter = new TestReporter('Storefront SF-W3 UI Consistency E2E');

const KHACHLINK = process.env.STORE_KHACHLINK_URL || config.KHACHLINK_URL;
const SLUG = process.env.STORE_SLUG || 'take-away';

test.describe.configure({ mode: isTierEnabled('e2e') ? 'serial' : 'skip' });

test.describe('Storefront UI Consistency SF-W3 (Gate 4)', () => {
  test.beforeAll(async () => {
    if (!isTierEnabled('e2e')) {
      reporter.setArchitectDecision('Bypassed by Architect - E2E tests disabled');
      test.skip();
    }
    reporter.log(`Starting SF-W3 E2E on ${KHACHLINK}/store/${SLUG}...`);
  });

  test('M1: không logo → không render hero-logo-placeholder', async ({ page }) => {
    await page.goto(`${KHACHLINK}/store/${SLUG}`);
    await page.waitForLoadState('networkidle');
    await expect(page.locator('.store-hero')).toBeVisible({ timeout: 20000 });
    // Tenant Vạn An Cafe hiện không có LogoUrl → placeholder phải vắng mặt.
    await expect(page.locator('.hero-logo-placeholder')).toHaveCount(0);
  });

  test('M2: section #campaigns nếu render thì phải có card (không header rỗng)', async ({ page }) => {
    await page.goto(`${KHACHLINK}/store/${SLUG}`);
    await page.waitForLoadState('networkidle');
    const section = page.locator('#campaigns');
    if (await section.count() === 0) {
      test.info().annotations.push({ type: 'info', description: 'campaign section ẩn — đúng khi rỗng' });
      return;
    }
    await expect(section.locator('.campaign-card').first()).toBeVisible();
    await expect(section.locator('.section-empty')).toHaveCount(0);
  });

  test('M3: section #social nếu render thì phải có social-card (không header rỗng)', async ({ page }) => {
    await page.goto(`${KHACHLINK}/store/${SLUG}`);
    await page.waitForLoadState('networkidle');
    const section = page.locator('#social');
    if (await section.count() === 0) {
      test.info().annotations.push({ type: 'info', description: 'social section ẩn — đúng khi không link' });
      return;
    }
    await expect(section.locator('.social-card').first()).toBeVisible();
  });

  test('C1: combo section styled theo design tokens (không còn raw link xanh)', async ({ page }) => {
    await page.goto(`${KHACHLINK}/store/${SLUG}`);
    await page.waitForLoadState('networkidle');
    const card = page.locator('.combo-card').first();
    if (await card.count() === 0) {
      test.info().annotations.push({ type: 'info', description: 'tenant không có combo — skip style check' });
      return;
    }
    const radius = await card.evaluate(el => getComputedStyle(el).borderRadius);
    expect(parseFloat(radius)).toBeGreaterThanOrEqual(16); // ~20px
    const ctaBg = await card.locator('.combo-card-cta').evaluate(el => getComputedStyle(el).backgroundImage);
    expect(ctaBg).not.toBe('none'); // gradient accent — không phải link mặc định
  });

  test('M4: footer tiếng Việt — không còn All rights reserved', async ({ page }) => {
    await page.goto(`${KHACHLINK}/store/${SLUG}`);
    await page.waitForLoadState('networkidle');
    const footer = page.locator('.store-footer');
    await expect(footer).toContainText('Đã đăng ký bản quyền');
    await expect(footer).not.toContainText('All rights reserved');
  });

  test('C5: mobile viewport — call fabs icon-only (ẩn label)', async ({ page }) => {
    await page.setViewportSize({ width: 375, height: 667 });
    await page.goto(`${KHACHLINK}/store/${SLUG}`);
    await page.waitForLoadState('networkidle');
    const label = page.locator('.store-call-fab span').first();
    if (await label.count() === 0) {
      test.info().annotations.push({ type: 'info', description: 'fabs tắt (Voice_Call_Enabled=false) — skip' });
      return;
    }
    await expect(label).toBeHidden();
    await expect(page.locator('.store-call-fab i').first()).toBeVisible();
  });
});
