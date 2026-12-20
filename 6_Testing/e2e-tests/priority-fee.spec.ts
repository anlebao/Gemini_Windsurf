import { test, expect, APIRequestContext } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

/**
 * PR2D E2E — Priority service fee at checkout (Gate 4, card §6 E2E + §7 RV).
 *
 * Flows (API-level, positive-data asserts):
 *  1. Owner POST /api/tenants/{id}/priority-config (PercentOfOrder) → GET trả version mới.
 *  2. Gateway POST /api/public/orders/fee-preview với opt-in → applies=true, fee đúng %.
 *  3. fee-preview không opt-in → applies=false (fail-safe, không lộ config).
 *  4. Đổi config → version tăng, fee-preview phản ánh mức mới (no retroactive qua UI order flow).
 *
 * Self-gating: skip trừ khi isTierEnabled('e2e') — chạy trong RV window sau deploy pilot.
 * dev/login chỉ có trên DEBUG ShopERP → graceful skip khi 404.
 */

const config = loadEnvConfig();
const reporter = new TestReporter('Priority Fee PR2D E2E');
const SHOPERP = process.env.PRIORITY_SHOPERP_URL || config.SHOPERP_URL;
const GATEWAY = process.env.PRIORITY_GATEWAY_URL || config.GATEWAY_PUBLIC_URL || config.GATEWAY_URL;
const TENANT_ID = process.env.PRIORITY_E2E_TENANT_ID || config.TEST_TENANT_ID;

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

test.describe('Priority Service Fee PR2D (Gate 4)', () => {
    test.beforeAll(async () => {
        if (!isTierEnabled('e2e')) {
            reporter.setArchitectDecision('Bypassed by Architect - E2E tests disabled');
            test.skip();
        }
        reporter.log('Starting Priority Fee E2E...');
    });

    test('owner config → fee-preview đúng % → đổi config → mức mới', async ({ request }) => {
        const token = await devLogin(request);
        if (!token) {
            test.skip(true, 'Dev login unavailable — cần DEBUG ShopERP hoặc RV seed token');
            return;
        }
        const headers = { Authorization: `Bearer ${token}` };

        // 1) POST v1: 5% → GET trả current + history.
        const post = await request.post(`${SHOPERP}/api/tenants/${TENANT_ID}/priority-config`, {
            headers,
            data: { mode: 'PercentOfOrder', serviceFeePercent: 5, reason: 'e2e-pr2d' },
        });
        if (post.status() === 404) {
            test.skip(true, 'priority-config endpoint chưa deploy trên môi trường này');
            return;
        }
        expect(post.status(), `POST config: ${await post.text()}`).toBe(200);
        const v1 = await post.json();
        expect(v1.version).toBeGreaterThanOrEqual(1);
        expect(v1.serviceFeePercent).toBe(5);

        const get = await request.get(`${SHOPERP}/api/tenants/${TENANT_ID}/priority-config`, { headers });
        expect(get.ok()).toBeTruthy();
        const cfg = await get.json();
        expect(cfg.current.version).toBe(v1.version);
        expect(cfg.history.length).toBeGreaterThanOrEqual(1);

        // 2) fee-preview opt-in trên đơn 200k → 5% = 10.000đ (positive-data assert).
        //    Lưu ý: cần replica PG đã sync (outbox up-sync có độ trễ) → retry ngắn.
        const preview = async () => {
            const r = await request.post(`${GATEWAY}/api/public/orders/fee-preview`, {
                data: {
                    tenantId: TENANT_ID,
                    customerPriorityOptIn: true,
                    subTotal: 200000,
                    discountAmount: 0,
                },
            });
            return r.ok() ? r.json() : null;
        };
        let fee = await preview();
        for (let i = 0; i < 6 && !(fee?.applies && fee?.fee === 10000); i++) {
            await new Promise(r => setTimeout(r, 5000));
            fee = await preview();
        }
        expect(fee?.applies, `preview: ${JSON.stringify(fee)} — PG replica chưa sync?`).toBe(true);
        expect(fee.fee).toBe(10000);
        expect(fee.version).toBe(v1.version);

        // 3) Không opt-in → applies=false (fail-safe).
        const noOpt = await request.post(`${GATEWAY}/api/public/orders/fee-preview`, {
            data: { tenantId: TENANT_ID, customerPriorityOptIn: false, subTotal: 200000, discountAmount: 0 },
        });
        expect(noOpt.ok()).toBeTruthy();
        expect((await noOpt.json()).applies).toBe(false);

        // 4) Config mới 8% → version tăng + preview đúng mức mới.
        const post2 = await request.post(`${SHOPERP}/api/tenants/${TENANT_ID}/priority-config`, {
            headers,
            data: { mode: 'PercentOfOrder', serviceFeePercent: 8, reason: 'e2e-pr2d-v2' },
        });
        expect(post2.ok()).toBeTruthy();
        const v2 = await post2.json();
        expect(v2.version).toBe(v1.version + 1);

        let fee2 = await preview();
        for (let i = 0; i < 6 && fee2?.fee !== 16000; i++) {
            await new Promise(r => setTimeout(r, 5000));
            fee2 = await preview();
        }
        expect(fee2?.fee).toBe(16000); // 8% của 200k
        expect(fee2?.version).toBe(v2.version);

        // 5) Cleanup: trả mode None → khách mới không bị thu phí sau test.
        const off = await request.post(`${SHOPERP}/api/tenants/${TENANT_ID}/priority-config`, {
            headers,
            data: { mode: 'None', reason: 'e2e-pr2d-cleanup' },
        });
        expect(off.ok()).toBeTruthy();
    });

    test('non-owner / cross-tenant → 403 hoặc 401', async ({ request }) => {
        const token = await devLogin(request);
        if (!token) {
            test.skip(true, 'Dev login unavailable');
            return;
        }
        // TenantId route ≠ claim → Forbid (403); không token → 401.
        const other = '99999999-9999-9999-9999-999999999999';
        const res = await request.get(`${SHOPERP}/api/tenants/${other}/priority-config`, {
            headers: { Authorization: `Bearer ${token}` },
        });
        if (res.status() === 404) {
            test.skip(true, 'endpoint chưa deploy');
            return;
        }
        expect([401, 403]).toContain(res.status());

        const anon = await request.get(`${SHOPERP}/api/tenants/${TENANT_ID}/priority-config`);
        expect(anon.status()).toBe(401);
    });
});
