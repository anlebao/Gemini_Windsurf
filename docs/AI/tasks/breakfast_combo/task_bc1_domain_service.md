# TASK CARD BC1 — COMBO ĂN SÁNG: DOMAIN + SERVICE — ✅ DONE (P1 — TDD, Gate 5)

> Status: ✅ DONE + DEPLOYED + RV PASS — commits `3df56ed8`, fix `b6e4a2cf`, parity `26999b96`.
> 16/16 tests green (T1–T14, SQLite in-memory thật) · CI SUCCESS (`26999b96`) · CD SUCCESS ·
> RV prod L1/L2 PASS: image `26999b96` trên shop-a, SQLite có 3 bảng combo + `Orders.PaidByComboId`
> + `JournalTemplate.Code/Description`; PG `Orders.PaidByComboId` (uuid, nullable) applied
> (`20261211154450_AddOrderPaidByComboId`); `/pos` 302 auth-gate.
> Entities: `1_Shared/Domain.cs` (ComboTemplate/CustomerCombo/ComboRedemption + `Order.PaidByComboId`,
> cột shared nên map ở CẢ VanAnDbContext PG lẫn ShopERPDbContext — KHÔNG Ignore) ·
> `5_WebApps/ShopERP/Services/ComboService.cs` · migrations `20261211150753_BreakfastComboBC1`
> (SQLite) + `20261211154450_AddOrderPaidByComboId` (PG) · hook `PaymentConfirmedSubscriber`
> → `ActivateAfterPaymentAsync` · `CustomerMergeService.MigrateComboDataAsync` (T14).
> Follow-up (không block): JE 3387 chi tiết cho purchase/redeem — điểm hook đã đánh dấu,
> wire trong BC2/BC3 khi chốt accountCode doanh thu của tenant pilot.
>
> --- archived below ---

# TASK CARD BC1 — COMBO ĂN SÁNG: DOMAIN + SERVICE (P1 — TDD, Gate 5)

> Status: 📋 PLAN — chờ BC0 duyệt + Gate 5 (Domain entity mới) · SRS `docs/specs/SRS_Breakfast_Combo_MVP_v1.0.md` · Plan `docs/AI/plans/breakfast-combo-master-plan.md`
> Phạm vi: entities + migration + `ComboService` (ShopERP SQLite). KHÔNG UI trong phase này.

---

## 1. MỤC TIÊU
1. `ComboTemplate` — tên, ProductId món, TotalUnits, Price (suy ra % giảm), MaxSales (null=không giới hạn), ExpiryDays?, IsActive, SoldCount
2. `CustomerCombo` — CustomerId, **snapshot điều khoản lúc mua** (tên/giá/suất/món/hạn), UnitsRemaining, AccessCode (opaque revocable), Status (Active/Exhausted/Expired/Locked)
3. `ComboRedemption` — append-only log: ComboId, Units, PosUserId, IdempotencyKey, ReversedBy
4. `Order.PaidByComboId` (nullable Guid) — redemption tạo order để món vào luồng kitchen/POS quen thuộc
5. `ComboService`: template CRUD · ActivateAfterPayment (idempotent) · **RedeemAsync (atomic)** · ReverseLastAsync · LockCard/ReissueCard · lookup (AccessCode | phone/tên)
6. **Activation trigger (D1):** 2 đường — (a) Tingee: `OrderPaymentConfirmed` outbox từ `PaymentGatewayService` (reuse Reseller pipeline, KHÔNG code payment mới) → subscriber ShopERP activate combo; (b) manual: POS confirm payment → cùng path MarkPaid. Cả 2 hội tụ ở ActivateAfterPayment(OrderId) — idempotent, không quan tâm nguồn

## 2. TDD — VIẾT TEST TRƯỚC, XEM FAIL, MỚI IMPLEMENT
Test project theo convention hiện có (xem `6_Tests/VanAn.Core.Tests` cho CoreHub; combo service host ShopERP → test với ShopERPDbContext Sqlite in-memory hoặc file-temp **KHÔNG dùng provider khác ngoài SQLite** vì atomicity cần verify đúng engine).

**Batch test bắt buộc (viết hết trước khi code service):**

| # | Test | Kỳ vọng |
|---|---|---|
| T1 | Redeem bình thường | UnitsRemaining −1, redemption log +1, Order tạo flag PaidByComboId, món đúng template |
| T2 | Số dư 0 | Từ chối, không âm, không order |
| T3 | Thẻ Locked / Expired / sai TenantId | Từ chối với reason rõ |
| T4 | **Concurrent redeem suất cuối (2 task song song)** | Đúng 1 thắng, số dư = 0, không âm |
| T5 | **Retry cùng IdempotencyKey** | Trả kết quả cũ, redemption chỉ 1 dòng |
| T6 | ReverseLastAsync | Số dư +1, redemption đánh Reversed; gọi lần 2 → từ chối (đã reversed) |
| T7 | Reverse redemption của ca/người khác | Từ chối (chỉ cùng ca/phiên) |
| T8 | Sửa template sau khi đã bán | CustomerCombo snapshot giữ nguyên; template chỉ ẩn/ngừng bán được |
| T9 | ActivateAfterPayment gọi 2 lần (retry webhook/confirm) | 1 CustomerCombo duy nhất |
| T10 | MaxSales = 20, bán lần 21 | Từ chối purchase |
| T11 | ReissueCard | AccessCode mới hoạt động, cũ từ chối, số dư giữ nguyên |
| T12 | Purchase gắn Customer guest (không login) | CustomerId tạo/đúng, merge sau không mất combo (xác minh A2 của BC0) |
| T13 | Activate từ `OrderPaymentConfirmed` event (Tingee path) VÀ từ manual POS confirm | Cả 2 trigger cùng ActivateAfterPayment → combo active 1 lần |
| T14 | Merge: `CustomerCombos.CustomerId` re-point từ stub sang login customer | Mở rộng `CustomerMergeService.MigrateCommunityDataAsync`-pattern — stub merge không làm orphan combo |

**Quy trình TDD:** viết T1–T12 fail → implement entities + service tối thiểu → test xanh → refactor → thêm edge nếu phát hiện.

## 3. FILES
- Tạo: entities trong `1_Shared/Domain.cs` (hoặc Domain/Aggregates nếu convention mới — kiểm tra) · `5_WebApps/ShopERP/Services/ComboService.cs` + `IComboService` · EF configs ShopERP · tests
- Sửa: `Order` entity (+`PaidByComboId`) · `ShopERPDbContext` · `Program.cs` DI
- Migration: additive ShopERP — 3 bảng + 1 cột nullable

## 4. RÀNG BUỘC
- Single-identity pattern: `Id = XxxId.Value` trong ctor + `builder.Ignore(e => e.XxxId)` — theo governance audit checklist
- `ComboRedemption` append-only; sửa sai = Reversal, không update dòng cũ (ngoài cờ ReversedBy)
- AccessCode: `Guid.NewGuid()` hoặc tương đương CSPRNG — KHÔNG sequential, không chứa dữ liệu
- Không đụng Loyalty/RedemptionService/AccountingEntry (immutable); posting JE chi tiết đã chốt ở D3 — nếu redeem cần JE thì theo pattern `CreateDepositOffset` (3387→revenue), qua pipeline hiện có, KHÔNG tự tạo entry type tùy ý
- SQLite: redeem transaction phải verify thật trên SQLite (T4 quan trọng nhất — optimistic concurrency yếu hơn PG)

## 5. ACCEPTANCE
- [ ] T1–T12 viết trước, từng cái fail đúng lý do trước khi implement
- [ ] T4 concurrent + T5 idempotency PASS trên SQLite thật
- [ ] `dotnet build` ShopERP + test project PASS; guard-check ALL PASS
- [ ] Migration chỉ additive; không sửa Domain ngoài phần đã duyệt Gate 5
