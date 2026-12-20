import { test, expect, APIRequestContext } from '@playwright/test';
import { loadEnvConfig, isTierEnabled } from '../utils/env-config';
import { TestReporter } from '../utils/test-reporter';

/**
 * PR3A E2E — tenant SaaS metering cho VanAn Priority (Gate 4, card task_pr3a §6).
 *
 * Flow (positive-data):
 *  1. dev-token → customer token; opt-in 3 consents + mode ON (Gateway /api/v1/priority/*).
 *  2. Internal check-in (ShopERP /api/internal/priority/check-in, X-Internal-Api-Key)
 *     → session Active — đường này fire `PriorityUsageMeteringService.RecordCheckInAsync`
 *     (fire-and-forget, fail-open G9).
 *  3. Poll metering `GET /v1/usage/events?tenantId&serviceCode=priority.checkin`
 *     (X-Caller-Id + X-Metering-Key) cho tới khi thấy ≥1 event — deterministic key
 *     `priority:checkin:{sessionId}`.
 *  4. Replay check cùng session → server dedupe (event count không tăng).
 *
 * Metering reachability:
 *  - Local/monitoring: METERING_URL=http://localhost:5050.
 *  - Demo: metering KHÔNG expose host port (docker network) → set METERING_URL qua
 *    `ssh -L 5050:metering:5050` trên demo host hoặc chạy spec từ trong network;
 *    khi METERING_URL trống → ledger assert skip (reporter note), vẫn verify ingest path.
 *
 * Caller creds: env METERING_CALLER_ID / METERING_CALLER_KEY (caller seeded "id:key"
 * trong Metering__CallerKeys của metering service — KHÔNG commit giá trị thật).
 *
 * Auth giống priority-vip.spec.ts: SYSADMIN_PASS cho owner ops (nếu cần bật flag),
 * DEV_TOKEN_SECRET cho customer token, INTERNAL_LOYALTY_API_KEY cho internal check-in.
 * Self-gating: skip trừ khi isTierEnabled('e2e') — chạy trong RV window sau deploy.
 */

const config = loadEnvConfig();
const reporter = new TestReporter('Priority Metering PR3A E2E');
const SHOPERP = process.env.PRIORITY_SHOPERP_URL || config.SHOPERP_URL;
const GATEWAY = process.env.PRIORITY_GATEWAY_URL || config.GATEWAY_PUBLIC_URL || config.GATEWAY_URL;
const METERING = process.env.METERING_URL || '';
const TENANT_ID = process.env.PRIORITY_E2E_TENANT_ID || config.TEST_TENANT_ID || '00000000-0000-0000-0000-000000000001';
const DEV_SECRET = process.env.DEV_TOKEN_SECRET || '';
const INTERNAL_KEY = process.env.INTERNAL_LOYALTY_API_KEY || '';
const METERING_CALLER_ID = process.env.METERING_CALLER_ID || 'shoperp';
const METERING_CALLER_KEY = process.env.METERING_CALLER_KEY || '';

test.describe.configure({ mode: isTierEnabled('e2e') ? 'serial' : 'skip' });

const CONSENTS = [
    { purpose: 'Presence', accepted: true },
    { purpose: 'LocationSoft', accepted: true },
    { purpose: 'VisitHistory', accepted: true },
];

async function customerToken(api: APIRequestContext, phone: string): Promise<{ token: string; customerId: string }> {
    const res = await api.post(`${GATEWAY}/api/customer-identity/dev-token`, {
        headers: { 'X-Dev-Secret': DEV_SECRET },
        data: { phoneNumber: phone, tenantId: TENANT_ID, displayName: 'RV PR3A Metering' },
        timeout: 15000,
    });
    if (!res.ok()) return { token: '', customerId: '' };
    const body = await res.json();
    return { token: body.token ?? '', customerId: body.customerId ?? body.customer?.id ?? '' };
}

async function usageCount(api: APIRequestContext, serviceCode: string): Promise<number | null> {
    try {
        const res = await api.get(
            `${METERING}/v1/usage/events?tenantId=${TENANT_ID}&serviceCode=${encodeURIComponent(serviceCode)}&pageSize=50`,
            { headers: { 'X-Caller-Id': METERING_CALLER_ID, 'X-Metering-Key': METERING_CALLER_KEY }, timeout: 10000 });
        if (!res.ok()) return null;
        const body = await res.json();
        const items = body.items ?? body.events ?? body;
        return Array.isArray(items) ? items.length : (body.totalCount ?? 0);
    } catch {
        return null;
    }
}

test('priority check-in → usage event priority.checkin xuất hiện trong ledger (dedupe-safe)', async ({ request }) => {
    test.skip(!DEV_SECRET, 'DEV_TOKEN_SECRET unset — RV window đóng');
    test.skip(!INTERNAL_KEY, 'INTERNAL_LOYALTY_API_KEY unset');

    // 1. Customer token + opt-in + mode on.
    const { token, customerId } = await customerToken(request, '0908888801');
    test.skip(!token, 'dev-token endpoint 404 — RV window chưa mở');
    reporter.log(`customer ${customerId} minted`);

    const optIn = await request.post(`${GATEWAY}/api/v1/priority/opt-in`, {
        headers: { Authorization: `Bearer ${token}` },
        data: { tenantId: TENANT_ID, grants: CONSENTS },
        timeout: 15000,
    });
    reporter.log(`opt-in ${optIn.status()}`);
    expect([200, 204]).toContain(optIn.status());

    const mode = await request.post(`${GATEWAY}/api/v1/priority/mode`, {
        headers: { Authorization: `Bearer ${token}` },
        data: { tenantId: TENANT_ID, enabled: true },
        timeout: 15000,
    });
    reporter.log(`mode on ${mode.status()}`);
    expect([200, 204]).toContain(mode.status());

    // 2. Internal check-in (ingest point).
    const baseline = METERING ? await usageCount(request, 'priority.checkin') : null;
    const checkIn = await request.post(`${SHOPERP}/api/internal/priority/check-in`, {
        headers: { 'X-Internal-Api-Key': INTERNAL_KEY },
        data: { tenantId: TENANT_ID, customerId },
        timeout: 15000,
    });
    reporter.log(`check-in ${checkIn.status()}`);
    expect([200, 201]).toContain(checkIn.status());
    const session = await checkIn.json();
    const sessionId = session.sessionId ?? session.id;
    expect(sessionId).toBeTruthy();
    reporter.log(`session ${sessionId} active`);

    // 3. Ledger assert — positive-data (skip khi metering unreachable).
    if (!METERING || !METERING_CALLER_KEY) {
        reporter.log('METERING_URL/creds unset — skip ledger assert (verify thủ công qua docker exec)');
        return;
    }
    let count = -1;
    for (let i = 0; i < 10; i++) {
        const c = await usageCount(request, 'priority.checkin');
        if (c !== null && (baseline === null || c > baseline)) { count = c; break; }
        await new Promise(r => setTimeout(r, 2000));
    }
    expect(count, 'ledger phải có ≥1 event priority.checkin mới sau check-in').toBeGreaterThan(baseline ?? 0);
    reporter.log(`ledger count ${baseline ?? '?'} → ${count}`);

    // 4. Replay dedupe — cùng session key `priority:checkin:{sessionId}` → count không tăng.
    const replay = await request.post(`${SHOPERP}/api/internal/priority/check-in`, {
        headers: { 'X-Internal-Api-Key': INTERNAL_KEY },
        data: { tenantId: TENANT_ID, customerId },
        timeout: 15000,
    });
    reporter.log(`replay check-in ${replay.status()} (session vẫn active → không tạo event mới)`);
    await new Promise(r => setTimeout(r, 3000));
    const after = await usageCount(request, 'priority.checkin');
    if (after !== null && count > 0) {
        expect(after).toBe(count);
        reporter.log('dedupe OK — count không đổi sau replay');
    }
});
