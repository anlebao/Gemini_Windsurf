# RUNTIME VERIFICATION (RV) TEST METHODOLOGY

**Priority: HIGHEST — run RV after every deploy to verify fixes work in production, not just in code.**

## WHY RV MATTERS
Code can build + pass CI but still fail at runtime due to:
- JavaScript hoisting bugs (only visible when browser executes JS)
- JSON deserialize type mismatches (API returns string, DTO expects int)
- CORS blocking cross-origin fetches
- WASM not deployed (Docker image stale, cache not busted)
- Service Worker serving old cached assets
- localStorage caching stale config
- Blazor WASM rendering client-side (prerender HTML is just shell)

## RV PROTOCOL (5 LAYERS — STOP AT FIRST FAILURE)

### RV SWEEP-FIRST METHODOLOGY (lesson 2026-10-06 — Booking P6/P7, user chốt)

> **KHÔNG fix case-by-case trong RV.** Khi 1 feature bước vào RV production, viết **RV sweep script toàn diện TRƯỚC** và chạy 1 lần để thu TOÀN BỘ FAIL, rồi mới phân tích + fix theo nhóm.

1. **Sweep script** (precedent `6_Testing/rv-scripts/booking-rv-sweep.mjs` — node, ~60 checks/lần):
   - Bao phủ: toàn bộ API surface (public + tenant) · UI route render · isolation (§18.3) · feature-gate · revoke/edge cases · happy path + negative path.
   - Mỗi check: in `[PASS]/[FAIL]` + response JSON detail → report file (`.devin/booking-rv-report.json`).
2. **Phân tích FAIL theo CỤM/root-cause** (không fix từng dòng FAIL):
   - **Cascade**: FAIL phụ do FAIL gốc (vd assign 400 → check-in/start/complete/commission fail) → fix gốc, các FAIL phụ tự hết.
   - **Cùng class** → 1 fix chung (vd exceptions binding sai ở 2 controller; CancellationToken param).
   - **Kỳ vọng test sai** → sửa CHECK không sửa code: enum ToString ('Earned'≠'EARNED'), DTO thiếu field (xác minh DB trực tiếp psql trước khi kết luận bug), state machine reject ĐÚNG theo spec, data collision do test run trước.
3. **Sweep phải re-run được**: self-cleanup dữ liệu test (cancel/complete) + dùng ngày/slot/đối tượng ĐỘNG mỗi run (hết slot hôm nay → dùng ngày mai).
4. **Fix theo nhóm → 1 deploy → re-sweep TOÀN BỘ** (không chỉ re-test case vừa fix). CD ~15-17 phút/vòng — sweep-first giảm từ N vòng case-by-case xuống 1-2 vòng.
5. E2E specs (Playwright) chạy SAU khi sweep sạch (0 FAIL) — spec là verify cuối, không phải công cụ dò bug đầu tiên.
6. **Sweep bắt bug mà unit test miss vì thiếu DATA thật** (lesson ATRS Wave 2, 2026-11-16): `GET /devices` 500 `ArgumentNullException` chỉ lộ khi DB có credential "orphan" (DeviceRecordId=null) — test InMemory luôn seed data "đẹp". Khi sweep phát hiện crash dạng này → check cả WRITE path đã từng tạo data đó chưa (xem mục "Dead write path" dưới).

### Dead Write Path — "list trả [] thành công" ≠ feature hoạt động (lesson 2026-11-16)

Endpoint list returning `[]`/200 KHÔNG chứng minh feature hoạt động — có thể write path chưa từng chạy (dead code). Ví dụ ATRS: `EnsureDeviceAsync` tồn tại + tests pass nhưng **không controller nào gọi** → device registry vĩnh viễn rỗng, mọi passkey đều orphan. Trong sweep: với mỗi entity/registry, verify có ≥1 row được TẠO qua API thật (không phải seed SQL), và entity con tham chiếu đúng parent (FK/recordId non-null).

### Positive-Data Assertion (T4 — bắt buộc, lesson 2026-12-13 combo-templates `200 []`)

`200` + empty/`[]`/`{}` KHÔNG được ghi `[PASS]`. Mọi API check trong RV sweep phải rơi vào 1 trong 2 loại:

- **Positive-data check**: assert nội dung cụ thể — seed/tạo data trước rồi verify nó xuất hiện (vd tạo combo-template → `GET /combo-templates` phải chứa record đó). Đây là dạng mặc định cho mọi list/feature endpoint.
- **Structure-only check**: chỉ verify status/shape (vd endpoint require-auth trả 401). Phải ghi nhãn `[PASS-STRUCT]` trong report, KHÔNG tính vào PASS coverage, và phải nêu lý do không seed được data.

`200 []` mà đánh dấu `[PASS]` = test giả — chính lỗi này để lọt `EnsureTenantScope` bug (user phải manual test mới phát hiện, QR-fix session 2026-12-13).

### Layer 1: API-Level Checks (curl/Invoke-WebRequest — 10 seconds)
Fastest verification. No browser needed. Check before anything else.

```powershell
# Check API response + CORS header
$r = Invoke-WebRequest -Uri "https://api2.khachvip.online/api/v1/khachlink-instances/by-domain/timlathay.com" -Headers @{"Origin"="https://timlathay.com"} -UseBasicParsing
$r.Content  # Check JSON fields (isActive, profile, navFlags)
$r.Headers["Access-Control-Allow-Origin"]  # Must match origin

# Check Guard API endpoints (expect 401 without auth = endpoint exists)
Invoke-WebRequest -Uri "https://api2.khachvip.online/api/guard/verify" -Method POST -Body '{"qrPayload":"test"}' -ContentType "application/json"
```

**STOP if:** API returns wrong data, CORS header missing, or endpoint 404.

### Layer 2: Static Asset Verification (curl — 10 seconds)
Verify new code is actually deployed on VPS (Docker image rebuilt).

```powershell
# Check WASM DLL has new code strings (UTF-16 encoding for .wasm files)
$r = Invoke-WebRequest -Uri "https://timlathay.com/_framework/VanAn.KhachLink.wasm" -UseBasicParsing
$text16 = [System.Text.Encoding]::Unicode.GetString($r.Content)
$text16 -match "khachlink-disabled-page"  # Check for new code markers

# Check JS files served
Invoke-WebRequest -Uri "https://app2.khachvip.online/js/lib/qrcode.js" -UseBasicParsing

# Check Service Worker version
$r = Invoke-WebRequest -Uri "https://timlathay.com/service-worker.js" -UseBasicParsing
$r.Content -match "v18-instance-disable"

# Check appsettings.json
Invoke-WebRequest -Uri "https://timlathay.com/appsettings.json" -UseBasicParsing
```

**STOP if:** New code strings not found in WASM/JS → Docker image not rebuilt, CD pipeline failed.

### Layer 3: Playwright Headless Runtime Test (30-60 seconds)
**CRITICAL: This is where real bugs are caught.** API + static checks pass but runtime fails.

```javascript
const { chromium } = require('playwright');
const browser = await chromium.launch({ headless: true });
const context = await browser.newContext({ bypassCSP: true, ignoreHTTPSErrors: true });
const page = await context.newPage();

// MUST: Navigate to app origin FIRST (for CORS — about:blank origin is blocked)
await page.goto('https://app2.khachvip.online', { waitUntil: 'networkidle' });

// Login via UI form (NOT API — ShopERP uses cookie auth, not Bearer for SSR pages)
await page.goto(`${APP}/Login`, { waitUntil: 'networkidle' });
await page.locator('#username').fill('baove@vanan.vn');
await page.locator('#password').fill('2026@vanan');
await page.locator('button[type="submit"]').click();
await page.waitForNavigation({ waitUntil: 'networkidle' });

// Navigate to target page
await page.goto(`${APP}/guard/scan`, { waitUntil: 'networkidle' });
await page.waitForTimeout(5000); // Wait for Blazor WASM boot

// Check DOM elements
const hasDisabledPage = await page.locator('.khachlink-disabled-page').count() > 0;

// Check JS globals (catches hoisting bugs, load failures)
const qrLoaded = await page.evaluate(() => typeof window.vananQR !== 'undefined');

// Directly test JS functions (catches runtime errors that UI flow may not trigger)
const qrResult = await page.evaluate(async () => {
    return await window.vananGuardCamera.generateQrImage('test', 300);
});

// Screenshot for evidence
await page.screenshot({ path: 'rv-test.png', fullPage: true });
```

**Key patterns:**
- `bypassCSP: true` — needed to evaluate JS freely
- `ignoreHTTPSErrors: true` — for self-signed certs in staging
- Navigate to app origin BEFORE any fetch() — avoids CORS `null` origin
- Login via UI form, not API — ShopERP uses cookie auth for SSR pages
- Wait 5+ seconds after navigation — Blazor WASM needs time to boot
- Check `window.*` globals — catches JS load failures
- Call JS functions directly — catches runtime errors (hoisting, undefined refs)
- Collect console logs + pageerror events — catches silent failures

**STOP if:** DOM elements missing, JS globals undefined, JS functions throw errors, console has errors.

### Layer 4: Full UI Flow Test (Playwright — 60-120 seconds)
Only if Layers 1-3 pass. Simulate actual user interaction.

```
Login → Navigate to page → Fill form → Click button → Verify result (DOM/screenshot)
```

**For Guard QR (#130):**
- Login as `baove@vanan.vn` / `2026@vanan`
- Navigate to `/guard/scan`
- Fill plate number
- Click "Cấp QR" button
- Verify QR image renders (canvas/img element with content)
- Verify short code displayed

**For KhachLink disable (#134):**
- Navigate to `https://timlathay.com`
- Verify "Instance tạm ngưng" page shows
- Verify NO cart/profile icons (FullCommerce fallback)
- Check localStorage for `khachlink_instance_config_v2`

### Layer 5: Browser Manual Verification (user — 2-5 minutes)
Final check by user in real browser. Only if Layers 1-4 pass.

```
1. Hard refresh (Ctrl+Shift+R) or DevTools → Application → Service Workers → Unregister
2. Open target URL
3. Verify visual result matches expectation
4. Check DevTools Console for errors
5. Check DevTools Application → localStorage / Service Workers
```

## COMMON RV FAILURES & ROOT CAUSES

| Symptom | Root Cause | Fix |
|---------|-----------|-----|
| API returns correct data but UI shows wrong | WASM not deployed (old Docker image) | Check WASM bytes for new code strings (Layer 2) |
| JS function throws "Cannot read properties of undefined" | Variable hoisting bug (var used before assignment) | Move var definition before first use |
| CORS error in Playwright | Origin is `null` (about:blank) or cross-origin fetch with credentials | Navigate to app origin first; use same-origin fetch |
| Blazor WASM page blank | WASM still booting (needs 5+ seconds) | Add `waitForTimeout(5000)` after navigation |
| Login fails with 401 | Wrong endpoint or password | ShopERP: `/api/platform/login`, password `2026@vanan` |
| Disabled instance still shows full UI | JSON deserialize fails silently → null → fallback | Check DTO types match API response (string vs int) |
| Old layout still renders | Wrong layout checked (nested vs outer) | Check `Routes.razor` for `DefaultLayout` — that's the outer layout |
| Service Worker serves old cache | SW version not bumped or old SW registered | Bump SW cache version; unregister old SW in DevTools |
| DLL grep for a string literal returns 0 → "fix not deployed" (false negative) | String literals live in the UTF-16 #US metadata heap; `grep` only reliably matches UTF-8 #Strings (type/method names) | Verify with type/method NAME markers or BEHAVIOR (runtime output format). See governance Pattern #13 |
| `gcloud compute ssh … 'bash -s' < script.sh` garbage ("command not found") | plink.exe on Windows mangles stdin piping | `gcloud compute scp` the script then `ssh --command "bash /tmp/x.sh"`. See governance Pattern #14 |
| Mirror/read-path shows a value that can never decrease (upward drift) after a write-path cutover | Legacy "protective" merge (MAX-merge) left in place after a new authority took over writes | Mirror must OVERWRITE with the authoritative value; rewrite the tests that codified the old contract. See governance Pattern #17 |
| Event consumer applies state out of order (newer event applied, then stale event clobbers) | Outbox double-delivery (direct NATS + worker) interleaves events | Full-precision timestamps + consumer ordering guard (apply only if event ≥ newest applied). See governance Pattern #15 |
| Leaflet "Map container is already initialized" → circuit chết (JSException trong OnAfterRenderAsync) | `initMap` gọi mỗi render trên cùng element — Leaflet giữ `_leaflet_id`, `innerHTML=''` không xóa được | `map.remove()` trước khi tạo lại + guard coords thay đổi (`_lastMapLat/Lng`) — governance Pattern #35 (`b6775af6`) |
| SPA nav cùng route chỉ khác query: URL đổi nhưng page KHÔNG re-render (wizard không mở) | Blazor .NET 8 không gọi OnParametersSet khi RouteData không đổi (query không thuộc route) | `NavigationManager.LocationChanged` thay OnParametersSet cho query parsing — governance Pattern #36 (`3f1d3a07`) |
| No-auth check trả 200 thay vì 401 (tưởng endpoint public) | `fetch()` follow redirect mặc định — auth challenge 302 → login page 200 | `redirect: 'manual'` — chấp nhận 302 hoặc 401 — governance Pattern #38 |
| `GET /<list>` 500 `ArgumentNullException: Value cannot be null. (Parameter 'key')` | `GroupBy` + `ToDictionaryAsync` trên cột **nullable** → null key (orphan row: FK null vì write path không gán) | Filter `!= null` trước GroupBy + test case "orphan row" trong service tests + kiểm tra write path có tạo orphan không (ATRS `/devices`, 2026-11-16) |
| Submit timeout trên selector success page nhưng PG đã có đơn | Submit điều hướng THẲNG sang route khác (`/order-tracking/{id}`) không qua màn success — đơn đã tạo, probe chờ sai đích | Chờ `waitForURL` route đích thay vì element; khi submit timeout → **check PG trước** khi kết luận fail (takeaway probe, 2026-12-04) |
| Spec pass local nhưng prod fast-mode không kích hoạt | Spec **seed localStorage** thay vì đi qua UI thật → che bug "write path không stamp shared state" (quick-add bypass `SetOrderTypeAsync`) | L4 probe phải drive UI thật ([+] → ĐẶT → checkout), không seed state (Pattern bên dưới, 2026-12-04) |

## RV SCRIPT TEMPLATE
Save as `rv-<issue>.js` in repo root (gitignore or delete after RV complete):

```javascript
const { chromium } = require('playwright');
(async () => {
    const browser = await chromium.launch({ headless: true });
    const context = await browser.newContext({ bypassCSP: true, ignoreHTTPSErrors: true });
    const page = await context.newPage();
    const logs = [];
    page.on('console', msg => logs.push(`[${msg.type()}] ${msg.text()}`));
    page.on('pageerror', err => logs.push(`[pageerror] ${err.message}`));

    // 1. Navigate to app origin (CORS)
    // 2. Login via UI form
    // 3. Navigate to target page
    // 4. Wait for Blazor WASM boot (5s)
    // 5. Check DOM elements
    // 6. Check JS globals
    // 7. Call JS functions directly
    // 8. Screenshot
    // 9. Print console errors
    // 10. Summary: PASS/FAIL

    await browser.close();
    process.exit(pass ? 0 : 1);
})();
```

## PRODUCTION WRITE-PATH E2E RV — SAFE PATTERN (Loyalty Batch 5 + BUG-1, 2026-09-21)

For features whose real path only activates under a mode not used in production yet (e.g. Alliance
wallet when production is Silo), you can still E2E-test the DEPLOYED code safely:

1. **Test tenants only** — pick tenants clearly named "Test"/designated RV tenants (e.g. "Vạn An
   Test" `0dfab177…`). Verify `LoyaltyTenantConfigs` has NO rows for them before flipping
   (`count = 0` → after RV, delete the created rows to restore pristine state).
2. **Flip mode via the real SystemAdmin API** (PUT tenant config → `{"mode":1,"isAllianceMember":true}`)
   — this exercises the deployed config surface itself.
3. **Drive the deployed service through its internal API** (`/api/internal/loyalty/award|spend`)
   with `X-Internal-Api-Key` read from the container env INSIDE the SSH script
   (`docker exec <gw> sh -c 'printf "%s" "$InternalLoyalty__ApiKey"'`) — the key NEVER appears in
   scripts/logs/conversation. Use a fresh test customer GUID (stub is created automatically).
4. **Verify at 3 layers**: (a) API response (balance), (b) PG tx log (attribution columns,
   wallet balance), (c) ShopERP SQLite mirror (stub + rewards row + history) — the mirror check is
   what caught BUG-1/1b that PG-only checks would miss.
5. **Cleanup BOTH sides + verify pristine**: PG (delete wallet + transactions + customer stub +
   config rows; assert `0` rows in wallets/transactions/config) AND shop-a SQLite (delete
   mirror stub + rewards row via host python3/sqlite3; assert `0`). Wait a few seconds for NATS
   async processing before cleanup.
6. **Behavioral L2 over grep markers**: to prove a string-literal fix deployed, verify its RUNTIME
   output (e.g. history entry timestamps now contain fractional seconds), NOT `grep` on the DLL
   (string literals live in the UTF-16 #US heap — see governance Pattern #13).

## RV ACCOUNTS & MFA — QUY TẮC BẮT BUỘC (2026-11-10, Zero-Cost Identity W1)

> MFA-1 (W1) đã thêm login 2 bước cho Owner (DemoUser `MfaEnabled=true`). RV production PHẢI tuân thủ:

1. **KHÔNG bật MFA trên account dùng cho RV:** `sysadmin@vanan.vn`, `adminvanan1`, `baove@vanan.vn`, `staff@vanan.vn`, `admin@vanan.vn` — nếu account bật MFA → login UI mắc kẹt ở step 2 → toàn bộ RV spec dùng storageState cũ FAIL.
2. **RV login path chính KHÔNG bị MFA:** `/api/platform/login` (sysadmin API — controller RIÊNG `PlatformUserLoginController`, không đi qua login page) + impersonate → storageState. Đây là path mặc định cho mọi RV sweep. Chỉ UI `/Login` (Razor page) mới có MFA step 2.
3. **Test MFA riêng:** dùng account RV chuyên dụng có MFA + secret lưu trong RV config (`rv-mfa-auth.cjs`) — Playwright tính TOTP bằng node `otplib` (card MFA-1 §5.5). KHÔNG đụng account thật của user.
4. **Trusted-device cookie `va_mfa_trust` (30 ngày):** sau 1 lần login MFA thành công, storageState lưu kèm cookie này → mọi spec trong context đó bỏ qua MFA. Auth script: login UI → step 2 (otplib) → `context.storageState(...)`.
5. **Nếu lỡ bật MFA trên account RV:** tắt qua `/account/mfa` (cần mật khẩu) — owner tự tắt được; hoặc dùng storageState có `va_mfa_trust`.
6. **W0 OtpService hardening (customer OTP):** API contract KHÔNG đổi (`/api/customer-identity/otp/send|verify` — cùng request/response). Nhưng >5 lần sai cùng SĐT/purpose → lock 5' (config `Otp:MaxAttempts`/`Otp:LockoutMinutes`). RV sweep KHÔNG spam sai OTP >5 lần cho cùng 1 SĐT.
7. **DevLoginController** chỉ tồn tại ở DEBUG build (compile-out Release) — KHÔNG dùng được trên production; không phụ thuộc vào nó.

## PASSKEY / WEBAUTHN RV — CDP VIRTUAL AUTHENTICATOR (lesson 2026-11-16, ATRS Wave 2)

Verify full WebAuthn ceremony trên prod **không cần device thật** — Playwright CDP
virtual authenticator chạy `navigator.credentials.create/get` thật end-to-end
(server challenge → attestation/assertion → credential lưu DB → step-up token).

```javascript
const cdp = await context.newCDPSession(page);
await cdp.send('WebAuthn.enable');
await cdp.send('WebAuthn.addVirtualAuthenticator', {
  options: {
    protocol: 'ctap2', ctap2Version: 'ctap2_1', transport: 'internal',
    hasResidentKey: true, hasUserVerification: true, isUserVerified: true,
    automaticPresenceSimulation: true,
  },
});
```

- Click nút "Tạo passkey" trên UI → ceremony chạy → verify credential xuất hiện
  qua API (`/webauthn/credentials`) — KHÔNG tin UI text alone.
- Sensitive action (generate codes/revoke) trigger assert → `signCount` tăng +
  `lastUsedAt` cập nhật trong DB = step-up thật đã xảy ra.
- **Vẫn cần L5 manual** cho platform thật (Chrome/Android, Safari/iOS —
  virtual authenticator không mô phỏng iCloud Keychain/Google Password Manager).
- Precedent script: `6_Testing/rv-scripts/atrs-security-probe.mjs`.

## CUSTOMER TOKEN RV MINT — DataProtection, KHÔNG CẦN OTP (lesson 2026-11-16)

Customer token (KhachLink) = `IDataProtector.Protect("{customerId}:{expiry:O}")`,
purpose `CustomerToken.v1`, app name `VanAnShopERP`, key ring `/app/keys` trong
ShopERP container. `DevToken__Secret` unset → KHÔNG dùng dev-token endpoint.

Cách mint an toàn (không lộ secret, không cần OTP/SĐT thật):

1. Build self-contained dotnet tool local (`Microsoft.NET.Sdk.Web`,
   `DataProtectionProvider.Create(keyDir, o => o.SetApplicationName("VanAnShopERP"))`
   → `CreateProtector("CustomerToken.v1")` → `Protect(payload)`),
   `dotnet publish -r linux-x64 --self-contained -p:PublishSingleFile=true`.
2. `gcloud compute scp` binary → VPS → `docker cp` vào ShopERP container →
   `docker exec <ctr> /tmp/mint /app/keys "<customerId>:<expiry:O>"`.
3. Verify token: `curl -H "X-Customer-Token: <t>" https://api2.khachvip.online/api/customer-identity/me` → 200.
4. **Xóa binary + file tạm trên VPS sau khi mint** (key material không rời VPS).

Expiry format `:O` (round-trip ISO-8601, chứa `:` — parser phải join parts).

## L4 UI-DRIVEN REAL-FLOW PROBE (lesson 2026-12-04 — takeaway fast-mode checkout)

**Bài học gốc:** unit/bUnit xanh + spec seed-state xanh ≠ flow thật hoạt động. Spec
`takeaway-*.spec.ts` pass 11/17 nhưng 6 case "place-order" bị skip vì "seed localStorage
không load được vào cold-boot WASM". Khi chạy probe UI thật lần đầu, phát hiện fast-mode
checkout **hoàn toàn không kích hoạt** trên prod — 2 bug mà toàn bộ test suite bỏ sót:

1. **`[+] quick-add` bypass `SetOrderTypeAsync`** — chỉ mode-tabs stamp mode; quick-add
   và sheet-add gọi thẳng `AddItemAsync` → `cart.OrderType=null` → checkout về classic.
2. **`LoadCartFromStorageAsync` bỏ sót `OrderType`/`TableNumber`** — comment W1-1 ghi
   contract "mode sống sót qua reload" nhưng code restore chưa từng được viết.

### Quy tắc

- **Mọi write path phải stamp shared state** — khi một state (OrderType, mode, flags)
  quyết định nhánh render ở trang sau, liệt kê TẤT CẢ entry points ghi (tabs, quick-add,
  sheet, reorder, deep-link) và verify từng cái stamp đủ. "1 path đúng" ≠ "mọi path đúng".
- **Persist contract = 2 chiều** — mỗi `Set*Async`/`Save*` phải có restore tương ứng trong
  `Load*`/`LoadFromStorage`. Comment ghi contract không phải bằng chứng — đọc code restore.
- **Probe L4 drive UI thật, không seed state** — `addInitScript(localStorage.setItem)`
  chỉ đáng tin cho read-side rendering; write-side flow phải click thật để đi qua đúng
  handler chain. Seed che bug "handler không gọi setter".
- **Submit timeout ≠ submit fail** — đơn thật có thể đã tạo. Check PG/route đích trước
  khi retry (retry mù tạo đơn trùng — probe takeaway tạo 2 đơn trước khi nhận ra).
- **Verify ở DB layer cho write-path** — UI success chỉ chứng minh render; PG confirm
  `OrderType=TAKEAWAY` + `CustomerNotes` convention + `PickupCodeRecords` (`Id=OrderId`
  single-identity) mới chứng minh pipeline (KhachLink→Gateway→NATS→ShopERP→sync ngược).
- **Phân biệt noise vs signal trong console** — 404 `conversations/Order/{id}` ("chưa có
  cuộc trò chuyện" cho đơn mới) là benign; đừng report là error. Log `page.on('response',
  r.status()>=400)` kèm body để phân loại nhanh.

### Template probe tái dùng: `6_Testing/rv-scripts/probe-fastmode-checkout.mjs`

Pattern chuẩn cho L4 buyer-flow probes (mobile viewport, checklist PASS/FAIL, exit code):

```javascript
// 1. Đi flow thật: trang bán → click add → CTA → trang đích
// 2. Assert TỪNG marker bằng data-testid (không assert text dễ đổi)
// 3. Submit thật trên tenant pilot (user đã cấp quyền)
// 4. waitForURL(route đích) — KHÔNG chờ success page (có thể điều hướng thẳng)
// 5. Chờ artifact async (pickup code sync qua NATS — timeout 90s)
// 6. Cross-check PG: đơn đúng type + notes convention + record sync ngược
// 7. Report dạng checklist "✅/❌ name — detail" + PAGE ERRORS riêng
```

Cleanup sau RV: probe tạo đơn thật trên tenant pilot → báo user danh sách mã (A001–A003)
để hủy trên board, không tự ý xóa DB.

## CREDENTIALS (PRODUCTION VPS)
- **ShopERP Login:** `baove@vanan.vn` (Guard) / `admin@vanan.vn` (Owner) / password: `2026@vanan`
- **Login endpoint:** `POST /api/platform/login` (ShopERP, not Gateway)
- **Gateway API:** `https://api2.khachvip.online`
- **ShopERP app:** `https://app2.khachvip.online`
- **KhachLink (timlathay):** `https://timlathay.com`
- **Tenant ID:** `00000000-0000-0000-0000-000000000001`

## RULES
1. **ALWAYS run Layer 1-3 before reporting "fixed"** — API checks + static asset + Playwright runtime
2. **NEVER trust build/CI pass as proof of runtime correctness** — CI tests unit logic, not deployed behavior
3. **NEVER skip Playwright (Layer 3)** — this is where JS hoisting, CORS, deserialize bugs are caught
4. **ALWAYS check console logs + pageerror events** — silent failures are common in WASM
5. **ALWAYS screenshot** — visual evidence for user review
6. **ALWAYS verify WASM bytes contain new code** — Docker image may be stale
7. **Delete RV scripts + screenshots before commit** — they are temporary, not part of codebase
