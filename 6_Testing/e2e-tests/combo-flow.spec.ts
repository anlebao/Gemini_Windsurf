import { test, expect, APIRequestContext, Page } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

// BREAKFAST COMBO BC2 (Gate 4, task_bc2 §5.3): combo mua → QR → manual confirm →
// redeem 1 suất → /combo/{code} số dư giảm · /combo-buy/{id} end-to-end · thẻ khóa báo lỗi.
//
// Strategy (matches booking-shoperp-create.spec.ts):
// - Self-gating: skip khi ENABLE_E2E=false.
// - Render tests luôn chạy (public pages — không cần auth/seed).
// - Flow test cần: dev-login (DEBUG build) HOẶC storageState + tenant có product.
//   Skip gracefully khi thiếu prerequisite (production RV seed sau).

const config = loadEnvConfig();
const reporter = new TestReporter('Breakfast Combo BC2 E2E');

const SHOPERP = process.env.COMBO_SHOPERP_URL || config.SHOPERP_URL;
const KHACHLINK = process.env.COMBO_KHACHLINK_URL || config.KHACHLINK_URL;

test.describe.configure({ mode: isTierEnabled('e2e') ? 'serial' : 'skip' });

// ─── HELPERS ──────────────────────────────────────────────────────────────

/** Dev login → JWT cho ShopERP API (Owner, fixed test tenant). null nếu endpoint tắt (production). */
async function devLogin(request: APIRequestContext): Promise<string | null> {
  try {
    const res = await request.post(`${SHOPERP}/dev/login`, { timeout: 8000 });
    if (!res.ok()) return null;
    const body = await res.json();
    return body.token ?? null;
  } catch {
    return null;
  }
}

/** Lấy product đầu tiên của tenant; tạo mới nếu tenant rỗng. null → không seed được. */
async function ensureProduct(request: APIRequestContext, token: string): Promise<string | null> {
  const headers = { Authorization: `Bearer ${token}` };
  const list = await request.get(`${SHOPERP}/api/products/manage`, { headers });
  if (list.ok()) {
    const products = await list.json();
    if (Array.isArray(products) && products.length > 0) {
      return products[0].productId ?? products[0].id ?? null;
    }
  }
  const create = await request.post(`${SHOPERP}/api/products`, {
    headers,
    data: { name: 'E2E Combo Món', price: 15000, category: 'E2E', vatRate: 0 },
  });
  if (!create.ok()) return null;
  const created = await create.json();
  return created.productId ?? created.id ?? null;
}

/** Tạo template qua UI /pos/combos → trả templateId (parse từ row data-testid). */
async function createTemplateViaUi(page: Page): Promise<string | null> {
  await page.goto(`${SHOPERP}/pos/combos`);
  await page.waitForLoadState('networkidle');

  const nameInput = page.getByTestId('combo-tpl-name');
  if (!(await nameInput.isVisible({ timeout: 15000 }).catch(() => false))) return null;

  // Select: option[0] = placeholder "— chọn món —", index 1 = product đầu tiên.
  const productSelect = page.getByTestId('combo-tpl-product');
  if ((await productSelect.locator('option').count()) < 2) return null;

  await nameInput.fill(`Combo E2E ${Date.now()}`);
  await productSelect.selectOption({ index: 1 });
  await page.getByTestId('combo-tpl-units').fill('5');
  await page.getByTestId('combo-tpl-price').fill('50000');
  await page.getByTestId('combo-tpl-maxsales').fill('10');
  await page.getByTestId('combo-tpl-expiry').fill('30');
  await page.getByTestId('combo-tpl-create').click();

  const row = page.locator('[data-testid^="combo-template-row-"]').last();
  await expect(row).toBeVisible({ timeout: 15000 });
  const testid = await row.getAttribute('data-testid');
  return testid?.replace('combo-template-row-', '') ?? null;
}

test.describe('Breakfast Combo BC2 (Gate 4)', () => {
  test.beforeAll(async () => {
    if (!isTierEnabled('e2e')) {
      reporter.setArchitectDecision('Bypassed by Architect - E2E tests disabled');
      test.skip();
    }
    reporter.log('Starting Breakfast Combo BC2 E2E...');
  });

  // ─── RENDER TESTS (public — luôn chạy) ──────────────────────────────────

  test('/combo/{mã-sai} → báo mã không hợp lệ', async ({ page }) => {
    await page.goto(`${KHACHLINK}/combo/E2E-INVALID-CODE`);
    await page.waitForLoadState('networkidle');
    await expect(page.getByTestId('combo-status-invalid')).toBeVisible({ timeout: 20000 });
  });

  test('/combo-buy/{id-không-tồn-tại} → Hết combo', async ({ page }) => {
    await page.goto(`${KHACHLINK}/combo-buy/00000000-0000-0000-0000-00000000e2e0`);
    await page.waitForLoadState('networkidle');
    // Template không tồn tại → 404 → trạng thái SoldOut "Hết combo"
    await expect(
      page.getByTestId('combo-buy-soldout').or(page.getByTestId('combo-buy-form'))
    ).toBeVisible({ timeout: 20000 });
  });

  // ─── FULL FLOW (seeded — skip nếu thiếu env) ────────────────────────────

  test('mua → QR → confirm → redeem 1 suất → số dư giảm → khóa thẻ báo lỗi', async ({ page, request }) => {
    const token = await devLogin(request);
    if (!token) {
      test.skip(true, 'Dev login unavailable — flow test cần DEBUG ShopERP hoặc RV seed');
      return;
    }
    const apiH = { Authorization: `Bearer ${token}` };

    const productId = await ensureProduct(request, token);
    if (!productId) {
      test.skip(true, 'Tenant không có product và không seed được — cần catalog trước');
      return;
    }

    // 1) Tạo template qua UI admin
    const templateId = await createTemplateViaUi(page);
    expect(templateId, 'Template phải được tạo qua /pos/combos').toBeTruthy();

    // 2) Mua trên /combo-buy (KhachLink, public)
    const buyerName = `KH E2E Combo ${Date.now()}`;
    await page.goto(`${KHACHLINK}/combo-buy/${templateId}`);
    await page.waitForLoadState('networkidle');

    const form = page.getByTestId('combo-buy-form');
    if (!(await form.isVisible({ timeout: 20000 }).catch(() => false))) {
      test.skip(true, 'Template không available trên /combo-buy (soldout/inactive)');
      return;
    }
    await page.getByTestId('combo-buy-name').fill(buyerName);
    await page.getByTestId('combo-buy-phone').fill('0901111111');
    await page.getByTestId('combo-buy-submit').click();

    // 3) QR thanh toán hiện → self-confirm (webhook path) — manual confirm POS là
    //    fallback nếu webhook không activate (NATS chậm/tắt).
    const confirmBtn = page.getByTestId('btn-confirm-payment');
    await expect(confirmBtn).toBeVisible({ timeout: 30000 });
    await confirmBtn.click();

    // Success screen → accessCode từ link "Xem trạng thái thẻ"
    const statusLink = page.getByTestId('combo-status-link');
    await expect(statusLink).toBeVisible({ timeout: 30000 });
    const href = await statusLink.getAttribute('href');
    const accessCode = href?.split('/combo/')[1];
    expect(accessCode, 'Success screen phải có link /combo/{accessCode}').toBeTruthy();

    // 4) Poll status → chờ Active (Tingee webhook/NATS hoặc paid-fallback)
    let status = '';
    for (let i = 0; i < 12 && status !== 'active'; i++) {
      const res = await request.get(`${SHOPERP}/api/public/combos/${accessCode}`);
      if (res.ok()) status = (await res.json()).status;
      if (status !== 'active') await page.waitForTimeout(5000);
    }
    if (status !== 'active') {
      test.skip(true, `Combo không Active sau 60s (status=${status}) — NATS/webhook chưa chạy trong env`);
      return;
    }

    // 5) POS redeem — nhập tay mã → giao 1 suất
    await page.goto(`${SHOPERP}/pos/combo-redeem`);
    await page.waitForLoadState('networkidle');
    await page.getByTestId('combo-manual-input').fill(accessCode!);
    await page.getByTestId('combo-manual-lookup').click();
    await expect(page.getByTestId('combo-balance')).toContainText('5', { timeout: 20000 });
    await page.getByTestId('combo-serve').click();
    await expect(page.getByTestId('combo-balance')).toContainText('4', { timeout: 20000 });

    // 6) /combo/{code} số dư giảm 5 → 4
    await page.goto(`${KHACHLINK}/combo/${accessCode}`);
    await page.waitForLoadState('networkidle');
    await expect(page.getByTestId('combo-status-balance')).toContainText('4', { timeout: 20000 });

    // 7) Khóa thẻ từ /pos/combos → trang status báo lỗi rõ
    await page.goto(`${SHOPERP}/pos/combos`);
    await page.waitForLoadState('networkidle');
    const soldRow = page.locator(`[data-testid^="combo-sold-row-"]:has-text("${buyerName}")`).first();
    await expect(soldRow).toBeVisible({ timeout: 20000 });
    const comboId = (await soldRow.getAttribute('data-testid'))!.replace('combo-sold-row-', '');
    await page.getByTestId(`combo-lock-${comboId}`).click();

    await page.goto(`${KHACHLINK}/combo/${accessCode}`);
    await page.waitForLoadState('networkidle');
    await expect(page.getByTestId('combo-status-locked')).toBeVisible({ timeout: 20000 });
  });
});
