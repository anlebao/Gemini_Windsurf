import { test, expect, request } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

/**
 * PR1D E2E — Priority opt-in / mode / opt-out (Gate 4, card §10.6).
 *
 * Flows:
 *  1. Tenant feature OFF → /profile has no Priority intro; baseline profile renders.
 *  2. Tenant feature ON (seeded via settings API) → intro appears.
 *  3. Customer opens intro, toggles each required consent, Marketing OFF → opt-in OK.
 *  4. API positive assert: priorityEnabled=true, priorityMode=true,
 *     3 required consents granted, Marketing NOT granted.
 *  5. Pause mode → reload persists OFF.
 *  6. Opt-out → flags false + non-identity consents revoked.
 *  7. Minor-restricted customer → blocked card, no opt-in CTA.
 *
 * Self-gating: skips entirely unless isTierEnabled('e2e') — production RV runs it
 * explicitly after a pilot tenant is enabled (card §13).
 */

const config = loadEnvConfig();
const reporter = new TestReporter('Priority Opt-In E2E');

test.describe.configure({ mode: isTierEnabled('e2e') ? 'parallel' : 'skip' });

// Pilot tenant: a dedicated RV tenant, never the mass-market default.
const TENANT_ID = process.env.PRIORITY_E2E_TENANT_ID || '00000000-0000-0000-0000-000000000001';
const REQUIRED_PURPOSES = ['IdentityProcessing', 'Presence', 'ProfileSharing'];

async function seedCustomerToken(apiContext: any, label: string): Promise<string> {
    // Dev/test customer-token endpoint is only available in RV windows; absent → skip.
    const resp = await apiContext.post('/api/dev/customer-token', {
        data: { label: `priority-e2e-${label}-${Date.now()}` },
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

async function getStatus(apiContext: any, token: string) {
    const resp = await apiContext.get(`/api/v1/priority/me?tenantId=${TENANT_ID}`, {
        headers: { 'X-Customer-Token': token },
    });
    if (!resp.ok()) return null;
    return resp.json();
}

test.describe('PR1D — Priority opt-in E2E', () => {
    test.beforeAll(async () => {
        if (!isTierEnabled('e2e')) {
            reporter.setArchitectDecision('Bypassed — e2e tier disabled');
            test.skip();
        }
        reporter.log(`Tenant under test: ${TENANT_ID}`);
    });

    test('1+2: feature OFF hides section; feature ON shows intro', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'visibility');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await setFeatureFlag(api, false);

        await page.addInitScript(t => localStorage.setItem('customer_token', t), token);
        await page.goto(`${config.KHACHLINK_URL}/profile`);
        await page.waitForLoadState('networkidle');

        await expect(page.locator('[data-testid="loyalty-hero"]')).toBeVisible();
        await expect(page.locator('[data-testid="priority-intro"]')).toHaveCount(0);

        await setFeatureFlag(api, true);
        await page.reload();
        await page.waitForLoadState('networkidle');
        await expect(page.locator('[data-testid="priority-intro"]')).toBeVisible();
        await api.dispose();
    });

    test('3+4: opt-in via toggles → flags + consents positive assert', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'optin');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await setFeatureFlag(api, true);

        await page.addInitScript(t => localStorage.setItem('customer_token', t), token);
        await page.goto(`${config.KHACHLINK_URL}/profile`);
        await page.waitForLoadState('networkidle');

        await page.locator('[data-testid="priority-intro-cta"]').click();
        await expect(page.locator('[data-testid="priority-consent-list"]')).toBeVisible();

        // No master checkbox; CTA disabled until all required toggles are ON.
        await expect(page.locator('[data-testid="priority-toggle-all"]')).toHaveCount(0);
        await expect(page.locator('[data-testid="priority-optin-cta"]')).toBeDisabled();

        for (const p of REQUIRED_PURPOSES) {
            await page.locator(`#consent-${p}`).check();
        }
        await expect(page.locator('[data-testid="priority-optin-cta"]')).toBeEnabled();
        await page.locator('[data-testid="priority-optin-cta"]').click();

        await expect(page.locator('[data-testid="priority-status"]')).toBeVisible();
        await expect(page.locator('[data-testid="priority-mode-badge"]')).toContainText('đang bật');

        // API positive assert — flags on, required granted, Marketing never implicit.
        const status = await getStatus(api, token);
        expect(status).not.toBeNull();
        expect(status.priorityEnabled).toBe(true);
        expect(status.priorityMode).toBe(true);
        const granted = status.purposes.filter((p: any) => p.granted).map((p: any) => p.purpose);
        for (const p of REQUIRED_PURPOSES) expect(granted).toContain(p);
        expect(granted).not.toContain('Marketing');
        await api.dispose();
    });

    test('5: pause mode persists across reload', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'mode');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await setFeatureFlag(api, true);
        await api.post('/api/v1/priority/opt-in', {
            headers: { 'X-Customer-Token': token },
            data: {
                tenantId: TENANT_ID,
                grants: REQUIRED_PURPOSES.map(p => ({ purpose: p, accepted: true })),
                idempotencyKey: `e2e-mode-${Date.now()}`,
            },
        });

        await page.addInitScript(t => localStorage.setItem('customer_token', t), token);
        await page.goto(`${config.KHACHLINK_URL}/profile`);
        await page.waitForLoadState('networkidle');

        await page.locator('[data-testid="priority-pause-btn"]').click();
        await expect(page.locator('[data-testid="priority-resume-btn"]')).toBeVisible();

        await page.reload();
        await page.waitForLoadState('networkidle');
        await expect(page.locator('[data-testid="priority-resume-btn"]')).toBeVisible();
        const status = await getStatus(api, token);
        expect(status.priorityMode).toBe(false);
        expect(status.priorityEnabled).toBe(true); // pause ≠ opt-out
        await api.dispose();
    });

    test('6: opt-out → flags off, non-identity consents revoked', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'optout');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await setFeatureFlag(api, true);
        await api.post('/api/v1/priority/opt-in', {
            headers: { 'X-Customer-Token': token },
            data: {
                tenantId: TENANT_ID,
                grants: REQUIRED_PURPOSES.map(p => ({ purpose: p, accepted: true })),
                idempotencyKey: `e2e-out-${Date.now()}`,
            },
        });

        await page.addInitScript(t => localStorage.setItem('customer_token', t), token);
        await page.goto(`${config.KHACHLINK_URL}/profile`);
        await page.waitForLoadState('networkidle');

        await page.locator('[data-testid="priority-optout-link"]').click();
        const modal = page.locator('[data-testid="priority-optout-modal"]');
        await expect(modal).toBeVisible();
        await expect(modal).toContainText('không xóa');
        await expect(modal).toContainText('định danh');
        await page.locator('[data-testid="priority-optout-confirm"]').click();

        await expect(page.locator('[data-testid="priority-status"]')).toHaveCount(0);
        const status = await getStatus(api, token);
        expect(status.priorityEnabled).toBe(false);
        expect(status.priorityMode).toBe(false);
        const granted = status.purposes.filter((p: any) => p.granted).map((p: any) => p.purpose);
        expect(granted).not.toContain('Presence');
        expect(granted).not.toContain('ProfileSharing');
        expect(granted).toContain('IdentityProcessing'); // legal basis — never revoked
        await api.dispose();
    });

    test('7: minor-restricted customer sees blocked card, no opt-in CTA', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'minor');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await setFeatureFlag(api, true);
        const seeded = await api.post('/api/dev/priority/minor-restrict', {
            headers: { 'X-Customer-Token': token },
        });
        if (!seeded.ok()) test.skip(true, 'minor-restrict seed endpoint unavailable outside RV window');

        await page.addInitScript(t => localStorage.setItem('customer_token', t), token);
        await page.goto(`${config.KHACHLINK_URL}/profile`);
        await page.waitForLoadState('networkidle');

        await expect(page.locator('[data-testid="priority-minor-blocked"]')).toBeVisible();
        await expect(page.locator('[data-testid="priority-intro-cta"]')).toHaveCount(0);
        await api.dispose();
    });
});
