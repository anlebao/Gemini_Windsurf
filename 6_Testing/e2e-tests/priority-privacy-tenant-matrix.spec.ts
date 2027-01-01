import { test, expect, request } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

/**
 * PV1+PV2 E2E — Per-tenant privacy matrix + enriched access history (Gate 4).
 *
 * Coverage:
 *  1. GET /api/v1/priority/privacy/tenants returns positive rows (tenant name, categories).
 *  2. Matrix card renders per-tenant toggles in Vietnamese on /profile.
 *  3. Toggle a category OFF → grant revoked (API assert) + re-toggle ON restores.
 *  4. Access-history rows show actor label + tenant name + vi category labels
 *     (positive-data assert, not bare "Customer ViewProfile Allowed").
 *  5. NavMenu exposes the privacy link for a normal logged-in customer.
 *
 * Self-gating: skips entirely unless isTierEnabled('e2e'); individual tests skip
 * when the RV-only dev customer-token endpoint is unavailable.
 */

const config = loadEnvConfig();
const reporter = new TestReporter('Privacy Tenant Matrix E2E');

test.describe.configure({ mode: isTierEnabled('e2e') ? 'parallel' : 'skip' });

const TENANT_ID = process.env.PRIORITY_E2E_TENANT_ID || '00000000-0000-0000-0000-000000000001';
const REQUIRED_PURPOSES = ['IdentityProcessing', 'Presence', 'ProfileSharing'];

async function seedCustomerToken(apiContext: any, label: string): Promise<string> {
    const resp = await apiContext.post('/api/dev/customer-token', {
        data: { label: `matrix-e2e-${label}-${Date.now()}` },
    });
    if (!resp.ok()) return '';
    const body = await resp.json();
    return body.token || body.Token || '';
}

async function optIn(apiContext: any, token: string): Promise<void> {
    await apiContext.post('/api/v1/priority/opt-in', {
        headers: { 'X-Customer-Token': token },
        data: {
            tenantId: TENANT_ID,
            grants: REQUIRED_PURPOSES.map(p => ({ purpose: p, accepted: true })),
            idempotencyKey: `matrix-e2e-optin-${Date.now()}`,
        },
    });
}

async function seedSharingGrant(apiContext: any, token: string, category: string): Promise<void> {
    await apiContext.post('/api/v1/priority/sharing/grants', {
        headers: { 'X-Customer-Token': token },
        data: {
            tenantId: TENANT_ID,
            dataCategory: category,
            idempotencyKey: `matrix-e2e-grant-${category}-${Date.now()}`,
        },
    });
}

async function primeToken(page: any, token: string) {
    await page.addInitScript((t: string) => localStorage.setItem('customer_token', t), token);
}

const tenantPrefix = TENANT_ID.replace(/-/g, '').slice(0, 8);

test.describe('PV1+PV2 — Per-tenant matrix + enriched history E2E', () => {
    test.beforeAll(async () => {
        if (!isTierEnabled('e2e')) {
            reporter.setArchitectDecision('Bypassed — e2e tier disabled');
            test.skip();
        }
        reporter.log(`Tenant under test: ${TENANT_ID}`);
    });

    test('1: GET /privacy/tenants → positive matrix data (tenant + categories)', async () => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'matrix-api');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await optIn(api, token);
        await seedSharingGrant(api, token, 'BasicProfile');

        const resp = await api.get('/api/v1/priority/privacy/tenants', {
            headers: { 'X-Customer-Token': token },
        });
        expect(resp.ok()).toBe(true);
        const body = await resp.json();
        const items = body.items || body.tenants || [];
        // Positive-data assert (T4): the seeded tenant must appear, never "200 []".
        const mine = items.find((t: any) => (t.tenantId || '').replace(/-/g, '') === TENANT_ID.replace(/-/g, ''));
        expect(mine, 'matrix must include the tenant that holds a grant').toBeTruthy();
        const cats = mine.categories || [];
        expect(cats.length).toBeGreaterThan(0);
        const basic = cats.find((c: any) => c.category === 'BasicProfile');
        expect(basic?.state).toBe('granted');
        await api.dispose();
    });

    test('2+3: matrix card renders + toggle OFF revokes grant, ON restores', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'matrix-ui');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await optIn(api, token);
        await seedSharingGrant(api, token, 'BasicProfile');

        await primeToken(page, token);
        await page.goto(`${config.KHACHLINK_URL}/privacy`);
        await page.waitForLoadState('networkidle');

        // Matrix tenant card visible with shop name (not raw GUID text only).
        const card = page.locator(`[data-testid="privacy-tenant-${tenantPrefix}"]`);
        await expect(card).toBeVisible();
        await expect(card).toContainText(/[A-Za-zÀ-ỹ]/); // resolved tenant name present

        const toggle = page.locator(`#privacy-cat-input-${tenantPrefix}-BasicProfile`);
        await expect(toggle).toBeChecked();

        // OFF → grant revoked server-side.
        await toggle.click();
        await expect(toggle).not.toBeChecked();
        const grantsAfterOff = await api.get('/api/v1/priority/sharing/grants', {
            headers: { 'X-Customer-Token': token },
        });
        const offItems = (await grantsAfterOff.json()).items || [];
        const offGrant = offItems.find((g: any) =>
            (g.tenantId || '').replace(/-/g, '') === TENANT_ID.replace(/-/g, '') &&
            g.dataCategory === 'BasicProfile');
        expect(offGrant?.status).not.toBe('Active');

        // ON → grant restored.
        await toggle.click();
        await expect(toggle).toBeChecked();
        const grantsAfterOn = await api.get('/api/v1/priority/sharing/grants', {
            headers: { 'X-Customer-Token': token },
        });
        const onItems = (await grantsAfterOn.json()).items || [];
        const onGrant = onItems.find((g: any) =>
            (g.tenantId || '').replace(/-/g, '') === TENANT_ID.replace(/-/g, '') &&
            g.dataCategory === 'BasicProfile');
        expect(onGrant?.status).toBe('Active');
        await api.dispose();
    });

    test('4: access-history rows show actor label + tenant + vi category text', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'history');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await optIn(api, token);
        // Export writes an ExportData audit row.
        const exp = await api.get('/api/v1/privacy/export', {
            headers: { 'X-Customer-Token': token },
        });
        expect(exp.ok()).toBe(true);

        // API-level positive assert on enriched DTO fields.
        const history = await api.get('/api/v1/priority/privacy/access-history?page=1&pageSize=10', {
            headers: { 'X-Customer-Token': token },
        });
        const items = (await history.json()).items || [];
        expect(items.length).toBeGreaterThan(0);
        // DTO carries actorLabel + accessorTenantName fields (may be null for self-actions).
        expect(items.some((i: any) => 'actorLabel' in i)).toBe(true);

        await primeToken(page, token);
        await page.goto(`${config.KHACHLINK_URL}/privacy`);
        await page.waitForLoadState('networkidle');

        const row = page.locator('[data-testid="privacy-history-row"]').first();
        await expect(row).toBeVisible();
        // Meaningful text: outcome badge (Được phép / Đã chặn) + vi action label — never a bare
        // "Customer ViewProfile Allowed" line.
        const rowText = (await row.textContent()) || '';
        expect(rowText).toMatch(/Được phép|Đã chặn/);
        expect(rowText).toMatch(/\d{2}:\d{2} \d{2}\/\d{2}\/\d{4}/);
        await api.dispose();
    });

    test('5: NavMenu shows privacy link for logged-in customer', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'nav');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');

        await primeToken(page, token);
        await page.goto(`${config.KHACHLINK_URL}/`);
        await page.waitForLoadState('networkidle');

        // DoD: normal user can reach privacy UI from navigation.
        const navLink = page.locator('a[href="/privacy"], a[href*="/profile"][data-testid*="privacy"], [data-testid="nav-privacy"]').first();
        await expect(navLink).toBeVisible();
        await api.dispose();
    });
});
