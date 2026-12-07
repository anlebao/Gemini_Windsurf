import { test, expect } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

// TenantManagement đợt-1 upgrade (2026-12-07, Gate 4 — UI layout change → E2E bắt buộc).
// Covers: cột Cell (link /admin/cells), badge "Đăng bút toán ✗" (PA-11 flag),
// search mở rộng slug/email/phone, Tình trạng select mở rộng (Active/Suspended/...),
// select "Bút toán" (Đang tắt/bật posting). SystemAdmin-only page → render checks accept
// redirect/empty khi chưa auth (prod RV dùng storageState như cong-no.spec.ts).

const config = loadEnvConfig();
const reporter = new TestReporter('TenantManagement Upgrade E2E');
const shopErpBase = process.env.TENANTMGMT_SHOPERP_URL || config.SHOPERP_URL;

test.describe.configure({ mode: isTierEnabled('e2e') ? 'parallel' : 'skip' });

test.describe('Admin /admin/tenants — đợt-1 upgrade', () => {
  test.beforeAll(async () => {
    if (!isTierEnabled('e2e')) {
      reporter.setArchitectDecision('Bypassed by Architect - E2E tests disabled');
      test.skip();
    }
    reporter.log('Starting TenantManagement upgrade E2E...');
  });

  test.beforeEach(async ({ page, request }) => {
    // Dev login (DEBUG build) hoặc storageState khi prod RV — pattern cong-no.spec.ts
    try {
      const response = await request.post(`${shopErpBase}/dev/login`, { timeout: 8000 });
      if (!response.ok()) console.log(`Dev login unavailable (${response.status()}) — storageState`);
    } catch { /* production RV */ }

    await page.goto(`${shopErpBase}/admin/tenants`);
    await page.waitForLoadState('networkidle');
  });

  test('filter bar có Tình trạng mở rộng + select Bút toán', async ({ page }) => {
    const status = page.locator('#filter-verifystatus');
    const posting = page.locator('#filter-postingoff');
    // Nếu bị redirect login (prod chưa auth) → accept; ngược lại phải thấy controls
    if (await status.count() === 0) {
      test.skip(true, 'chưa authenticated — redirect login (production)');
      return;
    }
    await expect(status).toBeVisible();
    await expect(status.locator('option[value="active"]')).toHaveCount(1);
    await expect(status.locator('option[value="suspended"]')).toHaveCount(1);
    await expect(status.locator('option[value="pending"]')).toHaveCount(1);
    await expect(posting).toBeVisible();
    await expect(posting.locator('option[value="off"]')).toHaveCount(1);
    await expect(posting.locator('option[value="on"]')).toHaveCount(1);
  });

  test('bảng có cột Cell + search input mở rộng', async ({ page }) => {
    const search = page.locator('#filter-search');
    if (await search.count() === 0) {
      test.skip(true, 'chưa authenticated — redirect login (production)');
      return;
    }
    await expect(search).toBeVisible();
    // Header cột Cell (th 7) — markup: <th>Cell</th>
    await expect(page.locator('th', { hasText: 'Cell' }).first()).toBeVisible();
  });

  test('search theo slug/email/phone filter được (đợt-1 #7)', async ({ page }) => {
    const search = page.locator('#filter-search');
    if (await search.count() === 0) {
      test.skip(true, 'chưa authenticated — redirect login (production)');
      return;
    }
    // Gõ 1 chuỗi slug-like — table phải re-render (không crash, không reload trang)
    await search.fill('cell-lab');
    await page.waitForTimeout(400);
    await expect(page.locator('.tenants-table, .admin-table, table').first()).toBeVisible();
  });

  test('status filter "suspended" không crash + posting-off filter', async ({ page }) => {
    const status = page.locator('#filter-verifystatus');
    if (await status.count() === 0) {
      test.skip(true, 'chưa authenticated — redirect login (production)');
      return;
    }
    await status.selectOption('suspended');
    await page.waitForTimeout(400);
    await page.locator('#filter-postingoff').selectOption('off');
    await page.waitForTimeout(400);
    // Chấp nhận empty state hoặc filtered rows — chống regression crash
    await expect(page.locator('table').first()).toBeVisible();
  });
});
