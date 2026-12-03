import { test, expect } from '@playwright/test';

// T1 Kiosk — RV L4: device camera + kiosk mode.
// Chạy: GUARDAPP_URL=https://timlathay.com/guard npx playwright test guard-kiosk.spec.ts
// Cần --use-fake-device-for-media-stream cho getUserMedia trong headless.
//
// NOTE: fullscreen/wakeLock API trong headless có thể no-op — test assert
// không crash + video có stream (fake device), không assert fullscreen thật.

const BASE = process.env.GUARDAPP_URL || 'http://localhost:5000';

test.describe('Guard kiosk (T1)', () => {
  test.use({ permissions: ['camera'] });

  test('kiosk page hides navigation', async ({ page }) => {
    await page.goto(`${BASE}/kiosk`);
    await expect(page.locator('.guard-nav')).toHaveCount(0);
    await expect(page.getByText('Vào chế độ kiosk')).toBeVisible({ timeout: 30000 });
  });

  test('fake device capture stores to offline queue', async ({ page }) => {
    await page.goto(`${BASE}/kiosk`);

    // Vào kiosk mode (fullscreen/wakeLock có thể no-op headless — chỉ cần không crash).
    await page.getByText('Vào chế độ kiosk').click();
    await expect(page.locator('#kioskVideo')).toBeVisible();

    await page.getByText('Bật camera').click();
    // Fake device stream — video playing.
    await page.waitForFunction(() => {
      const v = document.getElementById('kioskVideo') as HTMLVideoElement;
      return v && v.videoWidth > 0;
    }, null, { timeout: 15000 });

    await page.getByText('Chụp', { exact: true }).click();
    await expect(page.locator('.guard-kiosk-preview img')).toBeVisible({ timeout: 10000 });
    await expect(page.getByText('hàng đợi offline')).toBeVisible();
  });

  test('offline issue still works on kiosk path', async ({ page, context }) => {
    await page.goto(`${BASE}/kiosk`);
    await page.getByText('Vào chế độ kiosk').click();
    await page.getByText('Bật camera').click();
    await page.waitForFunction(() => {
      const v = document.getElementById('kioskVideo') as HTMLVideoElement;
      return v && v.videoWidth > 0;
    }, null, { timeout: 15000 });

    await context.setOffline(true);
    await page.getByText('Chụp', { exact: true }).click();
    await expect(page.locator('.guard-kiosk-preview img')).toBeVisible({ timeout: 10000 });
  });
});
