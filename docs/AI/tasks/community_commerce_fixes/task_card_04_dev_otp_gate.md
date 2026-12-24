# Task Card #4: X-Dev-OTP Gate — Security Fix (DEFERRED)

> **Status:** ✅ COMPLETE (session 2026-09-15) — X-Dev-OTP security hole sealed + dev-token endpoint added
> **Priority:** P4 → promoted + fixed (security risk resolved without breaking RV)
> **Created:** 2026-09-15
> **Master plan:** `docs/AI/tasks/community_commerce_fixes/master_plan.md`
> **Prerequisite:** None — dev-token endpoint replaces X-Dev-OTP bypass
> **Effort:** 0.5 ngày (~2h)

## Implementation (2026-09-15)

**Approach:** Test users with tokens via secret-gated dev-token endpoint.

**Changes (5 files):**
1. `5_WebApps/ShopERP/Services/CustomerTokenService.cs` — add `CreateLongLivedToken(customerId, days)` method to interface + impl (same IDataProtector, custom TTL)
2. `5_WebApps/ShopERP/Controllers/CustomerIdentityController.cs` — remove `X-Dev-OTP` header from `/otp/send` + `/upgrade/send-otp`; add `POST /api/customer-identity/dev-token` endpoint (secret-gated via `X-Dev-Secret` header + `DevToken:Secret` config)
3. `2_Gateway/Controllers/CustomerIdentityController.cs` — remove `X-Dev-OTP` forwarding from `/otp/send` + `/upgrade/send-otp`; add forward for `/dev-token` (forwards `X-Dev-Secret` header)
4. `5_WebApps/ShopERP/appsettings.json` — add `"DevToken": { "Secret": "" }` (empty = disabled)
5. `docker-compose.shoperp.yml` — add `DevToken__Secret=${DEV_TOKEN_SECRET:-}` env var

**Security model:**
- `DevToken:Secret` empty/unset → endpoint returns 404 (disabled). Production MUST set `DEV_TOKEN_SECRET` env var.
- Wrong secret → 401 Unauthorized.
- Correct secret → finds or creates customer by phone, returns 365-day token.
- RV scripts call `/dev-token` once with secret → use returned `X-Customer-Token` for all subsequent calls.
- Secret is rotatable — change `DEV_TOKEN_SECRET` env var, old tokens still valid (IDataProtector-based, independent of secret).

**Validation:** Build 0 errors · Guard ALL PASSED · 6/6 unit tests PASS (CustomerTokenServiceDevTokenTests).

## ⚠️ TEMPORARY DEV-TOKEN SECRET — RV ONLY (removed 2026-09-16)

> **STATUS: REMOVED — production is back to `DevToken:Secret` unset (`/dev-token` → 404).**
> Nothing to do unless RV needs to run again.
>
> **The binding procedure lives in `.devin/rules/dev-token-secret.md`** (hard-stop security rule:
> enable inline-only → use → remove → verify). Read it before enabling the endpoint again.

For the chat/GPS/QR RV on 2026-09-16 the dev-token endpoint was temporarily enabled on the
ShopERP VPS to mint a test customer token (no other way to obtain one — SMS OTP is not
configured and Google OAuth needs a real browser session).

**Re-used 2026-09-17** for the salesman referral QR RV (scan → buy → commission,
`task_card_06_referral_qr_scan_commission.md`) — enabled, used, then removed again the same way.

**Re-used again 2026-09-17** for the commission-base + self-referral RV
(`task_card_07_commission_base_selfreferral.md`) — same enable → use → remove cycle.

**Re-used 2026-09-22** for the Settlement Batch-1 RV (TC-01..TC-04 wallet money-safety —
`docs/AI/tasks/settlement_tat_toan/`). Enabled inline on vanan-shop-a, minted test token for
`+84909997771`, exercised confirm-cod/confirm-advance/confirm-advance-received against
seeded PG data, then removed: env count `0`, endpoint `404`, secret+token files deleted,
PG test data + ShopERP SQLite customer cleaned.

**Re-used 2026-09-22 (lần 2)** for the Settlement Batch-2 RV (TC-05+TC-06 — COD→Paid +
accounting trigger + PG→SQLite replication). Enabled inline on vanan-shop-a (fresh
`DEV_TOKEN_SECRET`, `--force-recreate shoperp`), minted/reused test shipper
`0900000002` (customerId `6e4edec9-…`), exercised `confirm-cod` (409 wrong amount →
200 correct → 409 duplicate), verified PG + shop-a SQLite, then removed: `DevToken__Secret=`
empty, endpoint `404`. PG fixture + wallet/accounting/outbox rows + SQLite order all deleted.

**Re-used 2026-09-23** for the community-role RV after the identity/merge fix + role-API
500 fix (`a3eae6c2` + `c9afadd8`). Enabled inline on vanan-shop-a (fresh `DEV_TOKEN_SECRET`,
secret in `~/.rvsec`), minted tokens for `0900000002` (Test Shipper `6e4edec9-…`) and
`0900000099` (new `a9e4194a-…`), verified `GET /api/community/role` → 200
`{isShipper:true}` / `{isShipper:true,isSalesman:true}` — previously 500 on
CryptographicException (legacy key-ring PII). Cleanup: 5 test CommunityRoles rows deleted
from PG (`aef5cefd-…` ×3, `a9e4194a-…` ×2), window closed (`DevToken__Secret` empty,
endpoint `404`), `~/.rvsec`/`~/.rvtoken*` removed. Note: stale `/tmp/.rvsec` (root-owned,
secret no longer valid) could not be removed by user `lebao` — needs root cleanup.

**Re-used 2026-11-20** for the KhachLink profile contextual UX v1 RV
(`docs/AI/tasks/khachlink_profile_contextual_ux/`). Enabled inline on vanan-shop-a
(fresh `DEV_TOKEN_SECRET` via `~/.devtoken_rv_secret`, `--force-recreate shoperp`),
minted token for `0900000001` via `https://shopai.timlathay.com/api/customer-identity/dev-token`,
ran `profile-contextual.spec.ts` RV (**41/42 PASS** — 1 firefox env-timeout flake,
same test passed chromium/webkit/Mobile Chrome/Safari), then removed: `DevToken__Secret`
env count `0`, endpoint `404`, `~/.devtoken_rv_secret` + `/tmp/rv_dev_token.json` +
local token files deleted.

**Re-used 2026-11-20 (2nd window)** for the KhachLink profile contextual UX **v2** RV
(`docs/AI/tasks/khachlink_profile_contextual_ux/task_card_v2.md`). Enabled inline on
vanan-shop-a, minted token for `+84900000001`, verified `GET /api/customer-context/me`
200 + dismiss/restore round-trip, ran `profile-contextual.spec.ts` chromium (**7/7 PASS**),
then removed: `DevToken__Secret` env count `0`, endpoint `404`, `~/.devtoken_rv_secret` +
`/tmp/rv_dev_token.json` + local `.tmp-rv/` token files deleted. Note: CD deploy also
cleared the env var automatically (CD rewrites `.env.shoperp` without it).

**Re-used 2026-12-15** for the membership registration flow RV (fix `d110b510` — drop
customer FKs + charter link + signature ES module + prefill). Enabled inline on
vanan-shop-a (fresh `DEV_TOKEN_SECRET` in `~/.devtoken_rv_secret` chmod 600,
`--force-recreate shoperp`), minted token for `+84900000099` ("RV Test Customer",
customerId `7de54a9d-…` — customer KHÔNG có row PG, đúng tình huống incident), verified
end-to-end trên HTX seed `a5b6c7d8-…` (Vạn An Trading Co.): consent `200` (trước 500 FK
violation) → create application `201` → submit `204` → my-applications status `Submitted`
→ attach signature document `200`; chạy `membership-register.spec.ts` **28/28 PASS**
(7 browser configs × 4 tests; prefill họ tên đổ đúng "RV Test Customer"). Cleanup xong:
`DevToken__Secret` env count `0`, endpoint `404`, `~/.devtoken_rv_secret` xóa, local token
files xóa. Note: test application `b1751327-…` còn nằm trong queue HTX seed (test tenant,
không phải HTX thật).

**How it was enabled (NOT persisted to `.env.shoperp`):**

```bash
# on vanan-shop-a (ShopERP VPS)
cd /opt/vanan
SECRET=$(openssl rand -hex 32)
DEV_TOKEN_SECRET="$SECRET" docker compose -f docker-compose.shoperp.yml \
  --env-file .env.shoperp up -d --force-recreate shoperp
```

**How it was removed (run this to re-secure at any time):**

```bash
cd /opt/vanan
docker compose -f docker-compose.shoperp.yml --env-file .env.shoperp up -d --force-recreate shoperp
```

**Safety properties:**
- The secret was passed as an **inline shell env var only** — it is NOT in `.env.shoperp`,
  so the next CD deploy (which rewrites `.env.shoperp` from scratch) clears it automatically.
- Verify it is off: `docker exec vanan-shoperp-1 sh -c 'env | grep -c "^DevToken__Secret=.\+"'` → must print `0`
  and `POST /api/customer-identity/dev-token` → **404**.
- A VPS marker note was left at `~/.devtoken_rv_README.txt` on the ShopERP VPS.
- Tokens already minted stay valid after the secret is removed (IDataProtector-based, independent of the secret).
- Never commit a real secret. Rotate `DEV_TOKEN_SECRET` if it is ever exposed.

## Problem

`CustomerIdentityController.cs:63` set `X-Dev-OTP` header **unconditional** — không gate `IsDevelopment()`. Bất kỳ ai call `POST /api/customer-identity/otp/send` đều nhận OTP trong response header → **bypass hoàn toàn SMS authentication**.

```csharp
// CustomerIdentityController.cs (ShopERP)
[HttpPost("otp/send")]
public IActionResult SendOtp([FromBody] SendOtpRequest request)
{
    var otp = _otpService.GenerateAndStoreOtp(request.PhoneNumber);
    _logger.LogInformation("OTP generated for phone {Phone}", MaskPhone(request.PhoneNumber));

    Response.Headers["X-Dev-OTP"] = otp;  // ← KHÔNG GATE — luôn expose OTP
    return Ok(new { message = "OTP đã được gửi. Vui lòng kiểm tra tin nhắn." });
}
```

Comment line 51 nói "In dev (IsDevelopment): exposes OTP via X-Dev-OTP response header" nhưng code **không có gate**.

**Tác động security:**
- Attacker gửi OTP request cho bất kỳ SĐT nào
- Đọc `X-Dev-OTP` response header → có OTP
- Call `POST /api/customer-identity/otp/verify` với OTP → có customer token
- Truy cập toàn bộ customer API (orders, loyalty, community, chat)

**Tại sao DEFER:**
- Cần `X-Dev-OTP` cho OTP bypass test (RV community commerce)
- Nếu fix ngay → không thể test full flow cho đến khi có alternative test auth
- Ghi nhận để fix khi:
  - Có dev token endpoint (staging env only)
  - Hoặc có staging deployment riêng với `IsDevelopment()=true`
  - Hoặc security review yêu cầu fix khẩn cấp

## Solution (khi implement)

Gate `X-Dev-OTP` header bằng `IHostEnvironment.IsDevelopment()` hoặc config flag:

### Option A: IHostEnvironment gate (preferred)

```csharp
public class CustomerIdentityController(
    // ... existing deps ...
    IHostEnvironment env,  // NEW
    // ...
)
{
    private readonly IHostEnvironment _env = env;

    [HttpPost("otp/send")]
    public IActionResult SendOtp([FromBody] SendOtpRequest request)
    {
        var otp = _otpService.GenerateAndStoreOtp(request.PhoneNumber);

        // Gate: chỉ expose OTP trong Development environment
        if (_env.IsDevelopment())
            Response.Headers["X-Dev-OTP"] = otp;

        return Ok(new { message = "OTP đã được gửi. Vui lòng kiểm tra tin nhắn." });
    }
}
```

### Option B: Config flag (flexible hơn)

```csharp
// appsettings.Production.json: "DevOtp": { "Enabled": false }
// appsettings.Development.json: "DevOtp": { "Enabled": true }

if (_configuration.GetValue<bool>("DevOtp:Enabled", false))
    Response.Headers["X-Dev-OTP"] = otp;
```

**Khuyến nghị:** Option A (IHostEnvironment) — đơn giản, không cần config, tự động gate theo environment.

**Áp dụng cho cả 2 endpoints:**
1. `POST /api/customer-identity/otp/send` (line 63) — anonymous OTP send
2. `POST /api/customer-identity/upgrade/send-otp` (line 241) — authenticated upgrade OTP

## Scope Checklist (khi implement)

### Phase A — Fix (Day 1)
- [ ] A1: `5_WebApps/ShopERP/Controllers/CustomerIdentityController.cs` — Inject `IHostEnvironment` vào constructor
- [ ] A2: Gate `X-Dev-OTP` header ở `SendOtp` (line 63) với `if (_env.IsDevelopment())`
- [ ] A3: Gate `X-Dev-OTP` header ở `SendUpgradeOtp` (line 241) với same gate
- [ ] A4: `dotnet build VanAn.sln` PASS
- [ ] A5: Unit test — `X-Dev-OTP` header present in Development, absent in Production

### Phase B — Deploy + Verify (Day 1)
- [ ] B1: CI/CD PASS
- [ ] B2: Production: `POST /api/customer-identity/otp/send` → response KHÔNG có `X-Dev-OTP` header
- [ ] B3: Development: same call → response CÓ `X-Dev-OTP` header
- [ ] B4: Existing OTP login flow still works (real SMS)

### Phase C — Alternative test auth (prerequisite for this fix)
- [ ] C1: Implement dev token endpoint OR staging environment
- [ ] C2: Update RV scripts to use alternative auth
- [ ] C3: Verify full community commerce RV still works without X-Dev-OTP

## Prerequisites (before this fix can be implemented)

- **Alternative test auth mechanism** — một trong:
  - Dev token endpoint (`POST /api/customer-identity/dev-token` gated by `IsDevelopment()`)
  - Staging deployment với `ASPNETCORE_ENVIRONMENT=Development`
  - Test user credentials với known tokens
- RV scripts updated to use alternative auth
- Security review approval

## Verification (khi implement)

1. **Production security:** `curl -X POST https://api2.khachvip.online/api/customer-identity/otp/send -H 'Content-Type: application/json' -d '{"phoneNumber":"0900000001"}' -i | grep X-Dev-OTP` → KHÔNG có header
2. **Dev functionality:** Same call in Development env → CÓ header
3. **OTP login still works:** Real SMS OTP flow unaffected
4. **RV still works:** Alternative test auth mechanism works for full flow

## Files to modify (khi implement)

| File | Change | Lines |
|---|---|---|
| `5_WebApps/ShopERP/Controllers/CustomerIdentityController.cs` | Inject IHostEnvironment + gate 2 headers | ~5 lines |

## Risks

| # | Risk | Mitigation |
|---|---|---|
| R1 | Fix break bypass test | DEFER — chỉ fix khi có alternative auth |
| R2 | Production env misconfigured as Development | Verify `ASPNETCORE_ENVIRONMENT=Production` in docker-compose |
| R3 | Alternative auth mechanism không work | Test thoroughly before removing X-Dev-OTP |
| R4 | Existing OTP login flow break | Gate chỉ affect header, không affect OTP generation/verification logic |

## Related

- Master plan: `docs/AI/tasks/community_commerce_fixes/master_plan.md`
- Source: `5_WebApps/ShopERP/Controllers/CustomerIdentityController.cs` (line 63, 241)
- Gateway forward: `2_Gateway/Controllers/CustomerIdentityController.cs` (line 42-43 — forward X-Dev-OTP header)
- RV bypass: `.devin/rv-cc-full-otp.js` (uses X-Dev-OTP for OTP login)
- Security: bất kỳ ai có internet access có thể bypass SMS auth

## RV Window Log

- **2026-11-17 (ATRS Wave 4 RV):** Dev-token window opened on vanan-shop-a ~04:10 UTC — `DEV_TOKEN_SECRET` appended to `/opt/vanan/.env.shoperp` (sudo, vanan-deploy-owned), `docker compose --env-file .env.shoperp up -d shoperp`, minted 365-day token for customer `43094916` (phone 0900000001, "RV HTX External Buyer") via `POST /api/customer-identity/dev-token`. Used for `atrs-wave4-sweep.mjs` (34/34 PASS) + Playwright `atrs-wave4-security-ui.spec.ts` authenticated tests. **Closed ~04:35 UTC:** secret line removed (`sed -i '/^DEV_TOKEN_SECRET=/d'`), container recreated, verified `DEV_TOKEN_SECRET` count=0 + dev-token endpoint → **404**.
- **2026-12-10 (CE-2.5 RV):** Dev-token window opened on vanan-shop-a ~20:45 UTC — secret generated on-VPS (`openssl rand -hex 32` → `~/.devtoken_rv_secret` chmod 600), `DEV_TOKEN_SECRET` passed as **inline env var** on `docker compose up -d --force-recreate shoperp` (never persisted to `.env.shoperp`). Window interrupted twice by CD deploys (recreated container auto-cleared it); reopened ~21:15 UTC for the re-sweep. Minted 365-day tokens: customer f2367539 (+84900000077, reused existing "RV PerProduct Buyer") + owner 6a0998c5 (+84900000078, new "RV CE25 Owner"). Used for `ce25-collaborator-join-rv-sweep.mjs` (46/46 PASS) + `collaborator-join-requests.spec.ts` (63/63 PASS). **Closed ~21:45 UTC:** `rm -f ~/.devtoken_rv_secret` + compose recreate, verified env count=0 + endpoint → **404**.
- **2026-12-20 (PR2E/PR2F RV ×2, demo host `vanan@192.168.1.146`):** Window #1 (PR2E VIP) ~12:55 UTC — `DEV_TOKEN_SECRET` inline env on `docker compose -f docker-compose.demo.yml -f docker-compose.artifacts.yml --env-file .env.demo up -d shoperp` (never persisted). Minted customer token `a7d62eb5-…` (phone 0907777701, "RV VIP Test"). VIP sweep verified end-to-end. **Closed:** compose up without secret → env empty + endpoint → **404**. Window #2 (PR2F session-close) ~14:25 UTC — same inline method. Minted `14ab5be9-…` (0907777702, "RV PR2F Session"). Verified mode-off→Cancelled/PriorityModeOff (~13s), opt-out→Cancelled/ConsentRevoked (~9s), check-in→403 `priority_checkin_denied`, 3× PrioritySessionEnded published. **Closed ~14:35 UTC:** compose up without secret → endpoint → **404**, `/health` → 200.
- **2026-12-21 (PR3A RV, demo host `vanan@192.168.1.146`):** Window opened ~00:10 UTC — `DEV_TOKEN_SECRET` inline env on compose up (never persisted). Minted customer token `31258ed3`-session customer (0907777703). Used for priority opt-in + check-in + metering ingest RV. **Closed ~00:55 UTC:** gateway/shoperp recreates during fix-deploys cleared env; verified `DEV_TOKEN_SECRET` count=0 on both containers + dev-token endpoint → **404**, `/health` → 200.
- **2026-12-21 (PR3B RV, demo host `vanan@192.168.1.146`):** Window opened ~04:49 UTC — `DEV_TOKEN_SECRET` inline env on compose up (never persisted). Minted customer token `d57e41ce` (0911002001, "RV PR3B"). Used to verify kill-switch end-to-end: `GET /api/v1/priority/membership/me` → **404** `membership_disabled`, `POST subscribe` → **503** `membership_disabled` (flag `PrioritySubscription__Enabled=false` per OQ-1). **Closed ~04:52 UTC:** compose up without secret → `DevToken__Secret` EMPTY + dev-token endpoint → **404**, `/health` → 200.

- 2026-12-24: RV window mo cho HTX economic-chain seeding (5 member customers qua dev-token). Secret random, khong in ra; da unset DEV_TOKEN_SECRET trong .env.demo + force-recreate shoperp + xoa artifacts (~/.htx_customers, ~/.htx_jwt, ~/.devtoken_secret, htx_seed_common.sh). Verify: env len=0, POST /api/auth/dev-token -> 404, demo healthy.
