# TASK CARD PR5C — UI COMPLETION: wire orphan pages + missing surfaces (Gate 4 compliance)

> Status: 🔵 READY (2026-12-22) — Gap analysis từ review `docs/guides/priority-user-guide.md` so với codebase. PR5A/PR5B đã merge nhưng vi phạm Gate 4 ("trang mới → NavMenu + Sitemap"): 3 trang orphan, 2 surface admin thiếu hẳn, checkout thiếu dòng phí. Depends: PR5A + PR5B đã merge vào `develop`.
> Phạm vi: KHÔNG xây feature mới — chỉ wire UI hiện có vào navigation + build 2 surface admin tối thiểu + 1 dòng hiển thị phí. KHÔNG đụng domain logic, KHÔNG sửa API contract (trừ khi thiếu endpoint list cho admin UI — xem §3).
>
> **TDD bắt buộc:** viết test trước (bUnit cho nav visibility + component mới), xem fail, mới implement.

---

## 1. CÁC GAP ĐÃ VERIFY (evidence — không tranh luận lại)

| # | Gap | Evidence |
|---|---|---|
| G1 | `/priority/credentials` (KhachLink) orphan — không link từ NavMenu/Hub/Profile | page tồn tại `5_WebApps/KhachLink/Pages/PriorityCredentials.razor` nhưng zero references |
| G2 | `/partner/credentials/verify` (ShopERP) orphan — staff không tìm được | không có trong `Sitemap.razor`/`NavMenu.razor` |
| G3 | `/admin/partner-networks` (ShopERP) orphan — sysadmin không tìm được | không có trong Sitemap |
| G4 | Không có admin UI cho Credential Issuer review — hard-stop H-6 yêu cầu SystemAdmin review thủ công nhưng chỉ có API | zero razor refs tới issuer management |
| G5 | Không có UI xử lý PrivacyRequest fulfillment cho sysadmin/owner | zero razor refs tới `PrivacyRequest` |
| G6 | `Checkout.razor` không hiển thị dòng `PriorityServiceFee` dù API trả về (`CheckoutResponse.cs:26`) — khách không thấy phụ thu trước xác nhận, vi phạm D-FEE hiển thị | grep zero `PriorityServiceFee` trong KhachLink |
| G7 | Khách không có UI submit PrivacyRequest (Access/Erasure/Restriction) — chỉ xem/revoke/export | `PriorityPrivacySection.razor` không có submit; http service không có POST `/privacy-requests` |

## 2. SCOPE — IMPLEMENTATION

### 2.1. Wire navigation (G1, G2, G3)

- **KhachLink NavMenu**: link `/priority/credentials` — hiện khi `_priorityEligible` (cùng điều kiện nav "Ưu tiên"). Thêm link trong Priority Hub (`PriorityHub.razor`) section credentials nếu phù hợp hơn — chọn 1 primary entry + 1 secondary. Label tiếng Việt "Chứng nhận của tôi".
- **ShopERP Sitemap**: link `/partner/credentials/verify` — hiện cùng điều kiện `_priorityEnabled` (staff+owner), group gần Priority Inbox. Label "Xác minh chứng nhận".
- **ShopERP Sitemap admin section**: link `/admin/partner-networks` — SystemAdmin-only (theo pattern các link admin khác trong sitemap, vd `/admin/membership/members` là SystemAdmin-only).
- Tuân thủ Gate 4: cập nhật E2E spec nếu pattern hiện có yêu cầu (xem `6_Testing/e2e-tests/` priority specs hiện có để theo pattern).

### 2.2. Admin Credential Issuers UI (G4) — `/admin/credential-issuers`

Trang mới trong ShopERP `Components/Pages/Admin/`:
- List issuers + filter theo status (reuse endpoint `GET /api/v1/admin/credential-issuers?status=`)
- Detail + actions: **activate** (pending review → active), suspend, revoke — với note/reason input
- SystemAdmin-only guard theo pattern admin pages hiện có
- UI Platform components bắt buộc (hard rule)
- Đăng ký Sitemap admin section

### 2.3. Privacy request submit UI (G7) — trong `PriorityPrivacySection.razor`

- Nút "Gửi yêu cầu quyền riêng tư" → dialog chọn loại: Access / Erasure / Restriction (Export đã có nút riêng) + optional note
- POST endpoint: verify endpoint thật trong `2_Gateway/Controllers/` privacy controller trước khi viết client — nếu endpoint đã có (PR1C implement workflow 72h) thì chỉ thêm http service method + UI; nếu thiếu thì STOP và báo lại, không tạo endpoint mới ngoài scope card
- Hiển thị request vừa gửi trong list ngay sau submit (reload)
- Minor-restricted: theo policy hiện có của section

### 2.4. PrivacyRequest fulfillment UI (G5) — `/admin/privacy-requests`

Trang mới SystemAdmin trong ShopERP:
- List requests + SLA badge (OnTrack/DueSoon/Overdue — endpoint internal đã có theo PR1C RV: list+start-review+complete)
- Actions: start review, complete (Fulfilled), với note
- Reuse internal endpoints đã verify trong PR1C — kiểm tra auth requirement (internal key hay SystemAdmin JWT) trước khi viết client; nếu endpoint chỉ nhận internal-key thì cần thin SystemAdmin-facing endpoint trong Gateway — cho phép thêm endpoint thin-wrap trong scope card này
- Đăng ký Sitemap admin section

### 2.5. Checkout fee line display (G6)

- `Checkout.razor`: hiển thị dòng "Phụ thu dịch vụ ưu tiên" khi `order.PriorityServiceFee > 0` — trong block breakdown hiện có (cạnh SubTotal/VAT), trước nút xác nhận
- Kiểm tra cả pre-confirm preview nếu có (endpoint fee-preview `/settings/priority` fee preview đã có ở PR3A — nhưng ở đây chỉ cần render field đã có trong response)
- Số tiền format VNĐ theo pattern hiện có

## 3. KHÔNG LÀM (out of scope)

- Không sửa domain/service logic credentials/networks
- Không implement vanity domain `priority.khachvip.online` (Q5 — infra task riêng)
- Không bật `PrioritySubscription__Enabled` (OQ-1 product decision)
- Không sửa membership subscription logic — PR3B đã done
- Không tạo service/host mới

## 4. REGRESSION GUARDS

- NavMenu/Sitemap changes phải giữ nguyên mọi link hiện có + test visibility rules
- Không break mass-market KhachLink experience cho non-priority user (SRS §8.5)
- T2 rule: mọi `[Inject]` mới trong components phải mock trong `ComponentTestBase` cùng commit

## 5. TESTS — TDD

| # | Test | Suite |
|---|---|---|
| T1 | bUnit NavMenu KhachLink: link credentials hiện khi priority eligible, ẩn khi không | ShopERP.Tests / KhachLink test project hiện có |
| T2 | bUnit Sitemap ShopERP: link verify + partner-networks đúng visibility (staff vs sysadmin) | VanAn.ShopERP.Tests |
| T3 | bUnit CredentialIssuers admin page: list render + activate flow gọi đúng endpoint | VanAn.ShopERP.Tests |
| T4 | bUnit PrivacyRequests admin page: list + SLA badge render | VanAn.ShopERP.Tests |
| T5 | bUnit privacy section: submit dialog post đúng payload, list reload | KhachLink tests |
| T6 | bUnit Checkout: fee line render khi PriorityServiceFee > 0, ẩn khi null/0 | KhachLink tests |
| T7 | Integration nếu thêm thin endpoint: SystemAdmin JWT ok, thiếu quyền 401/403 | VanAn.Integration.Tests |

## 6. DEFINITION OF DONE

- Build 0 errors, test suites xanh, guard-check pass
- Mọi trang trong §2 đều reachable bằng navigation thuần UI (không gõ URL)
- PR vào `develop`, branch `feat/pr5c-ui-completion`
- Report test counts + danh sách surfaces đã wire


## Follow-up deferrals (Devin Review PR #206 — user approved defer 2026-12-22)

1. **Cash checkout skips priority fee breakdown** — single cash/free/donation orders redirect straight to `/order-tracking/{id}` so the post-submit fee breakdown in Checkout.razor never renders. Fix direction: surface priority fee line in OrderTracking's amount display.
2. **CustomerNote missing from privacy admin review** — `PrivacyRequestDto` omits the customer-submitted note, so neither internal nor admin API can return it. Fix direction: PR1C contract change — add CustomerNote to admin-only projection + service mapping + both controllers, labeled separately from resolution notes.
