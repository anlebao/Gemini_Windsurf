import { test, expect, request } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

/**
 * PR2A E2E — Priority door-QR check-in (Gate 4, card §4.8 + §10).
 *
 * Flows:
 *  1. Door QR URL /priority/checkin/{tenantId}?src=door → logged-out user sees
 *     login card (no customer_token → no API call made).
 *  2. Logged-in + opted-in + Presence consent → page auto-checks-in (Qr method)
 *     → success card + expiresAt visible; API assert session row via
 *     GET /api/v1/priority/sessions/active.
 *  3. Idempotent re-entry: reload page → same session, no duplicate.
 *  4. Customer opted out / feature OFF → generic deny state (403), retry CTA.
 *  5. PII guard: public responses never expose customerId/name/phone.
 *
 * Self-gating: skips entirely unless isTierEnabled('e2e') — production RV runs it
 * explicitly after a pilot tenant is enabled (same convention as priority-optin.spec.ts).
 */

const config = loadEnvConfig();
const reporter = new TestReporter('Priority Check-In E2E');

test.describe.configure({ mode: isTierEnabled('e2e') ? 'parallel' : 'skip' });

// Pilot tenant: a dedicated RV tenant, never the mass-market default.
const TENANT_ID = process.env.PRIORITY_E2E_TENANT_ID || '00000000-0000-0000-0000-000000000001';
const REQUIRED_PURPOSES = ['IdentityProcessing', 'Presence', 'ProfileSharing'];

async function seedCustomerToken(apiContext: any, label: string): Promise<string> {
    // Dev/test customer-token endpoint is only available in RV windows; absent → skip.
    const resp = await apiContext.post('/api/dev/customer-token', {
        data: { label: `priority-checkin-e2e-${label}-${Date.now()}` },
    });
    if (!resp.ok()) return '';
    const body = await resp.json();
    return body.token || body.Token || '';
}

async function setFeatureFlag(apiContext: any, enabled: boolean): Promise<boolean> {
    const resp = await apiContext.post('/api/dev/priority/feature-flag', {
        data: { tenantId: TENANT_ID, enabled },
    });
    return resp.ok();
}

async function optIn(apiContext: any, token: string): Promise<void> {
    await apiContext.post('/api/v1/priority/opt-in', {
        headers: { 'X-Customer-Token': token },
        data: {
            tenantId: TENANT_ID,
            grants: REQUIRED_PURPOSES.map(p => ({ purpose: p, accepted: true })),
            idempotencyKey: `e2e-checkin-optin-${Date.now()}`,
        },
    });
}

async function getActiveSession(apiContext: any, token: string) {
    const resp = await apiContext.get(`/api/v1/priority/sessions/active?tenantId=${TENANT_ID}`, {
        headers: { 'X-Customer-Token': token },
    });
    if (!resp.ok()) return { httpStatus: resp.status(), active: null };
    const body = await resp.json();
    return { httpStatus: resp.status(), active: body.active ?? null, raw: body };
}

test.describe('PR2A — Priority door-QR check-in E2E', () => {
    test.beforeAll(async () => {
        if (!isTierEnabled('e2e')) {
            reporter.setArchitectDecision('Bypassed — e2e tier disabled');
            test.skip();
        }
        reporter.log(`Tenant under test: ${TENANT_ID}`);
    });

    test('1: logged-out user sees login card, no check-in call', async ({ page }) => {
        await page.goto(`${config.KHACHLINK_URL}/priority/checkin/${TENANT_ID}?src=door`);
        await page.waitForLoadState('networkidle');

        await expect(page.locator('[data-testid="priority-checkin-login"]')).toBeVisible();
        await expect(page.locator('[data-testid="priority-checkin-success"]')).toHaveCount(0);
    });

    test('2: opted-in customer auto-checks-in → success card + API session assert', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'checkin');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await setFeatureFlag(api, true);
        await optIn(api, token);

        await page.addInitScript(t => localStorage.setItem('customer_token', t), token);
        await page.goto(`${config.KHACHLINK_URL}/priority/checkin/${TENANT_ID}?src=door`);
        await page.waitForLoadState('networkidle');

        await expect(page.locator('[data-testid="priority-checkin-success"]')).toBeVisible();
        await expect(page.locator('[data-testid="priority-checkin-expires"]')).toBeVisible();

        // API positive assert — open session exists with Qr method + sane expiry.
        const { active } = await getActiveSession(api, token);
        expect(active).not.toBeNull();
        expect(active.status).toBe('Open');
        expect(active.checkInMethod).toBe('Qr');
        expect(new Date(active.expiresAt).getTime()).toBeGreaterThan(Date.now());
        await api.dispose();
    });

    test('3: idempotent re-entry — reload returns same session, no duplicate', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'idem');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await setFeatureFlag(api, true);
        await optIn(api, token);

        await page.addInitScript(t => localStorage.setItem('customer_token', t), token);
        await page.goto(`${config.KHACHLINK_URL}/priority/checkin/${TENANT_ID}?src=door`);
        await page.waitForLoadState('networkidle');
        await expect(page.locator('[data-testid="priority-checkin-success"]')).toBeVisible();
        const first = await getActiveSession(api, token);
        expect(first.active).not.toBeNull();

        await page.reload();
        await page.waitForLoadState('networkidle');
        await expect(page.locator('[data-testid="priority-checkin-success"]')).toBeVisible();
        const second = await getActiveSession(api, token);
        expect(second.active).not.toBeNull();
        expect(second.active.sessionId).toBe(first.active.sessionId); // same open session
        await api.dispose();
    });

    test('4: opted-out customer → generic deny state + retry CTA', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'denied');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await setFeatureFlag(api, true);
        // No opt-in → eligibility gate must deny (403) with generic error.

        await page.addInitScript(t => localStorage.setItem('customer_token', t), token);
        await page.goto(`${config.KHACHLINK_URL}/priority/checkin/${TENANT_ID}?src=door`);
        await page.waitForLoadState('networkidle');

        await expect(page.locator('[data-testid="priority-checkin-error"]')).toBeVisible();
        await expect(page.locator('[data-testid="priority-checkin-success"]')).toHaveCount(0);
        await expect(page.getByRole('button', { name: 'Thử lại' })).toBeVisible();
        await api.dispose();
    });

    test('5: PII guard — public check-in/active payloads carry no customer identifiers', async () => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'pii');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await setFeatureFlag(api, true);
        await optIn(api, token);

        const checkIn = await api.post('/api/v1/priority/check-in', {
            headers: { 'X-Customer-Token': token },
            data: { tenantId: TENANT_ID, method: 'Qr' },
        });
        expect(checkIn.status()).toBeGreaterThanOrEqual(200);
        expect(checkIn.status()).toBeLessThan(300);
        const checkInBody = JSON.stringify(await checkIn.json());
        expect(checkInBody).not.toMatch(/customerId/i);
        expect(checkInBody).not.toMatch(/phone|fullName|displayName/i);

        const { raw } = await getActiveSession(api, token);
        const activeBody = JSON.stringify(raw ?? {});
        expect(activeBody).not.toMatch(/customerId/i);
        expect(activeBody).not.toMatch(/phone|fullName|displayName/i);
        await api.dispose();
    });
});
