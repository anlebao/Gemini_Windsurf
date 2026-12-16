import { test, expect, request } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

/**
 * PR1C E2E — Privacy rights dashboard on KhachLink /profile (Gate 4, card §9.7).
 *
 * Minimum coverage (card §9.7):
 *  1. Seed/login customer with consent + sharing grant + access audit positive.
 *  2. /profile → privacy section visible WITH real data (no empty-state assert).
 *  3. Revoke one consent → UI updates to revoked.
 *  4. Toggle one privacy setting → reload still persists.
 *  5. Access history has a positive row after export/action.
 *  6. Export JSON response carries schemaVersion.
 *  7. Submit Erasure request → row appears with on-track SLA badge.
 *  8. Regression: /profile renders for a customer with NO priority data.
 *
 * Self-gating: skips entirely unless isTierEnabled('e2e'); individual tests skip
 * when the RV-only dev customer-token endpoint is unavailable.
 */

const config = loadEnvConfig();
const reporter = new TestReporter('Privacy Dashboard E2E');

test.describe.configure({ mode: isTierEnabled('e2e') ? 'parallel' : 'skip' });

const TENANT_ID = process.env.PRIORITY_E2E_TENANT_ID || '00000000-0000-0000-0000-000000000001';
const REQUIRED_PURPOSES = ['IdentityProcessing', 'Presence', 'ProfileSharing'];

async function seedCustomerToken(apiContext: any, label: string): Promise<string> {
    const resp = await apiContext.post('/api/dev/customer-token', {
        data: { label: `privacy-e2e-${label}-${Date.now()}` },
    });
    if (!resp.ok()) return '';
    const body = await resp.json();
    return body.token || body.Token || '';
}

/** Opt-in via the real endpoint → grants the 3 required consents (positive consent data). */
async function optIn(apiContext: any, token: string): Promise<void> {
    await apiContext.post('/api/v1/priority/opt-in', {
        headers: { 'X-Customer-Token': token },
        data: {
            tenantId: TENANT_ID,
            grants: REQUIRED_PURPOSES.map(p => ({ purpose: p, accepted: true })),
            idempotencyKey: `privacy-e2e-optin-${Date.now()}`,
        },
    });
}

/** Sharing grant via the real endpoint → positive grant row on the dashboard. */
async function seedSharingGrant(apiContext: any, token: string): Promise<void> {
    await apiContext.post('/api/v1/priority/sharing/grants', {
        headers: { 'X-Customer-Token': token },
        data: {
            tenantId: TENANT_ID,
            dataCategory: 'BasicProfile',
            idempotencyKey: `privacy-e2e-grant-${Date.now()}`,
        },
    });
}

/** Export writes a fail-closed ExportData audit row → positive access-history data. */
async function seedAccessAudit(apiContext: any, token: string): Promise<void> {
    await apiContext.get('/api/v1/privacy/export', {
        headers: { 'X-Customer-Token': token },
    });
}

async function primeToken(page: any, token: string) {
    await page.addInitScript((t: string) => localStorage.setItem('customer_token', t), token);
}

test.describe('PR1C — Privacy dashboard E2E', () => {
    test.beforeAll(async () => {
        if (!isTierEnabled('e2e')) {
            reporter.setArchitectDecision('Bypassed — e2e tier disabled');
            test.skip();
        }
        reporter.log(`Tenant under test: ${TENANT_ID}`);
    });

    test('1+2: seeded customer → dashboard shows consent + grant + history (positive data)', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'dashboard');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await optIn(api, token);
        await seedSharingGrant(api, token);
        await seedAccessAudit(api, token);

        await primeToken(page, token);
        await page.goto(`${config.KHACHLINK_URL}/profile`);
        await page.waitForLoadState('networkidle');

        await expect(page.locator('[data-testid="privacy-section"]')).toBeVisible();
        // Positive consent row (Presence granted via opt-in).
        const consent = page.locator('[data-testid="privacy-consent-Presence"]');
        await expect(consent).toBeVisible();
        await expect(consent).toContainText('Đang đồng ý');
        // Positive sharing-grant row.
        await expect(page.locator('[data-testid^="privacy-grant-"]').first()).toBeVisible();
        // Positive access-history row (ExportData audit written by seedAccessAudit).
        await expect(page.locator('[data-testid="privacy-history-row"]').first()).toBeVisible();
        // Settings toggles render.
        await expect(page.locator('[data-testid="privacy-toggle-basicProfile"]')).toBeVisible();
        await api.dispose();
    });

    test('3: revoke a granted consent → badge flips to revoked', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'revoke');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await optIn(api, token);

        await primeToken(page, token);
        await page.goto(`${config.KHACHLINK_URL}/profile`);
        await page.waitForLoadState('networkidle');

        const consent = page.locator('[data-testid="privacy-consent-Presence"]');
        await expect(consent).toContainText('Đang đồng ý');
        await page.locator('[data-testid="privacy-consent-revoke-Presence"]').click();

        // Section reloads from the server — Presence row shows revoked state.
        await expect(page.locator('[data-testid="privacy-section"]')).toBeVisible();
        await expect(consent).toContainText('Đã thu hồi');

        // API positive assert.
        const resp = await api.get('/api/v1/priority/consents/me', {
            headers: { 'X-Customer-Token': token },
        });
        expect(resp.ok()).toBe(true);
        const body = await resp.json();
        const presence = (body.items || []).find((c: any) => c.purpose === 'Presence');
        expect(presence?.status).not.toBe('Granted');
        await api.dispose();
    });

    test('4: toggle hide-setting → persists across reload', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'settings');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await optIn(api, token);

        await primeToken(page, token);
        await page.goto(`${config.KHACHLINK_URL}/profile`);
        await page.waitForLoadState('networkidle');

        const toggle = page.locator('#privacy-toggle-input-contactInfo');
        await expect(toggle).toBeVisible();
        const before = await toggle.isChecked();
        await toggle.click();
        await expect(toggle).toBeChecked({ checked: !before });

        await page.reload();
        await page.waitForLoadState('networkidle');
        const after = page.locator('#privacy-toggle-input-contactInfo');
        await expect(after).toBeChecked({ checked: !before });

        // API positive assert — server state is authoritative.
        const resp = await api.get('/api/v1/priority/privacy/settings', {
            headers: { 'X-Customer-Token': token },
        });
        expect(resp.ok()).toBe(true);
        const settings = await resp.json();
        expect(settings.hideContactInfoFromTenants).toBe(!before);
        await api.dispose();
    });

    test('5+6: export → schemaVersion in JSON + access-history positive row', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'export');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await optIn(api, token);

        const resp = await api.get('/api/v1/privacy/export', {
            headers: { 'X-Customer-Token': token },
        });
        expect(resp.ok()).toBe(true);
        expect(resp.headers()['content-disposition']).toContain('attachment');
        expect(resp.headers()['cache-control']).toContain('no-store');
        const body = await resp.json();
        expect(body.schemaVersion).toBe('1.0');
        expect(body.customer).toBeTruthy();
        expect(body.customer.customerId).toBeTruthy();

        // Export wrote an ExportData audit row → history endpoint has positive data.
        const history = await api.get('/api/v1/priority/privacy/access-history?page=1&pageSize=10', {
            headers: { 'X-Customer-Token': token },
        });
        expect(history.ok()).toBe(true);
        const items = (await history.json()).items || [];
        expect(items.length).toBeGreaterThan(0);
        expect(items.some((i: any) => i.action === 'ExportData')).toBe(true);

        // And the dashboard renders the row.
        await primeToken(page, token);
        await page.goto(`${config.KHACHLINK_URL}/profile`);
        await page.waitForLoadState('networkidle');
        await expect(page.locator('[data-testid="privacy-history-row"]').first()).toBeVisible();
        await api.dispose();
    });

    test('7: submit Erasure request → row + on-track SLA badge', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'erasure');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await optIn(api, token);

        const submit = await api.post('/api/v1/priority/privacy/requests', {
            headers: { 'X-Customer-Token': token },
            data: {
                type: 'Erasure',
                customerNote: 'privacy-e2e erasure request',
                idempotencyKey: `privacy-e2e-erasure-${Date.now()}`,
            },
        });
        expect(submit.status()).toBe(201);
        const created = await submit.json();
        expect(created.type).toBe('Erasure');
        expect(created.dueAtUtc).toBeTruthy();

        await primeToken(page, token);
        await page.goto(`${config.KHACHLINK_URL}/profile`);
        await page.waitForLoadState('networkidle');

        const row = page.locator(`[data-testid^="privacy-request-"]`).first();
        await expect(row).toBeVisible();
        await expect(row).toContainText('Erasure');
        const badge = row.locator('[data-testid="privacy-sla-badge"]');
        await expect(badge).toBeVisible();
        // Fresh request → "Trong hạn" (or "Sắp đến hạn" at the boundary), never overdue/closed.
        const badgeText = (await badge.textContent())?.trim() || '';
        expect(['Trong hạn', 'Sắp đến hạn']).toContain(badgeText);
        await api.dispose();
    });

    test('8: regression — customer without priority data still renders /profile', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'plain');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        // NO opt-in, NO grants — pure baseline customer journey.

        await primeToken(page, token);
        await page.goto(`${config.KHACHLINK_URL}/profile`);
        await page.waitForLoadState('networkidle');

        await expect(page.locator('[data-testid="loyalty-hero"]')).toBeVisible();
        // Settings auto-create → section still renders (card §11.4: renders not-granted state).
        await expect(page.locator('[data-testid="privacy-section"]')).toBeVisible();
        await expect(page.locator('[data-testid="privacy-error"]')).toHaveCount(0);
        await api.dispose();
    });
});
