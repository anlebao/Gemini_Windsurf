import { test, expect } from '@playwright/test';

/**
 * Customer Context CC-W1/W2 — RV production (SRS_Customer_Context_Greeting_v1.0).
 * Gate 4: UI change → E2E test.
 *
 * Phạm vi:
 *  - Trang /counter/customer-context render được với user đã đăng nhập (Staff/Owner).
 *  - Có đủ 2 lối vào: tìm tên + tra biển số.
 *  - Tìm tên không crash (có kết quả hoặc thông báo rỗng, không alert lỗi).
 *  - Tra biển số chưa có lần đến → không render card giả.
 *  - Link vào trang tồn tại trên Sitemap (đủ link cho user thường).
 *
 * Chạy: npx playwright test e2e-tests/customer-context.spec.ts --config playwright-rv-customer-context.config.ts
 */

const PAGE = '/counter/customer-context';

async function openPage(page: import('@playwright/test').Page) {
  const resp = await page.goto(PAGE, { waitUntil: 'domcontentloaded', timeout: 60000 });
  expect(resp?.status() ?? 0).toBeLessThan(400);
  await expect(page.locator('[data-testid="customer-context-page"]')).toBeVisible({ timeout: 45000 });
  // Blazor Server: chờ circuit connect (SSR → interactive) — pattern accounting-import.spec.ts:90
  await page.waitForTimeout(3000);
}

test.describe('Customer Context CC-W2 (RV prod)', () => {
  test('trang render + đủ 2 lối vào (tên / biển số) + card', async ({ page }) => {
    await openPage(page);

    await expect(page.locator('[data-testid="customer-context-search-input"]')).toBeVisible();
    await expect(page.locator('[data-testid="customer-context-search-btn"]')).toBeVisible();
    await expect(page.locator('[data-testid="customer-context-plate-input"]')).toBeVisible();
    await expect(page.locator('[data-testid="customer-context-plate-btn"]')).toBeVisible();
    await expect(page.locator('[data-testid="customer-context-card"]')).toBeVisible();
  });

  test('tìm theo tên: có kết quả hoặc thông báo rỗng, không alert lỗi', async ({ page }) => {
    await openPage(page);

    await page.fill('[data-testid="customer-context-search-input"]', 'Hùng');
    await page.click('[data-testid="customer-context-search-btn"]');

    const outcome = page.locator(
      '[data-testid="customer-context-results"], [data-testid="customer-context-no-results"]');
    await expect(outcome.first()).toBeVisible({ timeout: 30000 });

    await expect(page.locator('.alert-danger')).toHaveCount(0);
  });

  test('tra biển số chưa có lần đến → không render card giả', async ({ page }) => {
    await openPage(page);

    await page.fill('[data-testid="customer-context-plate-input"]', '99ZZ-00000');
    await page.click('[data-testid="customer-context-plate-btn"]');

    await expect(page.getByText('Không có lần đến nào cho biển số này trong shop.'))
      .toBeVisible({ timeout: 30000 });
    await expect(page.locator('[data-testid="customer-context-empty"]')).toBeVisible();
    await expect(page.locator('.alert-danger')).toHaveCount(0);
  });

  test('Sitemap có link "Khách tại quầy" (đủ link cho user thường)', async ({ page }) => {
    const resp = await page.goto('/sitemap', { waitUntil: 'domcontentloaded', timeout: 60000 });
    expect(resp?.status() ?? 0).toBeLessThan(400);

    await expect(page.locator('[data-testid="link-customer-context"]')).toBeVisible({ timeout: 30000 });
  });

  test('CC-W3: chọn khách → có hành động sự cố + khối gợi ý/nhãn', async ({ page }) => {
    await openPage(page);

    // Stub khách do order sync tạo có FullName "Khách hàng" → tìm "Kh".
    // Nếu shop chưa có khách thì bỏ qua (dữ liệu, không phải lỗi).
    await page.fill('[data-testid="customer-context-search-input"]', 'Kh');
    await page.click('[data-testid="customer-context-search-btn"]');

    const results = page.locator('[data-testid="customer-context-results"] li');
    const count = await results.count();
    test.skip(count === 0, 'Tenant chưa có khách để kiểm tra W3');

    await results.first().getByRole('button').click();

    await expect(page.locator('[data-testid="customer-context-name"]')).toBeVisible({ timeout: 30000 });
    await expect(page.locator('[data-testid="customer-context-add-incident"]')).toBeVisible();
    await expect(page.locator('.alert-danger')).toHaveCount(0);
  });

  test('CC-W3: kill-switch tồn tại trong Cấu hình tính năng Shop', async ({ page }) => {
    const resp = await page.goto('/settings/shop-features', { waitUntil: 'domcontentloaded', timeout: 60000 });
    expect(resp?.status() ?? 0).toBeLessThan(400);

    await page.waitForTimeout(3000); // Blazor circuit
    await expect(page.locator('[data-testid="toggle-customer-context-disabled"]')).toBeVisible({ timeout: 30000 });
  });

  test('claim-event: biển số đã claim hiện card XE QUEN + lần thứ N', async ({ page }) => {
    const plate = process.env.RV_CLAIM_PLATE;
    test.skip(!plate, 'Set RV_CLAIM_PLATE sau khi publish claim event (rv-vehicle-claim-pub.cjs)');

    await openPage(page);

    await page.fill('[data-testid="customer-context-plate-input"]', plate!);
    await page.click('[data-testid="customer-context-plate-btn"]');

    await expect(page.locator('[data-testid="customer-context-plate"]')).toBeVisible({ timeout: 30000 });
    await expect(page.locator('[data-testid="customer-context-visit-count"]'))
      .toContainText('Lần thứ', { timeout: 30000 });
    await expect(page.locator('.alert-danger')).toHaveCount(0);
  });
});
