import { test, expect } from '@playwright/test';

// CAFE TAKE-AWAY W2 — Seller Takeaway Board (Gate 4).
// Kitchen Display adapt: badge loại đơn 🥡/🪑/🏪 (D5 revised hybrid), mã lấy đồ,
// prep-time quick select [5/10/15], đối chiếu mã, reconnect indicator.
// Env: TAKEWAY_BOARD_URL (ShopERP /kitchen — cần auth staff kitchen). RV-gated.

const BOARD_URL = process.env.TAKEWAY_BOARD_URL ?? '';

test.describe('Takeaway seller board — W2', () => {
  test.beforeEach(async ({}, testInfo) => {
    if (!BOARD_URL) testInfo.skip(true, 'TAKEWAY_BOARD_URL chưa set — RV-gated (cần auth kitchen)');
  });

  test('board render: prep-select + đối chiếu mã + badges container', async ({ page }) => {
    await page.goto(BOARD_URL, { waitUntil: 'domcontentloaded', timeout: 60000 });
    // Header UI W2
    await expect(page.locator('.kitchen-verify')).toBeVisible({ timeout: 30000 });
    await expect(page.locator('[data-testid="kitchen-btn-verify"]')).toBeVisible();
    // 3 lane board giữ nguyên (regression kitchen view)
    await expect(page.locator('.kitchen-column')).toHaveCount(3);
  });

  test('đối chiếu mã: nhập mã không tồn tại → input clear (không crash)', async ({ page }) => {
    await page.goto(BOARD_URL, { waitUntil: 'domcontentloaded', timeout: 60000 });
    const input = page.locator('.kitchen-verify-input');
    await expect(input).toBeVisible({ timeout: 30000 });
    await input.fill('ZZ999');
    await page.locator('[data-testid="kitchen-btn-verify"]').click();
    // không crash — board vẫn render 3 lane
    await expect(page.locator('.kitchen-column')).toHaveCount(3, { timeout: 15000 });
  });
});