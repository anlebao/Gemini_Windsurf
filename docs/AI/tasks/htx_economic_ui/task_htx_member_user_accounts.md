# TASK CARD: HTX Member = User — tài khoản officer + member trên tenant HTX

> **Nguồn:** user directive 2026-12-26 — "hợp tác xã cũng như 1 loại tenant, thì cứ tạo Người dùng, cấp quyền tương tự" + chốt "member cũng là User" (chuyển qua officer hết).
> **Status:** ✅ PHASE 1 DONE (commit `a57be166`) — Phase 2+ pending
> **Quan hệ:** card `task_htx_member_dashboard.md` (Phase 1 money story đã xong trên KhachLink `/coop/statement`) — card này đưa member self-service lên **ShopERP bằng User account**; KhachLink surface giữ nguyên cho customer OTP (không gỡ).
> **DoD gốc đều cập nhật:** "người dùng sử dụng được" = member/officer login được bằng username+password trên ShopERP, không phụ thuộc seed data mù.

## 1. BỐI CẢNH — vì sao phải làm

**Gap hiện tại (verified 2026-12-26):**
- Member identity = `MemberCustomerId` (KhachLink OTP) hoặc `MemberTenantId` (pháp nhân — không có login path nào). Seed demo 5 member `HTX-2026-000x` không phone/email → không ai login xem được dashboard.
- Toàn bộ economic engine UI trong ShopERP là SystemAdmin-only → Vạn An ghi hộ; HTX không tự vận hành được (P0 blocker thật).
- Maker-checker sau #220 cần ≥2 người thao tác → cần ≥2 officer Users/HTX.

**Quyết định:** HTX = 1 loại tenant → người liên quan HTX (officer + member) là **User** trên tenant đó (`DemoUser` + `UserTenant`), login ShopERP bằng username/password — reuse toàn bộ auth/role/permission infra hiện có, KHÔNG build auth mới.

## 2. KHẢO SÁT — có sẵn gì

| Đã có | Vị trí |
|---|---|
| `HtxMembershipOfficer` policy = `tenant_id` claim + `Owner` role — **đúng nguyên mẫu officer** | `2_Gateway/Program.cs:1186` |
| `UserRole` enum: Owner/StoreKeeper/Guard/Staff/Masterchef | `1_Shared/Domain.cs:669` |
| `DemoUser` (username+BCrypt hash) + `UserTenant` (role per-tenant) | `1_Shared/Domain/Aggregates/UserAggregate/` |
| JWT mint `sub`=userId + `tenant_id` + role | `3_CoreHub/Services/JwtTokenService.cs` |
| `MembersController` officer endpoints `[Authorize(Policy="HtxMembershipOfficer")]` | `2_Gateway/Controllers/MembersController.cs` |
| `MemberStatementService` — statement + money story theo memberId | `3_CoreHub/Services/Cooperative/MemberStatementService.cs` |
| Money story waterfall UI (port được) | `5_WebApps/KhachLink/Components/CoopStatementContent.razor` |
| ShopERP member admin screens (list/capital/lifecycle) | `5_WebApps/ShopERP` MembershipMembers.razor |
| `CoopGovernancePosition` (chức danh đã model) — map officer role sau | Domain MembershipAggregate |

**Chưa có:** link User↔Member · role member · member-scoped endpoint · member provisioning UI · member pages trong ShopERP · officer seed trên demo.

## 3. THIẾT KẾ

### 3.1 Identity model

```
Officer HTX  = DemoUser + UserTenant(HTX, Owner)      → HtxMembershipOfficer (SẴN CÓ)
Member       = DemoUser + UserTenant(HTX, HtxMember)  → policy "HtxMember" (MỚI)
                      ▲
                      └─ Member.MemberUserId (link — ai được login xem member này)
```

- `UserTenant` cho phép 1 User là member ở N HTX (multi-HTX giữ được — picker như hiện tại).
- `Member.MemberCustomerId`/`MemberTenantId` **giữ nguyên** — đó là identity kinh tế (điểm patronage, pháp nhân); `MemberUserId` chỉ là login identity. Business member: User của người đại diện link vào MemberUserId.

### 3.2 Domain changes (Gate 5 — user đã duyệt hướng này)

| Change | Chi tiết |
|---|---|
| `UserRole.HtxMember = 8` | role member-scoped — chỉ xem record của mình (6/7 đã chiếm bởi ChiefAccountant/DebtAccountant) |
| `Member.MemberUserId` | `Guid?`, unique filtered index `WHERE MemberUserId IS NOT NULL`; nullable = member chưa cấp tài khoản (hợp lệ — cấp sau) |
| EF config + migration | `MemberConfiguration` + PG migration |

### 3.3 Provisioning (officer cấp tài khoản cho member)

- **API (đã ship)**: `POST /api/membership/members/{id}/account` — policy `HtxMembershipOfficer`. Body `{username?}` → `DemoUser(HtxMember)` + `UserTenant` + `MemberUserId`. **Password luôn = `Demo@2026`** (user chốt 2026-12-26) + `MustChangePassword` → bắt buộc đổi lần login đầu. Guard: member đã có account → 409; username trùng → 409.
- **Reset (đã ship)**: `POST .../account/reprovision` — reset password về Demo@2026 trên CÙNG user row (giữ username + audit) + `BumpTokenVersion` revoke JWT cũ. Chưa có DELETE account (deactivate user tay khi cần).
- **UI officer**: nút "Cấp tài khoản" trên member row (MembershipMembers.razor) + modal username/password. Username default = member number (`mem-htx-000001`, lowercase, unique).
- MVP KHÔNG làm: self-register, quên mật khẩu email, MFA member.

### 3.4 Member-scoped endpoints (Gateway)

- `GET /api/membership/members/me` — (đã ship) policy `HtxMember` → resolve `MemberUserId == sub && TenantId == tenant_id` → MemberDto. (Multi-HTX: mỗi HTX 1 member — mở rộng list khi cần.)
- `GET /api/member/me/statement` + `GET /api/member/me/transactions` — (đã ship) `MemberStatementController`, policy `HtxMember` → `GetStatementForUserAsync`/`GetTransactionsForUserAsync` — IDOR = `MemberUserId == sub && TenantId == tenant_id`. Reuse toàn bộ computation + money story.
- Negative (đã test): user HTX B gọi me/statement trên HTX A → null/404; user chưa link → null.

### 3.5 ShopERP member surface

- Member login (username/pass) → role `HtxMember` → redirect `/htx/me` — member dashboard:
  - Card thông tin member (số, loại, trạng thái) + vốn + điểm + **money story waterfall** (port markup từ `CoopStatementContent.razor` — backend giống nhau)
  - Giao dịch kỳ + nghị quyết/quyết toán đã publish
- Nav ShopERP: role HtxMember chỉ thấy section "HTX của tôi" — ẩn toàn bộ POS/kho/kế toán (role-filter nav hiện có).
- Officer: màn members có nút "Xem hộ" → cùng component member-dashboard truyền memberId (officer debug/support, audit-log lượt xem).
- HTX tenant cần ShopInstance trên môi trường deploy (HTX tenant đã chạy được ShopERP admin screens trong QC — verify khi RV).

### 3.6 Officer seed (demo + quy trình)

- Demo: 2 officer Users trên HTX tenant `3c0b2535-…` (Owner role) + 3 member Users (HtxMember role) link tới `HTX-2026-0001/0002/0005` — credentials documented trong `deploy/demo/CREDENTIALS.md` (hoặc task card — KHÔNG commit password thật, chỉ convention + cách mint).
- Production: onboarding HTX mới PHẢI tạo ≥2 officer (maker-checker sau #220) — checklist vào guide.

## 4. PHASES

### PHASE 1 — Member account core (auth + API + seed) — ✅ DONE `a57be166`
Domain (HtxMember + MemberUserId + MustChangePassword + migration) · policy `HtxMember` · provisioning API · `members/me` + `me/statement` + `me/transactions` · forced-change-password (login redirect + middleware gate + banner) · tests.
**DoD:**
- [x] Member login bằng username/pass → `members/me` trả đúng record của mình (service-level; e2e login ở Phase 2 khi có UI)
- [x] `me/statement` trả statement + money story (24/24 tests — same-DTO via user vs customer path)
- [x] User HTX B gọi `me/statement` trên HTX A → null (isolation negative test ✓)
- [x] Provision trùng → 409 Conflict; username trùng → 409; member chưa link → `me` trả 404 rõ
- [x] Password Demo@2026 + bắt buộc đổi login đầu: `must_change_pw` claim + middleware gate + redirect `?required=1` + flag clear trong `DemoUser.ChangePassword`
- [ ] Migration apply sạch trên demo PG — chờ deploy (CD deferred)

### PHASE 2 — ShopERP member dashboard + officer "xem hộ"
Page `/htx/me` port money story · nav role-filter · officer member-row actions (cấp tk/reset/xem hộ) · seed demo credentials.
**DoD:**
- [ ] Member login ShopERP → thấy dashboard đúng data thật (verify `HTX-2026-0001` = run Paid 4,032,000đ + waterfall)
- [ ] Member KHÔNG thấy bất kỳ màn POS/kho/admin nào (negative nav scan)
- [ ] Officer Owner login → members page đủ nút cấp tk/reset/xem hộ; xem hộ render đúng member đó
- [ ] 3 loại member matrix: Official full waterfall · LinkedCapital pool vốn · LinkedNonCapital không block phân phối
- [ ] `deploy/demo` credentials doc cập nhật (tài khoản nào → member nào → loại gì)

### PHASE 3 — Officer self-service economic engine (P0 vận hành)
Officer (Owner trên HTX tenant) mở được các màn economic engine hiện SystemAdmin-only — scope theo `tenant_id` claim, chặn cross-tenant.
**DoD:**
- [ ] Officer HTX A mở được members/patronage/resolutions/distributions/fund của HTX A; HTX B → 403/không data
- [ ] Officer KHÔNG thấy màn SystemAdmin (tenant CRUD, cross-tenant)
- [ ] Maker-checker: 2 officer users thật → generate+approve run bằng 2 tài khoản khác nhau pass; cùng 1 account bị chặn
- [ ] Guide cập nhật: onboarding HTX = tạo ≥2 officer accounts

### PHASE 4 — Dọn dẹp + quyết định KhachLink
Quyết định giữ/gỡ `/coop/statement` trên KhachLink (đề xuất: GIỮ — customer-member vẫn xem được bằng OTP, chi phí 0) · member invitation email qua Brevo khi cấp tài khoản (reuse `IEmailService`) · notification wire ATRS (Phase 2 của dashboard card).

## 5. OPEN QUESTIONS — đã chốt khi Phase 1

1. **Username convention:** ✅ `mem-{membernumber-lowercase}` mặc định (vd `mem-htx-2026-0001`), officer override qua `{username}` param.
2. **Password đầu:** ✅ **`Demo@2026` cố định** (user chốt 2026-12-26) + `MustChangePassword` → bắt buộc đổi lần login đầu (middleware gate + redirect).
3. **`MemberUserId` trên Member:** ✅ field trên Member + unique filtered index `UX_Members_MemberUserId` (1 user ≤ 1 member).
4. **Officer role:** ✅ `Owner` (policy `HtxMembershipOfficer` không đổi).
5. **Member song song customer:** ✅ CÓ — Customer cho kinh tế/điểm, User cho self-service dashboard.

## 6. RISKS

- **Gate 5**: `UserRole` + `Member` domain changes — duyệt kỹ migration trước khi chạy (append-only, nullable → an toàn).
- **ShopERP surface cho member**: member login thấy UI merchant — nav role-filter phải chặt, negative test bắt buộc.
- **Credential ops**: officer đặt password member → rủi ro password yếu/chia sẻ; pilot chấp nhận, Phase sau thêm "đổi pass lần đầu".
- **KhachLink/KhachLink duality**: 2 surface xem statement — số liệu cùng `MemberStatementService` nên luôn khớp; doc rõ surface nào là "chính".
