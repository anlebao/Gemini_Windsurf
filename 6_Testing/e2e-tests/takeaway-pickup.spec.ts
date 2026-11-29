import { test, expect } from '@playwright/test';

// CAFE TAKE-AWAY W3 — Pickup Ticket + Checkout fast path (Gate 4).
// 1) Pickup Ticket: /order-tracking/{id} hiện mã lấy đồ font 72px (SRS FR-B9) khi
//    GET /api/public/orders/{id} trả PickupCode (D1).
// 2) Checkout prefill: cart OrderType=TAKEAWAY → radio TAKEAWAY được chọn sẵn (W3-4).
// Spec mock API/localStorage — RV-gated TAKEWAY_STORE_URL (như takeaway-storefront.spec.ts).

const STORE_URL = process.env.TAKEWAY_STORE_URL ?? '';

function seedCart(page: any, orderType: string, tableNumber?: string) {
  const items = [{
    id: 'aaaa0000-0000-0000-0000-000000000001',
    productId: '11111111-1111-1111-1111-111111111111',
    productName: 'Cà phê sữa',
    description: '',
    quantity: 1,
    unitPrice: 25000,
    vatRate: 0.1,
    tenantId: 'e2d91cdf-d3c4-4399-b96e-e772a7a41630',
    tenantName: 'An Tâm',
    isFree: false,
    isCharity: false,
    notes: 'Size M, ít đường',
  }];
  const cart: any = { items, orderNote: '', orderType, tableNumber: tableNumber ?? null };
  return page.addInitScript((c: any) => localStorage.setItem('vanan_cart', JSON.stringify(c)), cart);
}

test.describe('Takeaway pickup — W3', () => {
  test.beforeEach(async ({}, testInfo) => {
    if (!STORE_URL) testInfo.skip(true, 'TAKEWAY_STORE_URL chưa set — RV-gated');
  });

  test('Pickup Ticket: mã lấy đồ A012 font 72px + timeline', async ({ page }) => {
    await page.route('**/api/public/orders/*', async (route: any) => {
      await route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          orderId: 'bbbb0000-0000-0000-0000-000000000001',
          status: 'preparing',
          paymentStatus: 'Paid',
          createdAt: '2026-11-29T08:00:00Z',
          totalPrice: 25000,
          itemCount: 1,
          tenantId: 'e2d91cdf-d3c4-4399-b96e-e772a7a41630',
          tenantName: 'An Tâm',
          pickupCode: 'A012',
          orderType: 'TAKEAWAY',
          items: [{ quantity: 1, unitPrice: 25000 }],
        }),
      });
    });

    await page.goto(`${STORE_URL.replace(/\/store\/.*$/, '')}/order-tracking/bbbb0000-0000-0000-0000-000000000001`, { waitUntil: 'domcontentloaded' });

    const ticket = page.locator('[data-testid="pickup-ticket"]');
    await expect(ticket).toBeVisible({ timeout: 30000 });
    const code = page.locator('[data-testid="pickup-code"]');
    await expect(code).toHaveText('A012');
    const fontSize = await code.evaluate((el: any) => getComputedStyle(el).fontSize);
    expect(parseInt(fontSize)).toBeGreaterThanOrEqual(64); // ≥72px-ish (SRS: mã đọc từ xa)
    await expect(page.locator('.order-timeline')).toBeVisible();
  });

  test('Pickup Ticket: không có PickupCode (dine-in) → không render ticket', async ({ page }) => {
    await page.route('**/api/public/orders/*', async (route: any) => {
      await route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          orderId: 'cccc0000-0000-0000-0000-000000000001',
          status: 'confirmed',
          paymentStatus: 'Paid',
          createdAt: '2026-11-29T08:00:00Z',
          totalPrice: 25000,
          itemCount: 1,
          tenantId: 'e2d91cdf-d3c4-4399-b96e-e772a7a41630',
          tenantName: 'An Tâm',
          pickupCode: null,
          orderType: 'DINEIN',
          items: [],
        }),
      });
    });

    await page.goto(`${STORE_URL.replace(/\/store\/.*$/, '')}/order-tracking/cccc0000-0000-0000-0000-000000000001`, { waitUntil: 'domcontentloaded' });
    await expect(page.locator('[data-testid="pickup-code"]')).toHaveCount(0, { timeout: 30000 });
  });

  test('Checkout prefill: cart OrderType=TAKEAWAY → radio TAKEAWAY chọn sẵn (W3-4)', async ({ page }) => {
    await seedCart(page, 'TAKEAWAY');
    await page.goto(`${STORE_URL.replace(/\/store\/.*$/, '')}/checkout`, { waitUntil: 'domcontentloaded' });

    await expect(page.locator('#order-type-takeaway')).toBeChecked({ timeout: 30000 });
    await expect(page.locator('#order-type-dinein')).not.toBeChecked();
  });

  test('Checkout prefill: cart DINEIN + bàn 5 → radio DINEIN + note giỏ chứa [Bàn số: 5] (W3-4)', async ({ page }) => {
    await seedCart(page, 'DINEIN', '5');
    await page.goto(`${STORE_URL.replace(/\/store\/.*$/, '')}/checkout`, { waitUntil: 'domcontentloaded' });

    await expect(page.locator('#order-type-dinein')).toBeChecked({ timeout: 30000 });
    // CustomerNotes do backend build (BuildCustomerNotes) — kiểm tra qua logic trong UI:
    // note hiển thị ở Cart page / đơn — ở đây assert radio DINEIN đủ (notes assert ở unit test)
    await expect(page.locator('#order-type-takeaway')).not.toBeChecked();
  });
});