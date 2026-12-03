# SRS — Customer Context & Personalized Greeting

- **Mã:** SRS_Customer_Context_Greeting_v1.0
- **Trạng thái:** APPROVED 2026-12-02 (D14–D18 chốt) · D9/D10/D12 còn OPEN
- **Nguồn:** directive user 2026-12-02 — "nhân viên chỉ cần mở miệng chào cá nhân hoá… nhớ tên, nhớ biệt danh… biết thích/không thích để tư vấn"
- **Nguyên tắc chi phối:** *Conversation → Connection → Relationship → Action* (Interaction Ecosystem master plan §1)
- **Phạm vi:** ShopERP (seller surface, nơi đặt module) + Domain (`1_Shared`) — **không** thêm service/controller ở Gateway

---

## 0. Document control

| Mục | Nội dung |
|---|---|
| Thay thế | không (spec mới) |
| Liên quan | `interaction-ecosystem-master-plan.md` (I5) · `van-an-identity-tiered-trust-master-plan.md` (ID-P1) · `SRS_Cafe_Takeaway_Layout_v1.0.md` §12 (preference memory) |
| Mode implement | ANALYZE → IMPLEMENT theo từng wave; Gate 5 cho Domain |
| Điều kiện DONE | tests + `guard-check.ps1` + `dotnet build VanAn.sln` + RV 5 lớp + KPI instrumented |

---

## 1. Bối cảnh & Mục tiêu

### 1.1 Vấn đề

Hệ thống đã có dữ liệu để "biết khách là ai" nhưng **không đưa ra trước mặt nhân viên đúng lúc khách bước vào**:

- Nhân viên phục vụ khách quen như người lạ.
- Khách phải nhắc lại sở thích, dị ứng, sự cố cũ.
- Dữ liệu nằm rải rác (`Orders`, `ItemNoteText`, `CustomerPreferenceService`, `Conversation`) và không ai mở ra kịp trong 3 giây đầu.

UX-C gate (2026-11-29) đã chốt nút thắt ở **phía shop** (12.8% conversation có reply). Spec này nhắm đúng nút thắt: **cho nhân viên ngữ cảnh trước khi mở miệng**.

### 1.2 Mục tiêu đo được

| # | Mục tiêu | Chỉ số | Baseline | Target 90 ngày |
|---|---|---|---|---|
| G1 | Chào đúng danh xưng | Tỷ lệ gọi đúng tên | 0% | 100% (0 lần sai) |
| G2 | Nhân viên dùng panel | Panel usage / ca | 0% | ≥ 60% |
| G3 | Khách quay lại | Repeat order rate | đo tại W1 | +10% tương đối |
| G4 | Giá trị đơn trung bình | AOV | đo tại W1 | +5–10% |
| G5 | Sự cố được nhớ | Reopen rate | đo tại W3 | −30% |

### 1.3 Non-goals

- Không nhận dạng khuôn mặt / sinh trắc học.
- Không tự động nhận dạng walk-in bằng BLE/UWB/Wi-Fi.
- Không đụng `AccountingEntry` / 18 bảng kế toán (schema freeze đến 2026-03-02).
- Không xây hệ tin nhắn mới (dùng `Conversation` + `RealtimeMessagingService`).
- Không CRM marketing tự động (thuộc I6).
- Không hiển thị uy tín công khai cho khách (wave riêng, cần chính sách pháp lý).

---

## 2. Findings — hiện trạng có evidence

| Năng lực | Trạng thái | Evidence |
|---|---|---|
| Hồ sơ khách (tên, hạng, tổng chi, lần cuối) | ✅ có | `Customer` — `1_Shared/Domain.cs:880-894` |
| Khách tồn tại trong ShopERP SQLite | ✅ có (stub khi sync đơn + loyalty sync) | `ShopERPDbContext.cs:41` · `OrderSyncSubscriber.cs:264-291` |
| Lịch sử đơn + món + ghi chú | ✅ có | `Order.Items[].ItemNoteText` |
| Preference theo món + confidence decay | ✅ có | `CustomerPreferenceService.cs:8-66` |
| Hội thoại nhiều nhân viên cùng thấy | ✅ có | Conversation khoá theo `(Tenant, Subject, initiatorId)` — `RealtimeMessagingService.cs:47-54` |
| Biển số xe (OCR + ảnh R2) | ✅ có, **PG-only, Ignore ở SQLite** | `ShopERPDbContext.cs:359` |
| Mã lấy đồ | ✅ có | `PickupCodeService` + Kitchen Display |
| **Tên gọi riêng / cách xưng hô** | ❌ thiếu | `Customer` chỉ có `FullName` |
| **Log lần đến (visit)** | ❌ thiếu | `store.visit` chỉ là metering |
| **Nhãn gu đã xác nhận** | ❌ thiếu | preference hiện chỉ là note per-product |
| **Sự cố / phàn nàn** | ❌ thiếu | không có entity trong `Domain.cs` |

---

## 3. Personas & Journey

| Persona | Nhu cầu chính |
|---|---|
| Nhân viên quầy (P1) | Một câu chào đúng + một gợi ý đúng, nhìn 2–3 giây |
| Chủ quán (P2) | Khách quay lại; kiểm soát dữ liệu |
| Khách quen (P3) | Được nhớ, không bị "soi" |
| Khách mới (P4) | Được chào tử tế, không bị gán nhãn |

```
Đến (xe/QR/đi bộ)
  → [≤3s] Panel ngữ cảnh trên quầy
  → Chào (tên nếu confirmed / thói quen nếu pseudonymous / trung tính nếu mới)
  → Gợi ý (như lần trước → hợp gu → combo)
  → Ghi nhận (note món / Đúng-Sai nhãn / sự cố)
  → Lần sau: vòng lặp tốt hơn
```

---

## 4. Nguyên tắc thiết kế

1. **Danh xưng có nguồn gốc** — chỉ hiện tên khi `NameSource ∈ {customer, staff-confirmed}`.
2. **Ba mức tin cậy hiển thị khác nhau** — `confirmed` / `pseudonymous` / `inferred`.
3. **Không thích > thích** — `Constraint` hiện đầu, chữ đỏ, không thu gọn.
4. **AI đề xuất, người duyệt** — AI không ghi `Confirmed`.
5. **Gợi ý phải nêu lý do** — ≥1 evidence.
6. **Đường lùi 1 chạm** — `[Không phải khách này]`, `[Xoá ngữ cảnh]`.
7. **Không đọc to PII**.
8. **Tenant isolation tuyệt đối**.

---

## 5. Kiến trúc — module trong ShopERP (D14)

```
5_WebApps/ShopERP/
  Modules/CustomerContext/
    Contracts/     ICustomerContextService, CustomerContextDto, ...
    Services/      CustomerContextService, VisitRecorder, PreferenceLabelService, IncidentService
    Components/    CustomerContextCard.razor (UI Platform)
  Infrastructure/  ShopERPDbContext map 3 bảng mới (SQLite)
1_Shared/Domain.cs  Customer + 6 field; 3 entity mới (Gate 5)
```

**Ràng buộc:**
- Không thêm service/controller ở Gateway (D14).
- Entity khai báo ở `1_Shared/Domain.cs`, chỉ map ở `ShopERPDbContext`, **Ignore ở `VanAnDbContext`** (đảo chiều pattern PG-only).
- Một cửa vào duy nhất `ICustomerContextService`; module khác không đọc DbSet trực tiếp.
- Feature flag `CustomerContext_Enabled` (tắt = UI biến mất, không ảnh hưởng bán hàng).

---

## 6. Luồng nghiệp vụ

### 6.1 Kịch bản A — khách quen, đã định danh (`confirmed`)

| Bước | Hệ thống | Nhân viên |
|---|---|---|
| A1 | Resolve `CustomerId` (claim QR / đơn đặt trước / gán tay) | — |
| A2 | Panel tải ≤800ms: tên, hạng, lần thứ N, 3–5 đơn gần nhất, "hay dùng", nhãn confirmed, "không dùng", sự cố | — |
| A3 | Hiện `Chào: Anh Hùng` | "Chào anh Hùng, lâu quá không gặp anh." |
| A4 | `[Như lần trước]` active | "Hôm nay vẫn bạc xỉu ít đá mang đi ạ?" |
| A5 | Nhân viên `[Ghi nhận thay đổi]` → nhãn `Proposed` | "Dạo này anh thích nhiều đá hơn ạ?" |
| A6 | Ghi `StoreVisitEvent(confirmed)` | — |

**Lùi:** `[Không phải khách này]` → xoá panel client-side ≤100ms, chuyển kịch bản C. Không hỏi khách lý do.

### 6.2 Kịch bản B — khách quen, chưa định danh (`pseudonymous`)

| Bước | Hệ thống | Nhân viên |
|---|---|---|
| B1 | OCR biển → chuẩn hoá → tra visit local | — |
| B2 | `XE QUEN · 59X1-12345 · lần thứ 5 · lần trước 12/11 · 2 bạc xỉu ít đá` + `KHÁCH: chưa xác định` | — |
| B3 | **Không hiện tên** | "Chào anh, xe anh quen quán rồi ạ. Hôm nay vẫn 2 bạc xỉu ít đá chứ ạ?" |
| B4 | `[Gán khách]` → chọn khách / 4 số cuối SĐT | Bấm khi khách thoải mái |
| B5 | `StoreVisitEvent(source=plate→manual, confirmed)`; gắn `CustomerId` vào xe | Lần sau chào được tên |

**Quy tắc:** biển số không bao giờ là khoá để hiện tên. OCR sai → panel `Không khớp xe nào`.

### 6.3 Kịch bản C — khách mới

| Bước | Hệ thống | Nhân viên |
|---|---|---|
| C1 | Panel trống, **không dữ liệu giả** | "Chào anh/chị, mời xem menu ạ." |
| C2 | — | Sau khi gọi món: "Em gọi anh là gì cho tiện ạ?" |
| C3 | Lưu `PreferredName` + `Salutation`, `NameSource=customer` | — |
| C4 | Trích preference từ note đơn đầu | — |
| C5 | `StoreVisitEvent(pos, confirmed)` | — |

Hỏi tên **một lần**. Khách từ chối → không hỏi lại, không ghi nhãn tiêu cực.

### 6.4 Vòng học 3 tầng

| Tầng | Cơ chế | Hiển thị | Duyệt |
|---|---|---|---|
| T1 Quan sát | Tự động từ đơn/ghi chú/thời gian/khuyến mãi | "Hay dùng" (fact) | không cần |
| T2 Đề xuất | Rule/AI sinh `Proposed` | Chỉ dạng câu hỏi cho người đang phục vụ | Nhân viên Đúng/Sai |
| T3 Xác nhận | `Confirmed` + hạn 6 tháng + evidence | "Đã xác nhận · 12/11" | — |

### 6.5 Tư vấn — thứ tự bắt buộc

1. **Như lần trước** — luôn nút đầu.
2. **Món mới hợp gu** — chỉ từ `Confirmed`, **phải nêu lý do**.
3. **Combo tiết kiệm** — chỉ khi có tín hiệu giá.

Cấm: gợi ý từ `Proposed`, hoặc suy từ giá trị đơn.

### 6.6 Sự cố

Panel hiện thời điểm, loại, thời gian xử lý. Nhân viên chủ động xin lỗi trước khi khách nhắc; không hỏi lại nguyên nhân.

---

## 7. Requirements — Functional

### 7.1 Danh xưng (FR-NM)

| ID | Yêu cầu | Ưu tiên | Acceptance |
|---|---|---|---|
| FR-NM-1 | Lưu `PreferredName` (≤50), `Salutation`, `NameSource`, `NameConfirmedAt/By` | MUST | migration additive, không default suy diễn |
| FR-NM-2 | `Salutation` do người đặt, **không suy từ tên/giới tính** | MUST | unit test |
| FR-NM-3 | Chỉ hiện tên khi `NameSource ∈ {customer, staff-confirmed}` | MUST | test |
| FR-NM-4 | Nhân viên sửa tên/xưng hô, có audit | MUST | `NameConfirmedBy` |
| FR-NM-5 | Biệt danh chỉ từ khách; cờ `NicknamePublic` | SHOULD | test |
| FR-NM-6 | Xoá tên theo yêu cầu khách (xoá thật) | MUST | audit giữ hash |

### 7.2 Panel ngữ cảnh (FR-CX)

| ID | Yêu cầu | Ưu tiên | Acceptance |
|---|---|---|---|
| FR-CX-1 | 1 service call trả toàn bộ card | MUST | p95 ≤800ms |
| FR-CX-2 | Card: danh xưng, hạng, lần thứ N, 3–5 đơn gần nhất, "hay dùng", nhãn confirmed, "không dùng", sự cố | MUST | snapshot |
| FR-CX-3 | Resolve theo `customerId` → `deviceId` → `plate` | MUST | 3 nhánh test |
| FR-CX-4 | Không dữ liệu → empty state, không dữ liệu giả | MUST | test |
| FR-CX-5 | `[Không phải khách này]` xoá panel client-side ≤100ms | MUST | Playwright |
| FR-CX-6 | `[Xoá ngữ cảnh]` xoá panel, không ghi nhãn tiêu cực | MUST | test |
| FR-CX-7 | Fail-open từng section | MUST | inject lỗi |
| FR-CX-8 | Filter `TenantId` mọi query | MUST | cross-tenant test |

### 7.3 Lần đến (FR-VS)

| ID | Yêu cầu | Ưu tiên | Acceptance |
|---|---|---|---|
| FR-VS-1 | `StoreVisitEvent` append-only | MUST | không có update/delete API |
| FR-VS-2 | `Source ∈ {qr, plate, pickup, pos, geofence, manual}`; `Confidence ∈ {confirmed, pseudonymous, inferred}` | MUST | enum validate |
| FR-VS-3 | Dedupe 4h theo identity | MUST | test 5 lần load = 1 |
| FR-VS-4 | "Lần thứ N" = confirmed + pseudonymous (loại inferred) | MUST | test |
| FR-VS-5 | Chuẩn hoá biển số (bỏ dấu/space/dot/dash, upper) | MUST | test 3 biến thể |
| FR-VS-6 | Guest hiển thị "chưa xác định", không gán `CustomerId` | MUST | test |

### 7.4 Nhãn gu (FR-PF)

| ID | Yêu cầu | Ưu tiên | Acceptance |
|---|---|---|---|
| FR-PF-1 | `CustomerPreferenceLabel` (Kind/Label/Value/Evidence/Status/ProposedBy/ConfirmedBy/ExpiresAt) | MUST | migration |
| FR-PF-2 | AI chỉ tạo `Proposed` | MUST | service guard |
| FR-PF-3 | `Constraint` hiện đầu, đỏ, không thu gọn | MUST | DOM order test |
| FR-PF-4 | `Confirmed` hết hạn sau 6 tháng | SHOULD | job/test clock |
| FR-PF-5 | Nhãn kèm evidence ngắn | MUST | snapshot |
| FR-PF-6 | Khách phủ nhận → `Rejected`, không hiện lại 6 tháng | MUST | test |

### 7.5 Gợi ý (FR-RC)

| ID | Yêu cầu | Ưu tiên | Acceptance |
|---|---|---|---|
| FR-RC-1 | `[Như lần trước]` từ đơn gần nhất, nút đầu | MUST | test |
| FR-RC-2 | Gợi ý mới chỉ dùng `Confirmed` + **bắt buộc Reason** | MUST | test |
| FR-RC-3 | Không gợi ý chứa `Constraint` | MUST | test |
| FR-RC-4 | Combo giá chỉ khi có tín hiệu giá | SHOULD | test |

### 7.6 Sự cố (FR-IN)

| ID | Yêu cầu | Ưu tiên | Acceptance |
|---|---|---|---|
| FR-IN-1 | `CustomerIncident` (tenant, customer?, order?, category, severity, opened/resolved, note, reopen) | MUST | migration |
| FR-IN-2 | Panel hiện ≤24 tháng + thời gian xử lý | MUST | test |
| FR-IN-3 | Không hiện sự cố tenant khác | MUST | cross-tenant test |

### 7.7 Quyền riêng tư (FR-PV)

| ID | Yêu cầu | Ưu tiên | Acceptance |
|---|---|---|---|
| FR-PV-1 | Thông báo mục đích tại điểm thu | MUST | copy UI |
| FR-PV-2 | Không log PII; metering dùng hash ref | MUST | grep log |
| FR-PV-3 | Không dùng ảnh khách (R2) cho CRM | MUST | không có field |
| FR-PV-4 | Xoá theo yêu cầu ≤30 ngày | MUST | runbook |
| FR-PV-5 | Retention: visit 24 tháng · nhãn 6 tháng · sự cố theo chính sách | SHOULD | job |

### 7.8 Nhân viên (FR-ST)

| ID | Yêu cầu | Ưu tiên | Acceptance |
|---|---|---|---|
| FR-ST-1 | Panel trên tablet quầy/Kitchen, không che thao tác chính | MUST | Playwright 3 breakpoint |
| FR-ST-2 | Font ≥16px, AA, UI Platform component | MUST | a11y |
| FR-ST-3 | ≤1 hành động chính + 1 phụ mỗi khối | MUST | review |
| FR-ST-4 | Không dùng `alert`/`confirm` browser | MUST | grep |

---

## 8. Requirements — Non-functional

| ID | Yêu cầu |
|---|---|
| NFR-1 | Panel p95 ≤800ms; p99 ≤1.5s (SQLite local, 0 hop) |
| NFR-2 | Không N+1: batch query order/label/incident |
| NFR-3 | Fail-open từng section |
| NFR-4 | Cache 60s trong bộ nhớ client; mất mạng → bản cũ + nhãn "có thể cũ" |
| NFR-5 | Không đổi schema 18 bảng kế toán |
| NFR-6 | Không thêm `.csproj`; Domain pure |
| NFR-7 | Multi-tenant enforced service + query filter + test |
| NFR-8 | Copy tiếng Việt |
| NFR-9 | Audit mọi thay đổi tên/nhãn |
| NFR-10 | Unit + integration + Playwright 3 kịch bản |

---

## 9. Mô hình dữ liệu

### 9.1 `Customer` — thêm 6 field (Gate 5)

| Field | Kiểu | Null | Ghi chú |
|---|---|---|---|
| `PreferredName` | string(50) | ✅ | Cách gọi |
| `Salutation` | string(10) | ✅ | `anh/chị/em/quý khách` |
| `NameSource` | enum | ✅ | `customer/staff-confirmed/imported` |
| `NameConfirmedAt` | DateTime? | ✅ | |
| `NameConfirmedBy` | Guid? | ✅ | |
| `NicknamePublic` | bool | ❌ | default false |

### 9.2 `StoreVisitEvent` (SQLite ShopERP)

`Id` · `TenantId` · `OccurredAt` · `Source` · `Confidence` · `CustomerId?` · `DeviceId?` · `VehicleSessionId?` · `PlateNormalized?` · `DedupeKey` (unique)
Index: `(TenantId, CustomerId, OccurredAt)` · `(TenantId, PlateNormalized, OccurredAt)` · unique `DedupeKey`

### 9.3 `CustomerPreferenceLabel` (SQLite ShopERP)

`Id` · `TenantId` · `CustomerId` · `Kind` · `Label` · `Value?` · `Evidence` · `Status` · `ProposedBy` · `ConfirmedBy?` · `ConfirmedAt?` · `ExpiresAt?`

### 9.4 `CustomerIncident` (SQLite ShopERP)

`Id` · `TenantId` · `CustomerId?` · `OrderId?` · `Category` · `Severity` · `OpenedAt` · `ResolvedAt?` · `ResolutionNote?` · `ResolvedBy?` · `ReopenCount`

---

## 10. API / surface

Vì module nằm trong ShopERP nên **không cần endpoint công khai**. Surface:

| Surface | Mục đích |
|---|---|
| `ICustomerContextService.GetContextAsync(tenantId, customerId?, deviceId?, plate?)` | Card 1 lần gọi |
| `ICustomerContextService.SetNameAsync(...)` | Đặt/sửa danh xưng |
| `IVisitRecorder.RecordAsync(...)` | Ghi visit idempotent |
| `ICustomerContextService.ProposeLabelAsync / ConfirmLabelAsync / RejectLabelAsync` | Nhãn gu |
| Trang `/counter/customer-context` + component `CustomerContextCard` | UI quầy |

Không thêm `GuardController`/`Gateway` endpoint (D16).

---

## 11. Invariants

| ID | Invariant |
|---|---|
| INV-01 | Không hiện tên nếu `NameSource ∉ {customer, staff-confirmed}` |
| INV-02 | Không trả dữ liệu khác tenant |
| INV-03 | `Constraint` render trước `Like`, không collapse |
| INV-04 | Gợi ý không có `Reason` → không render |
| INV-05 | Visit dedupe 4h/identity |
| INV-06 | Biển số không dùng làm khoá hiện danh xưng |
| INV-07 | Clear-context client-side ≤100ms |
| INV-08 | Không PII trong log/metering |
| INV-09 | AI không ghi `Confirmed` |
| INV-10 | Nhãn hết hạn 6 tháng |

---

## 12. Threat model

| ID | Threat | Kiểm soát |
|---|---|---|
| T-01 | Lộ dữ liệu tenant A → B | filter + cross-tenant test |
| T-02 | Gán nhầm người (xe/thiết bị dùng chung) | `Confidence` + không hiện tên khi pseudonymous + nút lùi |
| T-03 | Creepy over-share | rule UI + copy guideline |
| T-04 | Nhân viên lạm dụng tra cứu | audit mỗi lần resolve |
| T-05 | Biển số thành công cụ theo dõi | mục đích giới hạn + retention + không export |
| T-06 | PII rò qua log/metering | hash ref |
| T-07 | AI bịa gu | 2 tầng duyệt + evidence |
| T-08 | Dữ liệu cũ gây hại | decay 6 tháng + "Ghi nhận thay đổi" |

---

## 13. KPIs

| Event | Metadata (không PII) | Dùng cho |
|---|---|---|
| `context.panel.shown` | `resolveSource`, `confidence`, `sectionsCount` | G2 |
| `context.name.used` | `nameSource` | G1 |
| `context.name.corrected` | — | G1 |
| `context.rejected` | `resolveSource` | chất lượng dữ liệu |
| `visit.recorded` | `source`, `confidence` | G3 |
| `label.confirmed` / `label.rejected` | `kind` | chất lượng AI |
| `recommendation.accepted` | `type` | G4 |
| `incident.acknowledged` | `category` | G5 |

---

## 14. Acceptance & RV

| Wave | Nội dung | Acceptance |
|---|---|---|
| **W1** | Danh xưng + panel (không AI) | 3 kịch bản A/B/C; INV-01/02/07; p95 ≤800ms; RV 5 lớp |
| **W2** | `StoreVisitEvent` + ghi local lúc issue + gán khách | dedupe; "lần thứ N" khớp 1 tuần; chuẩn hoá biển |
| **W3** | Nhãn gu 2 tầng + gợi ý có lý do + sự cố | AI không ghi Confirmed; Constraint đầu; đo reopen |

RV 5 lớp theo `.devin/rules/runtime-verification.md`: API/service → static assets → Playwright runtime → UI flow → manual tại quán.

---

## 15. Phasing

| Wave | Phạm vi | Domain | Phụ thuộc |
|---|---|---|---|
| W1 | `PreferredName`/`Salutation` + panel + nút lùi | 6 field (Gate 5) | — |
| W2 | `StoreVisitEvent` + ghi local + gán khách | bảng mới | W1 |
| W3 | `CustomerPreferenceLabel` + `CustomerIncident` + gợi ý | 2 bảng | W1, W2 |

---

## 16. Tái sử dụng — không rebuild

| Cần | Dùng lại |
|---|---|
| Panel UI | UI Platform (`VanACard`, `VanABadge`, `VanAButton`) |
| Preference từ note | `CustomerPreferenceService` |
| Hội thoại | `Conversation` + `RealtimeMessagingService` |
| Biển số | `VehicleSession` + `guard-camera.js` (chỉ đọc biển tại chỗ, ghi visit local) |
| Claim/QR | `Scan.razor` + `VehicleSession.Claim` |
| Mã lấy đồ | `PickupCodeService` |
| Normalize | fold map từ search unification |
| Metering | `MeteringUsageEvent.MetadataJson` |

---

## 17. Rủi ro

| Rủi ro | Ảnh hưởng | Giảm thiểu |
|---|---|---|
| Gọi sai tên | mất khách | INV-01 + không suy diễn + nút lùi |
| OCR biển kém | "lần thứ N" sai | đo accuracy trước W2 |
| Domain change trượt Gate 5 | trễ wave | W1 chỉ 6 field |
| AI nhãn sai | tư vấn sai | 2 tầng duyệt + evidence |
| Panel chậm | nhân viên tắt | p95 ≤800ms + cache 60s + fail-open |
| SQLite migration drift | build/DB lỗi | viết migration tay theo `20261129080000_AddTakeawayModeToggle` |
| "Lần thứ N" bắt đầu từ 0 | cảm giác sai | backfill 3–6 tháng hoặc nhãn "trong X tháng" |
| Module bị lạm dụng | phình ShopERP | 1 cửa vào + arch test |

---

## 18. Decision log

| ID | Quyết định | Trạng thái |
|---|---|---|
| D1 | Danh xưng = `PreferredName` + `Salutation`, không suy giới tính | ✅ chốt |
| D2 | 3 mức tin cậy hiển thị khác nhau | ✅ chốt |
| D3 | Biển số = bí danh, không phải định danh | ✅ chốt |
| D4 | Nhãn gu = AI/rule đề xuất + nhân viên duyệt | ✅ chốt |
| D5 | `Constraint` ưu tiên hiển thị | ✅ chốt |
| D6 | Gợi ý phải nêu lý do | ✅ chốt |
| D7 | Clear-context 1 chạm, client-side | ✅ chốt |
| D8 | Dedupe visit 4h | ✅ chốt |
| D9 | Nơi lưu `StoreVisitEvent` | ✅ chốt: **ShopERP SQLite** |
| D10 | Thời hạn lưu biển số | ✅ chốt 2026-12-02: **24 tháng** cho dữ liệu visit đã chuẩn hoá (`PlateNormalized`); ảnh biển giữ theo retention giữ xe hiện tại |
| D11 | Dùng `PreferredName` thay `FullName` | ✅ chốt |
| D12 | Sự cố nội bộ, chưa công khai | ✅ chốt 2026-12-02: **chỉ nội bộ** — chưa có bề mặt công khai cho khách |
| D13 | Không dùng ảnh khách cho CRM | ✅ chốt |
| **D14** | **Đặt tại ShopERP module `Modules/CustomerContext`; không thêm service/controller Gateway** | ✅ chốt 2026-12-02 |
| **D15** | **AI (nhãn gu, xếp hạng món) tuỳ chọn, ngoài hot path; W1–W2 không cần AI** | ✅ chốt 2026-12-02 |
| **D16** | **Visit biển số ghi local lúc issue; không cần API tra biển số ở Gateway** | ✅ chốt 2026-12-02 |
| **D17** | **Tách service riêng chỉ khi có consumer thứ hai** | ✅ chốt 2026-12-02 |
| **D18** | **Rule chống phình Gateway** (edge + cross-tenant PG + realtime hubs; seller feature → ShopERP module trước) | ✅ chốt 2026-12-02 |
| **D19** | **Feature flag = kill-switch `CustomerContext_Disabled`** (SystemSetting `ShopFeature:{tenant}:CustomerContext_Disabled`, thiếu row = BẬT). Lý do: không đổi default của tenant đang chạy + không cần migration | ✅ chốt 2026-12-02 |
| **D20** | **Backfill = endpoint một lần** `POST /api/customer-context/backfill` (Owner/SystemAdmin, ≤5000 dòng, idempotent nhờ dedupe 4h). Không phải API thường trực | ✅ chốt 2026-12-02 |
| **D21** | **Claim-event qua NATS** `vanan.cloud.vehicle.claimed.{tenantId}`: Gateway `GuardService.ClaimAsync` publish (fire-and-forget, NATS down không chặn claim); ShopERP `VehicleClaimSyncSubscriber` → `IVisitClaimHandler` gắn CustomerId vào visit (khớp sessionId → biển số trong cửa sổ 4h → tạo visit `Qr` Confirmed). Không mở endpoint mới trên Gateway | ✅ chốt 2026-12-03 |
| **D22** | **OCR quality gate**: input fill = kết quả temporal-vote (đồng thuận ≥3 frame), không phải frame lẻ cuối cùng; không ghi đè khi guard sửa tay; `confirmPlate` cảnh báo format VN sai — bấm OK lần 2 mới chấp nhận | ✅ chốt 2026-12-03 |

---

## 19. Open questions

> D10 (24 tháng) và D12 (nội bộ) đã chốt 2026-12-02.

1. Có export dữ liệu khách cho chủ quán không? (đề xuất: không ở v1 — T-04).
2. Ngưỡng OCR để bật "lần thứ N" theo biển số (đề xuất ≥90%). **Đo prod 2026-12-02:** 42 phiên giữ xe · 40 có biển (95%) · **26/40 (65%) đúng format VN** sau chuẩn hoá · 0 phiên có `CustomerId` (chưa ai claim). → Chưa đạt ngưỡng; cần cải thiện OCR trước khi quảng bá "xe quen".
