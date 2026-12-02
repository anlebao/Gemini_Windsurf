# Task Card — CC-W3: Nhãn gu + Gợi ý + Sự cố

- **SRS:** `docs/specs/SRS_Customer_Context_Greeting_v1.0.md` §6.4–6.6, §7.4–7.6, §9.3–9.4
- **Wave:** W3 / 3 · **Mode:** ANALYZE → IMPLEMENT · **Gate 5:** CÓ (2 bảng)
- **Phụ thuộc:** W1, W2 · **AI:** tuỳ chọn (D15) — v1 dùng rule deterministic
- **Trạng thái:** ✅ CODE DONE 2026-12-02 — build 0 error · tests **31/31** (CustomerContext suite) · migration verify (2 CREATE TABLE + 2 index, 0 DROP)

## 0. Kết quả implement (2026-12-02)

| Hạng mục | Kết quả |
|---|---|
| Domain | `PreferenceKind/Status/ProposedBy`, `CustomerPreferenceLabel` (+Confirm/Reject/Expire); `IncidentCategory/Severity`, `CustomerIncident` (+Resolve/Reopen) |
| Infra | `ShopERPDbContext` map 2 bảng + `VanAnDbContext.Ignore<>`; migration `20261202180000` |
| App | `PreferenceRuleEngine` (≥3 lần cùng pattern → Proposed) · `PreferenceLabelService` (propose/confirm/reject, reject cooldown 6 tháng) · `IncidentService` (nội bộ) · `RecommendationService` (repeat + Confirmed-only + reason) |
| UI | Card: Constraint đỏ đầu → Đã xác nhận → Đề xuất (Đúng/Sai) → Gợi ý (kèm lý do) → Đơn → Sự cố; form ghi nhận sự cố |
| Flag | Kill-switch `CustomerContext_Disabled` (thiếu row = BẬT) + toggle trong `/settings/shop-features` + gate trang |
| Backfill | `IVisitRecorder.BackfillAsync` + `POST /api/customer-context/backfill` (Owner/SystemAdmin, ≤5000, idempotent) |

---

## 1. Scope

### Trong scope
- `CustomerPreferenceLabel` (SQLite) + state machine `Proposed → Confirmed | Rejected | Expired`.
- Rule deterministic đề xuất nhãn từ `ItemNoteText` (ít đá, ít đường, size, mang đi…) — tái dùng `CustomerPreferenceService`.
- UI `[Đúng] [Sai]` khi nhân viên đang phục vụ (pattern FR-PM3).
- `CustomerIncident` + khối sự cố trong panel + `[Ghi nhận sự cố]`.
- Gợi ý 3 kiểu: `[Như lần trước]`, "hợp gu" (có Reason), combo (khi có tín hiệu giá).
- Job hết hạn nhãn sau 6 tháng.

### Ngoài scope
- LLM/embedding ranking (bật sau khi `vanan-ai` deploy — D15).
- Uy tín công khai cho khách.

---

## 2. Files dự kiến

| Layer | File |
|---|---|
| Domain | `1_Shared/Domain.cs` — `CustomerPreferenceLabel`, `CustomerIncident` + enum |
| Infra | `ShopERPDbContext` + migration `*_AddPreferenceLabelsIncidents` |
| Infra | `VanAnDbContext` — `Ignore<>` cả 2 |
| App | `Services/PreferenceLabelService.cs`, `IncidentService.cs`, `RecommendationService.cs` |
| App | `Services/LabelExpiryJob.cs` (hosted service hoặc timer) |
| UI | `CustomerContextCard.razor` — nhãn, gợi ý, sự cố |
| Test | `PreferenceLabelServiceTests`, `RecommendationServiceTests`, `IncidentServiceTests` |

---

## 3. TDD plan

| Test | Invariant |
|---|---|
| `AiProposal_CannotBeConfirmed` (chỉ người duyệt được) | INV-09 |
| `Constraint_RendersFirst` | INV-03 |
| `Recommendation_WithoutReason_NotRendered` | INV-04 |
| `Recommendation_ExcludesConstraint` | FR-RC-3 |
| `RejectedLabel_Hidden6Months` | FR-PF-6 |
| `ExpiredLabel_NotUsedForRecommendation` | INV-10 |
| `Incident_NotCrossTenant` | FR-IN-3 |
| `RepeatRecommendation_UsesLatestOrder` | FR-RC-1 |

---

## 4. Acceptance

- [ ] Không có đường nào để AI ghi `Confirmed`.
- [ ] Nhãn `Constraint` luôn hiện đầu, không collapse.
- [ ] Mọi gợi ý có evidence hiển thị được.
- [ ] Đo: label confirm rate, recommendation accept rate, incident reopen rate.

## 5. Rủi ro

| Rủi ro | Giảm thiểu |
|---|---|
| Nhãn sai gây tư vấn sai | 2 tầng duyệt + evidence bắt buộc |
| Dữ liệu cũ | decay 6 tháng |
| Rule đề xuất quá nhạy | ngưỡng tối thiểu 3 đơn cùng pattern |
