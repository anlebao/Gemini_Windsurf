# TASK CARD: HTX Member = User — tài khoản officer + member trên tenant HTX

> **Nguồn:** user directive 2026-12-26 — "hợp tác xã cũng như 1 loại tenant, thì cứ tạo Người dùng, cấp quyền tương tự" + chốt "member cũng là User" (chuyển qua officer hết).
> **Status:** 📝 SPEC — chưa implement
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
| `UserRole.HtxMember = 6` | role member-scoped — chỉ xem record của mình |
| `Member.MemberUserId` | `Guid?`, unique filtered index `WHERE MemberUserId IS NOT NULL`; nullable = member chưa cấp tài khoản (hợp lệ — cấp sau) |
| EF config + migration | `MemberConfiguration` + PG migration |

### 3.3 Provisioning (officer cấp tài khoản cho member)

- **API**: `POST /api/admin/membership/members/{id}/account` — `HtxMembershipOfficer` hoặc SystemAdmin. Body `{username, password}` → tạo `DemoUser` + `UserTenant(HTX, HtxMember)` + set `MemberUserId`. Guard: member đã có account → 409; username trùng → 409.
- **Reset**: `POST .../account/reset-password` + `DELETE .../account` (deactivate user + clear link).
- **UI officer**: nút "Cấp tài khoản" trên member row (MembershipMembers.razor) + modal username/password. Username default = member number (`mem-htx-000001`, lowercase, unique).
- MVP KHÔNG làm: self-register, quên mật khẩu email, MFA member.

### 3.4 Member-scoped endpoints (Gateway)

- `GET /api/membership/members/me` — user-token (`HtxMember` policy) → resolve `Members.Where(MemberUserId == sub && TenantId == tenant_id)` → MemberDto. Multi-HTX: trả list.
- `GET /api/membership/members/me/statement` → `MemberStatementService` overload `GetStatementForUserAsync(userId, htxId, from, to)` — IDOR = `MemberUserId == userId` (thay MemberCustomerId check). Reuse toàn bộ computation + money story.
- Negative: user của HTX B không đọc được member record HTX A (tenant_id mismatch → null/403).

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

### PHASE 1 — Member account core (auth + API + seed)
Domain (HtxMember + MemberUserId + migration) · policy `HtxMember` · provisioning API · `members/me` + `me/statement` · tests (resolve, IDOR negative, isolation).
**DoD:**
- [ ] Member login bằng username/pass → `members/me` trả đúng record của mình
- [ ] `me/statement` trả statement + money story (số khớp service tests)
- [ ] User HTX B gọi `me/statement` trên HTX A → 403/null (isolation negative test)
- [ ] Provision trùng → 409; member chưa có account → login 401 rõ
- [ ] Migration apply sạch trên demo PG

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

## 5. OPEN QUESTIONS — trả lời trước khi IMPLEMENT Phase 1

1. **Username convention:** member number (`mem-htx-000001`) hay để officer tự đặt? (đề xuất: default member number, cho override)
2. **Password đầu:** officer tự đặt rồi đưa member, hay hệ thống sinh random hiển thị 1 lần? (đề xuất: officer đặt — đơn giản nhất cho pilot)
3. **`MemberUserId` trên Member vs link table riêng?** (đề xuất: field trên Member — 1-0..1, đơn giản; link table nếu sau này 1 member nhiều user xem)
4. **Officer role:** dùng luôn `Owner` (policy sẵn) hay tách `HtxOfficer`? (đề xuất: Owner cho pilot — policy `HtxMembershipOfficer` không cần đổi; tách sau khi cần phân quyền mịn KSV/Chủ tịch)
5. **Member vẫn được là customer trên KhachLink song song?** (đề xuất: CÓ — mua hàng/điểm vẫn qua customer identity; User chỉ cho self-service dashboard)

## 6. RISKS

- **Gate 5**: `UserRole` + `Member` domain changes — duyệt kỹ migration trước khi chạy (append-only, nullable → an toàn).
- **ShopERP surface cho member**: member login thấy UI merchant — nav role-filter phải chặt, negative test bắt buộc.
- **Credential ops**: officer đặt password member → rủi ro password yếu/chia sẻ; pilot chấp nhận, Phase sau thêm "đổi pass lần đầu".
- **KhachLink/KhachLink duality**: 2 surface xem statement — số liệu cùng `MemberStatementService` nên luôn khớp; doc rõ surface nào là "chính".
