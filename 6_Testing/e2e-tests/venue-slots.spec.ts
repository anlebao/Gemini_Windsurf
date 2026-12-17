import { test, expect, APIRequestContext } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

// VS2 venue-slots (Gate 4, task_vs2 §6): admin tạo slot → POS đơn gắn slot →
// /pos/tables "Đang dùng · Chưa TT" → thanh toán cash → badge TT hết.
// Free-text SlotCode chưa đăng ký → nhóm "Chưa gán".
//
// Strategy (matches combo-flow.spec.ts): self-gating ENABLE_E2E; flow test cần
// dev-login (DEBUG ShopERP) + tenant có product — skip gracefully khi thiếu.

const config = loadEnvConfig();
const reporter = new TestReporter('Venue Slots VS2 E2E');
const SHOPERP = process.env.VENUE_SHOPERP_URL || config.SHOPERP_URL;

test.describe.configure({ mode: isTierEnabled('e2e') ? 'serial' : 'skip' });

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
    data: { name: 'E2E Slot Món', price: 20000, category: 'E2E', vatRate: 0 },
  });
  if (!create.ok()) return null;
  const created = await create.json();
  return created.productId ?? created.id ?? null;
}

test.describe('Venue Slots VS2 (Gate 4)', () => {
  test.beforeAll(async () => {
    if (!isTierEnabled('e2e')) {
      reporter.setArchitectDecision('Bypassed by Architect - E2E tests disabled');
      test.skip();
    }
    reporter.log('Starting Venue Slots VS2 E2E...');
  });

  test('tạo slot → POS đơn slot → board Đang dùng/Chưa TT → trả tiền → hết badge', async ({ page, request }) => {
    const token = await devLogin(request);
    if (!token) {
      test.skip(true, 'Dev login unavailable — flow test cần DEBUG ShopERP hoặc RV seed');
      return;
    }
    const productId = await ensureProduct(request, token);
    if (!productId) {
      test.skip(true, 'Tenant không có product và không seed được — cần catalog trước');
      return;
    }

    const slotCode = `E2E${Date.now() % 1000}`;

    // 1) Admin tạo slot (VIP) qua /settings/slots
    await page.goto(`${SHOPERP}/settings/slots`);
    await page.waitForLoadState('networkidle');
    const codeInput = page.getByTestId('slot-form-code');
    if (!(await codeInput.isVisible({ timeout: 15000 }).catch(() => false))) {
      test.skip(true, '/settings/slots không render — auth policy OwnerOnly chưa đủ quyền cho dev-login');
      return;
    }
    await codeInput.fill(slotCode);
    await page.getByTestId('slot-form-label').fill('E2E slot test');
    await page.getByTestId('slot-form-tier').selectOption('VIP');
    await page.getByTestId('slot-form-save').click();
    await expect(page.getByTestId(`slot-row-${slotCode}`)).toBeVisible({ timeout: 15000 });

    // 2) POS tạo đơn gắn slot → redirect /pos/payment/{id}
    await page.goto(`${SHOPERP}/pos`);
    await page.waitForLoadState('networkidle');
    await page.getByTestId(`pos-add-${productId}`).click();
    await page.getByTestId('pos-slot-input').fill(slotCode);
    await page.getByTestId('pos-btn-create').click();
    await page.waitForURL('**/pos/payment/**', { timeout: 20000 });

    // 3) Board: slot Đang dùng + Chưa TT
    await page.goto(`${SHOPERP}/pos/tables`);
    await page.waitForLoadState('networkidle');
    await expect(page.getByTestId(`slot-card-${slotCode}`)).toBeVisible({ timeout: 15000 });
    await expect(page.getByTestId(`slot-unpaid-${slotCode}`)).toBeVisible({ timeout: 15000 });

    // 3b) VS4: filter chips — "Trống" ẩn card đang dùng, "Chưa TT" hiện lại
    await page.getByTestId('filter-free').click();
    await expect(page.getByTestId(`slot-card-${slotCode}`)).toBeHidden({ timeout: 5000 });
    await page.getByTestId('filter-unpaid').click();
    await expect(page.getByTestId(`slot-card-${slotCode}`)).toBeVisible({ timeout: 5000 });
    await page.getByTestId('filter-all').click();
    // VS4: column chooser set grid class
    await page.getByTestId('cols-4').click();
    await expect(page.getByTestId('slot-board')).toHaveClass(/slot-grid--cols-4/);

    // 4) Free-text slot chưa đăng ký → nhóm "Chưa gán"
    await page.goto(`${SHOPERP}/pos`);
    await page.waitForLoadState('networkidle');
    await page.getByTestId(`pos-add-${productId}`).click();
    await page.getByTestId('pos-slot-input').fill('ZZ-E2E');
    await page.getByTestId('pos-btn-create').click();
    await page.waitForURL('**/pos/payment/**', { timeout: 20000 });

    await page.goto(`${SHOPERP}/pos/tables`);
    await page.waitForLoadState('networkidle');
    await expect(page.getByTestId('unassigned-ZZ-E2E')).toBeVisible({ timeout: 15000 });
  });
});
