#!/usr/bin/env node
/**
 * Guard Offline-First — RV sweep (sweep-first).
 * SRS: docs/specs/SRS_Guard_Offline_First_v1.0.md §12
 * Card: docs/AI/tasks/guard_offline_first/task_rv_sweep.md
 *
 * Chạy 1 lần để thu TOÀN BỘ FAIL, phân tích theo cụm, fix 1 lần, re-sweep.
 *
 * Env:
 *   GUARD_API          Gateway base (default https://api2.khachvip.online)
 *   GUARDAPP_URL       GuardApp URL (bật L3 Playwright; bỏ trống = skip L3)
 *   RV_OWNER_TOKEN     Owner JWT (bật L0 device CRUD)
 *   RV_DEVICE_ID       Device GUID (bật pairing/token/sync)
 *   RV_PAIRING_KEY     Pairing key (plaintext, chỉ dùng trong RV window)
 *   RV_DEVICE_TOKEN    Device JWT (nếu đã pair sẵn — bật L1)
 *   RV_DEVICE_PIN      PIN thiết bị (bật L3 unlock)
 *   RV_REPORT          Report path (default .devin/guard-offline-rv-report.json)
 *
 * Không hardcode secret. Không in token/pairing key ra console.
 */

import fs from 'node:fs';
import path from 'node:path';

const API = (process.env.GUARD_API ?? 'https://api2.khachvip.online').replace(/\/+$/, '');
const APP = (process.env.GUARDAPP_URL ?? '').replace(/\/+$/, '');
const OWNER = process.env.RV_OWNER_TOKEN ?? '';
const DEVICE_ID = process.env.RV_DEVICE_ID ?? '';
const PAIRING_KEY = process.env.RV_PAIRING_KEY ?? '';
const DEVICE_TOKEN = process.env.RV_DEVICE_TOKEN ?? '';
const PIN = process.env.RV_DEVICE_PIN ?? '';
const REPORT = process.env.RV_REPORT ?? '.devin/guard-offline-rv-report.json';
const STAMP = new Date().toISOString().replace(/[-:.TZ]/g, '').slice(0, 14);

const results = [];
const state = { deviceId: DEVICE_ID, deviceToken: DEVICE_TOKEN, tenantId: '', tokens: [] };

function record(id, name, status, detail) {
    results.push({ id, name, status, detail });
    const icon = status === 'PASS' ? 'PASS' : status === 'SKIP' ? 'SKIP' : 'FAIL';
    console.log(`[${icon}] ${id} ${name}${status === 'FAIL' ? ' :: ' + JSON.stringify(detail) : ''}`);
}

async function check(id, name, fn) {
    try {
        const detail = await fn();
        record(id, name, 'PASS', detail ?? null);
    } catch (error) {
        record(id, name, 'FAIL', { error: String(error?.message ?? error) });
    }
}

function skip(id, name, reason) {
    record(id, name, 'SKIP', { reason });
}

function assert(condition, message) {
    if (!condition) throw new Error(message);
}

async function request(method, url, { token, body } = {}) {
    const headers = {};
    if (token) headers.Authorization = `Bearer ${token}`;
    if (body !== undefined) headers['Content-Type'] = 'application/json';

    const response = await fetch(`${API}${url}`, {
        method,
        headers,
        body: body === undefined ? undefined : JSON.stringify(body),
        signal: AbortSignal.timeout(15000)
    });

    const text = await response.text();
    let json = null;
    try {
        json = text ? JSON.parse(text) : null;
    } catch {
        // non-JSON error page — giữ text
    }

    return { status: response.status, text, json, headers: response.headers };
}

function decodeJwt(token) {
    const parts = String(token ?? '').split('.');
    if (parts.length < 2) return null;
    const payload = parts[1].replace(/-/g, '+').replace(/_/g, '/');
    const padded = payload + '='.repeat((4 - (payload.length % 4)) % 4);
    return JSON.parse(Buffer.from(padded, 'base64').toString('utf8'));
}

function containsSecret(payload) {
    const text = JSON.stringify(payload ?? '');
    return /"(pairingKey|keyHash|tokenHash|password)"\s*:/i.test(text);
}

// Create response TRẢ pairingKey plaintext 1 lần — chỉ cấm hash field/password.
function containsHashOrPassword(payload) {
    const text = JSON.stringify(payload ?? '');
    return /"(keyHash|tokenHash|password)"\s*:/i.test(text);
}

// ─────────────────────────────────────────────────────────────
// L0 — Device / token API (12)
// ─────────────────────────────────────────────────────────────

async function l0() {
    if (!OWNER) {
        for (let i = 1; i <= 12; i++) skip(`L0-${i}`, 'device/token API', 'RV_OWNER_TOKEN chưa set');
    } else {
        let created = null;

        await check('L0-1', 'Create device trả deviceId + pairingKey', async () => {
            const res = await request('POST', '/api/guard/devices', {
                token: OWNER,
                body: { name: `RV-${STAMP}` }
            });
            assert(res.status === 200, `HTTP ${res.status}`);
            assert(res.json?.deviceId && res.json?.pairingKey, 'thiếu deviceId/pairingKey');
            created = res.json;
            state.deviceId = res.json.deviceId;
            return { deviceId: res.json.deviceId };
        });

        await check('L0-2', 'Create response không chứa keyHash/pairingKey hash', async () => {
            assert(created, 'chưa create');
            assert(!containsHashOrPassword(created), 'response chứa hash/password field');
            return { keys: Object.keys(created) };
        });

        await check('L0-3', 'List devices không trả keyHash/pairingKey', async () => {
            const res = await request('GET', '/api/guard/devices', { token: OWNER });
            assert(res.status === 200, `HTTP ${res.status}`);
            assert(Array.isArray(res.json), 'response không phải array');
            assert(!containsSecret(res.json), 'list chứa secret field');
            return { count: res.json.length };
        });

        await check('L0-4', 'Pair valid key → device token', async () => {
            assert(created, 'chưa create');
            const res = await request('POST', '/api/guard/devices/pair', {
                body: { deviceId: created.deviceId, pairingKey: created.pairingKey }
            });
            assert(res.status === 200, `HTTP ${res.status}`);
            assert(res.json?.token, 'thiếu token');
            state.deviceToken = res.json.token;
            const claims = decodeJwt(res.json.token);
            assert(claims?.device_id === created.deviceId, 'device_id claim sai');
            assert(claims?.tenant_id, 'thiếu tenant_id claim');
            state.tenantId = claims.tenant_id;
            return { expiresAt: res.json.expiresAt };
        });

        await check('L0-5', 'Pair sai key → 401', async () => {
            const res = await request('POST', '/api/guard/devices/pair', {
                body: { deviceId: state.deviceId, pairingKey: 'wrong-key' }
            });
            assert(res.status === 401, `HTTP ${res.status}`);
            assert(!res.text.includes('wrong-key'), 'response echo key');
            return { status: res.status };
        });

        await check('L0-6', 'Reserve 5 token', async () => {
            const res = await request('POST', '/api/guard/tokens/reserve', {
                token: state.deviceToken,
                body: { deviceId: state.deviceId, count: 5, forDate: new Date().toISOString().slice(0, 10) }
            });
            assert(res.status === 200, `HTTP ${res.status}`);
            assert(res.json?.tokens?.length === 5, 'không đủ 5 token');
            state.tokens = res.json.tokens;
            assert(!containsSecret(res.json), 'reserve trả hash field');
            return { count: res.json.tokens.length };
        });

        await check('L0-7', 'Short code unique trong batch', async () => {
            const codes = new Set(state.tokens.map(t => t.shortCode));
            assert(codes.size === state.tokens.length, 'short code trùng');
            return { unique: codes.size };
        });

        await check('L0-8', 'Remaining = 5', async () => {
            const res = await request('GET', `/api/guard/tokens/remaining?forDate=${new Date().toISOString().slice(0, 10)}`, {
                token: state.deviceToken
            });
            assert(res.status === 200, `HTTP ${res.status}`);
            assert(res.json?.remaining === 5, `remaining=${res.json?.remaining}`);
            return { remaining: res.json.remaining };
        });

        await check('L0-9', 'Reserve vượt cap 500 → 409', async () => {
            const res = await request('POST', '/api/guard/tokens/reserve', {
                token: state.deviceToken,
                body: { deviceId: state.deviceId, count: 500, forDate: new Date().toISOString().slice(0, 10) }
            });
            assert(res.status === 409, `HTTP ${res.status}`);
            return { status: res.status };
        });

        await check('L0-10', 'Heartbeat → 200', async () => {
            const res = await request('POST', '/api/guard/devices/heartbeat', { token: state.deviceToken });
            assert(res.status === 200, `HTTP ${res.status}`);
            return { ok: res.json?.ok };
        });

        await check('L0-11', 'Device API không token → 401', async () => {
            const res = await request('GET', '/api/guard/devices');
            assert(res.status === 401, `HTTP ${res.status}`);
            return { status: res.status };
        });

        await check('L0-12', 'Revoke device → pair lại 409', async () => {
            const revoke = await request('POST', `/api/guard/devices/${state.deviceId}/revoke`, { token: OWNER });
            assert(revoke.status === 204, `revoke HTTP ${revoke.status}`);
            const pair = await request('POST', '/api/guard/devices/pair', {
                body: { deviceId: state.deviceId, pairingKey: created.pairingKey }
            });
            assert(pair.status === 409, `pair revoked HTTP ${pair.status}`);
            return { revoke: revoke.status, pair: pair.status };
        });
    }
}

// ─────────────────────────────────────────────────────────────
// L1 — Sync API (14)
// ─────────────────────────────────────────────────────────────

async function l1() {
    if (!state.deviceToken) {
        for (let i = 1; i <= 10; i++) skip(`L1-${i}`, 'sync API', 'RV_DEVICE_TOKEN/RV_OWNER_TOKEN chưa set');
        return;
    }

    let token = state.tokens[0] ?? null;

    if (!token) {
        const res = await request('POST', '/api/guard/tokens/reserve', {
            token: state.deviceToken,
            body: { deviceId: state.deviceId, count: 2, forDate: new Date().toISOString().slice(0, 10) }
        });
        token = res.json?.tokens?.[0] ?? null;
        state.tokens = res.json?.tokens ?? [];
    }

    const item = (t, plate) => ({
        clientSessionId: crypto.randomUUID(),
        tokenId: t.tokenId,
        token: t.token,
        plateNumber: plate,
        issuedAtLocal: new Date().toISOString(),
        clockOffsetMs: 0,
        checkout: false,
        checkedOutAtLocal: null,
        photos: []
    });

    const sync = async (items) => request('POST', '/api/guard/sessions/sync', {
        token: state.deviceToken,
        body: { items }
    });

    await check('L1-1', 'Sync happy path → Created', async () => {
        assert(token, 'không có token');
        const res = await sync([item(token, `RV-${STAMP}-A`)]);
        assert(res.status === 200, `HTTP ${res.status}`);
        assert(res.json?.items?.[0]?.status?.toLowerCase() === 'created', `status=${res.json?.items?.[0]?.status}`);
        return { sessionId: res.json.items[0].sessionId };
    });

    await check('L1-2', 'Sync lại cùng token → Duplicate', async () => {
        assert(token, 'không có token');
        const res = await sync([item(token, `RV-${STAMP}-A`)]);
        assert(res.status === 200, `HTTP ${res.status}`);
        assert(res.json?.items?.[0]?.status?.toLowerCase() === 'duplicate', `status=${res.json?.items?.[0]?.status}`);
        return { status: res.json.items[0].status };
    });

    await check('L1-3', 'Sync token sai → invalidToken', async () => {
        assert(token, 'không có token');
        const bad = { ...item(token, `RV-${STAMP}-B`), token: 'not-a-real-token' };
        const res = await sync([bad]);
        assert(res.status === 200, `HTTP ${res.status}`);
        assert(res.json?.items?.[0]?.status?.toLowerCase() === 'invalidtoken', `status=${res.json?.items?.[0]?.status}`);
        return { status: res.json.items[0].status };
    });

    await check('L1-4', 'Sync token không tồn tại → invalidToken', async () => {
        const res = await sync([{
            ...item({ tokenId: crypto.randomUUID(), token: 'x' }, `RV-${STAMP}-C`)
        }]);
        assert(res.status === 200, `HTTP ${res.status}`);
        assert(res.json?.items?.[0]?.status?.toLowerCase() === 'invalidtoken', `status=${res.json?.items?.[0]?.status}`);
        return { status: res.json.items[0].status };
    });

    await check('L1-5', 'Partial batch → per-item result', async () => {
        const second = state.tokens[1];
        assert(second, 'không có token thứ 2');
        const res = await sync([
            item(second, `RV-${STAMP}-D`),
            { ...item(second, `RV-${STAMP}-E`), token: 'bad' }
        ]);
        assert(res.status === 200, `HTTP ${res.status}`);
        assert(res.json?.items?.length === 2, 'thiếu item result');
        assert(res.json.items[0].status?.toLowerCase() === 'created', `item0=${res.json.items[0].status}`);
        assert(res.json.items[1].status?.toLowerCase() === 'invalidtoken', `item1=${res.json.items[1].status}`);
        return { statuses: res.json.items.map(i => i.status) };
    });

    await check('L1-6', 'Batch > 50 → 400', async () => {
        const items = Array.from({ length: 51 }, () => item({ tokenId: crypto.randomUUID(), token: 'x' }, 'RV-X'));
        const res = await sync(items);
        assert(res.status === 400, `HTTP ${res.status}`);
        return { status: res.status };
    });

    await check('L1-7', 'Sync response không chứa token/hash', async () => {
        const res = await sync([item({ tokenId: crypto.randomUUID(), token: 'x' }, 'RV-Y')]);
        assert(!containsSecret(res.json), 'response chứa secret field');
        return { keys: Object.keys(res.json ?? {}) };
    });

    await check('L1-8', 'Sync không token → 401', async () => {
        const res = await request('POST', '/api/guard/sessions/sync', { body: { items: [] } });
        assert(res.status === 401, `HTTP ${res.status}`);
        return { status: res.status };
    });

    skip('L1-9', 'Cross-tenant token', 'cần 2 owner token + 2 tenant (RV_OWNER_TOKEN_B)');
    skip('L1-10', 'Token expired/revoked', 'cần thao tác DB/time-travel (không có API)');

    // 14 checks tổng: 10 ở trên + 4 skip có chủ đích (đếm trong report)
    skip('L1-11', 'Photos sync → R2 key', 'cần ảnh base64 + R2 bucket RV');
    skip('L1-12', 'Clock offset applied', 'assert qua DB/ConsumedAt (không có API đọc token)');
    skip('L1-13', 'Checkout offline sync', 'cần phiên local + token chưa consume (chạy ở L3)');
    skip('L1-14', 'Session xuất hiện trong Today board', 'device token không có role Guard để đọc sessions');
}

// ─────────────────────────────────────────────────────────────
// L2 — DB / secret hygiene (8)
// ─────────────────────────────────────────────────────────────

async function l2() {
    if (!OWNER) {
        skip('L2-1', 'Device list 200 (bảng GuardDevices tồn tại)', 'RV_OWNER_TOKEN chưa set');
        skip('L2-2', 'Không có password trong device list', 'RV_OWNER_TOKEN chưa set');
    } else {
        await check('L2-1', 'Device list 200 (bảng GuardDevices tồn tại)', async () => {
            const res = await request('GET', '/api/guard/devices', { token: OWNER });
            assert(res.status === 200, `HTTP ${res.status}`);
            return { status: res.status };
        });

        await check('L2-2', 'Không có password trong device list', async () => {
            const res = await request('GET', '/api/guard/devices', { token: OWNER });
            assert(!/password/i.test(res.text), 'response chứa password');
            return { bytes: res.text.length };
        });
    }

    if (!state.deviceToken) {
        skip('L2-3', 'Không có keyHash/tokenHash trong reserve response', 'device token chưa có');
    } else {
        await check('L2-3', 'Không có keyHash/tokenHash trong reserve response', async () => {
            const res = await request('POST', '/api/guard/tokens/reserve', {
                token: state.deviceToken,
                body: { deviceId: state.deviceId, count: 1, forDate: new Date().toISOString().slice(0, 10) }
            });
            assert(!containsSecret(res.json), 'reserve chứa hash field');
            return { status: res.status };
        });
    }

    if (!state.deviceId) {
        skip('L2-4', 'Pair sai key không echo key', 'device chưa có');
    } else {
        await check('L2-4', 'Pair sai key không echo key', async () => {
            const res = await request('POST', '/api/guard/devices/pair', {
                body: { deviceId: state.deviceId, pairingKey: 'rv-secret-should-not-echo' }
            });
            assert(!res.text.includes('rv-secret-should-not-echo'), 'response echo pairing key');
            return { status: res.status };
        });
    }

    await check('L2-5', 'Error body không chứa stack trace', async () => {
        const res = await request('POST', '/api/guard/devices/pair', { body: { deviceId: 'bad', pairingKey: 'x' } });
        assert(!/at VanAn\.|StackTrace|System\./i.test(res.text), 'error lộ stack trace');
        return { status: res.status };
    });

    skip('L2-6', 'DB chỉ lưu hash (psql)', 'cần quyền DB — chạy tay: SELECT "KeyHash","TokenHash" FROM ...');
    skip('L2-7', 'Log Gateway không chứa pairing key/token', 'cần SSH gateway — chạy tay: docker logs | grep -i key');
    skip('L2-8', 'Migration AddGuardDeviceAndTokens applied', 'cần psql __EFMigrationsHistory');
}

// ─────────────────────────────────────────────────────────────
// L3 — PWA offline (10)
// ─────────────────────────────────────────────────────────────

async function l3() {
    if (!APP) {
        for (let i = 1; i <= 10; i++) skip(`L3-${i}`, 'GuardApp PWA', 'GUARDAPP_URL chưa set');
        return;
    }

    let chromium;
    try {
        ({ chromium } = await import('playwright'));
    } catch (error) {
        for (let i = 1; i <= 10; i++) skip(`L3-${i}`, 'GuardApp PWA', `playwright không khả dụng: ${error.message}`);
        return;
    }

    const browser = await chromium.launch({ headless: true });
    const context = await browser.newContext({ ignoreHTTPSErrors: true, serviceWorkers: 'allow' });
    const page = await context.newPage();
    const consoleErrors = [];
    page.on('pageerror', error => consoleErrors.push(error.message));

    try {
        await page.goto(`${APP}/pair`, { waitUntil: 'networkidle', timeout: 60000 });
        await page.waitForTimeout(3000);

        await check('L3-1', 'Pair page render (WASM boot)', async () => {
            assert(await page.locator('.vanan-card').count() > 0, 'không thấy .vanan-card');
            return { title: await page.title() };
        });

        await check('L3-2', 'Service worker registered', async () => {
            const registered = await page.evaluate(async () => {
                const reg = await navigator.serviceWorker.getRegistration();
                return !!reg;
            });
            assert(registered, 'không có service worker');
            return { registered };
        });

        await check('L3-3', 'Validation: deviceId sai', async () => {
            await page.fill('#deviceId', 'not-a-guid');
            await page.fill('#pairingKey', 'x');
            await page.fill('#pin', '1234');
            await page.click('button.vanan-button');
            await page.waitForSelector('.vanan-alert__message', { timeout: 10000 });
            const text = await page.locator('.vanan-alert__message').first().textContent();
            assert(text.includes('Device ID'), `message=${text}`);
            return { message: text.trim() };
        });

        await check('L3-4', 'Reload offline vẫn boot app shell', async () => {
            await context.setOffline(true);
            await page.reload({ waitUntil: 'domcontentloaded', timeout: 30000 }).catch(() => { });
            await page.waitForTimeout(4000);
            const hasShell = await page.locator('.guard-shell, .guard-boot').count() > 0;
            await context.setOffline(false);
            assert(hasShell, 'offline reload không render shell');
            return { hasShell };
        });

        if (DEVICE_ID && PAIRING_KEY) {
            await check('L3-5', 'Pair thật → lưu token ciphertext', async () => {
                await page.goto(`${APP}/pair`, { waitUntil: 'networkidle' });
                await page.fill('#deviceId', DEVICE_ID);
                await page.fill('#pairingKey', PAIRING_KEY);
                await page.fill('#pin', PIN || '1234');
                await page.click('button.vanan-button');
                await page.waitForTimeout(5000);

                const stored = await page.evaluate(() => localStorage.getItem('guard_device_token_v1'));
                assert(stored, 'không lưu token');
                const parsed = JSON.parse(stored);
                assert(parsed.data && parsed.iv && parsed.salt, 'token không phải ciphertext');
                assert(!('token' in parsed), 'token lưu plaintext');
                return { keys: Object.keys(parsed) };
            });

            if (PIN) {
                await check('L3-6', 'Unlock bằng PIN → /issue', async () => {
                    await page.goto(`${APP}/unlock`, { waitUntil: 'networkidle' });
                    await page.fill('#unlockPin', PIN);
                    await page.click('button.vanan-button');
                    await page.waitForTimeout(4000);
                    assert(page.url().includes('/issue'), `url=${page.url()}`);
                    return { url: page.url() };
                });

                await check('L3-7', 'Issue page render (unlocked)', async () => {
                    const hasForm = await page.locator('#issuePlate, [data-testid="issue-result"]').count() > 0;
                    assert(hasForm, 'issue page không render');
                    return { url: page.url() };
                });
            } else {
                skip('L3-6', 'Unlock bằng PIN', 'RV_DEVICE_PIN chưa set');
                skip('L3-7', 'Issue page render', 'RV_DEVICE_PIN chưa set');
            }
        } else {
            skip('L3-5', 'Pair thật', 'RV_DEVICE_ID/RV_PAIRING_KEY chưa set');
            skip('L3-6', 'Unlock bằng PIN', 'RV_DEVICE_ID/RV_PAIRING_KEY chưa set');
            skip('L3-7', 'Issue page render', 'RV_DEVICE_ID/RV_PAIRING_KEY chưa set');
        }

        await check('L3-8', 'Verify page render', async () => {
            await page.goto(`${APP}/verify`, { waitUntil: 'networkidle' });
            await page.waitForTimeout(2500);
            const ok = await page.locator('.vanan-card').count() > 0;
            assert(ok, 'verify page không render');
            return { url: page.url() };
        });

        await check('L3-9', 'Today page render', async () => {
            await page.goto(`${APP}/today`, { waitUntil: 'networkidle' });
            await page.waitForTimeout(2500);
            const ok = await page.locator('.vanan-card').count() > 0;
            assert(ok, 'today page không render');
            return { url: page.url() };
        });

        await check('L3-10', 'Không có pageerror nghiêm trọng', async () => {
            assert(consoleErrors.length === 0, `pageerrors: ${consoleErrors.slice(0, 3).join(' | ')}`);
            return { errors: 0 };
        });
    } finally {
        await browser.close();
    }
}

// ─────────────────────────────────────────────────────────────
// L4 — Capture tiers (6) — chưa implement (R-T2/R-T1)
// ─────────────────────────────────────────────────────────────

function l4() {
    for (let i = 1; i <= 6; i++) {
        skip(`L4-${i}`, 'Capture T2/T1', 'chưa implement (R-T2 BrowserDirect / R-T1 kiosk)');
    }
}

// ─────────────────────────────────────────────────────────────
// Run
// ─────────────────────────────────────────────────────────────

(async () => {
    console.log(`Guard Offline RV sweep @ ${API}`);
    console.log(`App: ${APP || '(skip L3)'} · Owner token: ${OWNER ? 'yes' : 'no'} · Device token: ${state.deviceToken ? 'yes' : 'no'}`);
    console.log('');

    await l0();
    await l1();
    await l2();
    await l3();
    l4();

    const passed = results.filter(r => r.status === 'PASS').length;
    const failed = results.filter(r => r.status === 'FAIL').length;
    const skipped = results.filter(r => r.status === 'SKIP').length;

    fs.mkdirSync(path.dirname(REPORT), { recursive: true });
    fs.writeFileSync(REPORT, JSON.stringify({
        stamp: new Date().toISOString(),
        api: API,
        app: APP || null,
        summary: { total: results.length, passed, failed, skipped },
        results
    }, null, 2));

    console.log('');
    console.log(`Summary: ${passed} PASS · ${failed} FAIL · ${skipped} SKIP · report ${REPORT}`);
    process.exit(failed > 0 ? 1 : 0);
})().catch(error => {
    console.error('RV sweep crashed:', error);
    process.exit(2);
});
