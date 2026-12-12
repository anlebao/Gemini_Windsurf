import { test, expect, Page } from '@playwright/test';

// DIR-QR (task_dir_qr_scan.md — Gate 4: UI layout change → E2E bắt buộc).
// Quét mã QR trên Directory (timlathay.com): entry button Home + StoreFinder,
// lazy-load scanner JS (perf contract: 0 request js/qr* trước khi user bấm),
// manual fallback input, external-URL confirm, javascript: scheme → Invalid.
// Camera decode path nằm ngoài spec này (cần fake media device) — spec verify
// wiring + fallback + perf contract.
// Env: DIRECTORY_URL (default https://timlathay.com).

const BASE = process.env.DIRECTORY_URL || 'https://timlathay.com';

test.use({
  baseURL: BASE,
  storageState: { cookies: [], origins: [] }, // guest — directory là public surface
  viewport: { width: 375, height: 812 },
});

/** Đếm request tới scanner assets (perf contract). */
function watchQrAssets(page: Page) {
  const hits: string[] = [];
  page.on('request', (req) => {
    const u = req.url();
    if (u.includes('/js/qr') || u.includes('/lib/qr/')) hits.push(u);
  });
  return hits;
}

test.describe('Directory QR scan (DIR-QR) @mobile', () => {
  test('perf contract: 0 request js/qr* cho tới khi mở dialog', async ({ page }) => {
    const hits = watchQrAssets(page);
    await page.goto('/', { waitUntil: 'networkidle' });

    // Trang load xong + search card render — scanner assets CHƯA load
    await expect(page.locator('button', { hasText: 'Quét mã QR' })).toBeVisible({ timeout: 30000 });
    expect(hits, `QR assets phải lazy — đã load sớm: ${hits.join(', ')}`).toHaveLength(0);

    // Mở dialog — vẫn chưa load (chỉ load khi bấm "Bật camera")
    await page.locator('button', { hasText: 'Quét mã QR' }).click();
    await expect(page.locator('.modal')).toBeVisible();
    await expect(page.locator('button', { hasText: 'Bật camera quét' })).toBeVisible();
    expect(hits, `QR assets load sớm khi chỉ mở dialog: ${hits.join(', ')}`).toHaveLength(0);

    // Bấm "Bật camera" → module chain mới load (qr-loader → qr-scanner [+ lib])
    await page.locator('button', { hasText: 'Bật camera quét' }).click();
    await expect.poll(() => hits.length, { timeout: 15000 }).toBeGreaterThan(0);
    expect(hits.some(u => u.includes('/js/qr-loader.js') || u.includes('/js/qr-scanner.js'))).toBe(true);
  });

  test('manual fallback: nhập text → feed vào search box', async ({ page }) => {
    await page.goto('/', { waitUntil: 'networkidle' });
    await page.locator('button', { hasText: 'Quét mã QR' }).click();
    await expect(page.locator('.modal')).toBeVisible();

    await page.locator('#qr-manual-input').fill('cà phê');
    await page.locator('button', { hasText: 'Tra cứu' }).click();

    // Dialog đóng + keyword feed vào search → kết quả/loading chạy
    await expect(page.locator('.modal')).toHaveCount(0, { timeout: 10000 });
    await expect(page.locator('input[aria-label="Tìm cửa hàng"]')).toHaveValue('cà phê');
  });

  test('manual fallback: URL ngoài → confirm card trước khi mở', async ({ page }) => {
    await page.goto('/', { waitUntil: 'networkidle' });
    await page.locator('button', { hasText: 'Quét mã QR' }).click();

    await page.locator('#qr-manual-input').fill('https://example.com/some-promo');
    await page.locator('button', { hasText: 'Tra cứu' }).click();

    // Confirm card hiện rõ URL — chưa mở tab nào
    await expect(page.locator('.qr-external-confirm')).toBeVisible();
    await expect(page.locator('.qr-external-url')).toContainText('https://example.com/some-promo');
    await expect(page.locator('button', { hasText: 'Mở liên kết' })).toBeVisible();

    // Hủy → quay lại màn quét/nhập, không mở tab
    await page.locator('button', { hasText: 'Hủy' }).click();
    await expect(page.locator('.qr-external-confirm')).toHaveCount(0);
    await expect(page.locator('#qr-manual-input')).toBeVisible();
  });

  test('manual fallback: link /store/ VanAn → mở tab mới', async ({ page, context }) => {
    await page.goto('/', { waitUntil: 'networkidle' });
    await page.locator('button', { hasText: 'Quét mã QR' }).click();

    const popupPromise = context.waitForEvent('page', { timeout: 15000 });
    await page.locator('#qr-manual-input').fill('/store/nonexistent-slug-qr-e2e');
    await page.locator('button', { hasText: 'Tra cứu' }).click();

    const popup = await popupPromise;
    expect(popup.url()).toContain('/store/nonexistent-slug-qr-e2e');
    await popup.close();

    // Dialog đã đóng trên tab gốc
    await expect(page.locator('.modal')).toHaveCount(0, { timeout: 10000 });
  });

  test('manual fallback: javascript: scheme → Invalid, không navigate', async ({ page }) => {
    await page.goto('/', { waitUntil: 'networkidle' });
    await page.locator('button', { hasText: 'Quét mã QR' }).click();

    await page.locator('#qr-manual-input').fill('javascript:alert(1)');
    await page.locator('button', { hasText: 'Tra cứu' }).click();

    await expect(page.locator('.modal')).toBeVisible(); // dialog vẫn mở
    await expect(page.locator('.modal')).toContainText('không hợp lệ');
    // Vẫn ở trang gốc — không bị navigate/xss
    expect(page.url()).toContain(new URL(BASE).hostname);
  });

  test('camera denied (headless không có cam) → error + manual input vẫn dùng được', async ({ page }) => {
    await page.goto('/', { waitUntil: 'networkidle' });
    await page.locator('button', { hasText: 'Quét mã QR' }).click();
    await page.locator('button', { hasText: 'Bật camera quét' }).click();

    // Headless CI không có camera → checkCameraPermission false → thông báo fallback
    await expect(page.locator('.modal')).toContainText('Không truy cập được camera', { timeout: 20000 });
    await expect(page.locator('#qr-manual-input')).toBeVisible();
  });

  test('entry button trên /stores (StoreFinder) mở cùng dialog', async ({ page }) => {
    await page.goto('/stores', { waitUntil: 'networkidle' });
    const btn = page.locator('button', { hasText: 'Quét mã QR' });
    await expect(btn).toBeVisible({ timeout: 30000 });
    await btn.click();
    await expect(page.locator('.modal')).toBeVisible();
    await expect(page.locator('#qr-manual-input')).toBeVisible();
  });
});
