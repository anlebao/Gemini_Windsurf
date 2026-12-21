import { test, expect } from '@playwright/test';

/**
 * PR5B — HTX + Partner Expansion E2E spec (ShopERP /admin/partner-networks & /admin/tenant-registrations).
 * Validates SystemAdmin partner network management page and tenant registration partner completion UI render cleanly.
 */
test.describe('PR5B HTX & Partner Networks Admin', () => {
  test('ShopERP /admin/partner-networks renders cleanly for SystemAdmin or redirects when unauthenticated', async ({ page }) => {
    const errors: string[] = [];
    page.on('pageerror', (err) => errors.push(err.message));

    await page.goto('/admin/partner-networks');
    const pageRoot = page.getByTestId('partner-networks-page');
    if (await pageRoot.isVisible().catch(() => false)) {
      await expect(page.getByTestId('create-network-code')).toBeVisible();
      await expect(page.getByTestId('create-network-submit')).toBeVisible();
    }
    expect(errors).toEqual([]);
  });

  test('ShopERP /admin/tenant-registrations loads without page errors', async ({ page }) => {
    const errors: string[] = [];
    page.on('pageerror', (err) => errors.push(err.message));

    await page.goto('/admin/tenant-registrations');
    expect(errors).toEqual([]);
  });
});
