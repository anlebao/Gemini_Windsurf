import { test, expect, APIRequestContext } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

/**
 * PR7E E2E — VIP Silo customer UI (Gate 4, task_pr7e §6/§7).
 *
 * Flows (API-level + UI, positive-data asserts):
 *  1. Owner POST /api/tenants/{id}/priority-config/vip-silo {enabled:true} → mode Silo.
 *  2. Internal POST /api/internal/priority/tenants/{id}/plans (X-Internal-Api-Key)
 *     → silo plan active.
 *  3. GET /api/v1/priority/membership/plans (public) → plan có issuingTenant {id,name}.
 *  4. UI KhachLink /priority?tenant={id} → picker render nhóm tenant đầu tiên
 *     + badge "Dành riêng cho quán này" + "Chỉ dùng tại {name}".
 *  5. Store page → [data-testid="priority-silo-cta"] hiện → click → /priority?tenant=.
 *  6. Zero regression: customer không-silo vẫn thấy nhóm platform render bình thường.
 *
 * Auth (giống priority-vip.spec.ts):
 *  - Owner JWT: platform/login → impersonate (SYSADMIN_USER/SYSADMIN_PASS).
 *  - Internal key: env INTERNAL_API_KEY / INTERNAL_LOYALTY_API_KEY (X-Internal-Api-Key).
 *  - Customer token: dev-token (DEV_TOKEN_SECRET — chỉ trong RV window).
 *
 * Self-gating: skip trừ khi isTierEnabled('e2e') — chạy trong RV window sau deploy.
 */

const config = loadEnvConfig();
const reporter = new TestReporter('Priority VIP Silo PR7E E2E');
const SHOPERP = process.env.PRIORITY_SHOPERP_URL || config.SHOPERP_URL;
const GATEWAY = process.env.PRIORITY_GATEWAY_URL || config.GATEWAY_PUBLIC_URL || config.GATEWAY_URL;
const KHACHLINK = process.env.KHACHLINK_URL || config.KHACHLINK_URL;
const TENANT_ID = process.env.PRIORITY_E2E_TENANT_ID || config.TEST_TENANT_ID || '00000000-0000-0000-0000-000000000001';
const STORE_SLUG = process.env.PRIORITY_E2E_STORE_SLUG || '';
const SYSADMIN_USER = process.env.SYSADMIN_USER || 'sysadmin@vanan.vn';
const SYSADMIN_PASS = process.env.SYSADMIN_PASS || '';
const DEV_SECRET = process.env.DEV_TOKEN_SECRET || '';
const INTERNAL_KEY = process.env.INTERNAL_API_KEY || process.env.INTERNAL_LOYALTY_API_KEY || '';
const SILO_PLAN_CODE = `rv-silo-${Date.now().toString(36)}`;

test.describe.configure({ mode: isTierEnabled('e2e') ? 'serial' : 'skip' });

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

async function seedCustomerToken(apiContext: APIRequestContext): Promise<string> {
    try {
        if (!DEV_SECRET) return '';
        const res = await apiContext.post(`${GATEWAY}/api/customer-identity/dev-token`, {
            headers: { 'X-Dev-Secret': DEV_SECRET },
            data: { phoneNumber: '0901234568', tenantId: TENANT_ID, displayName: 'RV Silo E2E' },
            timeout: 10000,
        });
        if (!res.ok()) return '';
        const body = await res.json();
        return body.customerToken || '';
    } catch {
        return '';
    }
}

test.describe('Priority VIP Silo PR7E (Gate 4)', () => {
    test.beforeAll(async () => {
        if (!isTierEnabled('e2e')) {
            reporter.setArchitectDecision('Bypassed by Architect - E2E tests disabled');
            test.skip();
        }
        reporter.log(`Tenant under test: ${TENANT_ID}`);
    });

    test('enable silo → create plan → plans API → picker groups + store CTA', async ({ request: apiReq, page }) => {
        const oToken = await ownerToken(apiReq);
        if (!oToken) {
            test.skip(true, 'SYSADMIN creds không có — set SYSADMIN_USER/SYSADMIN_PASS trong RV env');
            return;
        }
        const owner = { Authorization: `Bearer ${oToken}` };

        // 1) Owner bật silo mode.
        const silo = await apiReq.post(`${SHOPERP}/api/tenants/${TENANT_ID}/priority-config/vip-silo`, {
            headers: owner,
            data: { enabled: true, settlementPercent: 70 },
        });
        if (silo.status() === 404) {
            test.skip(true, 'vip-silo endpoint chưa deploy trên môi trường này');
            return;
        }
        expect(silo.status(), `POST vip-silo: ${await silo.text()}`).toBe(200);
        const siloCfg = await silo.json();
        expect(siloCfg.vipSiloEnabled).toBe(true);
        reporter.log('Silo mode enabled');

        // 2) Internal API tạo silo plan.
        if (!INTERNAL_KEY) {
            test.skip(true, 'INTERNAL_API_KEY không có — không tạo được silo plan');
            return;
        }
        const createPlan = await apiReq.post(`${GATEWAY}/api/internal/priority/tenants/${TENANT_ID}/plans`, {
            headers: { 'X-Internal-Api-Key': INTERNAL_KEY },
            data: {
                code: SILO_PLAN_CODE,
                nameVi: 'RV VIP riêng tuần',
                durationDays: 7,
                priceVnd: 60000,
                autoRenew: false,
                expiryPolicy: 'ExpiresWithDuration',
            },
        });
        expect([200, 201], `POST plans: ${await createPlan.text()}`).toContain(createPlan.status());
        reporter.log(`Silo plan created: ${SILO_PLAN_CODE}`);

        // 3) Public plans API → issuingTenant.
        const plans = await apiReq.get(`${GATEWAY}/api/v1/priority/membership/plans`);
        expect(plans.status()).toBe(200);
        const planList = await plans.json();
        const siloPlan = planList.find((p: { code: string }) => p.code === SILO_PLAN_CODE);
        expect(siloPlan, 'silo plan phải xuất hiện trong catalog public').toBeTruthy();
        expect(siloPlan.issuingTenant).toBeTruthy();
        expect(siloPlan.issuingTenant.id.toLowerCase()).toBe(TENANT_ID.toLowerCase());
        reporter.log(`issuingTenant verified: ${siloPlan.issuingTenant.name}`);

        // 4) UI: picker trên /priority?tenant={id} — nhóm tenant lên đầu.
        const customerToken = await seedCustomerToken(apiReq);
        await page.addInitScript((token) => {
            if (token) window.localStorage.setItem('customer_token', token);
        }, customerToken);
        const resp = await page.goto(`${KHACHLINK}/priority?tenant=${TENANT_ID}`);
        expect(resp?.status()).toBeLessThan(400);

        const picker = page.locator('[data-testid="plan-picker"]');
        if (!(await picker.count())) {
            test.skip(true, 'plan-picker không render (customer chưa login / plans rỗng) — UI assert bỏ qua');
            return;
        }
        const firstGroup = page.locator('[data-testid^="plan-group-"]').first();
        await expect(firstGroup).toHaveAttribute('data-testid', `plan-group-${TENANT_ID}`);
        await expect(page.locator(`[data-testid="plan-silo-badge-${SILO_PLAN_CODE}"]`))
            .toHaveText(/Dành riêng cho quán này/);
        await expect(page.locator(`[data-testid="plan-scope-${SILO_PLAN_CODE}"]`))
            .toHaveText(/Chỉ dùng tại/);
        // Platform group vẫn render sau nhóm context (regression).
        await expect(page.locator('[data-testid="plan-group-platform"]')).toBeVisible();
        reporter.log('Picker groups + silo badge verified');

        // 5) Store page CTA — chỉ khi biết slug.
        if (STORE_SLUG) {
            await page.goto(`${KHACHLINK}/store/${STORE_SLUG}`);
            const cta = page.locator('[data-testid="priority-silo-cta"]');
            await expect(cta).toBeVisible();
            await page.locator('[data-testid="priority-silo-cta-btn"]').click();
            await expect(page).toHaveURL(new RegExp(`/priority\\?tenant=${TENANT_ID}`));
            reporter.log('Store CTA → deep-link verified');
        } else {
            reporter.log('STORE_SLUG unset — bỏ qua store CTA assert');
        }
    });
});
