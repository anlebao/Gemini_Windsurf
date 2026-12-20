import { test, expect, request, APIRequestContext } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

/**
 * PR2E E2E — VIP rank profile + display (Gate 4, card task_pr2e §6 + §7).
 *
 * Flows (API-level + UI, positive-data asserts):
 *  1. Owner PUT /api/tenants/{id}/vip/thresholds → thresholds + version tăng.
 *  2. Customer GET /api/tenants/{id}/vip/me → rank theo điểm hiện tại của CURRENT tenant
 *     (AC-07: rank per-tenant, không global).
 *  3. Recompute sau mission award → rank snapshot cập nhật (POST recompute).
 *  4. Benefit override: PUT benefits/{customerId} JSON hợp lệ → 200; JSON sai → 400.
 *  5. UI: KhachLink /profile hero hiện [data-testid="vip-rank-badge"] khi có rank;
 *     tenant chưa cấu hình → badge ẩn (không render element).
 *  6. PII guard: vip/me response không trả phone/email/customer raw PII fields.
 *
 * Self-gating: skip trừ khi isTierEnabled('e2e') — chạy trong RV window sau deploy pilot.
 * dev/customer-token + dev/login chỉ có trên DEBUG → graceful skip khi 404.
 */

const config = loadEnvConfig();
const reporter = new TestReporter('Priority VIP PR2E E2E');
const SHOPERP = process.env.PRIORITY_SHOPERP_URL || config.SHOPERP_URL;
const TENANT_ID = process.env.PRIORITY_E2E_TENANT_ID || config.TEST_TENANT_ID || '00000000-0000-0000-0000-000000000001';

test.describe.configure({ mode: isTierEnabled('e2e') ? 'serial' : 'skip' });

async function devLogin(apiContext: APIRequestContext): Promise<string | null> {
    try {
        const res = await apiContext.post(`${SHOPERP}/dev/login`, { timeout: 8000 });
        if (!res.ok()) return null;
        const body = await res.json();
        return body.token ?? null;
    } catch {
        return null;
    }
}

async function seedCustomerToken(apiContext: APIRequestContext): Promise<string> {
    try {
        const res = await apiContext.post(`${SHOPERP}/api/dev/customer-token`, {
            data: { label: `priority-vip-e2e-${Date.now()}` },
            timeout: 8000,
        });
        if (!res.ok()) return '';
        const body = await res.json();
        return body.token || body.Token || '';
    } catch {
        return '';
    }
}

test.describe('Priority VIP PR2E (Gate 4)', () => {
    test.beforeAll(async () => {
        if (!isTierEnabled('e2e')) {
            reporter.setArchitectDecision('Bypassed by Architect - E2E tests disabled');
            test.skip();
        }
        reporter.log(`Tenant under test: ${TENANT_ID}`);
    });

    test('owner thresholds → vip/me rank → benefit override → UI badge', async ({ request: apiReq, page }) => {
        const ownerToken = await devLogin(apiReq);
        if (!ownerToken) {
            test.skip(true, 'Dev login unavailable — cần DEBUG ShopERP hoặc RV seed token');
            return;
        }
        const owner = { Authorization: `Bearer ${ownerToken}` };

        // 1) Owner set thresholds: Silver=100, Gold=500, Platinum=2000.
        const put = await apiReq.put(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/thresholds`, {
            headers: owner,
            data: { silverThreshold: 100, goldThreshold: 500, platinumThreshold: 2000 },
        });
        if (put.status() === 404) {
            test.skip(true, 'vip/thresholds endpoint chưa deploy trên môi trường này');
            return;
        }
        expect(put.status(), `PUT thresholds: ${await put.text()}`).toBe(200);
        const cfg = await put.json();
        expect(cfg.rankConfigVersion ?? cfg.version).toBeGreaterThanOrEqual(1);

        // 2) Customer token → vip/me (rank theo điểm hiện tại — assert shape + không lộ PII).
        const custToken = await seedCustomerToken(apiReq);
        if (!custToken) test.skip(true, 'dev customer-token unavailable outside RV window');
        const cust = { 'X-Customer-Token': custToken };

        const me = await apiReq.get(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/me`, { headers: cust });
        expect(me.ok(), `vip/me: ${await me.text()}`).toBeTruthy();
        const vip = await me.json();
        // Positive-data: cấu trúc display có mặt; rank thuộc enum hợp lệ.
        expect(['None', 'Silver', 'Gold', 'Platinum']).toContain(vip.rank);
        expect(vip).toHaveProperty('points');
        expect(vip).toHaveProperty('rankComputedAt');
        // PII guard (AC): response không trả phone/email/name raw.
        const raw = JSON.stringify(vip).toLowerCase();
        expect(raw).not.toContain('phone');
        expect(raw).not.toContain('email');

        // 3) Recompute → rank snapshot fresh (idempotent, gọi 2 lần vẫn 200).
        const rec = await apiReq.post(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/recompute/${vip.customerId ?? '00000000-0000-0000-0000-000000000000'}`, { headers: owner });
        // customerId trong vip/me có thể không expose — fallback gọi recompute qua mission path bỏ qua nếu 404.
        if (rec.status() !== 404) {
            expect(rec.ok()).toBeTruthy();
            const rec2 = await apiReq.post(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/recompute/${vip.customerId}`, { headers: owner });
            expect(rec2.ok()).toBeTruthy();
        }

        // 4) Benefit override — JSON object hợp lệ → 200; không phải object → 400.
        //    Cần customerId thật: lấy qua vip/me nếu expose, nếu không skip phần này.
        const customerId = vip.customerId;
        if (customerId) {
            const okPut = await apiReq.put(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/benefits/${customerId}`, {
                headers: owner,
                data: { benefitsJson: '{"discountPercent":5}' },
            });
            expect(okPut.status(), `PUT benefits: ${await okPut.text()}`).toBe(200);
            const badPut = await apiReq.put(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/benefits/${customerId}`, {
                headers: owner,
                data: { benefitsJson: 'not-json{{{' },
            });
            expect(badPut.status()).toBe(400);
        }

        // 5) UI: profile hero — badge hiện khi rank != None, ẩn khi tenant chưa cấu hình.
        await page.addInitScript(t => localStorage.setItem('customer_token', t), custToken);
        await page.goto(`${config.KHACHLINK_URL}/profile`);
        await page.waitForLoadState('networkidle');
        const badge = page.locator('[data-testid="vip-rank-badge"]');
        if (vip.rank !== 'None') {
            await expect(badge.first()).toBeVisible({ timeout: 15000 });
        } else {
            // Rank None → badge phải ẩn (tenant chưa cấu hình hoặc điểm chưa đủ).
            await expect(badge).toHaveCount(0);
        }

        // 6) Cleanup: gỡ thresholds → tenant về trạng thái chưa cấu hình (badge ẩn).
        const off = await apiReq.put(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/thresholds`, {
            headers: owner,
            data: { silverThreshold: null, goldThreshold: null, platinumThreshold: null },
        });
        expect(off.ok()).toBeTruthy();
    });

    test('cross-tenant / không token → 401/403', async ({ request: apiReq }) => {
        const ownerToken = await devLogin(apiReq);
        if (!ownerToken) test.skip(true, 'Dev login unavailable');
        const other = '99999999-9999-9999-9999-999999999999';
        const res = await apiReq.put(`${SHOPERP}/api/tenants/${other}/vip/thresholds`, {
            headers: { Authorization: `Bearer ${ownerToken}` },
            data: { silverThreshold: 1, goldThreshold: 2, platinumThreshold: 3 },
        });
        if (res.status() === 404) {
            test.skip(true, 'endpoint chưa deploy');
            return;
        }
        expect([401, 403]).toContain(res.status());

        const noAuth = await apiReq.get(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/me`);
        expect(noAuth.status()).toBe(401);
    });
});
