// RV W4-V6 — settings toggles (F1) + panel (prod).
import { test, expect } from '@playwright/test';

test.describe('CC-V6 prod', () => {
  test('settings page shows 5 greeting require toggles', async ({ page }) => {
    await page.goto('/settings/shop-features');
    await page.waitForTimeout(4000);
    for (const id of ['plate-photo', 'plate-text', 'customer-photo', 'phone', 'name']) {
      await expect(page.getByTestId(`toggle-greeting-req-${id}`)).toBeVisible({ timeout: 15000 });
    }
  });
});
