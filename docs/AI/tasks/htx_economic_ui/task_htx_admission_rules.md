# TASK CARD: HTX Admission Rules — cấu hình + enforce điều kiện kết nạp thành viên

> **Nguồn:** câu hỏi user 2026-12-24 — "có chỗ thiết lập quy định điều kiện chấp nhận 1 thành viên chính thức chưa?" → khảo sát xác nhận CHƯA có rule engine
> **Status:** ✅ DONE — IMPLEMENTED + DEPLOYED + RV PASS (2026-12-25)
>
> **Commits:** 3 phase main (`d00987c8`/`6ea3cf4a`/`6b6804e8` + W12-G7 fix `1028744f`) · cherry-pick develop `c84b7774` · cd-dev deployed.
> **OQ answers:** capital commitment nhập post-approve (không rule capital lúc approve) · region rule = soft warning · non-retroactive · Owner HTX tự cấu hình.
> **RV demo positive asserts (T4):** backward-compat approve 200 khi chưa có rules · rule-check violation Blocker message VN rõ ràng · approve-no-override → **409** · approve+overrideReason → 200 + audit columns persisted (DB-verified `AdmissionOverrideReason`+snapshot) · rule CRUD round-trip · migrations applied trên demo PG.
> **Tests:** 15 evaluator + 9 enforcement integration + 8 service + 3 bUnit — CI xanh main.
> **Demo data:** HTX tenant `3c0b2535` có rule active Level2 + application Submitted sẵn (`11111111-1111-1111-1111-111111111103` — Nguyễn Văn Demo) cho approve-flow demo.

## 1. OBJECTIVE

Cho phép mỗi HTX thiết lập **điều kiện kết nạp thành viên dạng cấu hình được** (per-HTX, per-loại-thành-viên) và hệ thống **tự động kiểm tra khi approve** — thay vì người duyệt tự chấm thủ công như hiện nay.

## 2. HIỆN TRẠNG (đã khảo sát 2026-12-24)

**Có sẵn:**
- `HtxProfile.TermsVersion` / `CharterVersion` / `CharterUrl` / `CharterCapital` — điều kiện gia nhập dạng **văn bản versioning**; consent snapshot vào application khi đăng ký. Owner tự cập nhật ở `/admin/membership/htx-profile`
- Rules hardcoded: anti-gaming duplicate guard (1 hồ sơ active/(htx, applicant)), cấm self-membership, bắt buộc họ tên+SĐT, consent Điều lệ
- `MembershipApplication` đã có sẵn các trường làm input cho rules: `MembershipType` (1=Official/2=LinkedCapital/3=LinkedNonCapital), `Region`, `ExpectedRole` (Seller/Ctv/Shipper/Supplier/Customer), `IdentityVerificationLevel` (1=OTP→4=Manual), `CapitalFeeStatus` (None/Pending/Satisfied)

**Thiếu — gap chính:**
- `ApproveAsync` (`MembershipApplicationService.cs` ~line 101) **không validate điều kiện nào** — chỉ check status transition rồi tạo Member
- Không có cấu hình ngưỡng vốn tối thiểu, mức xác minh danh tính yêu cầu, khu vực/ngành hạn chế, phí gia nhập bắt buộc — theo loại thành viên
- `CapitalFeeStatus` chỉ tracking, không chặn approve

## 3. THIẾT KẾ ĐỀ XUẤT

### 3.1. Domain mới: `HtxAdmissionRuleSet` (per-HTX, versioned theo TermsVersion)

Entity riêng trong MembershipAggregate — KHÔNG nhét JSON thô vào HtxProfile (queryable + audit được):

```
HtxAdmissionRuleSet
├── HtxTenantId (FK)
├── AppliesToMembershipType (OfficialMember / LinkedCapital / LinkedNonCapital)
├── MinCapitalCommitment (decimal?)      — vốn cam kết tối thiểu
├── RequiredVerificationLevel (enum?)    — vd OfficialMember đòi Level2PersonalInfo trở lên
├── CapitalFeeMustBeSatisfied (bool)     — phí/vốn gia nhập phải Satisfied trước approve
├── AllowedRegions (string[]?)           — null = không giới hạn khu vực
├── AllowedExpectedRoles (enum[]?)       — null = không giới hạn vai trò
├── MaxActiveMembers (int?)              — trần số thành viên (nếu điều lệ giới hạn)
├── EffectiveFrom / EffectiveTo          — versioning theo thời gian
└── IsActive
```

⚠️ **Gate 5 bắt buộc** — entity mới trong Domain: theo Single-Identity Pattern (Id = BusinessKey.Value, EF Ignore VO), Domain pure (không EF annotation). Migration + tenant filter.

### 3.2. Enforcement trong `ApproveAsync` — fail-closed với override có audit

```
ApproveAsync(applicationId, reviewedByUserId, overrideReason = null):
  1. Load rules active cho (htx, application.MembershipType) tại thời điểm hiện tại
  2. Đánh giá từng rule → violations[]
  3. Nếu violations rỗng → approve bình thường
  4. Nếu có violations:
     - Không có overrideReason → throw AdmissionRuleViolationException
       kèm danh sách violations tiếng Việt (UI hiển thị cho người duyệt)
     - Có overrideReason → approve + ghi audit log
       (rule đã vi phạm + lý do override + người override) — anti-gaming:
       override KHÔNG được âm thầm
```

Nguyên tắc: **rule là hỗ trợ quyết định, không thay con người** — HTX vẫn có quyền kết nạp ngoại lệ theo điều lệ, nhưng phải ghi rõ lý do (tương tự maker-checker distribution).

### 3.3. Rule nào check ở đâu

| Rule | Input | Enforcement |
|---|---|---|
| MinCapitalCommitment | `Member.CapitalContributionAmount` sau approve? → **đảo flow**: cam kết phải nhập TRƯỚC/NGAY khi approve — cân nhắc thêm field `IntendedCapitalCommitment` vào application (hiện form register KHÔNG thu — xem Open Question #1) | Tại approve |
| RequiredVerificationLevel | `application.IdentityVerificationLevel` | Tại approve |
| CapitalFeeMustBeSatisfied | `application.CapitalFeeStatus == Satisfied` | Tại approve |
| AllowedRegions | `application.Region` (string match — cần chuẩn hóa, xem Open Question #2) | Tại approve — và warning ngay khi submit (UX tốt hơn) |
| AllowedExpectedRoles | `application.ExpectedRole` | Tại approve + submit-time warning |
| MaxActiveMembers | count `Members` active cùng loại | Tại approve |

### 3.4. UI

| Màn | Change |
|---|---|
| `/admin/membership/htx-profile` (Owner) | Thêm section "Điều kiện kết nạp" — form rule set per loại thành viên. Owner tự quản được vì đây là quyền tự chủ của HTX theo điều lệ |
| `/admin/membership` (duyệt đơn) | Hiển thị **rule-check panel** trên mỗi hồ sơ: ✅/❌ từng điều kiện trước khi bấm Approve; nút Approve disabled khi có violation, trừ khi tick "ghi nhận ngoại lệ" + nhập lý do |
| MembershipRegister (KhachLink) | (Optional phase 2) cảnh báo sớm khi applicant chọn loại TV/vai trò/khu vực không đạt điều kiện — tránh nộp hồ sơ chắc chắn bị reject |

## 4. OPEN QUESTIONS (cần quyết trước IMPLEMENT)

1. **Vốn cam kết nhập ở đâu?** Hiện form register không thu vốn; `CapitalContributionAmount` nhập sau ở members screen. Nếu rule MinCapitalCommitment check tại approve thì cần hoặc (a) thêm trường intended-commitment vào application+form register, hoặc (b) rule chỉ là warning. Khuyến nghị (a) cho OfficialMember
2. **Region là free-text** — "Quận 1, TP.HCM" không match rule được nếu nhập khác format. Cần chuẩn hóa (dropdown tỉnh/thành?) hoặc rule region chỉ là cảnh báo mềm
3. Rules có apply **retroactive** cho members hiện hữu không? (Khuyến nghị: không — chỉ enforce cho hồ sơ mới; members cũ là quyết định đã duyệt)
4. Ai được cấu hình rules — Owner HTX tự quản (khuyến nghị, theo quyền tự chủ điều lệ) hay sysadmin?

## 5. ACCEPTANCE

- [ ] Owner HTX cấu hình rule set cho từng loại thành viên ở màn htx-profile (CRUD + versioning)
- [ ] Approve hồ sơ vi phạm rule KHÔNG override → bị chặn với thông báo rõ vi phạm điều kiện nào
- [ ] Approve có override + lý do → thành công, audit log ghi đủ (rule vi phạm, lý do, người override)
- [ ] Rule-check panel hiển thị ✅/❌ trước khi duyệt — không cần bấm approve mới biết
- [ ] Không có rule set nào (HTX chưa cấu hình) → approve hoạt động như hiện tại (backward compatible)
- [ ] MaxActiveMembers đạt trần → chặn approve kèm thông báo
- [ ] Tests: domain rule evaluation unit tests + service integration tests + bUnit rule-check panel — cùng commit (T1)

## 7. IMPLEMENTATION PROGRESS (2026-12-24)

User đã trả lời 4 OQ: OQ#1 officer nhập vốn sau duyệt (không rule vốn cam kết) · OQ#2 region = cảnh báo mềm · OQ#3 không retroactive · OQ#4 Owner tự cấu hình + Gate 5 approved.

- [x] **Phase 2a** (commit `d00987c8`): Domain `HtxAdmissionRuleSet` + migration `AddHtxAdmissionRuleSets` + `HtxAdmissionRuleEvaluator` pure logic — 15/15 unit tests pass
- [x] **Phase 2b**: enforcement trong `ApproveAsync` — blocker không override throw `AdmissionRuleViolationException` (tiếng Việt), override ghi `AdmissionOverrideReason` + snapshot lên application (anti-gaming audit); migration `AddApplicationAdmissionAudit` (2 nullable cols); controller nhận body overrideReason — 9/9 integration tests pass
- [x] **Phase 2c**: `HtxAdmissionRuleService` (CRUD versioning + evaluate preview) + `HtxAdmissionRulesController` + UI config trong `/admin/membership/htx-profile` + rule-check → override dialog trong duyệt đơn — 3/3 bUnit + service tests
- [ ] Push main → CI xanh → cherry-pick develop → cd-dev → RV demo

## 6. NOTES

- Liên quan: SRS Membership §37 (anti-gaming), Luật HTX 2023 Đ16-17 (điều kiện thành viên), quyền tự chủ điều lệ của HTX
- Phân biệt rõ với TermsVersion hiện có: Terms là **văn bản** applicant consent; AdmissionRules là **điều kiện machine-checkable** hệ thống enforce — hai thứ bổ sung nhau, không thay thế
- Batch gợi ý: làm sau 2 UI gaps (`htx_distribution_config_ui`, `htx_revenue_cost_entries_ui`) vì độ phức tạp cao hơn (đụng Domain + Gate 5)
