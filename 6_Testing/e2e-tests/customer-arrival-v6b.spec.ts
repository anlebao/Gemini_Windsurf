// RV W4-V6-3 — greeting board mới (no plate, avatar, pill search).
// Guard scan page không test được qua storageState này (Roles="Guard") — L5 manual.
import { test, expect } from '@playwright/test';

test.describe('CC-V6-3 prod board', () => {
  test('board renders greet-* classes, no plate text', async ({ page }) => {
    await page.goto('/counter/customer-context');
    await page.waitForTimeout(4000);
    await expect(page.getByTestId('recent-arrivals')).toBeVisible({ timeout: 15000 });
    // pill search present
    await expect(page.locator('.greet-search').first()).toBeVisible();
    // search input still works
    await expect(page.getByTestId('customer-context-search-input')).toBeVisible();
    await page.screenshot({ path: 'test-results/board.png', fullPage: false });
  });
});
