import { test, expect, APIRequestContext } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

/**
 * PR7F E2E — VIP Silo owner UI + admin oversight (Gate 4, task_pr7f §6).
 *
 * Flows (API-level + UI, positive-data asserts):
 *  1. Dev login Owner (DEBUG ShopERP) → JWT + cookie session.
 *  2. API POST /api/tenants/{id}/priority-config/vip-silo {enabled:true} → 200.
 *  3. API POST /api/priority/plans (owner proxy → gateway internal) → silo plan created.
 *  4. API GET /api/priority/plans → plan listed (positive-data).
 *  5. UI ShopERP /settings/vip-silo → page + toggle + plan row + report card render.
 *  6. Cleanup: deactivate plan + silo off.
 *
 * Auth: POST {SHOPERP}/dev/login/owner — chỉ có trên DEBUG ShopERP / RV window;
 * 404 → graceful skip (giống priority-fee.spec.ts). UI dùng localStorage.staff_token.
 *
 * Self-gating: skip trừ khi isTierEnabled('e2e') — chạy trong RV window sau deploy.
 */

const config = loadEnvConfig();
const reporter = new TestReporter('Priority VIP Silo Owner PR7F E2E');
const SHOPERP = process.env.PRIORITY_SHOPERP_URL || config.SHOPERP_URL;
const TENANT_ID = process.env.PRIORITY_E2E_TENANT_ID || config.TEST_TENANT_ID || '00000000-0000-0000-0000-000000000001';
const PLAN_CODE = `rv-silo-owner-${Date.now().toString(36)}`;

test.describe.configure({ mode: isTierEnabled('e2e') ? 'serial' : 'skip' });

async function devOwnerLogin(apiContext: APIRequestContext): Promise<string | null> {
    try {
        const res = await apiContext.post(`${SHOPERP}/dev/login/owner`, { timeout: 8000 });
        if (!res.ok()) return null;
        const body = await res.json();
        return body.token ?? null;
    } catch {
        return null;
    }
}

test.describe('PR7F — VIP Silo owner settings + admin oversight', () => {
    test.beforeAll(async () => {
        if (!isTierEnabled('e2e')) {
            reporter.setArchitectDecision('Bypassed — e2e tier disabled');
            test.skip();
        }
        reporter.log(`Tenant under test: ${TENANT_ID}, plan code: ${PLAN_CODE}`);
    });

    test('1: owner API flow — enable silo, create + list plan', async ({ request }) => {
        const token = await devOwnerLogin(request);
        if (!token) test.skip(true, 'Dev owner login unavailable — cần DEBUG ShopERP / RV window');
        const headers = { Authorization: `Bearer ${token}` };

        // Enable silo (settlement 70% to tenant).
        const enable = await request.post(`${SHOPERP}/api/tenants/${TENANT_ID}/priority-config/vip-silo`, {
            headers, data: { enabled: true, settlementPercent: 70 },
        });
        expect(enable.ok()).toBeTruthy();

        // Create silo plan via owner proxy (caps: price ≤500k, duration ≤90d).
        const create = await request.post(`${SHOPERP}/api/priority/plans`, {
            headers,
            data: {
                code: PLAN_CODE, nameVi: `RV gói riêng ${PLAN_CODE}`,
                durationDays: 7, priceVnd: 49000, autoRenew: false,
                expiryPolicy: 'ExpiresWithDuration', grantsAnnualDiscount: false,
            },
        });
        expect(create.ok()).toBeTruthy();

        // List → plan must appear (positive-data assert — T4).
        const list = await request.get(`${SHOPERP}/api/priority/plans`, { headers });
        expect(list.ok()).toBeTruthy();
        const plans = await list.json();
        const mine = (plans.items ?? plans).find((p: any) => p.code === PLAN_CODE);
        expect(mine).toBeTruthy();
        expect(mine.priceVnd).toBe(49000);
        reporter.log(`Created silo plan ${PLAN_CODE} via owner API`);
    });

    test('2: owner UI — /settings/vip-silo renders sections + plan row', async ({ page, request }) => {
        const token = await devOwnerLogin(request);
        if (!token) test.skip(true, 'Dev owner login unavailable — cần DEBUG ShopERP / RV window');
        const headers = { Authorization: `Bearer ${token}` };

        await request.post(`${SHOPERP}/api/tenants/${TENANT_ID}/priority-config/vip-silo`, {
            headers, data: { enabled: true, settlementPercent: 70 },
        });

        await page.addInitScript(t => localStorage.setItem('staff_token', t), token);
        await page.goto(`${SHOPERP}/settings/vip-silo`, { waitUntil: 'domcontentloaded' });

        await expect(page.locator('[data-testid="vip-silo-page"]')).toBeVisible({ timeout: 15000 });
        await expect(page.locator('[data-testid="silo-config-card"]')).toBeVisible();
        await expect(page.locator('[data-testid="silo-enabled-toggle"]')).toBeChecked();
        await expect(page.locator('[data-testid="silo-plan-form-card"]')).toBeVisible();
        await expect(page.locator('[data-testid="silo-report-card"]')).toBeVisible();

        // Plan created in test 1 must render as a row (positive-data).
        const row = page.locator(`[data-testid="silo-plan-${PLAN_CODE}"]`);
        await expect(row).toBeVisible({ timeout: 10000 });
        await expect(row).toContainText('49.000');
        reporter.log('Owner page rendered with silo plan row');
    });

    test('3: cleanup — deactivate plan + silo off', async ({ request }) => {
        const token = await devOwnerLogin(request);
        if (!token) test.skip(true, 'Dev owner login unavailable');
        const headers = { Authorization: `Bearer ${token}` };

        const deact = await request.post(`${SHOPERP}/api/priority/plans/${PLAN_CODE}/deactivate`, { headers });
        expect(deact.ok()).toBeTruthy();

        const off = await request.post(`${SHOPERP}/api/tenants/${TENANT_ID}/priority-config/vip-silo`, {
            headers, data: { enabled: false },
        });
        expect(off.ok()).toBeTruthy();
        reporter.log('Cleanup done — plan deactivated, silo disabled');
    });
});
