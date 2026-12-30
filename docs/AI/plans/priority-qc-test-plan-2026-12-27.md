# QC Test Plan — VanAn Priority full spine (demo host)

> Date: 2026-12-27 · Baseline doc: `docs/guides/priority-user-guide.md` (2026-12-25)
> Mode: QC_TEST · Env: demo host `vanan@192.168.1.146`, domains `*-demo.timlathay.com`
> Methodology: `.devin/skills/qc-lead-testing` + `.devin/workflows/qc_spine_test.md`

## Seam map

```
Customer (KhachLink WASM) ── api2-demo (Gateway) ── app2/www2-demo (ShopERP SQLite)
   X-Customer-Token              JWT staff              PriorityVisitSession
        │                            │
        ├── Tingee UAT (membership subscribe → checkoutUrl)
        ├── NATS routed order sync (PG→SQLite)
        └── Metering (priority.checkin / priority.membership)
```

## Auth per role
- Customer: dev-token window (inline `DEV_TOKEN_SECRET` trên `docker compose up`, đóng + verify 404 sau đợt) → `X-Customer-Token` / localStorage `customer_token`
- Staff/Owner/SysAdmin: ShopERP login UI (`demo-owner`, `vipstaff`, `sysadmin@vanan.vn`) + minted JWT cho API-level checks
- Tenant: `be8afcb1` Vạn An Cafe, Priority_Enabled=1

## Payment decision
Tingee **UAT** configured trên demo. Approach: **(b) stop-at-redirect** — verify checkoutUrl tạo được + returnUrl; không quét QR thanh toán thật (không có thiết bị UAT). Webhook path: verify code/config, không giả lập trừ khi cần.

## Priority tiers
- **P0 (money+trust):** opt-in/consent enforcement · check-in gate fail-closed · phụ thu VIP đúng config · mini-profile không lộ CustomerId/PII · magic token single-use · privacy export · VPC- single-use · issuer PendingReview
- **P1 (spine):** inbox alert ≤3s · assign/accept/mark-served · tạo order hộ + link session · magic QR onboarding → Tingee → check-in · VIP staff flag toggle · feature flag OFF clean
- **P2 (UX):** vanity entry redirect · premium theme · hub sections · FAQ claims
- **P3:** deferred — covered by unit/integration tests (consent ledger, immutability)

## Known config prep (ghi nhận, không sửa code)
- `Priority_StaffAssistedOnboarding_Enabled` đang OFF trên tenant demo → bật qua owner flow để test §2.4/§3.3 (đây cũng là test cho §4.1).
- DevToken window: mở lúc bắt đầu customer flows, đóng + verify 404 cuối đợt.

## Go/No-Go criteria (chốt trước)
- GO: không có P0 FAIL nào · P1 FAIL ≤2 và đều có workaround · guide patch xong
- NO-GO: bất kỳ P0 nào fail (PII leak, check-in gate bypass, fee sai, token reuse) hoặc spine (check-in→inbox→order) gãy end-to-end
- Design friction & guide bugs: không chặn GO, ghi vào report + patch guide

## Findings log (append trong đợt)
- F-ENV-1: `demo.timlathay.com`, `voice-demo`, `live-demo` root → 404 (xác nhận có route thật hay vân vân)
- F-ENV-2: `app2-demo`/`www2-demo` → Location `/Login` dùng scheme `http://` (kiểm tra HSTS)
- F-GUIDE-1: guide §2.10 nói "API membership/plans" — không có endpoint này (verify trên UI)
- F-ENV-3: cloudflared config trong repo thiếu `priority-demo` + `hoptacxa-demo` (host đã có — drift file)
