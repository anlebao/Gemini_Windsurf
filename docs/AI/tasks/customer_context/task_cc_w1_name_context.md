# Task Card — CC-W1: Danh xưng + Panel ngữ cảnh (không AI)

- **SRS:** `docs/specs/SRS_Customer_Context_Greeting_v1.0.md` §7.1, §7.2, §9.1, §11
- **Wave:** W1 / 3 · **Mode:** ANALYZE → IMPLEMENT · **Gate 5:** CÓ (6 field `Customer`)
- **Mục tiêu:** nhân viên mở panel thấy đúng ngữ cảnh trong ≤800ms và chào đúng danh xưng.
- **Trạng thái:** ✅ CODE DONE 2026-12-02 — guard PASSED · ShopERP build 0 error · tests 14/14

## 0. Kết quả implement (2026-12-02)

| Hạng mục | Kết quả |
|---|---|
| Domain | `CustomerNameSource` + 6 field + `SetPreferredName` / `ClearPreferredName` / `SetNicknameVisibility` / `CanDisplayPreferredName` |
| Migration | SQLite `20261202120000` + PG `20261202120100` — verify script: 6 `ADD COLUMN`, **0 DROP** |
| Service | `Modules/CustomerContext/CustomerContextService` (aggregate local; 0 hop Gateway) |
| UI | `Components/Shared/CustomerContextCard.razor` + `/counter/customer-context` |
| DI | `Program.cs` — 1 registration |
| Tests | `CustomerContextServiceTests` 9/9 + `CustomerContextCardTests` 5/5 |

**Hoãn sang W2:** feature flag `CustomerContext_Enabled` (page hiện không có trong NavMenu → không ảnh hưởng bán hàng); tìm theo 4 số cuối SĐT; visit log.

---

## 1. Scope

### Trong scope
- 6 field `Customer`: `PreferredName`, `Salutation`, `NameSource`, `NameConfirmedAt`, `NameConfirmedBy`, `NicknamePublic` + 2 method domain.
- `CustomerContextService` aggregate **dữ liệu local ShopERP SQLite**: Customer, Orders + Items + `ItemNoteText`, loyalty (đã sync), `CustomerPreferenceService`.
- `CustomerContextCard.razor` (UI Platform) + trang `/counter/customer-context`.
- Nút `[Không phải khách này]` (clear client-side) + `[Ghi nhận thay đổi]` (tạo ghi chú chờ W3).
- Feature flag `CustomerContext_Enabled`.

### Ngoài scope
- Visit log, biển số (W2) · nhãn gu, sự cố, gợi ý (W3) · AI/LLM.

---

## 2. Files dự kiến

| Layer | File |
|---|---|
| Domain | `1_Shared/Domain.cs` — `Customer` + 6 field + `SetPreferredName`, `ClearPreferredName` |
| Infra | `3_CoreHub/Infrastructure/Configurations/CustomerConfiguration.cs` — maxlength/mapping |
| Infra | `5_WebApps/ShopERP/Migrations/*_AddCustomerPreferredName.cs` (SQLite) |
| Infra | `3_CoreHub/Migrations/*_AddCustomerPreferredName.cs` (PG Gateway) |
| App | `5_WebApps/ShopERP/Modules/CustomerContext/Contracts/ICustomerContextService.cs` + DTOs |
| App | `5_WebApps/ShopERP/Modules/CustomerContext/Services/CustomerContextService.cs` |
| UI | `5_WebApps/ShopERP/Modules/CustomerContext/Components/CustomerContextCard.razor` |
| UI | `5_WebApps/ShopERP/Components/Pages/Counter/CustomerContext.razor` |
| DI | `5_WebApps/ShopERP/Program.cs` |
| Test | `6_Tests/VanAn.ShopERP.Tests/CustomerContext/CustomerContextServiceTests.cs` |

---

## 3. TDD plan (viết test trước)

| Test | Invariant |
|---|---|
| `PreferredName_NotShown_WhenSourceIsImported` | INV-01 |
| `PreferredName_Shown_WhenSourceIsCustomer` | INV-01 |
| `Salutation_NotInferredFromName` | FR-NM-2 |
| `EmptyCustomer_ReturnsEmptyState_NoFakeData` | FR-CX-4 |
| `Context_IsTenantScoped` (customer tenant B không xuất hiện) | INV-02 |
| `Card_ShowsLast3Orders_AndTopItems` | FR-CX-2 |
| `ConstraintBlock_RendersBeforeLike` (chuẩn bị W3, dữ liệu rỗng v1) | INV-03 |
| `ClearContext_DoesNotPersistNegativeLabel` | FR-CX-6 |

---

## 4. Acceptance

- [ ] Migration SQLite + PG additive, không drop, verify script 2 provider.
- [ ] Build 0 error · `guard-check.ps1` PASS.
- [ ] Panel p95 ≤800ms với 1 khách có 50 đơn.
- [ ] 3 kịch bản A/B/C render đúng (B/C khi W2 chưa có → trống hợp lệ).
- [ ] Không thêm endpoint/controller ở Gateway.
- [ ] RV: service → Playwright runtime → manual tại quán.

## 5. Rủi ro

| Rủi ro | Giảm thiểu |
|---|---|
| SQLite migration drift | viết tay theo `20261129080000_AddTakeawayModeToggle`, patch snapshot đúng |
| `Customer` map ở 2 provider | migration cả 2, verify `ALTER TABLE ADD COLUMN` đơn lẻ |
| Panel chậm | query batch, `AsNoTracking`, Take(5) |
