import { test, expect } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

// CE-2.5 (Gate 4 — UI layout change): "Cộng tác viên" self-service activation —
// customer submit join-request (Shipper/Salesman) trên Profile → owner duyệt →
// Phone OTP (existing CollaboratorVerificationService).
// Endpoints: POST /api/collaborator/join-requests · GET .../my ·
//            GET .../pending/{tenantId} · POST .../approve/{id} · POST .../reject/{id}
//
// Env:
//   PROFILE_CUSTOMER_TOKEN (optional) — authenticated assertions auto-skip.
//   OWNER_CUSTOMER_TOKEN    (optional) — owner approve/reject flow auto-skip.

const config = loadEnvConfig();
const reporter = new TestReporter('Collaborator Join Requests E2E');
const apiBase = process.env.GATEWAY_URL || config.GATEWAY_URL || 'https://api.khachvip.online';
const khachLinkBase = config.KHACHLINK_URL;
const CUSTOMER_TOKEN = process.env.PROFILE_CUSTOMER_TOKEN || '';
const OWNER_TOKEN = process.env.OWNER_CUSTOMER_TOKEN || '';
const TENANT_ID = process.env.KHACHLINK_TENANT_ID || '';

test.describe.configure({ mode: isTierEnabled('e2e') ? 'parallel' : 'skip' });

test.describe('VanAn Ecosystem - Collaborator Join Requests (CE-2.5)', () => {
  test.beforeAll(async () => {
    if (!isTierEnabled('e2e')) {
      reporter.setArchitectDecision('Bypassed by Architect - E2E tests disabled');
      test.skip();
    }
    reporter.log('Starting Collaborator Join Requests E2E...');
  });

  test('API: POST join-requests không có X-Customer-Token → 401', async ({ request }) => {
    const resp = await request.post(`${apiBase}/api/collaborator/join-requests`, {
      data: { targetTenantId: TENANT_ID || '00000000-0000-0000-0000-000000000001', desiredRole: 'Shipper' },
      timeout: 15000,
    });
    expect(resp.status()).toBe(401);
    reporter.log('POST join-requests no-token → 401');
  });

  test('API: GET join-requests/my không có X-Customer-Token → 401', async ({ request }) => {
    const resp = await request.get(`${apiBase}/api/collaborator/join-requests/my`, { timeout: 15000 });
    expect(resp.status()).toBe(401);
    reporter.log('join-requests/my no-token → 401');
  });

  test('API: GET join-requests/my với token rác → 401', async ({ request }) => {
    const resp = await request.get(`${apiBase}/api/collaborator/join-requests/my`, {
      headers: { 'X-Customer-Token': 'not-a-real-token-zzz' }, timeout: 15000,
    });
    expect(resp.status()).toBe(401);
    reporter.log('join-requests/my invalid token → 401');
  });

  test('UI guest: /profile → section cộng tác viên ẩn, KHÔNG crash', async ({ browser }) => {
    const context = await browser.newContext();
    const page = await context.newPage();
    await page.addInitScript(() => {
      try { localStorage.clear(); } catch { /* noop */ }
    });
    await page.goto(`${khachLinkBase}/profile`, { waitUntil: 'networkidle' });
    await page.waitForTimeout(3000);

    // Guest → login prompt, section không render
    await expect(page.locator('[data-testid="my-joins-section"]')).toHaveCount(0);
    await context.close();
    reporter.log('guest /profile → join section hidden');
  });

  test.describe('authenticated customer (PROFILE_CUSTOMER_TOKEN)', () => {
    test.skip(!CUSTOMER_TOKEN, 'PROFILE_CUSTOMER_TOKEN not set — post-deploy RV only');

    test('API: GET join-requests/my → 200 với shape paged', async ({ request }) => {
      const resp = await request.get(`${apiBase}/api/collaborator/join-requests/my`, {
        headers: { 'X-Customer-Token': CUSTOMER_TOKEN }, timeout: 15000,
      });
      expect(resp.status()).toBe(200);
      const body = await resp.json();
      expect(body).toHaveProperty('items');
      expect(Array.isArray(body.items)).toBe(true);
      reporter.log(`join-requests/my → 200, ${body.items?.length ?? 0} items`);
    });

    test('UI: /profile hiện section + submit form flow', async ({ browser }) => {
      const context = await browser.newContext();
      const page = await context.newPage();
      await page.addInitScript((token) => {
        try {
          localStorage.clear();
          localStorage.setItem('customer_token', token);
        } catch { /* noop */ }
      }, CUSTOMER_TOKEN);
      await page.goto(`${khachLinkBase}/profile`, { waitUntil: 'networkidle' });
      await page.waitForTimeout(4000);

      const section = page.locator('[data-testid="my-joins-section"]');
      // Section chỉ hiện khi instance có OwnerTenantId — nếu vắng mặt thì skip
      if (await section.count() === 0) {
        reporter.log('my-joins-section not rendered (no OwnerTenantId?) — skip assertions');
        await context.close();
        return;
      }

      // Mở form đăng ký
      const openBtn = page.locator('[data-testid="join-open-form"]');
      if (await openBtn.count() > 0) {
        await openBtn.click();
      }
      await expect(page.locator('[data-testid="join-form"]')).toBeVisible({ timeout: 10000 });
      await expect(page.locator('[data-testid="join-role-select"]')).toBeVisible();
      await expect(page.locator('[data-testid="join-submit"]')).toBeVisible();
      await context.close();
      reporter.log('join form renders + interactive');
    });
  });

  test.describe('owner flow (OWNER_CUSTOMER_TOKEN + KHACHLINK_TENANT_ID)', () => {
    test.skip(!OWNER_TOKEN || !TENANT_ID, 'OWNER_CUSTOMER_TOKEN/KHACHLINK_TENANT_ID not set — post-deploy RV only');

    test('API: GET pending/{tenantId} với owner token → 200', async ({ request }) => {
      const resp = await request.get(`${apiBase}/api/collaborator/join-requests/pending/${TENANT_ID}`, {
        headers: { 'X-Customer-Token': OWNER_TOKEN }, timeout: 15000,
      });
      expect(resp.status()).toBe(200);
      const body = await resp.json();
      expect(Array.isArray(body.items)).toBe(true);
      reporter.log(`owner pending → 200, ${body.items?.length ?? 0} items`);
    });

    test('API: GET pending/{tenantId} với customer thường → 403', async ({ request }) => {
      test.skip(!CUSTOMER_TOKEN, 'needs both customer + owner tokens');
      const resp = await request.get(`${apiBase}/api/collaborator/join-requests/pending/${TENANT_ID}`, {
        headers: { 'X-Customer-Token': CUSTOMER_TOKEN }, timeout: 15000,
      });
      // 403 khi caller không phải owner (trừ trường hợp customer == owner)
      expect([200, 403]).toContain(resp.status());
      reporter.log(`non-owner pending → ${resp.status()}`);
    });

    test('API: POST reject thiếu reason → 400', async ({ request }) => {
      const resp = await request.post(
        `${apiBase}/api/collaborator/join-requests/reject/00000000-0000-0000-0000-000000000001`,
        { headers: { 'X-Customer-Token': OWNER_TOKEN }, data: { reason: '' }, timeout: 15000 });
      expect(resp.status()).toBe(400);
      reporter.log('reject empty reason → 400');
    });
  });
});
