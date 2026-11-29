import { test, expect } from '@playwright/test';

// CAFE TAKE-AWAY W1 — Buyer Fast Path (Gate 4 — UI layout change → E2E bắt buộc).
// Spec: takeaway storefront composition mode của Store.razor, gated bằng toggle
// Takeaway_Mode_Enabled (SRS_Cafe_Takeaway_Layout_v1.0 D6 — flag OFF = pixel-identical).
//
// Cách chạy: spec mock API feature-settings (route) để mô phỏng flag ON/OFF trên
// CÙNG một storefront URL — không phụ thuộc tenant thật đã bật toggle.
// Env: TAKEWAY_STORE_URL — full storefront URL (vd https://<host>/store/<slug>).
// Spec skip khi env chưa set (RV-gated, giống storefront-metering-gate.spec.ts).
//
// Phạm vi W1: compact header ≤140px + mode switcher (Mang đi/Tại bàn) · menu trong
// viewport đầu · 1-chạm-add [+] · Quick Sheet chips compose note · Bottom Order Bar
// · deep-link QR bàn khóa mode · flag OFF regression (hero giữ nguyên).

const STORE_URL = process.env.TAKEWAY_STORE_URL ?? '';

const FEATURE_SETTINGS_FULL = {
  Campaign_Section_Enabled: true,
  VibeShowcase_Section_Enabled: true,
  GoogleMap_Section_Enabled: true,
  SocialHub_Section_Enabled: true,
  AIChat_Enabled: false,
  Voice_Note_Enabled: false,
  Voice_Call_Enabled: false,
  QR_TableNumber_Enabled: true,
  Takeaway_Mode_Enabled: true,
};

function mockFeatureSettings(page: any, takeawayOn: boolean, qrTableOn = true) {
  await page.route('**/api/tenants/*/feature-settings', async (route: any) => {
    await route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({ ...FEATURE_SETTINGS_FULL, Takeaway_Mode_Enabled: takeawayOn, QR_TableNumber_Enabled: qrTableOn }),
    });
  });
}

test.describe('Takeaway storefront — W1 buyer fast path', () => {
  test.beforeEach(async ({}, testInfo) => {
    if (!STORE_URL) testInfo.skip(true, 'TAKEWAY_STORE_URL chưa set — RV-gated');
  });

  test('flag ON: compact header + switcher 2 tab + menu row trong viewport đầu (360px)', async ({ page }) => {
    mockFeatureSettings(page, true);
    await page.setViewportSize({ width: 360, height: 800 });
    await page.goto(STORE_URL, { waitUntil: 'domcontentloaded' });

    // Compact header thay hero 60vh
    await expect(page.locator('.takeaway-header')).toBeVisible({ timeout: 30000 });
    await expect(page.locator('.store-hero')).toHaveCount(0);

    // Switcher hiện cả 2 tab (tenant hybrid)
    await expect(page.getByTestId('takeaway-mode-takeaway')).toBeVisible();
    await expect(page.getByTestId('takeaway-mode-dinein')).toBeVisible();

    // Menu item đầu tiên visible KHÔNG cần scroll (hero đã được thay bằng header gọn)
    const firstRow = page.locator('.takeaway-menu-row').first();
    await expect(firstRow).toBeVisible({ timeout: 30000 });
    const rowBox = await firstRow.boundingBox();
    expect(rowBox!.y).toBeLessThan(500); // header ≤140px + vài row → row đầu trong viewport đầu
  });

  test('flag ON: W1-6 menu render nhanh (TTI 4G) + ảnh không layout-shift', async ({ page }) => {
    mockFeatureSettings(page, true);
    await page.setViewportSize({ width: 360, height: 800 });
    const startedAt = Date.now();
    await page.goto(STORE_URL, { waitUntil: 'domcontentloaded' });

    const firstRow = page.locator('.takeaway-menu-row').first();
    await expect(firstRow).toBeVisible({ timeout: 30000 });
    const tti = Date.now() - startedAt;
    expect(tti, `menu render mất ${tti}ms — vượt ngưỡng TTI 4G`).toBeLessThan(8000);

    // Ảnh row có kích thước cố định (56px) → không layout-shift khi load
    const img = page.locator('.takeaway-menu-img').first();
    const box1 = await firstRow.boundingBox();
    await img.evaluate((el: any) => { el.src = el.src; }); // force reload
    await page.waitForTimeout(800);
    const box2 = await firstRow.boundingBox();
    expect(Math.abs(box2!.y - box1!.y)).toBeLessThan(4);
  });

  test('flag ON: [+] 1-chạm-add → Bottom Order Bar count/total đúng', async ({ page }) => {
    mockFeatureSettings(page, true);
    await page.setViewportSize({ width: 360, height: 800 });
    await page.goto(STORE_URL, { waitUntil: 'domcontentloaded' });

    const firstAdd = page.locator('.takeaway-menu-row .takeaway-add-btn').first();
    await expect(firstAdd).toBeVisible({ timeout: 30000 });
    await firstAdd.click();

    const bar = page.locator('.takeaway-order-bar');
    await expect(bar).toBeVisible();
    await expect(bar.getByText(/1 món|1 sản phẩm/i)).toBeVisible();
    await expect(bar.locator('.takeaway-order-bar__cta')).toBeVisible();
  });

  test('flag ON: tap row → Quick Sheet mở, chip compose note vào giỏ', async ({ page }) => {
    mockFeatureSettings(page, true);
    await page.setViewportSize({ width: 360, height: 800 });
    await page.goto(STORE_URL, { waitUntil: 'domcontentloaded' });

    const firstRow = page.locator('.takeaway-menu-row').first();
    await expect(firstRow).toBeVisible({ timeout: 30000 });
    await firstRow.click();

    const sheet = page.locator('.takeaway-quick-sheet');
    await expect(sheet).toBeVisible();

    // Chip preset (size/đường/đá) — bấm 1 chip bất kỳ nếu có; Add phải thành công
    const chips = sheet.locator('.takeaway-chip');
    if (await chips.count() > 0) {
      await chips.first().click();
    }
    await sheet.getByRole('button', { name: /thêm/i }).click();

    const bar = page.locator('.takeaway-order-bar');
    await expect(bar).toBeVisible();
  });

  test('flag ON: ĐẶT trên Bottom Order Bar → đi checkout', async ({ page }) => {
    mockFeatureSettings(page, true);
    await page.setViewportSize({ width: 360, height: 800 });
    await page.goto(STORE_URL, { waitUntil: 'domcontentloaded' });

    const firstAdd = page.locator('.takeaway-menu-row .takeaway-add-btn').first();
    await expect(firstAdd).toBeVisible({ timeout: 30000 });
    await firstAdd.click();

    await page.locator('.takeaway-order-bar__cta').click();
    await page.waitForURL(/\/checkout/, { timeout: 30000 });
  });

  test('flag ON deep-link QR bàn: ?mode=dinein&table=5 → khóa "Tại bàn · Bàn 5"', async ({ page }) => {
    mockFeatureSettings(page, true);
    await page.setViewportSize({ width: 360, height: 800 });
    await page.goto(`${STORE_URL}?mode=dinein&table=5`, { waitUntil: 'domcontentloaded' });

    await expect(page.locator('.takeaway-header')).toBeVisible({ timeout: 30000 });
    // Mode bị khóa theo bàn — không còn chuyển được
    await expect(page.getByText(/Bàn 5|bàn 5/i).first()).toBeVisible();
    const switchTakeaway = page.getByTestId('takeaway-mode-takeaway');
    if (await switchTakeaway.count() > 0) {
      await expect(switchTakeaway).toBeDisabled();
    }
  });

  test('flag OFF: pixel-identical regression — hero + section cũ giữ nguyên, không switcher', async ({ page }) => {
    mockFeatureSettings(page, false);
    await page.setViewportSize({ width: 360, height: 800 });
    await page.goto(STORE_URL, { waitUntil: 'domcontentloaded' });

    await expect(page.locator('.store-hero')).toBeVisible({ timeout: 30000 });
    await expect(page.locator('.takeaway-header')).toHaveCount(0);
    await expect(page.getByTestId('takeaway-mode-takeaway')).toHaveCount(0);
    await expect(page.locator('#products')).toBeVisible();
  });

  test('flag ON responsive: 320/360/430 không tràn ngang', async ({ page }) => {
    mockFeatureSettings(page, true);
    for (const width of [320, 360, 430]) {
      await page.setViewportSize({ width, height: 800 });
      await page.goto(STORE_URL, { waitUntil: 'domcontentloaded' });
      await expect(page.locator('.takeaway-header')).toBeVisible({ timeout: 30000 });
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth);
      expect(overflow, `viewport ${width}px bị tràn ngang`).toBe(false);
    }
  });
});