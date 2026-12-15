# TASK CARD PR2D — PHỤ THU VIP TẠI CHECKOUT (TenantPriorityConfig + Service Fee Line + Hoạch toán)

> Status: 🔵 READY (2026-12-15) — SRS `docs/specs/SRS_VanAn_Priority_v2.0.md` (D-FEE §3, AC-10/AC-11 §12) · Master plan `docs/AI/plans/vanan-priority-master-plan.md` §2 (anti-regression) + §3 wave map · Depends: **PR1A** (entity base) + **PR1D** (`Priority_Enabled` flag ownership — hard dependency, xem §2 Feature flag)
> Phạm vi: `TenantPriorityConfig` entity (versioned fee config) + admin UI ShopERP (owner tự set) + checkout surcharge line (Gateway order creator) + hoạch toán doanh thu dịch vụ của shop qua voucher/accounting pipeline hiện có + refund reversal + AC-11 no-hardcode test.
>
> **CARD NHẠY CẢM NHẤT (accounting).** Mọi thay đổi accounting PHẢI additive, reversal-based, test bằng SQLite thật. HARD STOP: không UPDATE/DELETE AccountingEntry, không hardcode mức phí, không retroactive.
>
> **TDD bắt buộc:** viết test T1–T24 (§6) TRƯỚC, xem fail, mới implement. Không implement endpoint/service chưa có test.

---

## 1. QUYẾT ĐỊNH ĐÃ CHỐT (từ SRS D-FEE — không tranh luận lại)

| # | Quyết định | Hệ quả implementation |
|---|---|---|
| D-FEE.1 | Phụ thu VIP = **đối giá dịch vụ phục vụ ưu tiên do chính shop cung cấp** — shop là bên thu và bên hưởng. Vạn An KHÔNG chạm dòng tiền khách→shop | KHÔNG qua metering, KHÔNG ví platform. Tiền thu cùng order của shop qua kênh thanh toán hiện có |
| D-FEE.2 | Thuế GTGT theo TT 219/2013/TT-BTC Điều 7: giá tính thuế **bao gồm phụ thu** — tính thuế suất **theo hàng hóa/dịch vụ chính**, xuất **trên cùng hóa đơn** với order, khuyến nghị **dòng riêng** "Phụ thu dịch vụ ưu tiên". HKD (TT 152/2025): cộng vào doanh thu dịch vụ trong kỳ. DN (TT 200): Nợ 111/112/131 — Có 5113 — Có 3331. **KHÔNG voucher type mới** — phụ thu là một dòng doanh thu của chứng từ bán hàng | Hoạch toán đi qua `GenerateForPaymentAsync` hiện có (OrderService), thêm dòng revenue entry cho phụ thu — KHÔNG đăng ký phiếu mới trong VoucherTypeRegistry cho khoản này. (Voucher framework hiện có dùng cho chứng từ thủ công: `3_CoreHub/Services/Vouchers/VoucherFramework.cs` — phụ thu tự động sinh từ order nên đi theo order accounting path, không qua form phiếu) |
| D-FEE.3 | Mức phí do **owner shop tự thiết lập** — `ServiceFeeMode` (`None`/`PercentOfOrder`/`FixedPerVisit`/`FixedPerOrder`) + `ServiceFeePercent` + `ServiceFeeFixedVnd` + `EffectiveFrom`/`EffectiveTo` + Version. **Versioned, không retroactive** (pattern rate-card metering append-only + LoyaltyTenantConfig). Con số 1–2%/10.000đ trong tài liệu CHỈ là ví dụ — cấm xuất hiện trong code | Config versions append-only; checkout resolve version hiệu lực tại `OrderDate` |
| D-FEE.3 + Q3 | **Ceiling kỹ thuật 10%** — CHỐT (Q3 trong master plan). Ceiling là guard chống nhập nhầm, KHÔNG phải mức phí mặc định. Fixed fee ceiling: **1.000.000đ/lần** (guard chống nhập nhầm tương đương) | Validate server-side + client-side; reject với message rõ |
| D-FEE.3 + Risk table | Đổi mức phí = thao tác owner + **confirm 2 bước** + audit log append-only hiện có (`AuditLog`, `1_Shared/Domain/Audit/AuditLog.cs`) | UI: modal confirm hiển thị mức cũ → mức mới + phải gõ xác nhận; mọi mutation ghi AuditLog cùng SaveChanges |
| D-FEE.4 | Minh bạch khách: phụ thu hiển thị **trước khi xác nhận order** (dòng riêng tại checkout "Phụ thu dịch vụ ưu tiên — X đ"); khách có quyền không dùng Priority → không phụ thu; không tự động cộng khi khách chưa chấp thuận | Client checkout phải nhận fee preview từ server (không tự tính); checkbox/opt-out tuỳ tenant config (xem open question OQ-1) |
| D-FEE.2.6 | Refund → phụ thu hoàn cùng order qua **reversal append-only** — `RefundOrchestrationService` hiện có (`3_CoreHub/Services/IRefundOrchestrationService.cs`) | Mở rộng reversal hiện có, KHÔNG cơ chế riêng |
| AC-11 | Không giá trị mức phí nào hardcode trong codebase — **test scan chứng minh** | T23 scan test |
| Q3 follow-up | **Làm tròn chuẩn kế toán VN:** phụ thu percent tính trên **giá trị order trước VAT sau giảm giá** (`SubTotal - DiscountAmount` — cùng base với `netRevenue` trong `OrderService.GenerateForPaymentAsync` L491), làm tròn đến **đồng** (`Math.Round(x, 0, MidpointRounding.AwayFromZero)` — half-up, chuẩn kế toán VN phổ biến TT 200/133). **Snapshot số tiền cuối lên Order** — không bao giờ tính lại từ percent khi đọc | T13–T15 rounding tests |

---

## 2. AUDIT HIỆN TRẠNG (evidence — đã verify bằng code đọc trực tiếp)

| Thành phần | Evidence | Dùng thế nào |
|---|---|---|
| Order entity | `1_Shared/Domain.cs` ~L2423: `SubTotal`, `TotalVatAmount`, `ShippingFee`, `DiscountAmount`, `TotalAmount` — đều `protected set`, comment "Financial Calculations (2026 Tax Compliance - DO NOT MUTATE)". Precedent additive nullable: `PlatformFeeAmount` (VALCN v2.0 — "Set by Phase 2 when feature flag ON. Null = legacy/not calculated") | Theo đúng precedent `PlatformFeeAmount`: thêm `PriorityServiceFee` (nullable decimal) + snapshot fields. Null = order không có phụ thu (legacy + fee mode None) — backward compatible tuyệt đối |
| Order accounting | `3_CoreHub/Services/OrderService.cs` `GenerateForPaymentAsync` L439+: revenue account `"511"`/`"512"` (HTX nội bộ), VAT `"3331"`, reference-per-payment dedupe (`"entries already exist for payment" — skipping` L461), `RecordOrderPaymentAsync` idempotent theo `SourceEventId` (`"order-{id}"`) | Thêm dòng entry `5113` (doanh thu dịch vụ — DN) / cùng doanh thu dịch vụ HKD cho phần phụ thu + VAT phân bổ, reference suffix `-FEE` — dedupe kế thừa sẵn. **Verify account mapping với HKD TT152 trong IMPLEMENT** — không hardcode giả định, đọc `revenueAccount` resolution hiện có trước |
| Checkout flow | `2_Gateway/Controllers/PublicOrdersController.cs` `CreateCheckoutOrder` L113+: validate tier-0/1 (price/product match), group theo tenant, `CreateOrderCommand` L406 → `_orderService.CreateOrderFromCommandAsync(command, tenantId, routingKey)` L441 → response `CreatedOrderDto{Amount, SubTotal, TotalVatAmount}` | Surcharge tính **server-side tại Gateway order creator** — client không quyết định số tiền. Thêm vào `CreateOrderCommand` pipeline, không xây endpoint thu phí riêng (đúng SRS §5.4) |
| Voucher framework | `3_CoreHub/Services/Vouchers/VoucherFramework.cs`: `VoucherTypeRegistry.Register(def, strategy, intents)` + `IVoucherPostingStrategy.PostAsync` trả `VoucherLine(AccountNumber, Debit, Credit)` — strategies mẫu: `AdvancePostingStrategy` (141), `StockIssuePostingStrategy` (632/154), `AssetDisposalPostingStrategy` | **KHÔNG đăng ký voucher type mới cho phụ thu** (D-FEE.2.3: "qua voucher framework hiện có như một dòng doanh thu của chứng từ bán hàng — KHÔNG cần voucher type mới"). Chứng từ bán hàng hiện có tự động sinh từ order payment → phụ thu là dòng thêm của entries đó. Registry reference chỉ để implementer hiểu pattern posting |
| Feature flag | `ShopFeatureSettingsEntity` pattern `AIChat_Enabled` (`1_Shared/Services/IShopFeatureSettingsService.cs:44`); down-sync NATS `vanan.cloud.shop.feature.settings.changed` (`2_Gateway/Controllers/TenantsController.cs:452` → `DataSyncSubscriber.cs:173`) | `Priority_Enabled` flag thuộc ownership **PR1D** (hard dependency — KHÔNG tự thêm trong card này, tránh duplicate migration). Implement card này PHẢI verify PR1D đã merge; nếu chưa, STOP chờ PR1D. Flag OFF → checkout byte-identical với hiện tại |
| Refund | `RefundOrchestrationService` — reversal append-only hiện có, `TransactionRefunded` event đã flow (SRS §6) | Phụ thu reversal = entry bù trừ append-only, reference `-FEE-REV` |
| Feature config precedent | `LoyaltyTenantConfig` (`Domain.cs` L3546): 1 row/tenant, `LastChangedAt/LastChangedBy` audit, setter validation (`ArgumentException`) | `TenantPriorityConfig` theo cùng shape + thêm version chain (xem §3 — khác LoyaltyTenantConfig ở chỗ fee cần effective-dated versions, không update-in-place) |
| e-invoice | `3_CoreHub/Services/Providers/EInvoice/` Viettel provider + orchestrator | Phụ thu = dòng riêng trên hóa đơn order — **verify invoice line build hiện có trong IMPLEMENT** (không thuộc scope code card này nếu invoice pipeline render từ order lines; nếu invoice đọc từ Order totals thì cần thêm dòng — ghi nhận trong OQ-2) |

---

## 3. DATA MODEL — ADDITIVE ONLY

### 3.1. Entity mới `TenantPriorityConfig` (1_Shared/Domain.cs)

```
public class TenantPriorityConfig : BaseEntity, IMustHaveTenant   // 1 row active / tenant — version chain
```

| Field | Type | Ghi chú |
|---|---|---|
| `TenantPriorityConfigId` | VO | Single-identity: ctor `Id = TenantPriorityConfigId.Value`; EF `builder.Ignore(e => e.TenantPriorityConfigId)` — checklist governance |
| `PriorityEnabled` | bool | tenant opt-in vào Priority network (notification policy/zone config ở PR2A-B — card này chỉ phần fee) |
| `ServiceFeeMode` | enum `ServiceFeeMode { None=0, PercentOfOrder=1, FixedPerVisit=2, FixedPerOrder=3 }` | enum mới trong Domain.cs |
| `ServiceFeePercent` | decimal? | null khi mode không phải Percent; validate `0 < x ≤ 10` (ceiling Q3) |
| `ServiceFeeFixedVnd` | decimal? | null khi mode không phải Fixed*; validate `0 < x ≤ 1.000.000` |
| `EffectiveFrom` | DateTime | bắt buộc — version chỉ áp dụng cho order `OrderDate >= EffectiveFrom` |
| `EffectiveTo` | DateTime? | null = đang hiệu lực; set khi version mới thay thế |
| `Version` | int | tăng dần từ 1 — unique `(TenantId, Version)` |
| `IsActive` | bool | chỉ 1 row active/tenant |
| `ChangedBy` | string | audit |
| `AccountantConfirmedAt` / `AccountantConfirmedBy` | DateTime?/string? | **D-FEE.2 checklist flag** — owner xác nhận đã chốt trình bày hóa đơn với kế toán trưởng. PR3A dùng làm blocking gate; card này chỉ thêm field + UI checkbox (null = chưa xác nhận) |

**Versioning semantics (append-only, pattern metering rate-card):**
- Đổi config = **insert row mới** (Version+1, EffectiveFrom = thời điểm owner chọn — mặc định now), đồng thời UPDATE row cũ `EffectiveTo = newVersion.EffectiveFrom` + `IsActive=false`. *(Cho phép UPDATE đúng 2 field lifecycle này — không phải business history mutation; cách khác là không update gì và resolve theo "latest EffectiveFrom ≤ orderDate" — chọn cách không update: **resolve rule đơn giản hơn, test dễ hơn. CHỐT: không UPDATE — chain thuần append-only, active = row có EffectiveFrom lớn nhất ≤ now và chưa bị supersede. `IsActive` chỉ là cache denormalized, có thể bỏ nếu test chứng minh không cần — implementer quyết trong TDD, ưu tiên đơn giản.)*
- Resolve fee tại thời điểm order: `versions.Where(v => v.EffectiveFrom <= orderDate).OrderByDescending(v => v.EffectiveFrom).First()` — **không retroactive** vì Order snapshot số tiền.

### 3.2. Mở rộng `Order` (additive nullable — precedent `PlatformFeeAmount`)

| Field | Type | Ghi chú |
|---|---|---|
| `PriorityServiceFee` | decimal? | **snapshot số tiền cuối** đã làm tròn. Null = không phụ thu (legacy/None/khách không dùng priority) |
| `PriorityServiceFeeVat` | decimal? | VAT phân bổ trên phụ thu (theo thuế suất dịch vụ chính — xem T16) |
| `PriorityServiceFeeConfigVersion` | int? | version config đã áp — bằng chứng no-retroactive + debug |
| `PrioritySessionId` | Guid? | link `PriorityVisitSession` (PR2A) nếu có — nullable, không FK cứng cross-database |

`TotalAmount` = giữ nguyên công thức hiện có **+ phụ thu cộng vào** chỉ khi fee > 0. Setter domain method mới `ApplyPriorityServiceFee(decimal fee, decimal feeVat, int configVersion)` — validate một lần duy nhất, throw nếu gọi 2 lần (idempotency guard), KHÔNG cho mutate sau khi order Paid.

### 3.3. Migration
- PG (Gateway): ADD TABLE `TenantPriorityConfigs` + ADD COLUMN nullable trên `Orders`. Zero ALTER/DROP.
- SQLite (ShopERP): mirror schema — `SharedSchemaParityTests` phải PASS.
- Backfill: KHÔNG cần — null = legacy.

---

## 4. IMPLEMENTATION

### 4.1. Domain (`1_Shared/Domain.cs`)
1. Enum `ServiceFeeMode` + entity `TenantPriorityConfig` (§3.1) — ctor validation ceiling, method `ValidateFeeConfig()` gọi trong ctor/setter.
2. `Order` additive fields + `ApplyPriorityServiceFee` (§3.2).
3. EF config: `TenantPriorityConfigConfiguration` — ignore VO, unique index `(TenantId, Version)`, index `(TenantId, EffectiveFrom)`; `OrderConfiguration` thêm 4 cột nullable.

### 4.2. Fee resolution service — `3_CoreHub/Services/Priority/TenantPriorityConfigService.cs` (mới)
```
ResolveEffectiveConfigAsync(tenantId, atUtc) → TenantPriorityConfig? (chain rule §3.1)
ComputeFeeAsync(tenantId, orderSubTotal, orderDiscount, orderDateUtc) → FeeComputation? 
  record FeeComputation(decimal Fee, decimal FeeVat, int ConfigVersion, ServiceFeeMode Mode)
```
- `PercentOfOrder`: `fee = Round((subTotal - discount) × percent/100, 0, AwayFromZero)`; VAT trên phụ thu: **theo thuế suất bình quân của order** `vatRate = TotalVatAmount / (SubTotal - DiscountAmount)` (cùng derivation OrderService L608) → `feeVat = Round(fee × vatRate/(1+vatRate)…)` — **implementer verify công thức VAT-inclusive hiện có trong OrderService trước khi viết, phải consistent tuyệt đối với pipeline hiện tại** (T16).
- `FixedPerOrder`: `fee = ServiceFeeFixedVnd` — cộng 1 lần/order.
- `FixedPerVisit`: `fee = ServiceFeeFixedVnd` — chỉ áp khi order gắn `PrioritySessionId` (khách đang trong phiên priority); order thường không có session → 0. Nếu nhiều order trong 1 visit: **CHỐT đơn giản — áp cho mọi order trong session** (owner được cảnh báo trong UI description); OQ-3 nếu muốn 1 lần/visit thật.
- `None` / không config / flag OFF / khách không opt-in priority → `null` (không phụ thu).

### 4.3. Checkout integration — Gateway order creator
1. `CreateOrderCommand` (`3_CoreHub/Commands/`) thêm nullable `PrioritySessionId` + `CustomerPriorityOptIn` — client KHÔNG gửi số tiền fee.
2. `PublicOrdersController.CreateCheckoutOrder` — sau validate tier-1, trước `CreateOrderFromCommandAsync`: resolve khách priority opt-in (`Customer.PriorityEnabled` — PR1D; nếu chưa có thì derive từ presence of valid priority session/opt-in flag — **fallback an toàn: không có signal priority thì không phụ thu**).
3. `OrderService.CreateOrderFromCommandAsync` — sau khi tính SubTotal/VAT/Total theo pipeline hiện có: nếu đủ điều kiện → `ComputeFeeAsync` → `ApplyPriorityServiceFee` → `TotalAmount += fee + feeVat` (verify công thức với pipeline VAT-inclusive hiện có trong implement).
4. `CreatedOrderDto` thêm `PriorityServiceFee` — client hiển thị.
5. **Preview endpoint** `POST /api/public/orders/fee-preview` (hoặc mở rộng checkout validate): input items+tenant → trả fee preview — client hiển thị dòng "Phụ thu dịch vụ ưu tiên — X đ" **trước khi khách confirm** (D-FEE.4). Rate-limit theo pattern public hiện có.

### 4.4. Accounting — hoạch toán doanh thu dịch vụ của shop
- `OrderService.GenerateForPaymentAsync`: sau entries revenue/VAT hiện có, nếu `order.PriorityServiceFee > 0`:
  - Revenue entry: account theo resolution hiện có (HKD TT152: doanh thu dịch vụ cùng nhóm — **verify**; DN TT200: `5113`), reference `{orderRef}-FEE`, amount = fee net VAT.
  - VAT entry: `3331`, reference `{orderRef}-FEE-VAT`.
  - Cash side: đã nằm trong payment tổng (khách trả 1 lần gồm phụ thu) — KHÔNG thêm dòng cash riêng.
  - Dedupe: reference-based skip đã có sẵn (L461) — tái dùng.
- HTX nội bộ: account `512` tương đương (cùng rule `internalTx` hiện có).
- Refund: mở rộng reversal trong refund pipeline — entries bù trừ `-FEE-REV` append-only khi `TransactionRefunded`. Verify `RefundOrchestrationService` hiện xử lý reversal revenue thế nào và **đi theo đúng pattern đó**.

### 4.5. Owner admin UI — ShopERP `5_WebApps/ShopERP/Components/Pages/Settings/PriorityConfig.razor` (`/settings/priority`)
- UI Platform components only (VanAnCard/VanAnInput/VanAnButton/VanAnAlert/VanATable) — hard rule.
- Section 1: Priority opt-in + hiển thị config version hiệu lực.
- Section 2: form fee config — mode dropdown + percent/fixed input + effective-from picker (default now).
- **Confirm 2 bước:** bước 1 nút "Lưu cấu hình" → modal VanAModal hiển thị diff cũ→mới + cảnh báo "áp dụng cho đơn tạo sau thời điểm hiệu lực, không ảnh hưởng đơn đã tạo" → bước 2 gõ lại mức phí mới vào ô xác nhận → submit.
- Section 3: checkbox "Tôi đã xác nhận cách trình bày phụ thu trên hóa đơn với kế toán trưởng" + hiển thị `AccountantConfirmedAt/By` (D-FEE.2 checklist — PR3A dùng làm gate thu thật).
- Section 4: VanATable lịch sử versions (read-only).
- Mọi mutation ghi `AuditLog` cùng SaveChanges (pattern metering).
- NavMenu (`ShopErpMenuService`) + Sitemap + E2E spec (Gate 4).
- API: `GET/POST /api/tenants/{id}/priority-config` (ShopERP host — tenant-scoped data đúng ranh giới SRS §5.4). Owner permission check theo staff JWT pattern hiện có.

### 4.6. Client display — KhachLink checkout
- Checkout page hiển thị dòng riêng phụ thu từ fee-preview/created order — **verify trang checkout KhachLink cụ thể trong IMPLEMENT** (checkout flow take-away/store). Không hardcode label mức phí; label chuẩn: "Phụ thu dịch vụ ưu tiên".
- Khách không opt-in priority → không thấy dòng này, flow byte-identical hiện tại.

---

## 5. REGRESSION GUARDS (master plan §2 — bắt buộc)

1. **Flag OFF test:** `Priority_Enabled=false` HOẶC fee mode `None` HOẶC không config → order tạo ra `PriorityServiceFee=null`, `TotalAmount` y hệt công thức cũ, response shape không đổi với client cũ (field mới null/absent).
2. **Regression test chứng minh:** checkout không-priority tạo order giống hệt trước PR2D — snapshot test trên totals.
3. Additive-only migration — verify bằng migration review + `SharedSchemaParityTests`.
4. Single-identity checklist cho `TenantPriorityConfig` (§3.1).
5. Tenant isolation: tenant A không đọc/sửa config tenant B — API-level test.
6. Không business logic trong controller — controller chỉ orchestrate, fee logic trong service.

---

## 6. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

Project: service/accounting → `VanAn.Core.Tests` + `VanAn.ShopERP.Tests` (SQLite thật `Mode=Memory;Cache=Shared` — cấm EF InMemory cho unique/race); Gateway integration → `VanAn.Gateway.Tests` nếu có pattern sẵn (verify); bUnit UI → `VanAn.ShopERP.Tests/Components`.

| # | Test |
|---|---|
| T1 | Config ctor validation: percent 0 / âm / >10 → ArgumentException; fixed 0 / âm / >1.000.000 → ArgumentException; mode None + percent != null → invalid |
| T2 | Version chain: insert v1 (effective T0), v2 (effective T1>T0) → resolve tại T0+ε → v1; tại T1+ε → v2; tại T0-ε → null |
| T3 | Unique `(TenantId, Version)` — insert trùng version race 2 thread (SQLite shared-cache) → đúng 1 thành công |
| T4 | Resolve tenant isolation: config tenant A không resolve cho tenant B |
| T5 | ComputeFee PercentOfOrder: subTotal 1.000.000, discount 0, percent X% → fee đúng công thức base `subTotal - discount` |
| T6 | ComputeFee có discount: base trừ discount đúng |
| T7 | ComputeFee FixedPerOrder: đúng số cố định bất kể order value |
| T8 | ComputeFee FixedPerVisit: có PrioritySessionId → fee; không session → null |
| T9 | ComputeFee mode None / không config / flag OFF → null |
| T10 | **Rounding:** percent × base lẻ (vd 199.999 × 1,5% = 2.999,985) → round half-up thành 3.000 (AwayFromZero); case .5 chính xác → lên; case xuống → xuống. Ít nhất 6 ca biên |
| T11 | **Rounding VAT phụ thu:** consistent với pipeline VAT hiện có — tổng `fee + feeVat` khớp tổng order; không lệch 1đ so với tính tay |
| T12 | Order.ApplyPriorityServiceFee: gọi 2 lần → throw; gọi sau khi Paid → throw |
| T13 | Checkout integration: order priority có fee → `TotalAmount = tổng cũ + fee (+ feeVat nếu applicable)`, `PriorityServiceFee` snapshot đúng, `PriorityServiceFeeConfigVersion` đúng version hiệu lực tại OrderDate |
| T14 | **No retroactive (key test):** tạo order ở config v1 → đổi config v2 mức khác → order cũ giữ nguyên snapshot v1; order mới tạo sau EffectiveFrom v2 → mức v2 |
| T15 | Regression: order không priority → byte-identical totals với baseline trước PR2D (snapshot test) |
| T16 | Accounting: order có fee → entries gồm dòng revenue fee (`-FEE`) + VAT fee (`-FEE-VAT`); tổng debit = tổng credit (double-entry balance) |
| T17 | Accounting dedupe: GenerateForPaymentAsync gọi 2 lần → không entry trùng (reference skip) |
| T18 | Accounting flag OFF / fee null → entries y hệt baseline (không dòng -FEE) |
| T19 | Refund: refund order có fee → reversal entries append-only (`-FEE-REV`); không UPDATE/DELETE entry gốc; tổng sau reversal = 0 |
| T20 | Fee-preview endpoint: trả đúng fee theo config; tenant không config → fee null; rate-limit hoạt động; **không lộ config của tenant khác** |
| T21 | API config: GET/POST owner đúng tenant; non-owner/staff thiếu quyền → 403; tenant A POST không đọc được tenant B (AC-02) |
| T22 | Config POST tạo version mới — row cũ không bị UPDATE business fields (append-only verify); AuditLog có entry cùng transaction |
| T23 | **AC-11 scan test:** scan toàn bộ source tree (script test đọc file) — không regex pattern mức phí hardcode (vd literal `0.01`/`0.02`/`10000` gắn fee/priority context) ngoài ceiling constants được đánh dấu explicit `// FEE-CEILING-GUARD` + file test/example được whitelist |
| T24 | bUnit PriorityConfig.razor: form validate ceiling client-side; confirm modal hiển thị diff; submit 2-step mới lưu; history table render versions |

E2E (Gate 4 — sau implement): spec `6_Testing/e2e-tests/priority-fee.spec.ts` — owner set fee → khách checkout thấy dòng phụ thu trước confirm → order tạo đúng số tiền → đổi config → order mới mức mới, order cũ không đổi.

---

## 7. RV 5-LAYER (sau deploy — positive-data assert, rule T4)

1. **API layer:** `POST /api/tenants/{id}/priority-config` tenant pilot (fee percent nhỏ thật) → GET trả version mới đúng — assert giá trị percent cụ thể, không phải `200` suông.
2. **Static assets:** build output có `PriorityConfig` page, không 404.
3. **Playwright runtime:** mở `/settings/priority` → form render, không JS error console.
4. **UI flow:** đổi fee qua UI thật → checkout KhachLink tenant đó thấy dòng "Phụ thu dịch vụ ưu tiên — X đ" với X đúng số đã set (positive-data).
5. **Manual browser:** tạo order thật trên pilot → verify `PriorityServiceFee` trong DB + entries accounting đủ dòng.

**STOP at first failure** — không qua layer tiếp. Đọc `.devin/rules/runtime-verification.md` đầy đủ trước RV.

---

## 8. ROLLBACK PLAN

- Feature flag `Priority_Enabled` OFF → behavior quay về hiện tại ngay (không cần rollback code).
- Fee mode set về `None` bởi owner → order mới không phụ thu; order cũ giữ snapshot (đúng pháp lý — đã thu của khách).
- Rollback code: cột/table mới additive nullable → revert code deploy không cần rollback migration (schema thừa nullable không ảnh hưởng). KHÔNG rollback accounting entries đã ghi — sửa sai bằng reversal.
- Nếu bug tính fee sai trên production: flag OFF + reversal entries bù trừ cho các order bị ảnh hưởng (manual ops runbook — ghi trong PR deploy notes).

---

## 9. DEPENDENCIES & OPEN QUESTIONS

**Depends:** PR1A (entity base infra — có thể parallel vì fee không cần consent enforcement); đọc trước khi implement: `SRS §3 D-FEE`, OrderService L439-560, VoucherFramework.cs, metering rate-card versioning pattern.

| # | Open question — STOP hỏi owner nếu chưa rõ |
|---|---|
| OQ-1 | Khách opt-out priority tại checkout có cần checkbox hiện hay không (D-FEE.4: "khách có quyền không dùng Priority service") — hay opt-out là tắt Priority Mode trong profile? |
| OQ-2 | Invoice pipeline hiện render order lines hay totals — phụ thu cần thành dòng riêng trên hóa đơn VAT: verify + có thể cần task nhỏ tiếp theo trong e-invoice module |
| OQ-3 | FixedPerVisit nhiều order/visit: card chốt "mọi order trong session đều thu" — owner confirm? |
| OQ-4 | HKD TT152 account mapping cho doanh thu phụ thu — cùng 511 nhóm hay tách? Cần kế toán trưởng xác nhận (vận hành, không block code) |
