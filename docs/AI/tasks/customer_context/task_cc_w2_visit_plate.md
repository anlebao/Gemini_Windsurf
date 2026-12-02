# Task Card — CC-W2: Visit log + biển số + Gán khách

- **SRS:** `docs/specs/SRS_Customer_Context_Greeting_v1.0.md` §6.2, §7.3, §9.2, D10/D16
- **Wave:** W2 / 3 · **Mode:** ANALYZE → IMPLEMENT · **Gate 5:** CÓ (bảng `StoreVisitEvent`)
- **Phụ thuộc:** W1
- **Trạng thái:** ✅ CODE DONE 2026-12-02 — ShopERP build 0 error · tests **22/22** (CustomerContext + VisitRecorder) · migration script verify (1 CREATE TABLE + 3 index, 0 DROP)

## 0. Kết quả implement (2026-12-02)

| Hạng mục | Kết quả |
|---|---|
| Domain | `VisitSource` + `VisitConfidence` + `StoreVisitEvent` (+ `AssignCustomer`) — `IMustHaveTenant`, append-only |
| Infra | `ShopERPDbContext` explicit map (SQLite-only) + `VanAnDbContext.Ignore<StoreVisitEvent>()` |
| Migration | `20261202150000_AddStoreVisitEvents` — 1 bảng + unique `DedupeKey` + 2 composite index |
| App | `PlateNormalizer` (bỏ space/dot/dash, upper) + `VisitRecorder` (dedupe 4h, race-safe) |
| Service | `GetContextAsync(..., plate)` — tra biển số, `VisitCount` loại `Inferred`, tự resolve khách đã gán; `AssignCustomerAsync` |
| Hook | `Scan.razor.cs` ghi visit **local** ngay sau `IssueAsync` (fail-open) — không gọi Gateway |
| UI | Card: "XE QUEN · biển số", "Lần thứ N", `[Gán khách]`; page: ô tra biển số + luồng gán |
| Tests | `VisitRecorderTests` 8/8 (dedupe, normalize, count, INV-06, tenant, assign) |

**Chưa làm:** backfill lịch sử cũ · đo OCR accuracy trên biển thật (điều kiện bật pilot).

---

## 1. Scope

### Trong scope
- `StoreVisitEvent` (SQLite ShopERP, append-only) + dedupe 4h.
- Chuẩn hoá biển số (bỏ dấu/space/dot/dash, upper) — dùng fold map sẵn có.
- **Ghi visit local lúc guard issue** (`Scan.razor` → `IVisitRecorder.RecordAsync(source=plate)`) — **không** gọi Gateway.
- Ghi visit khi: khách quét QR, POS tạo đơn, pickup code xuất.
- `[Gán khách]`: gắn `CustomerId` cho visit gần nhất của biển số + hiện danh sách khách gần đây / 4 số cuối SĐT.
- "Lần thứ N" trong panel.

### Ngoài scope
- Backfill lịch sử cũ (task riêng, một lần).
- Sync `VehicleSession` sang SQLite (không cần — D16).
- Nhãn gu / sự cố (W3).

---

## 2. Files dự kiến

| Layer | File |
|---|---|
| Domain | `1_Shared/Domain.cs` — `StoreVisitEvent` + enum `VisitSource`, `VisitConfidence` |
| Infra | `5_WebApps/ShopERP/Infrastructure/ShopERPDbContext.cs` — DbSet + config |
| Infra | `5_WebApps/ShopERP/Migrations/*_AddStoreVisitEvents.cs` |
| Infra | `3_CoreHub/Infrastructure/VanAnDbContext.cs` — `Ignore<StoreVisitEvent>()` |
| App | `Modules/CustomerContext/Services/VisitRecorder.cs` + `PlateNormalizer.cs` |
| UI | `CustomerContextCard.razor` — khối "lần thứ N" + `[Gán khách]` |
| Hook | `Components/Pages/Guard/Scan.razor.cs` — record sau `IssueAsync` thành công |
| Test | `VisitRecorderTests` (dedupe, normalize, tenant), `PlateNormalizerTests` |

---

## 3. TDD plan

| Test | Invariant |
|---|---|
| `Record_5LoadsSameHour_Produces1Visit` | INV-05 |
| `Normalize_3Variants_SameKey` | FR-VS-5 |
| `VisitCount_ExcludesInferred` | FR-VS-4 |
| `GuestVisit_HasNoCustomerId` | FR-VS-6 |
| `AssignCustomer_LinksLatestVehicleVisit` | FR-VS-4 |
| `Visit_IsTenantScoped` | INV-02 |
| `Plate_DoesNotDriveNameDisplay` | INV-06 |

---

## 4. Acceptance

- [ ] Dedupe đúng; "lần thứ N" khớp thực tế 1 tuần tại pilot tenant.
- [ ] OCR accuracy đo trên ≥100 biển thật; ghi số vào card trước khi bật.
- [ ] Không có endpoint mới ở Gateway (D16).
- [ ] RV: ghi visit từ Scan → panel hiện lần thứ N trong cùng ca.

## 5. Rủi ro

| Rủi ro | Giảm thiểu |
|---|---|
| OCR sai → gán nhầm xe | chỉ dùng làm `pseudonymous`; không hiện tên |
| Đếm trùng do nhiều entry point | `DedupeKey` unique + 4h window |
| Số bắt đầu từ 0 | backfill hoặc nhãn "trong X tháng" |
