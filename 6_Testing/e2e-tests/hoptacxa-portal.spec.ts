import { test, expect } from '@playwright/test';
import { loadEnvConfig } from '../utils/env-config';

// Task W2-2 (Gate 4 rules — UI layout change → E2E bắt buộc).
// Hoptacxa portal landing (Profile=Hoptacxa): hero + module cards +
// "Các hợp tác xã" + "Cửa hàng thành viên" sections, mobile 375px.
// Env: HOPTACXA_URL (default https://hoptacxa.timlathay.com).

const config = loadEnvConfig();
const BASE = process.env.HOPTACXA_URL || 'https://hoptacxa.timlathay.com';

test.use({
  baseURL: BASE,
  storageState: { cookies: [], origins: [] }, // guest — portal là public surface
  viewport: { width: 375, height: 812 },
});

test.describe('Hoptacxa portal landing (W2-2) @mobile', () => {
  test('hero + module cards + sections render trên 375px', async ({ page }) => {
    await page.goto('/', { waitUntil: 'networkidle' });

    // Portal landing thay commerce home
    await expect(page.locator('.hoptacxa-portal')).toBeVisible({ timeout: 30000 });
    await expect(page.locator('.htx-hero-title')).toContainText('Hợp tác xã');

    // Module cards: 6 ô (Cơm từ thiện, Cộng tác viên, Quyền lợi TV, Hồ sơ gia nhập, Mua chung, Sàn việc)
    const modules = page.locator('.htx-module-card');
    await expect(modules).toHaveCount(6);
    await expect(page.locator('.htx-module-card', { hasText: 'Cơm từ thiện' })).toBeVisible();
    await expect(page.locator('.htx-module-card', { hasText: 'Hồ sơ gia nhập' })).toBeVisible();
    await expect(page.locator('.htx-module-card', { hasText: 'Sắp ra mắt' }).first()).toBeVisible();

    // Sections
    await expect(page.locator('#htx-coops')).toBeVisible();
    await expect(page.locator('.htx-section-title', { hasText: 'Các hợp tác xã' })).toBeVisible();

    // Không overflow ngang ở 375px
    const scrollWidth = await page.evaluate(() => document.documentElement.scrollWidth);
    expect(scrollWidth).toBeLessThanOrEqual(376);
  });

  test('member cards (nếu có data) mang data-tenant-id cho W3 AI attach', async ({ page }) => {
    await page.goto('/', { waitUntil: 'networkidle' });
    await expect(page.locator('.hoptacxa-portal')).toBeVisible({ timeout: 30000 });

    // Đợi data load xong: Blazor WASM boot + fetch xong thì spinner biến mất (_loading=false
    // phủ cả 2 section). KHÔNG count ngay sau networkidle — WASM chưa kịp boot/fetch.
    await expect(page.locator('.hoptacxa-portal .spinner-border')).toHaveCount(0, { timeout: 40000 });

    const memberCards = page.locator('.htx-member-card');
    const count = await memberCards.count();
    if (count === 0) {
      test.skip(true, 'Chưa có HTX/member data trên prod — empty state hợp lệ');
    }
    // Mỗi member card phải có tenant id (W3 contextual attach contract)
    for (let i = 0; i < count; i++) {
      const tid = await memberCards.nth(i).getAttribute('data-tenant-id');
      expect(tid).toBeTruthy();
    }
  });

  // CE-2.4 (Gate 4): HTX card phải có nút "Gia nhập HTX" → /membership/register/{tenantId}
  // — đây là entry point duy nhất vào flow đăng ký thành viên (trước đây là orphan page).
  test('HTX cards có nút Gia nhập HTX link tới membership register', async ({ page }) => {
    await page.goto('/', { waitUntil: 'networkidle' });
    await expect(page.locator('.hoptacxa-portal')).toBeVisible({ timeout: 30000 });

    // Đợi WASM boot + cooperatives fetch xong (spinner biến mất) trước khi count —
    // networkidle fire trước khi WASM kịp gọi API → count=0 giả (skip sai).
    await expect(page.locator('.hoptacxa-portal .spinner-border')).toHaveCount(0, { timeout: 40000 });

    const joinButtons = page.locator('.htx-join-btn');
    const count = await joinButtons.count();
    if (count === 0) {
      test.skip(true, 'Chưa có HTX data trên prod — empty state hợp lệ');
    }
    for (let i = 0; i < count; i++) {
      const href = await joinButtons.nth(i).getAttribute('href');
      expect(href).toMatch(/^\/membership\/register\/[0-9a-f-]{36}$/i);
    }

    // Module card "Hồ sơ gia nhập" → /membership/my (tracking page)
    const trackingCard = page.locator('.htx-module-card', { hasText: 'Hồ sơ gia nhập' });
    await expect(trackingCard).toHaveAttribute('href', '/membership/my');
  });
});
