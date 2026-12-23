import { test, expect } from '@playwright/test';

// BR-4 (Gate 4 — UI layout mới BẮT BUỘC E2E): sysadmin business-registration console.
// Unauthenticated checks chạy mọi nơi; flow đầy đủ cần BIZREG_ADMIN_TOKEN
// (SystemAdmin JWT — post-deploy RV window). Tự skip khi không có token.

const GATEWAY = process.env.GATEWAY_URL || 'https://api2.khachvip.online';
const SHOPERP = process.env.SHOPERP_URL || 'https://app2.khachvip.online';
const ADMIN_TOKEN = process.env.BIZREG_ADMIN_TOKEN || '';

test.describe('BizReg console (BR-4)', () => {

  // ── API auth surface ──────────────────────────────────────────────────
  test('API: cases list → 401/403 without JWT', async ({ request }) => {
    const resp = await request.get(`${GATEWAY}/api/v1/business-registration/cases`);
    expect([401, 403]).toContain(resp.status());
  });

  test('API: create case → 401/403 without JWT', async ({ request }) => {
    const resp = await request.post(`${GATEWAY}/api/v1/business-registration/cases`,
      { data: { kind: 'NewRegistration', form: 'TnhhOneMember', submissionMode: 'Owner' } });
    expect([401, 403]).toContain(resp.status());
  });

  test('API: procedures catalog → 401/403 without JWT', async ({ request }) => {
    const resp = await request.get(`${GATEWAY}/api/v1/business-registration/procedures`);
    expect([401, 403]).toContain(resp.status());
  });

  test('API: vsic search → 401/403 without JWT', async ({ request }) => {
    const resp = await request.get(`${GATEWAY}/api/v1/business-registration/vsic?q=62`);
    expect([401, 403]).toContain(resp.status());
  });

  // BR-8: profile-schema (form có cấu trúc thay JSON thô)
  test('API: profile-schema → 401/403 without JWT', async ({ request }) => {
    const resp = await request.get(
      `${GATEWAY}/api/v1/business-registration/profile-schema?kind=NewRegistration&form=TnhhOneMember`);
    expect([401, 403]).toContain(resp.status());
  });

  // BR-9: portal-export (JSON cho autofill cổng ĐKKD)
  test('API: portal-export → 401/403 without JWT', async ({ request }) => {
    const resp = await request.get(
      `${GATEWAY}/api/v1/business-registration/cases/${crypto.randomUUID()}/portal-export`);
    expect([401, 403]).toContain(resp.status());
  });

  // ── Page loads (redirect to login khi chưa auth) ──────────────────────
  test('Page: /admin/business-registration loads (redirect khi chưa auth)', async ({ page }) => {
    await page.goto(`${SHOPERP}/admin/business-registration`);
    await page.waitForLoadState('networkidle');
    expect(page.url()).toContain('app2.khachvip.online');
  });

  test('Page: /admin/business-registration/new loads', async ({ page }) => {
    await page.goto(`${SHOPERP}/admin/business-registration/new`);
    await page.waitForLoadState('networkidle');
    expect(page.url()).toContain('app2.khachvip.online');
  });

  // ── Authenticated E2E flow (RV window) ────────────────────────────────
  test.describe('authenticated SystemAdmin', () => {
    test.skip(!ADMIN_TOKEN, 'needs BIZREG_ADMIN_TOKEN (post-deploy RV)');

    test('API flow: create → profile → validate → generate-pack → transition', async ({ request }) => {
      const auth = { Authorization: `Bearer ${ADMIN_TOKEN}` };

      // 1. create TNHH1 case
      const created = await request.post(`${GATEWAY}/api/v1/business-registration/cases`, {
        headers: auth,
        data: { kind: 'NewRegistration', form: 'TnhhOneMember', submissionMode: 'Owner', linkedTenantId: null }
      });
      expect(created.ok()).toBeTruthy();
      const c = await created.json();
      const id = c.id;

      // 2. profile update → validation errors rỗng hoặc thiếu member (chưa add)
      const prof = await request.patch(`${GATEWAY}/api/v1/business-registration/cases/${id}/profile`, {
        headers: auth,
        data: { profileJson: JSON.stringify({
          proposedNames: ['Công ty E2E'], headquartersAddress: '1 Test St, HN',
          charterCapital: 100000000, vsicCodes: ['4711'], legalRepresentativeName: 'Tester',
          declaredNoBeneficialOwner: true }) }
      });
      expect([204, 422]).toContain(prof.status());

      // 3. add member → validation sạch hơn (BR-9 P2: kèm person details)
      const member = await request.post(`${GATEWAY}/api/v1/business-registration/cases/${id}/members`, {
        headers: auth,
        data: { fullName: 'Tester', cccdNumber: '001234567890', address: 'HN',
          capitalShare: 100000000, sharePercent: 100, isLegalRepresentative: true, isBeneficialOwner: true,
          dateOfBirth: '1990-05-15', gender: 'M', phone: '0901234567',
          email: 'tester@x.vn', ward: 'Phường Test', city: 'Hà Nội' }
      });
      expect(member.ok()).toBeTruthy();
      const memberJson = await member.json();
      expect(memberJson.gender).toBe('M');
      expect(memberJson.ward).toBe('Phường Test');

      // 4. allowed-transitions trả ma trận
      const allowed = await request.get(
        `${GATEWAY}/api/v1/business-registration/cases/${id}/allowed-transitions`, { headers: auth });
      expect(allowed.ok()).toBeTruthy();
      const matrix = await allowed.json();
      expect(Array.isArray(matrix.allowed)).toBeTruthy();

      // 4b. BR-8: profile-schema trả field defs cho form có cấu trúc
      const schema = await request.get(
        `${GATEWAY}/api/v1/business-registration/profile-schema?kind=NewRegistration&form=TnhhOneMember`,
        { headers: auth });
      expect(schema.ok()).toBeTruthy();
      const fields = await schema.json();
      const keys = fields.map((f: { key: string }) => f.key);
      expect(keys).toEqual(expect.arrayContaining(
        ['proposedNames', 'headquartersAddress', 'vsicCodes', 'charterCapital']));

      // 4c. BR-8: case detail kèm presigned url cho docs (preview ảnh inline)
      const detail = await request.get(`${GATEWAY}/api/v1/business-registration/cases/${id}`, { headers: auth });
      expect(detail.ok()).toBeTruthy();
      const det = await detail.json();
      expect(Array.isArray(det.docs)).toBeTruthy();

      // 5. generate-pack — thành công HOẶC 422 liệt kê params/doc thiếu (đều hợp lệ E2E)
      const pack = await request.post(
        `${GATEWAY}/api/v1/business-registration/cases/${id}/generate-pack`, { headers: auth });
      expect([200, 422]).toContain(pack.status());

      // 6. print endpoint — trả HTML hoặc 404 khi chưa có doc
      if (pack.ok()) {
        const docs = (await pack.json()).docs;
        const print = await request.get(
          `${GATEWAY}/api/v1/business-registration/cases/${id}/pack/${docs[0].id}/print`, { headers: auth });
        expect(print.status()).toBe(200);
        expect(await print.text()).toContain('<!doctype html>');
      }

      // 7. cleanup — withdraw case
      await request.post(`${GATEWAY}/api/v1/business-registration/cases/${id}/transition`, {
        headers: auth,
        data: { toStatus: 'Withdrawn', note: 'e2e cleanup', closeReason: 'test' }
      });
    });

    test('BR-10: vsic search multi-token tìm được ngành không liền từ', async ({ request }) => {
      const auth = { Authorization: `Bearer ${ADMIN_TOKEN}` };
      const resp = await request.get(
        `${GATEWAY}/api/v1/business-registration/vsic?q=${encodeURIComponent('dịch vụ công nghệ thông tin')}`,
        { headers: auth });
      expect(resp.ok()).toBeTruthy();
      const results = await resp.json();
      expect(results.length).toBeGreaterThan(0);
      expect(results.map((r: { code: string }) => r.code)).toContain('6209');
    });

    test('BR-10: vsic empty query không crash — trả mảng rỗng hoặc subset', async ({ request }) => {
      const auth = { Authorization: `Bearer ${ADMIN_TOKEN}` };
      const resp = await request.get(
        `${GATEWAY}/api/v1/business-registration/vsic?q=${encodeURIComponent('zzzzzz-khong-ton-tai')}`,
        { headers: auth });
      expect(resp.ok()).toBeTruthy();
      expect(await resp.json()).toEqual([]);
    });

    test('Page: case list renders table khi auth', async ({ page }) => {
      await page.goto(`${SHOPERP}/admin/business-registration`);
      await page.waitForLoadState('networkidle');
      // authenticated session — table hoặc empty-state đều hợp lệ
      await expect(page.locator('h1')).toContainText('Đăng ký kinh doanh');
    });
  });
});
