import { test, expect, APIRequestContext } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

/**
 * PR3B E2E — Priority Membership + Subscription (Gate 4, card task_pr3b §RV).
 *
 * Flows (API-level + UI, positive-data asserts):
 *  1. GET /api/v1/priority/membership/me — Level Free + Status None cho customer mới
 *     (positive-data: response shape đầy đủ, không null).
 *  2. POST subscribe → checkoutUrl + PendingPayment (requires PriorityMembership:Enabled=true
 *     + PaymentProviderConfig platform-level — flag OFF hoặc chưa cấu hình → 503 → skip).
 *  3. POST cancel khi chưa trả/active → 404 no_active_subscription.
 *  4. UI /priority → [data-testid="membership-card"] render level + expiry/subscribe CTA.
 *  5. Re-subscribe khi pending → trả CÙNG link (idempotent — không duplicate payment).
 *
 * Auth:
 *  - Customer token: POST {GATEWAY}/api/customer-identity/dev-token
 *    header X-Dev-Secret = env DEV_TOKEN_SECRET (RV window only — mặc định 404 → skip).
 *  - UI login: inject customer_token vào localStorage trước khi load /priority.
 *
 * OQ-1: thu thật chờ product validation — spec này KHÔNG complete real payment
 * (subscribe dừng ở PendingPayment + checkoutUrl; cancel test trên sub pending → 404).
 *
 * Self-gating: skip trừ khi isTierEnabled('e2e') — chạy trong RV window sau deploy pilot.
 */

const config = loadEnvConfig();
const reporter = new TestReporter('Priority Membership PR3B E2E');
const GATEWAY = process.env.PRIORITY_GATEWAY_URL || config.GATEWAY_PUBLIC_URL || config.GATEWAY_URL;
const KHACHLINK = process.env.KHACHLINK_URL || config.KHACHLINK_URL;
const TENANT_ID = process.env.PRIORITY_E2E_TENANT_ID || config.TEST_TENANT_ID || '00000000-0000-0000-0000-000000000001';
const DEV_SECRET = process.env.DEV_TOKEN_SECRET || '';

test.describe.configure({ mode: isTierEnabled('e2e') ? 'serial' : 'skip' });

async function seedCustomerToken(apiContext: APIRequestContext, phone: string): Promise<{ token: string; customerId: string }> {
    try {
        if (!DEV_SECRET) return { token: '', customerId: '' };
        const res = await apiContext.post(`${GATEWAY}/api/customer-identity/dev-token`, {
            headers: { 'X-Dev-Secret': DEV_SECRET },
            data: { phoneNumber: phone, tenantId: TENANT_ID, displayName: 'RV Membership E2E' },
            timeout: 10000,
        });
        if (!res.ok()) return { token: '', customerId: '' };
        const body = await res.json();
        return { token: body.customerToken || '', customerId: body.customerId || '' };
    } catch {
        return { token: '', customerId: '' };
    }
}

test.describe('Priority Membership PR3B (Gate 4)', () => {
    test.beforeAll(async () => {
        if (!isTierEnabled('e2e')) {
            reporter.setArchitectDecision('Bypassed by Architect - E2E tests disabled');
            test.skip();
        }
        reporter.log(`Gateway under test: ${GATEWAY}`);
    });

    test('me → subscribe pending → idempotent re-subscribe → cancel reject → UI card', async ({ request: apiReq, page }) => {
        const { token: custToken } = await seedCustomerToken(apiReq, '0911002001');
        if (!custToken) {
            test.skip(true, 'dev-token unavailable — mở RV window (DEV_TOKEN_SECRET)');
            return;
        }
        const cust = { 'X-Customer-Token': custToken };

        // 1) GET me — customer mới: Level Free (0) + Status None (0), SubscriptionId null.
        const me = await apiReq.get(`${GATEWAY}/api/v1/priority/membership/me`, { headers: cust });
        expect(me.status(), `membership/me: ${await me.text()}`).toBe(200);
        const view = await me.json();
        expect(view).toHaveProperty('level');
        expect(view).toHaveProperty('status');
        expect(view.level).toBe(0); // Free — chưa subscribe
        reporter.log(`membership/me: level=${view.level} status=${view.status}`);

        // 2) POST subscribe Monthly → pending link (flag ON + provider config cần thiết).
        const sub = await apiReq.post(`${GATEWAY}/api/v1/priority/membership/subscribe`, {
            headers: cust,
            data: { period: 1 },
        });
        const subBody = await sub.json().catch(() => ({}));
        if (sub.status() === 503) {
            // membership_disabled / price_not_configured — OQ-1 chưa mở thu thật.
            test.skip(true, `subscribe disabled: ${JSON.stringify(subBody)}`);
            return;
        }
        expect(sub.status(), `subscribe: ${JSON.stringify(subBody)}`).toBe(200);
        expect(subBody.success).toBe(true);
        expect(subBody.checkoutUrl, 'checkoutUrl phải có (Tingee/VietQR link)').toBeTruthy();
        expect(subBody.priceVnd).toBeGreaterThan(0);
        reporter.log(`subscribe → pending link: ${subBody.checkoutUrl}`);

        // 3) Re-subscribe → CÙNG link (idempotent — card T1c).
        const re = await apiReq.post(`${GATEWAY}/api/v1/priority/membership/subscribe`, {
            headers: cust,
            data: { period: 1 },
        });
        const reBody = await re.json();
        expect(re.status()).toBe(200);
        expect(reBody.checkoutUrl).toBe(subBody.checkoutUrl);
        expect(reBody.subscriptionId).toBe(subBody.subscriptionId);

        // me → PendingPayment state.
        const me2 = await apiReq.get(`${GATEWAY}/api/v1/priority/membership/me`, { headers: cust });
        const view2 = await me2.json();
        expect(view2.subscriptionStatus).toBe(0); // PendingPayment
        expect(view2.pendingCheckoutUrl).toBe(subBody.checkoutUrl);

        // 4) cancel khi chưa có ACTIVE subscription → 404 no_active_subscription.
        const cancel = await apiReq.post(`${GATEWAY}/api/v1/priority/membership/cancel`, {
            headers: cust,
            data: { reason: 'e2e-pending' },
        });
        expect(cancel.status()).toBe(404);

        // 5) UI: inject customer_token → /priority → membership card render.
        if (KHACHLINK) {
            await page.addInitScript((tok) => {
                window.localStorage.setItem('customer_token', tok);
            }, custToken);
            await page.goto(`${KHACHLINK}/priority`, { waitUntil: 'networkidle' });
            const card = page.locator("[data-testid='membership-card']");
            await expect(card).toBeVisible({ timeout: 15000 });
            // Pending payment → nút "Tiếp tục thanh toán" (KHÔNG nút Đăng ký).
            await expect(page.locator("[data-testid='membership-pay-pending']")).toBeVisible();
            await expect(page.locator("[data-testid='membership-subscribe-btn']")).toHaveCount(0);
        }
    });

    test('X-Customer-Token thiếu/sai → 401', async ({ request: apiReq }) => {
        const noTok = await apiReq.get(`${GATEWAY}/api/v1/priority/membership/me`);
        expect(noTok.status()).toBe(401);
        const badTok = await apiReq.get(`${GATEWAY}/api/v1/priority/membership/me`, {
            headers: { 'X-Customer-Token': 'invalid-token-xyz' },
        });
        expect(badTok.status()).toBe(401);
    });
});
