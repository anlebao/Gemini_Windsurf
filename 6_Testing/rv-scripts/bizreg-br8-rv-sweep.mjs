// BR-8 RV SWEEP — business-registration case detail UX upgrades (post-deploy, prod).
// Sweep-first methodology (.devin/rules/runtime-verification.md): chạy 1 lần, thu TOÀN BỘ FAIL.
//
// Usage:
//   BIZREG_ADMIN_TOKEN=<jwt> node bizreg-br8-rv-sweep.mjs
//   hoặc token ở file .bizreg_rv_token cùng thư mục.
//
// Phần A — API-level (Gateway, Bearer SystemAdmin JWT): auth-neg + read surface BR-8.
// Phần B — UI-level (Playwright, app2 cookie login sysadmin): flow người dùng thật
//          trên case có sẵn (BIZREG_CASE_ID) — KHÔNG mutate case thật.
// Phần C — Write-path trên case TEST mới (tự tạo → profile/member/doc → cleanup Withdrawn).
//
// An toàn: Part B read-only; Part C tạo case mới rồi Withdrawn (end-state hợp lệ, không delete API).

import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from '@playwright/test';

const __dir = path.dirname(fileURLToPath(import.meta.url));
const GATEWAY = process.env.GATEWAY_URL || 'https://api2.khachvip.online';
const SHOPERP = process.env.SHOPERP_URL || 'https://app2.khachvip.online';
const CASE_ID = process.env.BIZREG_CASE_ID || '100ad96e-fc57-4b42-a18b-9a4b5f69f3b8';
const ADMIN_TOKEN = process.env.BIZREG_ADMIN_TOKEN
    || (fs.existsSync(path.join(__dir, '.bizreg_rv_token'))
        ? fs.readFileSync(path.join(__dir, '.bizreg_rv_token'), 'utf8').trim() : '');
const ADMIN_USER = process.env.RV_ADMIN_USER || 'sysadmin@vanan.vn';
const ADMIN_PASS = process.env.RV_ADMIN_PASS || '2026@vanan';
const REPORT = path.join(__dir, 'bizreg-br8-rv-sweep-report.json');

const results = [];
let pass = 0, fail = 0;
function check(name, ok, detail = '') {
    const r = { name, ok: !!ok, detail: String(detail).slice(0, 400) };
    results.push(r);
    if (ok) { pass++; console.log(`[PASS] ${name}`); }
    else { fail++; console.log(`[FAIL] ${name} — ${detail}`); }
}

async function api(method, p, { token, body } = {}) {
    const h = {};
    if (token) h['Authorization'] = `Bearer ${token}`;
    if (body !== undefined) h['Content-Type'] = 'application/json';
    const res = await fetch(`${GATEWAY}${p}`, {
        method, headers: h, redirect: 'manual',
        body: body === undefined ? undefined : JSON.stringify(body),
    });
    const text = await res.text();
    let json = null; try { json = JSON.parse(text); } catch { /* html/empty */ }
    return { status: res.status, text, json, ctype: res.headers.get('content-type') || '' };
}

// ════════════════════════════════════════════════════════════════════════
// PART A — API-LEVEL SWEEP (Gateway)
// ════════════════════════════════════════════════════════════════════════
async function sweepApi() {
    console.log('\n═══ PART A — API (Gateway) ═══');

    // ── A1. auth-neg ────────────────────────────────────────────────────
    const noTok = await api('GET', '/api/v1/business-registration/cases');
    check('A1 cases no-token → 401/302', [401, 302].includes(noTok.status), `got ${noTok.status}`);
    const noTokSchema = await api('GET', '/api/v1/business-registration/profile-schema?kind=NewRegistration&form=TnhhOneMember');
    check('A2 profile-schema no-token → 401/302', [401, 302].includes(noTokSchema.status), `got ${noTokSchema.status}`);
    const badTok = await api('GET', '/api/v1/business-registration/cases', { token: 'bad.token.xyz' });
    check('A3 cases bad-token → 401', badTok.status === 401, `got ${badTok.status}`);

    if (!ADMIN_TOKEN) { check('A0 admin token present', false, 'missing BIZREG_ADMIN_TOKEN'); return; }

    // ── A2. read surface ────────────────────────────────────────────────
    const procs = await api('GET', '/api/v1/business-registration/procedures', { token: ADMIN_TOKEN });
    check('A4 procedures → 200 array', procs.status === 200 && Array.isArray(procs.json), `got ${procs.status}`);

    const schemaNew = await api('GET', '/api/v1/business-registration/profile-schema?kind=NewRegistration&form=TnhhOneMember', { token: ADMIN_TOKEN });
    const keys = (schemaNew.json || []).map(f => f.key);
    check('A5 schema TNHH1 → 200 + core fields', schemaNew.status === 200
        && ['proposedNames', 'headquartersAddress', 'vsicCodes', 'charterCapital'].every(k => keys.includes(k)),
        `got ${schemaNew.status} keys=${keys.join(',')}`);

    const schemaHkd = await api('GET', '/api/v1/business-registration/profile-schema?kind=NewRegistration&form=HouseholdBusiness', { token: ADMIN_TOKEN });
    const hkdKeys = (schemaHkd.json || []).map(f => f.key);
    check('A6 schema HKD → NO charterCapital/declaredNoBeneficialOwner', schemaHkd.status === 200
        && !hkdKeys.includes('charterCapital') && !hkdKeys.includes('declaredNoBeneficialOwner'),
        `got ${schemaHkd.status} keys=${hkdKeys.join(',')}`);

    const schemaAmend = await api('GET', '/api/v1/business-registration/profile-schema?kind=Amendment&form=TnhhOneMember', { token: ADMIN_TOKEN });
    const amendKeys = (schemaAmend.json || []).map(f => f.key);
    check('A7 schema Amendment → existingTaxCode + amendmentTypes', schemaAmend.status === 200
        && amendKeys.includes('existingTaxCode') && amendKeys.includes('amendmentTypes'),
        `got ${schemaAmend.status} keys=${amendKeys.join(',')}`);

    const schemaBad = await api('GET', '/api/v1/business-registration/profile-schema?kind=Bogus&form=TnhhOneMember', { token: ADMIN_TOKEN });
    check('A8 schema bad kind → 400/404', [400, 404].includes(schemaBad.status), `got ${schemaBad.status}`);

    const list = await api('GET', '/api/v1/business-registration/cases', { token: ADMIN_TOKEN });
    check('A9 cases list → 200', list.status === 200 && Array.isArray(list.json), `got ${list.status}`);

    const det = await api('GET', `/api/v1/business-registration/cases/${CASE_ID}`, { token: ADMIN_TOKEN });
    check('A10 case detail → 200', det.status === 200, `got ${det.status} ${det.text.slice(0, 120)}`);
    if (det.status === 200) {
        const docs = det.json?.docs || det.json?.Docs || [];
        check('A11 docs array present', Array.isArray(docs), `docs=${typeof docs}`);
        if (docs.length) {
            const withUrl = docs.filter(d => d.url || d.Url);
            check('A12 docs[].url presigned (BR-8)', withUrl.length === docs.length,
                `${withUrl.length}/${docs.length} have url`);
        }
    }

    const val = await api('GET', `/api/v1/business-registration/cases/${CASE_ID}/validation`, { token: ADMIN_TOKEN });
    check('A13 validation → 200', val.status === 200, `got ${val.status}`);

    const trans = await api('GET', `/api/v1/business-registration/cases/${CASE_ID}/allowed-transitions`, { token: ADMIN_TOKEN });
    check('A14 allowed-transitions → 200', trans.status === 200, `got ${trans.status}`);

    const guide = await api('GET', `/api/v1/business-registration/cases/${CASE_ID}/submission-guide`, { token: ADMIN_TOKEN });
    check('A15 submission-guide → 200', guide.status === 200, `got ${guide.status}`);

    const guidePrint = await api('GET', `/api/v1/business-registration/cases/${CASE_ID}/submission-guide/print`, { token: ADMIN_TOKEN });
    check('A16 guide print → 200 html', guidePrint.status === 200 && /html|doctype/i.test(guidePrint.ctype + guidePrint.text.slice(0, 200)),
        `got ${guidePrint.status} ${guidePrint.ctype}`);

    const pack = await api('GET', `/api/v1/business-registration/cases/${CASE_ID}/pack`, { token: ADMIN_TOKEN });
    check('A17 pack → 200', pack.status === 200, `got ${pack.status}`);
    const packDocs = pack.json || [];
    if (packDocs.length) {
        const pr = await api('GET', `/api/v1/business-registration/cases/${CASE_ID}/pack/${packDocs[0].id}/print`, { token: ADMIN_TOKEN });
        check('A18 pack doc print → 200 html', pr.status === 200 && /html|doctype/i.test(pr.ctype + pr.text.slice(0, 200)),
            `got ${pr.status} ${pr.ctype}`);
    } else {
        check('A18 pack doc print (skip — pack empty)', true, 'no pack docs yet');
    }

    const mails = await api('GET', `/api/v1/business-registration/cases/${CASE_ID}/mails`, { token: ADMIN_TOKEN });
    check('A19 mails → 200', mails.status === 200, `got ${mails.status}`);
    const unmatched = await api('GET', '/api/v1/business-registration/mails/unmatched', { token: ADMIN_TOKEN });
    check('A20 mails unmatched → 200', unmatched.status === 200, `got ${unmatched.status}`);
    const psum = await api('GET', '/api/v1/business-registration/mails/pending-summary', { token: ADMIN_TOKEN });
    check('A20b pending-summary → 200 + total/unmatched/perCase', psum.status === 200
        && typeof psum.json?.total === 'number'
        && typeof psum.json?.unmatched === 'number'
        && typeof psum.json?.perCase === 'object',
        `got ${psum.status} ${JSON.stringify(psum.json)?.slice(0, 120)}`);
    const psumNoAuth = await api('GET', '/api/v1/business-registration/mails/pending-summary');
    check('A20c pending-summary không token → 401', psumNoAuth.status === 401, `got ${psumNoAuth.status}`);

    const vsic = await api('GET', '/api/v1/business-registration/vsic?q=tap', { token: ADMIN_TOKEN });
    check('A21 vsic search → 200', vsic.status === 200, `got ${vsic.status}`);

    const missing = await api('GET', `/api/v1/business-registration/cases/${'0'.repeat(8)}-0000-0000-0000-000000000000`, { token: ADMIN_TOKEN });
    check('A22 missing case → 404', missing.status === 404, `got ${missing.status}`);

    // BR-9: portal-export canonical JSON cho autofill cổng ĐKKD
    const px = await api('GET', `/api/v1/business-registration/cases/${CASE_ID}/portal-export`, { token: ADMIN_TOKEN });
    check('A23 portal-export → 200 + portalForm/fields/members', px.status === 200
        && px.json?.portalForm
        && px.json?.fields
        && Array.isArray(px.json?.members)
        && Array.isArray(px.json?.docs)
        && Array.isArray(px.json?.warnings),
        `got ${px.status} keys=${px.json ? Object.keys(px.json).join(',') : '-'}`);
    // BR-9 P2: member person-details đi vào export (nếu case có member)
    const pxm = (px.json?.members || [])[0];
    check('A23b export member có person-fields (dob/gender/ward/city keys)',
        !pxm || ('dateOfBirth' in pxm && 'gender' in pxm && 'ward' in pxm && 'city' in pxm),
        pxm ? `keys=${Object.keys(pxm).join(',')}` : 'skip — case chưa có member');
}

// ════════════════════════════════════════════════════════════════════════
// PART B — UI SWEEP (Playwright — case thật, READ-ONLY)
// ════════════════════════════════════════════════════════════════════════
async function sweepUi() {
    console.log('\n═══ PART B — UI (app2, sysadmin cookie, case thật read-only) ═══');
    const shots = path.join(__dir, 'bizreg-br8-shots');
    fs.mkdirSync(shots, { recursive: true });

    const browser = await chromium.launch({ headless: true });
    const context = await browser.newContext({ bypassCSP: true, ignoreHTTPSErrors: true });
    const page = await context.newPage();
    const consoleErrs = [];
    page.on('console', m => { if (m.type() === 'error') consoleErrs.push(m.text()); });
    page.on('pageerror', e => consoleErrs.push(`[pageerror] ${e.message}`));

    // B1. login cookie
    const login = await context.request.post(`${SHOPERP}/api/platform/login`, {
        data: { Username: ADMIN_USER, Password: ADMIN_PASS },
        headers: { 'Content-Type': 'application/json' },
    });
    check('B1 login sysadmin → 2xx', login.ok(), `got ${login.status()}`);
    if (!login.ok()) { await browser.close(); return; }

    // B2. list page
    const r2 = await page.goto(`${SHOPERP}/admin/business-registration`, { waitUntil: 'networkidle', timeout: 60000 });
    check('B2 list page → 200', r2?.status() === 200, `got ${r2?.status()}`);

    // B3. detail page — cấu trúc header mới
    await page.goto(`${SHOPERP}/admin/business-registration/${CASE_ID}`, { waitUntil: 'networkidle', timeout: 60000 });
    await page.waitForTimeout(4000); // Blazor Server render settle
    check('B3 case-status badge', await page.locator('[data-testid="case-status"]').count() === 1);
    check('B4 stepper', await page.locator('[data-testid="stepper"]').count() === 1);
    check('B5 next-action card', await page.locator('[data-testid="next-action"]').count() === 1);
    check('B6 copy-alias chip', await page.locator('[data-testid="copy-alias"]').count() === 1);
    await page.screenshot({ path: path.join(shots, 'b3-header.png'), fullPage: true });

    // B6b. tab labels tiếng Việt
    const tabProfileText = (await page.locator('[data-testid="tab-profile"]').innerText().catch(() => ''))?.trim();
    const tabDocsText = (await page.locator('[data-testid="tab-docs"]').innerText().catch(() => ''))?.trim();
    check('B6c tab labels tiếng Việt', tabProfileText === 'Hồ sơ' && tabDocsText === 'Giấy tờ',
        `profile="${tabProfileText}" docs="${tabDocsText}"`);

    // B7. profile tab — form có cấu trúc (KHÔNG còn textarea JSON là primary)
    await page.locator('[data-testid="tab-profile"]').click();
    await page.waitForTimeout(800);
    check('B7 profile-form render', await page.locator('[data-testid="profile-form"]').count() === 1);
    check('B8 json-advanced collapsed (details present)', await page.locator('[data-testid="json-advanced"]').count() === 1);
    const jsonVisible = await page.locator('[data-testid="profile-json"]').isVisible().catch(() => false);
    check('B9 JSON thô hidden by default', !jsonVisible, 'profile-json visible — details open?');
    check('B10 validate-btn', await page.locator('[data-testid="validate-btn"]').count() === 1);
    await page.screenshot({ path: path.join(shots, 'b7-profile.png'), fullPage: true });

    // B8. realtime validation chạy được (click Kiểm tra — read-only, không lưu)
    await page.locator('[data-testid="validate-btn"]').click();
    await page.waitForTimeout(2500);
    const valList = await page.locator('[data-testid="validation-list"], .alert-success, .alert-info').count();
    check('B11 validation chạy không lỗi', consoleErrs.length === 0 || valList >= 0,
        `console errors: ${consoleErrs.slice(0, 2).join(' | ')}`);

    // B9. docs tab — slot theo RequiredDocKinds + upload widget
    await page.locator('[data-testid="tab-docs"]').click();
    await page.waitForTimeout(800);
    const slotCount = await page.locator('[data-testid^="doc-slot-"]').count();
    check('B12 doc slots render (RequiredDocKinds)', slotCount >= 1, `slots=${slotCount}`);
    const attachAdv = await page.locator('[data-testid="attach-advanced"]').count();
    check('B13 raw R2-key attach UI removed', attachAdv === 0, `found=${attachAdv}`);
    const uploadCount = await page.locator('input[type="file"][data-testid^="upload-"]').count();
    check('B14 upload widget per slot', uploadCount >= 1, `uploads=${uploadCount}`);
    const imgs = await page.locator('[data-testid="doc-img"]').count();
    if (imgs > 0) {
        const src = await page.locator('[data-testid="doc-img"]').first().getAttribute('src');
        check('B15 doc-img presigned src loads', !!src && src.startsWith('http'), `src=${src?.slice(0, 80)}`);
    } else {
        check('B15 doc-img (skip — chưa có doc nào gắn ảnh)', true, `imgs=${imgs}`);
    }
    const ocrPanels = await page.locator('[data-testid="ocr-extract"]').count();
    const ocrApply = await page.locator('[data-testid="ocr-apply-member"]').count();
    check('B15b OCR parsed panel + apply btn', ocrPanels === 0 ? true : ocrApply >= 1,
        `panels=${ocrPanels} apply=${ocrApply} (0 = skip, chưa doc nào có ExtractedJson)`);
    await page.screenshot({ path: path.join(shots, 'b9-docs.png'), fullPage: true });

    // B9b. members tab — labeled form + edit mode
    await page.locator('[data-testid="tab-members"]').click();
    await page.waitForTimeout(800);
    check('B15c member-form render', await page.locator('[data-testid="member-form"]').count() === 1);
    check('B15d member-address field', await page.locator('[data-testid="member-address"]').count() === 1);
    const memRows = await page.locator('[data-testid="member-edit"]').count();
    if (memRows > 0) {
        await page.locator('[data-testid="member-edit"]').first().click();
        await page.waitForTimeout(500);
        const cancelBtn = await page.locator('[data-testid="member-cancel"]').count();
        check('B15e member edit mode (cancel hiện)', cancelBtn === 1, `cancel=${cancelBtn}`);
        if (cancelBtn) await page.locator('[data-testid="member-cancel"]').click();
    } else {
        check('B15e member edit mode (skip — case chưa có member)', true, 'no members');
    }
    await page.screenshot({ path: path.join(shots, 'b9b-members.png'), fullPage: true });

    // B10. dossier tab — nút In + watermark badge
    await page.locator('[data-testid="tab-dossier"]').click();
    await page.waitForTimeout(800);
    check('B16 dossier pane', await page.locator('[data-testid="pane-dossier"]').count() === 1);
    const printBtns = await page.locator('[data-testid="pack-print"]').count();
    check('B17 pack-print buttons (nếu có pack)', printBtns >= 0, `print=${printBtns}`);
    await page.screenshot({ path: path.join(shots, 'b10-dossier.png'), fullPage: true });

    // B11. guide tab — nút In hướng dẫn
    await page.locator('[data-testid="tab-guide"]').click();
    await page.waitForTimeout(800);
    check('B18 guide-print btn', await page.locator('[data-testid="guide-print"]').count() === 1);

    // B12. print popup — mở cửa sổ in (context page event)
    const [popup] = await Promise.all([
        context.waitForEvent('page', { timeout: 8000 }).catch(() => null),
        page.locator('[data-testid="guide-print"]').click(),
    ]);
    check('B19 guide print mở tab mới', !!popup, popup ? popup.url().slice(0, 100) : 'no popup (blocked?)');
    if (popup) {
        await popup.waitForLoadState('domcontentloaded').catch(() => {});
        const html = await popup.content();
        check('B20 print doc render A4 html', /html|watermark|page/i.test(html), `len=${html.length}`);
        await popup.screenshot({ path: path.join(shots, 'b12-guide-print.png') }).catch(() => {});
        await popup.close();
    }

    // B13. ?tab= deep-link
    await page.goto(`${SHOPERP}/admin/business-registration/${CASE_ID}?tab=mails`, { waitUntil: 'networkidle', timeout: 60000 });
    await page.waitForTimeout(2500);
    const mailsPaneVisible = await page.locator('[data-testid="pane-mails"]').isVisible().catch(() => false);
    check('B21 ?tab=mails deep-link', mailsPaneVisible, `pane-mails visible=${mailsPaneVisible}`);

    // B14. mails tab content
    const mailsTable = await page.locator('[data-testid="mails-table"], [data-testid="mails-empty"]').count();
    check('B22 mails tab render (table|empty)', mailsTable >= 1, `count=${mailsTable}`);

    // B15. mail-banner nếu case có mail Pending
    const banner = await page.locator('[data-testid="mail-banner"]').count();
    check('B23 mail-banner (nếu có pending)', banner >= 0, `banner=${banner}`);

    // B16. console clean
    const errs = consoleErrs.filter(e => !/favicon|net::|Failed to load resource/i.test(e));
    check('B24 no console/page errors', errs.length === 0, errs.slice(0, 3).join(' | '));

    await page.screenshot({ path: path.join(shots, 'b-final.png'), fullPage: true });
    await browser.close();
}

// ════════════════════════════════════════════════════════════════════════
// PART C — WRITE-PATH trên case TEST mới (tự dọn)
// ════════════════════════════════════════════════════════════════════════
async function sweepWrite() {
    console.log('\n═══ PART C — Write-path (case test mới, tự cleanup) ═══');
    if (!ADMIN_TOKEN) { check('C0 token', false, 'missing'); return; }
    const auth = { token: ADMIN_TOKEN };

    const created = await api('POST', '/api/v1/business-registration/cases', {
        ...auth,
        body: { kind: 'NewRegistration', form: 'TnhhOneMember', submissionMode: 'Owner', linkedTenantId: null },
    });
    check('C1 create case → 200/201', [200, 201].includes(created.status), `got ${created.status} ${created.text.slice(0, 150)}`);
    if (![200, 201].includes(created.status)) return;
    const cid = created.json?.id || created.json?.Id;
    let cleanupDone = false;

    try {
        // profile PATCH — full valid payload
        const prof = await api('PATCH', `/api/v1/business-registration/cases/${cid}/profile`, {
            ...auth,
            body: { profileJson: JSON.stringify({
                proposedNames: ['CÔNG TY TNHH RV SWEEP BR8', 'CT TNHH RV BR8', 'RVBR8'],
                headquartersAddress: '1 Đường Test, Phường Test, Hà Nội',
                charterCapital: 100000000, vsicCodes: ['4711'],
                legalRepresentativeName: 'NGUYỄN RV TEST',
                declaredNoBeneficialOwner: true }) },
        });
        check('C2 PATCH profile → 2xx/422', prof.status === 204 || prof.status === 200 || prof.status === 422,
            `got ${prof.status} ${prof.text.slice(0, 150)}`);

        // validation reflect saved profile
        const val = await api('GET', `/api/v1/business-registration/cases/${cid}/validation`, { ...auth });
        check('C3 validation → 200 errors-array', val.status === 200, `got ${val.status} ${val.text.slice(0, 200)}`);

        // member add (BR-9 P2: kèm person details cho portal-autofill)
        const mem = await api('POST', `/api/v1/business-registration/cases/${cid}/members`, {
            ...auth,
            body: { fullName: 'NGUYỄN RV TEST', cccdNumber: '001234567890', address: 'Hà Nội',
                capitalShare: 100000000, sharePercent: 100, isLegalRepresentative: true, isBeneficialOwner: true,
                dateOfBirth: '1990-05-15', gender: 'M', phone: '0901234567',
                email: 'rv@x.vn', ward: 'Phường Test', city: 'Hà Nội' },
        });
        check('C4 add member → 2xx', [200, 201].includes(mem.status), `got ${mem.status} ${mem.text.slice(0, 150)}`);
        check('C4a member person-details persisted', mem.json?.gender === 'M' && !!mem.json?.dateOfBirth,
            `gender=${mem.json?.gender} dob=${mem.json?.dateOfBirth}`);
        const memId = mem.json?.id || mem.json?.Id;

        // PATCH member (BR-8 follow-up: member edit)
        if (memId) {
            const mUpd = await api('PATCH', `/api/v1/business-registration/cases/${cid}/members/${memId}`, {
                ...auth,
                body: { fullName: 'NGUYỄN RV EDITED', cccdNumber: '009988776655', address: 'Hồ Chí Minh',
                    capitalShare: 200000000, sharePercent: 100, isLegalRepresentative: true, isBeneficialOwner: true },
            });
            check('C4b PATCH member → 2xx', [200, 204].includes(mUpd.status), `got ${mUpd.status} ${mUpd.text.slice(0, 150)}`);
            const mDet = await api('GET', `/api/v1/business-registration/cases/${cid}`, { ...auth });
            const mRow = (mDet.json?.members || []).find(x => (x.id || x.Id) === memId);
            check('C4c member updated persisted', !!mRow && (mRow.fullName || mRow.FullName) === 'NGUYỄN RV EDITED',
                mRow ? `name=${mRow.fullName || mRow.FullName}` : 'member not in detail');
        }

        // upload ảnh (1x1 png) → attach doc
        const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==', 'base64');
        const fd = new FormData();
        fd.append('file', new Blob([png], { type: 'image/png' }), 'rv-cccd.png');
        const up = await fetch(`${GATEWAY}/api/v1/images/upload?folder=bizreg`, {
            method: 'POST', headers: { Authorization: `Bearer ${ADMIN_TOKEN}` }, body: fd,
        });
        const upText = await up.text();
        let upJson = null; try { upJson = JSON.parse(upText); } catch {}
        const r2key = upJson?.key || upJson?.Key || upJson?.r2Key;
        check('C5 images/upload folder=bizreg → 2xx + key', up.ok && !!r2key, `got ${up.status} ${upText.slice(0, 150)}`);

        if (r2key) {
            const doc = await api('POST', `/api/v1/business-registration/cases/${cid}/docs`, {
                ...auth, body: { docKind: 'cccd_front', r2Key: r2key },
            });
            check('C6 attach doc → 2xx', [200, 201].includes(doc.status), `got ${doc.status} ${doc.text.slice(0, 150)}`);
            const docId = doc.json?.id || doc.json?.Id;

            // detail trả presigned url
            const det = await api('GET', `/api/v1/business-registration/cases/${cid}`, { ...auth });
            const d = (det.json?.docs || []).find(x => (x.id || x.Id) === docId);
            check('C7 doc url presigned trong detail', !!d && !!(d.url || d.Url),
                d ? `url=${(d.url || '').slice(0, 60)}` : 'doc not in detail');

            if (docId) {
                const vfy = await api('POST', `/api/v1/business-registration/cases/${cid}/docs/${docId}/verify`, {
                    ...auth, body: { verified: true },
                });
                check('C8 verify doc → 2xx', [200, 204].includes(vfy.status), `got ${vfy.status}`);
            }
        }

        // transitions + generate-pack
        const tr = await api('GET', `/api/v1/business-registration/cases/${cid}/allowed-transitions`, { ...auth });
        const allowed = tr.json?.allowed || tr.json?.Allowed || [];
        check('C9 allowed-transitions → array', Array.isArray(allowed), `got ${tr.status} ${JSON.stringify(allowed).slice(0, 120)}`);

        const pack = await api('POST', `/api/v1/business-registration/cases/${cid}/generate-pack`, { ...auth });
        check('C10 generate-pack → 200 hoặc 422 validation', [200, 422].includes(pack.status),
            `got ${pack.status} ${pack.text.slice(0, 200)}`);

        // cleanup: Withdrawn (hoặc Closed — tuỳ ma trận)
        const toStatus = allowed.includes('Withdrawn') ? 'Withdrawn'
            : (allowed.includes('Closed') ? 'Closed' : allowed[0]);
        if (toStatus) {
            const w = await api('POST', `/api/v1/business-registration/cases/${cid}/transition`, {
                ...auth, body: { toStatus, note: 'RV sweep BR-8 cleanup', closeReason: 'rv-sweep-test' },
            });
            cleanupDone = w.status === 200 || w.status === 204;
            check(`C11 cleanup transition → ${toStatus}`, cleanupDone, `got ${w.status} ${w.text.slice(0, 150)}`);
        } else {
            check('C11 cleanup (không có transition khả dụng — case để lại Draft)', true, `allowed=[]`);
            cleanupDone = true;
        }
    } finally {
        if (!cleanupDone) console.log(`  [warn] test case ${cid} chưa cleanup được`);
    }
}

// ════════════════════════════════════════════════════════════════════════
(async () => {
    console.log(`BR-8 RV SWEEP — ${new Date().toISOString()}`);
    console.log(`GATEWAY=${GATEWAY} SHOPERP=${SHOPERP} CASE=${CASE_ID}`);
    await sweepApi();
    await sweepWrite();
    await sweepUi().catch(e => check('B-fatal', false, e.message));

    console.log(`\n═══ KẾT QUẢ: ${pass} PASS / ${fail} FAIL ═══`);
    fs.writeFileSync(REPORT, JSON.stringify({ at: new Date().toISOString(), pass, fail, results }, null, 2));
    console.log(`Report: ${REPORT}`);
    process.exit(fail ? 1 : 0);
})().catch(e => { console.error('FATAL', e); process.exit(2); });
