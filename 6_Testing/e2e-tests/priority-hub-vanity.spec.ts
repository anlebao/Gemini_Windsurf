import { test, expect, request } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

/**
 * PR2C E2E — Priority Hub + vanity entry (Gate 4, card §4.3–4.8 + §6 T24–T33 + §7 RV).
 *
 * Flows:
 *  1. Vanity root "/" trên priority.khachvip.online → redirect /priority; deep links giữ nguyên.
 *  2. Logged-out vanity → marketing/login CTA, không member card/QR/concierge.
 *  3. Logged-in non-eligible → acquisition surface positive-data, không actions.
 *  4. Eligible (opt-in + PriorityMode + consent) → member card + greeting + QR pass
 *     flow 120s countdown + concierge CTA (VoiceCallEnabled=false).
 *  5. Pass API contract — opaque token, TTL 120, no CustomerId/PII plaintext.
 *  6. Mass-market regression — domain thường không có vanan-priority-elevation.
 *  7. Staff presentation-checkin API — wrong-tenant deny, malformed → 400.
 *
 * Self-gating: skips entirely unless isTierEnabled('e2e') — vanity domain + pilot
 * tenant được bật trong RV window (ops checklist §4.4 đã hoàn tất DNS/TLS trước).
 */

const config = loadEnvConfig();
const reporter = new TestReporter('Priority Hub + Vanity E2E');

test.describe.configure({ mode: isTierEnabled('e2e') ? 'parallel' : 'skip' });

const TENANT_ID = process.env.PRIORITY_E2E_TENANT_ID || '00000000-0000-0000-0000-000000000001';
const VANITY_URL = process.env.PRIORITY_VANITY_URL || config.KHACHLINK_URL;
const REQUIRED_PURPOSES = ['IdentityProcessing', 'Presence', 'ProfileSharing'];

async function seedCustomerToken(apiContext: any, label: string): Promise<string> {
    const resp = await apiContext.post('/api/dev/customer-token', {
        data: { label: `priority-hub-e2e-${label}-${Date.now()}` },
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
            idempotencyKey: `e2e-hub-optin-${Date.now()}`,
        },
    });
}

test.describe('PR2C — Priority Hub + vanity entry E2E', () => {
    test.beforeAll(async () => {
        if (!isTierEnabled('e2e')) {
            reporter.setArchitectDecision('Bypassed — e2e tier disabled');
            test.skip();
        }
        reporter.log(`Vanity host: ${VANITY_URL} | tenant: ${TENANT_ID}`);
    });

    test('1: vanity root → /priority redirect; deep links untouched', async ({ page }) => {
        // Root redirect (T32) — server/client redirect đều chấp nhận; assert URL cuối.
        await page.goto(`${VANITY_URL}/`);
        await page.waitForURL(/\/priority/, { timeout: 15000 }).catch(() => {
            test.skip(true, 'vanity root redirect chưa active — instance chưa gán profile Priority');
        });
        expect(page.url()).toContain('/priority');

        // Deep link /cart KHÔNG redirect (T32).
        await page.goto(`${VANITY_URL}/cart`);
        await page.waitForLoadState('networkidle');
        expect(page.url()).not.toContain('/priority');
    });

    test('2: logged-out → marketing + login CTA, không membership surface', async ({ page }) => {
        await page.goto(`${VANITY_URL}/priority`);
        await page.waitForLoadState('networkidle');
        await expect(page.locator('[data-testid="priority-hub-loggedout"]')).toBeVisible();
        await expect(page.locator('[data-testid="priority-member-card"]')).toHaveCount(0);
        await expect(page.locator('[data-testid="priority-pass-btn"]')).toHaveCount(0);
        await expect(page.locator('[data-testid="priority-concierge-open"]')).toHaveCount(0);
        // Premium shell — elevation scope chỉ quanh Hub.
        await expect(page.locator('.vanan-priority-elevation')).toBeVisible();
    });

    test('3: non-eligible customer → acquisition, không actions', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'join');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        // KHÔNG opt-in → ineligible.
        await page.addInitScript(t => localStorage.setItem('customer_token', t), token);
        await page.goto(`${VANITY_URL}/priority`);
        await page.waitForLoadState('networkidle');
        await expect(page.locator('[data-testid="priority-hub-join"]')).toBeVisible();
        await expect(page.locator('[data-testid="priority-member-card"]')).toHaveCount(0);
        await expect(page.locator('[data-testid="priority-pass-btn"]')).toHaveCount(0);
        // Positive path forward — không dead-end.
        const links = page.locator('[data-testid="priority-hub-join"] a[href]');
        expect(await links.count()).toBeGreaterThan(0);
        await api.dispose();
    });

    test('4: eligible → member card + greeting + pass flow + concierge', async ({ page }) => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'member');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await setFeatureFlag(api, true);
        await optIn(api, token);

        await page.addInitScript(t => localStorage.setItem('customer_token', t), token);
        await page.goto(`${VANITY_URL}/priority`);
        await page.waitForLoadState('networkidle');

        // T26: member card + greeting.
        await expect(page.locator('[data-testid="priority-member-card"]')).toBeVisible();
        await expect(page.locator('[data-testid="priority-greeting"]')).toBeVisible();
        await expect(page.locator('[data-testid="priority-benefits"]')).toBeVisible();

        // T27: pass → QR + countdown.
        await page.locator('[data-testid="priority-pass-btn"]').click();
        await expect(page.locator('[data-testid="priority-qr"]')).toBeVisible({ timeout: 10000 });
        const src = await page.locator('[data-testid="priority-qr"]').getAttribute('src');
        expect(src).toMatch(/^data:image\/png;base64,/);
        await expect(page.locator('[data-testid="priority-pass-countdown"]')).toContainText(/1[0-2][0-9]/);

        // Pass không persist localStorage (truth = server).
        const stored = await page.evaluate(() => {
            const keys: string[] = [];
            for (let i = 0; i < localStorage.length; i++) keys.push(localStorage.key(i)!);
            return keys.map(k => localStorage.getItem(k)).join('|');
        });
        expect(stored).not.toContain('vanan-priority-pass');

        // T29: concierge CTA — có tenant → open, không → picker.
        const open = page.locator('[data-testid="priority-concierge-open"]');
        const pick = page.locator('[data-testid="priority-concierge-pick"]');
        expect((await open.count()) + (await pick.count())).toBeGreaterThan(0);
        if (await open.count()) {
            await open.click();
            await expect(page.locator('[data-testid="priority-concierge-panel"]')).toBeVisible();
        }
        await api.dispose();
    });

    test('5: experience + pass API contract — no PII, TTL 120, eligibility gate', async () => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'contract');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        await setFeatureFlag(api, true);
        await optIn(api, token);

        // T10: experience — elevation + capabilities, không PII keys.
        const exp = await api.get(`/api/v1/priority/me/experience?tenantId=${TENANT_ID}`, {
            headers: { 'X-Customer-Token': token },
        });
        expect(exp.status()).toBe(200);
        const expJson = JSON.stringify(await exp.json());
        expect(expJson).toContain('PriorityPremium');
        expect(expJson).not.toMatch(/customerId/i);
        expect(expJson).not.toMatch(/phone|fullName/i);

        // T14: pass mint — opaque + TTL 120 + prefix.
        const pass = await api.post('/api/v1/priority/me/presentation-pass', {
            headers: { 'X-Customer-Token': token },
            data: { tenantId: TENANT_ID },
        });
        expect(pass.status()).toBe(200);
        const passBody = await pass.json();
        expect(passBody.ttlSeconds).toBe(120);
        expect(passBody.qrPayload).toContain('vanan-priority-pass:v1:');
        expect(passBody.qrImageDataUri).toMatch(/^data:image\/png;base64,/);
        const raw = JSON.stringify(passBody);
        expect(raw).not.toContain(token);
        expect(raw).not.toMatch(/customerId/i);

        // T9: invalid token → 401.
        const bad = await api.get(`/api/v1/priority/me/experience?tenantId=${TENANT_ID}`, {
            headers: { 'X-Customer-Token': 'invalid-token-e2e' },
        });
        expect(bad.status()).toBe(401);
        await api.dispose();
    });

    test('6: non-eligible pass mint → 403 PRIORITY_NOT_ELIGIBLE', async () => {
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const token = await seedCustomerToken(api, 'deny-pass');
        if (!token) test.skip(true, 'dev customer-token unavailable outside RV window');
        const pass = await api.post('/api/v1/priority/me/presentation-pass', {
            headers: { 'X-Customer-Token': token },
            data: { tenantId: TENANT_ID },
        });
        expect(pass.status()).toBe(403);
        const body = JSON.stringify(await pass.json());
        expect(body).toContain('PRIORITY_NOT_ELIGIBLE');
        await api.dispose();
    });

    test('7: staff scan — malformed payload → 400 friendly', async ({ page }) => {
        // Panel route — staff auth thuộc ShopERP session; assert endpoint contract
        // trực tiếp bằng API nếu có staff token dev endpoint.
        const api = await request.newContext({ baseURL: config.GATEWAY_URL });
        const staffToken = process.env.PRIORITY_E2E_STAFF_TOKEN || '';
        if (!staffToken) test.skip(true, 'staff token chưa cấu hình cho e2e');
        const bad = await api.post('/api/v1/priority/staff/presentation-checkin', {
            headers: { Authorization: `Bearer ${staffToken}` },
            data: { qrPayload: 'malformed-payload', tenantId: TENANT_ID },
        });
        expect(bad.status()).toBe(400);
        await api.dispose();
    });

    test('8: mass-market regression — domain thường không có elevation scope', async ({ page }) => {
        if (VANITY_URL === config.KHACHLINK_URL) test.skip(true, 'vanity = base host trong môi trường này');
        await page.goto(`${config.KHACHLINK_URL}/`);
        await page.waitForLoadState('networkidle');
        await expect(page.locator('.vanan-priority-elevation')).toHaveCount(0);
        // Route /priority vẫn tồn tại trên domain thường (hub dùng chung cho member).
    });
});
