// RV W4-V6 — ArrivalNote JSON → panel hiển thị "anh RV · Ô tô · 2 người · ao so mi trang".
import { test, expect } from '@playwright/test';

test.describe('CC-V6 note', () => {
  test('panel renders guard arrival note', async ({ page }) => {
    await page.goto('/counter/customer-context');
    await page.waitForTimeout(4000);
    const row = page.locator('[data-testid="recent-arrivals"] ul li', { hasText: 'RV6NOTE' });
    await expect(row).toBeVisible({ timeout: 15000 });
    await expect(row).toContainText('anh RV');
    await expect(row).toContainText('Ô tô');
    await expect(row).toContainText('2 người');
    await expect(row).toContainText('ao so mi trang');
  });
});
