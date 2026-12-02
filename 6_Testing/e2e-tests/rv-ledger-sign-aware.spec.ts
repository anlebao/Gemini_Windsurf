import { test, expect, Page, BrowserContext, Locator } from '@playwright/test';
import * as fs from 'fs';
import * as path from 'path';

// ============================================================================
// RV sign-aware balance display (2026-12-02 — hotfix/so-cai-sign-aware)
// ----------------------------------------------------------------------------
// Mục tiêu: quét TẤT CẢ surface hiển thị số dư tài khoản, phát hiện bug class
// "raw negative trên TK dư Có" — ví dụ user manual-test thấy Sổ Chi Tiết hiển
// thị "Dư đầu kỳ: -112.559.000" cho TK 511 (credit-normal) của Vạn An Cafe.
//
// Chuẩn đúng (implementation-agnostic):
//   1. Summary Dư đầu/cuối kỳ KHÔNG được hiển thị số âm raw ("-112.559.000").
//      Dư của TK credit-normal phải hiện dương (theo bên Dư Có / hoặc normalize).
//   2. KHÔNG có alert "ÂM SỐ DƯ" false-positive trên TK credit-normal đang dư Có.
//      (Âm quỹ/âm kho chỉ là violation trên TK debit-normal — 111/152/156...)
//
// Tenant test: Vạn An Cafe HKD Group 1 (00000000-0000-0000-0000-000000000001)
//   — HKD/TT152 không kết chuyển 511 về 911 → dư Có lũy kế vĩnh viễn → mọi kỳ
//   đều là test case lý tưởng. Dùng tháng 10/2026 (tháng có nhiều phát sinh).
//
// Kỳ vọng hiện tại (2026-12-02, chưa deploy hotfix):
//   - Sổ Cái: FAIL trên prod hiện tại, PASS sau khi deploy hotfix (regression)
//   - Sổ Chi Tiết: FAIL — bug user đã manual confirm (chưa fix)
//   - Số Dư TK: discovery — ghi nhận trạng thái thực tế
// ============================================================================

const CAFE_TENANT = '00000000-0000-0000-0000-000000000001'; // Vạn An Cafe (HKD Group 1)
const YEAR = '2026';
const MONTH = '10'; // tháng có nhiều phát sinh 511

// Regex nhận diện số âm định dạng Việt: -112.559.000 (dấu - theo sau là chữ số).
const NEGATIVE_NUMBER = /-\d[\d.]*/;

/**
 * Đọc credentials sysadmin — KHÔNG hardcode trong repo (user directive 2026-12-02).
 * Ưu tiên: env RV_SYSADMIN_PASSWORD → file gitignored 6_Testing/auth/sysadmin.local.json
 *   { "username": "...", "password": "..." }
 */
function readSysadminCreds(): { username: string; password: string } {
  const envPass = process.env.RV_SYSADMIN_PASSWORD;
  const envUser = process.env.RV_SYSADMIN_USERNAME ?? 'sysadmin@vanan.vn';
  if (envPass) return { username: envUser, password: envPass };

  const credsPath = path.join(__dirname, '..', 'auth', 'sysadmin.local.json');
  if (fs.existsSync(credsPath)) {
    const parsed = JSON.parse(fs.readFileSync(credsPath, 'utf-8'));
    if (parsed?.password) return { username: parsed.username ?? envUser, password: parsed.password };
  }
  throw new Error(
    'Thiếu sysadmin credentials — tạo 6_Testing/auth/sysadmin.local.json (gitignored) ' +
    'hoặc set env RV_SYSADMIN_PASSWORD. KHÔNG hardcode password trong spec.',
  );
}

/** Login sysadmin → impersonate tenant Vạn An Cafe (pattern rv-w1-auth.cjs). */
async function loginAsCafeTenant(context: BrowserContext, page: Page) {
  const creds = readSysadminCreds();
  const login = await context.request.post('/api/platform/login', {
    data: { Username: creds.username, Password: creds.password },
    headers: { 'Content-Type': 'application/json' },
  });
  expect(login.ok(), 'login sysadmin phải thành công').toBeTruthy();

  const imp = await context.request.post(`/api/admin/impersonate/${CAFE_TENANT}`);
  expect(imp.ok(), 'impersonate Vạn An Cafe phải thành công').toBeTruthy();
}

/**
 * Chọn kỳ + tài khoản trên trang sổ có period-picker (Ledger/SubLedger cùng pattern),
 * rồi bấm Áp dụng và chờ report load xong.
 */
async function selectAccountAndApply(page: Page, accountCode: string) {
  const yearInput = page.locator('label:has-text("Năm") input');
  await yearInput.fill(YEAR);
  await page.locator('label:has-text("Tháng") select').selectOption(MONTH);
  await page.locator('label:has-text("Tài khoản") select').selectOption(accountCode);
  await page.getByRole('button', { name: 'Áp dụng' }).click();
  // Blazor Server cập nhật qua SignalR — chờ totals-row xuất hiện/refresh.
  await expect(page.locator('.totals-row')).toBeVisible({ timeout: 30000 });
}

/** Lấy text của vùng summary chứa nhãn chỉ định (ví dụ "Dư đầu kỳ:"). */
async function summaryValue(totalsRow: Locator, label: string): Promise<string> {
  const text = (await totalsRow.textContent()) ?? '';
  const idx = text.indexOf(label);
  if (idx < 0) return '';
  // Cắt đoạn sau nhãn đến nhãn kế tiếp hoặc hết chuỗi.
  return text.slice(idx + label.length, idx + label.length + 40).trim();
}

test.describe('RV sign-aware — Sổ Cái & Sổ Chi Tiết (TK 511 credit-normal)', () => {
  for (const surface of [
    { name: 'Sổ Cái', path: '/accounting/ledger' },
    { name: 'Sổ Chi Tiết', path: '/accounting/sub-ledger' },
  ]) {
    test(`${surface.name}: TK 511 dư Có — summary KHÔNG hiển thị số âm raw, không alert ÂM SỐ DƯ false-positive`, async ({ page, context }) => {
      await loginAsCafeTenant(context, page);
      await page.goto(surface.path);
      await page.waitForLoadState('networkidle');

      await selectAccountAndApply(page, '511');

      // ── Check 1: Dư đầu kỳ không âm raw ──
      const totalsRow = page.locator('.totals-row');
      const opening = await summaryValue(totalsRow, 'Dư đầu kỳ:');
      const closing = await summaryValue(totalsRow, 'Dư cuối kỳ:');

      expect(
        NEGATIVE_NUMBER.test(opening),
        `${surface.name}: "Dư đầu kỳ" hiển thị số âm raw → "${opening.slice(0, 30)}" — TK 511 credit-normal phải hiện dương theo bên Dư Có`,
      ).toBeFalsy();
      expect(
        NEGATIVE_NUMBER.test(closing),
        `${surface.name}: "Dư cuối kỳ" hiển thị số âm raw → "${closing.slice(0, 30)}"`,
      ).toBeFalsy();

      // ── Check 2: không alert âm quỹ false-positive trên TK dư Có ──
      const falseAlert = page.locator('text=/ÂM SỐ DƯ/');
      await expect(
        falseAlert,
        `${surface.name}: alert "ÂM SỐ DƯ" false-positive trên TK 511 đang dư Có — âm quỹ chỉ áp dụng TK debit-normal`,
      ).toHaveCount(0);

      // ── Check 3: trang render không lỗi ──
      await expect(page.locator('.vanan-alert--error, .alert-danger')).toHaveCount(0);
    });
  }

  test('Sổ Cái: TK 111 (debit-normal control) — render bình thường, không crash', async ({ page, context }) => {
    await loginAsCafeTenant(context, page);
    await page.goto('/accounting/ledger');
    await page.waitForLoadState('networkidle');

    await selectAccountAndApply(page, '111');

    // Control surface: chỉ verify trang render + totals hiển thị (dương hay âm
    // đều hợp lệ về mặt display — âm quỹ 111 là violation THẬT nếu có, alert đúng).
    await expect(page.locator('.totals-row')).toBeVisible();
    await expect(page.locator('.vanan-alert--error, .alert-danger')).toHaveCount(0);
  });
});

test.describe('RV sign-aware — discovery scan các surface khác', () => {
  test('Số Dư Tài Khoản (/accounting/balance): cột chi tiết gọi đúng tên "Phát Sinh Thuần" (không phải "Số Dư")', async ({ page, context }) => {
    // LƯU Ý (2026-12-02): trang này hiển thị PHÁT SINH THUẦN THÁNG theo TK — KHÔNG phải
    // số dư. Dấu âm ở đây CÓ NGHĨA (reversal/giảm trừ vượt phát sinh thuận trong tháng),
    // không thuộc bug class credit-normal. Invariant đúng: terminology phải chính xác.
    await loginAsCafeTenant(context, page);
    await page.goto('/accounting/balance');
    await page.waitForLoadState('networkidle');

    await expect(
      page.locator('th:has-text("Phát Sinh Thuần"), text=Phát Sinh Thuần').first(),
      '/accounting/balance: cột chi tiết phải gọi đúng "Phát Sinh Thuần" — đây không phải số dư',
    ).toBeVisible({ timeout: 20000 });
  });

  for (const surface of [
    { name: 'Sổ Quỹ Tiền Mặt', path: '/accounting/cash-book' },
    { name: 'Sổ Tiền Gửi', path: '/accounting/bank-book' },
  ]) {
    test(`${surface.name}: render không lỗi (control — TK debit-normal cố định)`, async ({ page, context }) => {
      await loginAsCafeTenant(context, page);
      await page.goto(surface.path);
      await page.waitForLoadState('networkidle');

      // CashBook/BankBook chỉ hiển thị 111/112 (debit-normal) — không thuộc bug
      // class credit-normal. Verify render sạch làm regression control.
      await expect(page.locator('.vanan-alert--error, .alert-danger').first()).toHaveCount(0);
      await expect(page.locator('text=/lỗi|error/i').first()).toHaveCount(0);
    });
  }
});
