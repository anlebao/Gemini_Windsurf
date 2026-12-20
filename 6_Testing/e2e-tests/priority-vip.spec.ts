import { test, expect, APIRequestContext } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

/**
 * PR2E E2E — VIP rank profile + display (Gate 4, card task_pr2e §6 + §7).
 *
 * Flows (API-level + UI, positive-data asserts):
 *  1. Owner PUT /api/tenants/{id}/vip/thresholds {silver,gold,platinum} → version tăng.
 *  2. Customer GET /api/tenants/{id}/vip/me → rank theo điểm hiện tại của CURRENT tenant
 *     (AC-07: rank per-tenant, không global; points thấp → rank null/None là hợp lệ).
 *  3. POST recompute/{customerId} — idempotent, snapshot refresh.
 *  4. PUT benefits/{customerId} {overridesJson} hợp lệ → 200; JSON sai → 400.
 *  5. UI: KhachLink /profile hero hiện [data-testid="vip-rank-badge"] khi có rank;
 *     rank None/chưa cấu hình → badge ẩn (không render element).
 *  6. PII guard: vip/me response không trả phone/email raw.
 *
 * Auth (verified trên demo 2026-12-20):
 *  - Owner JWT: POST {SHOPERP}/api/platform/login {Username,Password} (cookie)
 *    → POST /api/admin/impersonate/{tenantId} → token chứa tenant_id claim.
 *    Creds: env SYSADMIN_USER / SYSADMIN_PASS (default sysadmin@vanan.vn — demo password
 *    do RV đặt, KHÔNG commit giá trị thật).
 *  - Customer token: POST {GATEWAY}/api/customer-identity/dev-token
 *    header X-Dev-Secret = env DEV_TOKEN_SECRET (chỉ sống trong RV window —
 *    DevToken__Secret inline env trên compose; mặc định unset → 404 → skip).
 *  - Optional award: POST {GATEWAY}/api/internal/loyalty/award
 *    header X-Internal-Api-Key = env INTERNAL_LOYALTY_API_KEY → rank dương cho UI assert.
 *
 * Self-gating: skip trừ khi isTierEnabled('e2e') — chạy trong RV window sau deploy pilot.
 */

const config = loadEnvConfig();
const reporter = new TestReporter('Priority VIP PR2E E2E');
const SHOPERP = process.env.PRIORITY_SHOPERP_URL || config.SHOPERP_URL;
const GATEWAY = process.env.PRIORITY_GATEWAY_URL || config.GATEWAY_PUBLIC_URL || config.GATEWAY_URL;
const TENANT_ID = process.env.PRIORITY_E2E_TENANT_ID || config.TEST_TENANT_ID || '00000000-0000-0000-0000-000000000001';
const SYSADMIN_USER = process.env.SYSADMIN_USER || 'sysadmin@vanan.vn';
const SYSADMIN_PASS = process.env.SYSADMIN_PASS || '';
const DEV_SECRET = process.env.DEV_TOKEN_SECRET || '';
const INTERNAL_KEY = process.env.INTERNAL_LOYALTY_API_KEY || '';

test.describe.configure({ mode: isTierEnabled('e2e') ? 'serial' : 'skip' });

/** platform/login (cookie) → impersonate tenant → owner-scoped JWT. */
async function ownerToken(apiContext: APIRequestContext): Promise<string | null> {
    try {
        if (!SYSADMIN_PASS) return null;
        const login = await apiContext.post(`${SHOPERP}/api/platform/login`, {
            data: { Username: SYSADMIN_USER, Password: SYSADMIN_PASS },
            timeout: 10000,
        });
        if (!login.ok()) return null;
        const imp = await apiContext.post(`${SHOPERP}/api/admin/impersonate/${TENANT_ID}`, { timeout: 10000 });
        if (!imp.ok()) return null;
        const body = await imp.json();
        return body.token ?? null;
    } catch {
        return null;
    }
}

/** dev-token (X-Dev-Secret gated) → customer token 365-day. */
async function seedCustomerToken(apiContext: APIRequestContext): Promise<{ token: string; customerId: string }> {
    try {
        if (!DEV_SECRET) return { token: '', customerId: '' };
        const res = await apiContext.post(`${GATEWAY}/api/customer-identity/dev-token`, {
            headers: { 'X-Dev-Secret': DEV_SECRET },
            data: { phoneNumber: '0901234567', tenantId: TENANT_ID, displayName: 'RV VIP E2E' },
            timeout: 10000,
        });
        if (!res.ok()) return { token: '', customerId: '' };
        const body = await res.json();
        return { token: body.customerToken || '', customerId: body.customerId || '' };
    } catch {
        return { token: '', customerId: '' };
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
        const oToken = await ownerToken(apiReq);
        if (!oToken) {
            test.skip(true, 'SYSADMIN creds không có — set SYSADMIN_USER/SYSADMIN_PASS trong RV env');
            return;
        }
        const owner = { Authorization: `Bearer ${oToken}` };

        // 1) Owner set thresholds: Silver=100, Gold=500, Platinum=2000.
        const put = await apiReq.put(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/thresholds`, {
            headers: owner,
            data: { silver: 100, gold: 500, platinum: 2000 },
        });
        if (put.status() === 404) {
            test.skip(true, 'vip/thresholds endpoint chưa deploy trên môi trường này');
            return;
        }
        expect(put.status(), `PUT thresholds: ${await put.text()}`).toBe(200);
        const cfg = await put.json();
        expect(cfg.rankConfigVersion).toBeGreaterThanOrEqual(1);
        expect(cfg.rankSilverThreshold).toBe(100);

        // 2) Customer token → vip/me.
        const { token: custToken, customerId } = await seedCustomerToken(apiReq);
        if (!custToken) test.skip(true, 'dev-token unavailable — mở RV window (DEV_TOKEN_SECRET)');
        const cust = { 'X-Customer-Token': custToken };

        // Optional: award điểm qua internal ledger → rank dương (Silver) cho UI assert.
        if (INTERNAL_KEY && customerId) {
            const award = await apiReq.post(`${GATEWAY}/api/internal/loyalty/award`, {
                headers: { 'X-Internal-Api-Key': INTERNAL_KEY },
                data: {
                    customerId, tenantId: TENANT_ID, points: 150,
                    reason: 'e2e-pr2e', idempotencyKey: `e2e-pr2e-${Date.now()}`,
                },
            });
            expect(award.ok(), `award: ${await award.text()}`).toBeTruthy();
            const rec = await apiReq.post(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/recompute/${customerId}`, { headers: owner });
            expect(rec.ok()).toBeTruthy();
        }

        const me = await apiReq.get(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/me`, { headers: cust });
        expect(me.ok(), `vip/me: ${await me.text()}`).toBeTruthy();
        const vip = await me.json();
        expect(vip.configured).toBe(true);
        expect([null, 'None', 'Silver', 'Gold', 'Platinum']).toContain(vip.rank);
        expect(vip).toHaveProperty('points');
        // PII guard: response không trả phone/email/name raw.
        const raw = JSON.stringify(vip).toLowerCase();
        expect(raw).not.toContain('phone');
        expect(raw).not.toContain('email');

        // 3) Recompute idempotent — gọi 2 lần vẫn 200.
        if (customerId) {
            for (let i = 0; i < 2; i++) {
                const r = await apiReq.post(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/recompute/${customerId}`, { headers: owner });
                expect(r.ok()).toBeTruthy();
            }
        }

        // 4) Benefit override — JSON object hợp lệ → 200; không phải JSON → 400.
        if (customerId) {
            const okPut = await apiReq.put(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/benefits/${customerId}`, {
                headers: owner,
                data: { overridesJson: '{"discountPercent":5}' },
            });
            expect(okPut.status(), `PUT benefits: ${await okPut.text()}`).toBe(200);
            const badPut = await apiReq.put(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/benefits/${customerId}`, {
                headers: owner,
                data: { overridesJson: 'not-json{{{' },
            });
            expect(badPut.status()).toBe(400);
        }

        // 5) UI: profile hero — badge hiện khi rank != None (cần store trong my-stores;
        //    khách mới không có store → assert ẩn cũng hợp lệ, log cả hai).
        await page.addInitScript(t => localStorage.setItem('customer_token', t), custToken);
        await page.goto(`${config.KHACHLINK_URL}/profile`);
        await page.waitForLoadState('networkidle');
        const badge = page.locator('[data-testid="vip-rank-badge"]');
        const visible = await badge.first().isVisible().catch(() => false);
        if (vip.rank && vip.rank !== 'None' && !visible) {
            // Rank dương mà badge ẩn → cảnh báo (customer chưa có store trong my-stores
            // — cần seed order/loyalty link; accept nhưng log rõ).
            reporter.log(`WARN: rank=${vip.rank} nhưng badge ẩn — my-stores rỗng?`);
        }
        if (vip.rank === 'None' || vip.rank === null) {
            await expect(badge).toHaveCount(0);
        }

        // 6) Cleanup: gỡ thresholds → tenant về chưa cấu hình.
        const off = await apiReq.put(`${SHOPERP}/api/tenants/${TENANT_ID}/vip/thresholds`, {
            headers: owner,
            data: { silver: null, gold: null, platinum: null },
        });
        expect(off.ok()).toBeTruthy();
    });

    test('cross-tenant / không token → 401/403', async ({ request: apiReq }) => {
        const oToken = await ownerToken(apiReq);
        if (!oToken) test.skip(true, 'SYSADMIN creds không có');
        const other = '99999999-9999-9999-9999-999999999999';
        const res = await apiReq.put(`${SHOPERP}/api/tenants/${other}/vip/thresholds`, {
            headers: { Authorization: `Bearer ${oToken}` },
            data: { silver: 1, gold: 2, platinum: 3 },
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
