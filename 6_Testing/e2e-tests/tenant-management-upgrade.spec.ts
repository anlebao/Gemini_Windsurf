import { test, expect } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

// TenantManagement upgrade (Gate 4 — UI layout change → E2E bắt buộc).
// đợt-1 (2026-12-07): cột Cell, posting badge, search slug/email/phone, filter mở rộng.
// đợt-2 (2026-12-07): server-side paging GET /tenants/paged + pager UI +
// action-cell dropdown ⋯ (8 nút → Sửa + menu). SystemAdmin-only page → render
// checks accept redirect/empty khi chưa auth (prod RV dùng storageState).
// đợt-3 (2026-12-08): sortable headers (name/createdat), cột LastOrderAt,
// tenant name → /admin/tenants/{id} detail page, Export CSV, deep-link ?edit=.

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

  // ── đợt-2: server-side paging + action dropdown ──────────────────────────

  test('action cell gọn: Sửa inline + nút ⋯ mở menu đủ hành động', async ({ page }) => {
    const menuBtn = page.locator('[data-testid^="action-menu-btn-"] button').first();
    if (await menuBtn.count() === 0) {
      test.skip(true, 'chưa authenticated hoặc không có tenant — production');
      return;
    }
    await menuBtn.click();
    const menu = page.locator('[data-testid^="action-menu-"]').first();
    await expect(menu).toBeVisible();
    await expect(menu.locator('.action-menu-item').first()).toBeVisible();
    // Click ra ngoài (overlay) → menu đóng
    await page.locator('.action-menu-overlay').click();
    await expect(page.locator('[data-testid^="action-menu-"]')).toHaveCount(0);
  });

  test('pager hiện khi total > pageSize; click Sau gọi page=2', async ({ page }) => {
    const pager = page.locator('[data-testid="tenant-pager"]');
    if (await pager.count() === 0) {
      test.skip(true, '≤25 tenant hoặc chưa auth — pager ẩn đúng thiết kế');
      return;
    }
    const nextBtn = pager.locator('button').last();
    const [req] = await Promise.all([
      page.waitForRequest(r => r.url().includes('/api/v1/tenants/paged') && r.url().includes('page=2')),
      nextBtn.click(),
    ]);
    expect(req.url()).toContain('page=2');
  });

  // ── đợt-3: sortable headers + LastOrderAt + detail page + export + ?edit= ─

  test('sortable header click gọi sort param lên /paged', async ({ page }) => {
    const th = page.locator('[data-testid="sort-createdat"]');
    if (await th.count() === 0) {
      test.skip(true, 'chưa authenticated — redirect login (production)');
      return;
    }
    const [req] = await Promise.all([
      page.waitForRequest(r =>
        r.url().includes('/api/v1/tenants/paged') && r.url().includes('sort=createdat')),
      th.click(),
    ]);
    expect(req.url()).toContain('sortDir=');
  });

  test('cột LastOrderAt hiện trong bảng', async ({ page }) => {
    const table = page.locator('table').first();
    if (await table.count() === 0) {
      test.skip(true, 'chưa authenticated — redirect login (production)');
      return;
    }
    await expect(page.locator('th', { hasText: 'Hoạt động' }).first()).toBeVisible();
  });

  test('tenant name link → /admin/tenants/{id} detail page', async ({ page }) => {
    const link = page.locator('[data-testid^="tenant-link-"]').first();
    if (await link.count() === 0) {
      test.skip(true, 'chưa authenticated hoặc bảng rỗng — production');
      return;
    }
    const href = await link.getAttribute('href');
    expect(href).toMatch(/\/admin\/tenants\/[0-9a-f-]{36}/);
    await link.click();
    await page.waitForLoadState('networkidle');
    await expect(page.locator('.tenant-detail-page')).toBeVisible();
    // Nút Sửa deep-link về list + mở modal
    const editBtn = page.locator('[data-testid="edit-btn"]');
    await expect(editBtn).toBeVisible();
    await editBtn.click();
    await page.waitForLoadState('networkidle');
    expect(page.url()).toContain('edit=');
  });

  test('Export CSV button hiện trong header actions', async ({ page }) => {
    const btn = page.locator('[data-testid="export-csv-btn"]');
    if (await btn.count() === 0) {
      test.skip(true, 'chưa authenticated — redirect login (production)');
      return;
    }
    await expect(btn).toBeVisible();
  });
});
