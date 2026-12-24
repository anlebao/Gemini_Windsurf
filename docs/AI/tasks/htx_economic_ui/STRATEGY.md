# STRATEGY: HTX Economic Engine UI + Admission Rules — lộ trình triển khai an toàn

# STRATEGY: HTX Economic Engine UI + Admission Rules — lộ trình triển khai an toàn

> ⚠️ **CẬP NHẬT 2026-12-24 — CORRECTION LỚN:** Phase 1a + 1b **HỦY** — kiểm chứng lại trước khi implement
> phát hiện cả 2 tính năng ĐÃ TỒN TẠI trong code: config UI trong `HtxResolutions.razor` (modal "Config Điều lệ"),
> revenue/cost entry forms trong `HtxDistributions.razor` ("Ghi thu tay"/"Ghi chi tay" + collect).
> Audit findings #2/#3 là FALSE POSITIVE — grep tìm URL string trong razor nhưng URL nằm trong API client.
> 2 task cards đã đánh dấu INVALID. **Strategy còn lại: chỉ Phase 2 (admission rules) + Phase 0 docs.**
> Nội dung Phase 1 giữ lại dưới đây làm ký lục, KHÔNG thực thi.

> **Phạm vi:** 3 task cards trong `docs/AI/tasks/htx_economic_ui/`
> **Ràng buộc:** không conflict với session song song (pr5 worktree — Priority tests) · Gate 5 cho Domain · TDD tests-in-commit · deploy chain main → develop → cd-dev → RV
> **Ngày lập:** 2026-12-24

---

## 1. Phân tích va chạm (conflict surface) — đã kiểm chứng bằng git diff

### 1.1. Session pr5 đang đụng gì

| File pr5 đã sửa | Mức độ | Task nào của ta liên quan |
|---|---|---|
| `HtxAdminApiClient.cs` | **2 dòng** — cleanup JsonContent, vùng document-templates | Tránh được hoàn toàn (xem 1.2) |
| `HtxProfileService.cs` + `IHtxProfileService.cs` | +28 dòng — `PublishTenantTypeChangedAsync` (priority) | Phase 3 đụng vùng htx-profile — xem rủi ro 3.3 |
| `PriorityMembershipController.cs`, `PriorityMembershipHttpService.cs` | priority-only | Không liên quan |

### 1.2. Bề mặt file của từng task (thiết kế để TỐI THIỂU overlap)

| File | Phase 1a (config UI) | Phase 1b (rev/cost UI) | Phase 2+3 (admission) |
|---|---|---|---|
| `HtxResolutions.razor` | ✏️ sửa | — | — |
| `HtxDistributions.razor` | — | ✏️ sửa *(nếu gộp)* | — |
| Page mới `HtxRevenueCost.razor` | — | 🆕 tạo *(nếu tách)* | — |
| **`HtxAdminApiClient.cs`** | **không đụng** ✅ | **không đụng** ✅ | — |
| `ShopErpMenuService.cs` | — | ✏️ +1 dòng menu *(nếu tách page)* | — |
| `MembershipHtxProfile.razor` | — | — | ✏️ sửa |
| `MembershipApplications.razor` | — | — | ✏️ sửa |
| `MembershipApiClient.cs` | — | — | ✏️ thêm method |
| `MembershipApplicationService.cs` | — | — | ✏️ enforce |
| Domain `MembershipAggregate/` | — | — | 🆕 entity + Gate 5 |
| `MembershipApplication.cs` | — | — | ✏️ thêm field *(OQ#1)* |
| `MembershipRegister.razor` (KhachLink) | — | — | ✏️ phase 2b *(optional)* |

**Kết luận then chốt:** API client methods cho cả 2 UI tasks **đã tồn tại sẵn** (`GetDistributionConfigAsync`, `SaveDistributionConfigAsync`, `RecordRevenueEntryAsync`, `RecordCostEntryAsync`, `CollectCommissionsAsync` — xác nhận grep 5/5) → Phase 1 chỉ viết **UI + tests**, không sửa file nào pr5 đang đụng. Xung đột git thực tế ≈ 0 cho Phase 1.

---

## 2. Lộ trình 3 phase — dependency-driven

```
Phase 0 (docs baseline)
    │
    ▼
Phase 1a + 1b ──────────────── có thể song song trong 1 session,
(config UI) + (rev/cost UI)    nhưng commit RIÊNG, push RIÊNG
    │                           (không phụ thuộc nhau, không phụ thuộc gì)
    ▼
Phase 2 (admission rules) — SAU KHI trả lời 4 Open Questions
    │
    ▼
Phase 3 (register form + early warning) — optional, sau Phase 2
```

### Tại sao thứ tự này

1. **Phase 1 trước** vì: rủi ro thấp nhất (không Domain, không migration, không conflict pr5), value tức thì (sysadmin vận hành demo/production đang phải gọi API bằng tay), và nó làm quen pattern trước khi vào task khó
2. **Admission rules đứng sau** vì: cần Gate 5 + 4 open questions chưa có câu trả lời — không được implement khi chưa chốt (Gate 1 anti-guessing: Open Questions ≥ 3 → CẤM sửa code). Phase 1 xong không unblock gì cho nó — nó unblock bởi **quyết định**, không bởi code
3. Không làm 3 task trong 1 commit/PR — mỗi task độc lập deploy + revert được

---

## 3. Phase 0 — Docs baseline (làm ngay, 1 commit)

**Mục tiêu:** đưa guide + 3 task cards + strategy lên main trước khi code — tránh mất công khảo sát nếu session chết giữa chừng.

- Files: `docs/guides/htx-user-guide.md` + `docs/AI/tasks/htx_economic_ui/*` (3 cards + STRATEGY.md) + `task_card_04_dev_otp_gate.md` (dòng RV window log đang modified)
- Commit docs-only → pre-push hook pass ngay (không build) → push main → **không cần cherry-pick develop** (docs không ảnh hưởng runtime; cherry-pick gom theo batch code sau)
- ⚠️ Không commit lẫn bất kỳ file code nào vào commit này

---

## 4. Phase 1a — Distribution Config UI

### 4.1. Thiết kế chốt trước khi code (tránh rework)

- Vị trí: section mới **đầu trang** `HtxResolutions.razor`, dưới `htx-picker` — vì config là "cài đặt nền" còn nghị quyết là "sự kiện kỳ"
- Fields theo đúng signature `SaveDistributionConfigAsync`: `patronagePoolMinPct` (%), `fundMinPctExternal` (%), `usageWeight`, `laborWeight`, `effectiveFrom` (date)
- Load: `GetDistributionConfigAsync(htxTenantId)` khi picker đổi HTX — nếu chưa có config (404/empty) hiển thị form trống + note "chưa cấu hình — số dự kiến đang dùng mặc định hệ thống"
- **Kiểm tra validation server TRƯỚC khi viết client validation** (Open Question nhỏ trong task card): đọc endpoint POST config xem có enforce `usageWeight + laborWeight == 1` không — client mirror đúng rule server, không tự thêm rule

### 4.2. Test-first (TDD)

1. Viết bUnit test `HtxResolutionsConfigTests.cs` TRƯỚC: render → picker chọn HTX → form load config mock → sửa field → save → assert API client nhận đúng tham số
2. Mock `HtxAdminApiClient` theo pattern sẵn có trong `VanAn.ShopERP.Tests` (xem `HtxAdminApiClientRenderTests.cs` — đã có sẵn cho màn documents)
3. Implement đến khi test xanh

### 4.3. Commit + deploy

```
test + impl (1 commit) → push main (smoke) → CI full gate
→ cherry-pick develop → cd-dev build → host pull
→ RV: login sysadmin demo → /admin/htx/resolutions → chọn HTX seed
  → đổi usageWeight → save → GET /api/member/{id}/statement
  → positive assert: estimatedBenefit thay đổi đúng hướng
```

### 4.4. Rollback

Reversible hoàn toàn: UI-only, không schema change. Revert commit = xong. Config đã lưu trong DB không bị ảnh hưởng.

---

## 5. Phase 1b — Revenue/Cost Entries UI

### 5.1. Quyết định thiết kế mở trong task card — CHỐT luôn tại đây

**Chọn phương án tách page mới `/admin/htx/revenue-cost`**, lý do:
- `HtxDistributions.razor` đã dài (run workflow 4 bước + report grids) — gộp thêm 2 form + 1 grid sẽ vượt ngưỡng đọc
- Tách page thì chỉ đụng file MỚI + 1 dòng menu → diff tối thiểu, review dễ, không động vào page đang hoạt động
- Grid read-only revenues hiện có trong Distributions giữ nguyên (read-only view), page mới là nơi nhập liệu — không duplicate chức năng vì một bên chỉ xem một bên chủ yếu nhập

### 5.2. Phạm vi page mới

- `htx-picker` + period picker
- Form Revenue entry: source (enum từ `RevenueEntryApiDto` — **đọc enum thật trước khi hardcode options**), amount, period, documentRef, basis
- Form Cost entry: tương tự theo `CostEntryApiDto`
- Nút "Tập hợp hoa hồng tự động" → `CollectCommissionsAsync` → hiển thị số bản ghi vừa tập hợp
- Grid cả revenue + cost entries của kỳ đang chọn
- Help text: "chỉ ghi phần HTX giữ lại — KHÔNG ghi doanh số shop thành viên" (UC-ECO-02)
- Menu: +1 item "Thu/chi HTX" trong nhóm Hệ thống sau "Phân phối HTX" (`ShopErpMenuService.cs` line ~492 — vùng này pr5 không đụng)
- Page `[Authorize(Policy = "SystemAdmin")]` — giống các màn economic khác

### 5.3. TDD + deploy + rollback

Giống Phase 1a. RV bổ sung: ghi 1 revenue entry qua UI → check xuất hiện trong grid + GET API round-trip → chạy collect → assert không duplicate khi bấm lần 2.

### 5.4. Có thể gộp 1a+1b chung session nhưng TUYỆT ĐỐI 2 commit riêng — revert độc lập được.

---

## 6. Phase 2 — Admission Rules (KHÔNG bắt đầu khi chưa qua cửa)

### 6.1. Cửa vào bắt buộc (Gate 1 + Gate 5)

Trước khi viết bất kỳ dòng code nào, cần user chốt **4 open questions** trong task card — quan trọng nhất:

- **OQ#1 (blocker thiết kế):** vốn cam kết nhập ở đâu? Khuyến nghị của strategy: phương án (a) — thêm `IntendedCapitalCommitment` nullable vào application + optional field vào register form (chỉ hiện khi chọn OfficialMember). Nullable để backward compatible với hồ sơ cũ
- **OQ#2:** region free-text → rule khu vực chỉ làm **cảnh báo mềm** (hiển thị trong rule-check panel nhưng không chặn), hard-block chỉ cho các rule machine-checkable chắc chắn (verification level, capital fee, max members, min commitment)
- **OQ#3:** không retroactive — khuyến nghị đã ghi trong card
- **OQ#4:** Owner HTX tự cấu hình — khuyến nghị đã ghi trong card

Gate 5: entity `HtxAdmissionRuleSet` mới trong Domain → cần user approval tường minh cho domain modeling trước khi implement (theo governance Domain Modification By Mode).

### 6.2. Sub-phases trong Phase 2 — mỗi cái 1 commit, deploy độc lập

```
2a. Domain + migration + rule evaluation service (pure logic, unit tests)
    — chưa nối vào ApproveAsync → zero behavior change, deploy an toàn
2b. Enforcement trong ApproveAsync + override + audit log
    — backward compatible: HTX không có rule set → path cũ nguyên xi
    — tests: violation chặn approve, override pass + audit đủ, no-rules pass-through
2c. UI cấu hình rules trong MembershipHtxProfile + rule-check panel
    trong MembershipApplications + MembershipApiClient method mới
    — đến đây mới có giá trị user-facing
```

Lý do tách: 2a deploy mà không đổi hành vi (safe rollout); 2b bật enforcement nhưng chưa có UI thì vẫn vận hành được qua data seed — nếu 2b có vấn đề production, revert chỉ 2b mà 2a (schema) vẫn ở lại vô hại vì migration additive.

### 6.3. Rủi ro conflict với pr5 — và cách né

- `MembershipHtxProfile.razor` (2c): pr5 **không** đụng file razor này — an toàn
- `HtxProfileService.cs`: pr5 thêm method priority vào đây. **Phase 2 không sửa file này** — rules CRUD đặt trong service riêng `HtxAdmissionRuleService.cs` mới (cleaner cả về kiến trúc lẫn conflict)
- `MembershipApplicationService.cs` + `MembershipApiClient.cs`: kiểm tra pr5 không đụng (xác nhận qua diff — không có trong list) — an toàn
- **Quy tắc chung cả 3 phase:** trước khi bắt đầu mỗi phase, chạy `cd ../Gemini_Windsurf-pr5 && git diff --name-only main...HEAD` để re-verify bề mặt — nếu pr5 mở rộng sang file ta sắp đụng thì ưu tiên đổi thiết kế sang file mới hoặc đợi merge

### 6.4. Migration safety

- `HtxAdmissionRuleSets` table mới — **additive only**, không alter bảng hiện có (trừ OQ#1 nếu chọn (a): thêm nullable column `IntendedCapitalCommitment` vào Applications — nullable nên không phá data cũ, không cần backfill)
- EF migration chạy tự động lúc startup trên demo — verify log sau deploy
- Production: additive migration vẫn review tay trước khi approve deploy

---

## 7. Checklist an toàn dùng chung cho mọi commit

- [ ] Re-verify pr5 surface (`git diff --name-only main...HEAD` trong worktree pr5) trước khi bắt đầu phase
- [ ] Tests viết cùng commit (T1) — bUnit cho razor, unit cho service logic
- [ ] Mock mới ở `ComponentTestBase` nếu thêm `[Inject]` (T2)
- [ ] Build chain đụng-vào pass local trước push; CI là full gate
- [ ] Push main → **đợi CI xanh** → mới cherry-pick develop (tránh cherry-pick rác)
- [ ] cd-dev success → host pull → **RV positive-data assert** (T4: `200 []` ≠ PASS)
- [ ] Mỗi phase 1 revert-point rõ ràng — không squash chung với phase khác
- [ ] Demo seed data hiện có (HTX `3c0b2535`, 5 members, run Paid) dùng làm RV fixture — không cần seed lại

## 8. Xử lý khi có conflict bất ngờ với pr5

1. Nếu push main bị reject (pr5 push trước): `git pull --rebase` → resolve → chạy lại build vùng đụng → push
2. Nếu cherry-pick develop conflict: dùng temp worktree (pattern đã dùng batch BR-10/BR-12: `gw-tmp-*`, xóa sau) — không resolve trong main worktree đang làm việc
3. Nếu conflict nội dung thật (cả hai sửa cùng logic): STOP — đọc intent của phía pr5 trước khi chọn side, không bao giờ auto-take-ours

## 9. Ước lượng thứ tự làm việc đề xuất với user

| Bước | Cần user? |
|---|---|
| Phase 0: commit docs | Không — làm ngay khi được lệnh |
| Phase 1a + 1b | Không — task cards đã đủ rõ, quyết định thiết kế đã chốt trong strategy này |
| Phase 2 gate | **CÓ** — phải trả lời OQ#1, #2, #4 + approve domain entity mới (Gate 5) trước khi implement |
| Phase 3 (early-warning register) | Optional — bàn sau khi Phase 2 xong |
