# Task Card — D1: Delivery evidence ảnh (MVP) — 3 chặng bàn giao

- **Nguồn:** yêu cầu user 2026-12-03 — "quét QR trích xuất lại hình ảnh/video lúc đóng gói,
  bàn giao shop→shipper, shipper→khách"
- **Master plan:** `docs/AI/plans/parking-camera-provider-master-plan.md` (mở rộng sang delivery)
- **Wave:** D1 · **Mode:** ANALYZE → IMPLEMENT · **Gate 5:** **CÓ** (`DeliveryEvidence` entity)
- **Phụ thuộc:** A4 (camera stack), B1 (edge agent — optional cho shop-side), Guard T1 (camera capture pattern)
- **Trạng thái:** 📝 PLANNED — **cần duyệt Gate 5 + D1-Dx quyết định** trước khi code

---

## 1. Vì sao bắt buộc

Hiện `DeliveryTask` chỉ ghi **ai/lúc nào/ở đâu** (status + GPS) — KHÔNG có media nào.
Khi tranh chấp "hàng có trong túi lúc bàn giao không / đồ có nguyên vẹn không" →
không có bằng chứng nào để trích. Ý tưởng cốt lõi: **QR trên đơn/bưu kiện →
tra evidence theo chặng bàn giao.**

---

## 2. Kiến trúc

```
Shop cố định (bàn đóng gói)                Shipper (điện thoại)
────────────────────────────               ─────────────────────
ParkingCamera (Transport=EdgeAgent         App/PWA shipper:
  hoặc GatewayDirect lab)                    chặng 1: bấm "Nhận hàng" → chụp ảnh
  camera quay sẵn bàn đóng gói               chặng 2: bấm "Giao xong" → chụp ảnh
        │                                        │ multipart upload
        ▼                                        ▼
        └──────► POST /api/delivery/evidence ◄────┘
                        │
                        ▼
              DeliveryEvidence (tenant, orderId,
                deliveryTaskId?, stage, mediaKey,
                capturedAt, capturedBy, source)
                        │
        ┌───────────────┴───────────────────┐
        ▼                                   ▼
  Shop: camera capture              R2 key `delivery-evidence/`
  (ICameraCaptureService mở         (shipper upload trực tiếp
   rộng endpoint)                    hoặc presigned PUT)
                        │
                        ▼
  QR trên đơn: GET /api/delivery/{orderId}/evidence?token=…
    → danh sách evidence + presigned GET (TTL ngắn)
```

**3 chặng evidence (v1):**
| Stage | Ai chụp | Thiết bị |
|---|---|---|
| `Packing` | Shop (tự động) | Camera cố định tại bàn đóng gói — capture khi staff bấm "Đóng gói xong" |
| `ShopHandover` | Shipper | Smartphone — chụp khi `MarkPickedUp` |
| `Delivered` | Shipper | Smartphone — chụp khi `MarkDelivered` |

---

## 3. Scope

### Trong scope
- Entity `DeliveryEvidence` (Gate 5) + EF config + migration (CREATE only).
- `POST /api/delivery/orders/{orderId}/evidence` (shipper upload ảnh multipart, Guard/Shipper role).
- `POST /api/delivery/orders/{orderId}/evidence/capture` (staff trigger camera bàn đóng gói — reuse `ICameraCaptureService`, mở rộng `CameraTransport`/key prefix `delivery-evidence/`).
- `GET /api/delivery/orders/{orderId}/evidence` — auth: owner/shipper-of-task/customer-of-order; trả kèm presigned GET.
- QR: `GET /d/{evidenceToken}` public-light → redirect presigned (token = HMAC(orderId+evidenceId), TTL 15').
- Shipper UI: 1 component chụp/upload trong trang delivery task (`<input capture>` ảnh — video ở D3).
- Shop UI: nút "Chụp ảnh đóng gói" trên màn hình đóng gói (nếu tenant cấu hình camera packing).
- `DeliveryEvidenceSource`: `ShopCamera` | `ShipperPhone` | `Bodycam` (future).
- Error codes: `EVID_*` — evidenceMissing không block transition (pattern G5-3).

### Ngoài scope
- Video clip (D2/D3).
- Bodycam sync.
- OCR nhận diện sản phẩm trong ảnh.
- Retention/lifecycle policy tự động (v1: giữ 90 ngày thủ công).

---

## 4. Quyết định cần duyệt

| # | Quyết định | Đề xuất | Vì sao |
|---|---|---|---|
| D1-D1 | `DeliveryEvidence` entity mới | **CÓ** | Gate 5 |
| D1-D2 | Tái dùng `ICameraCaptureService` cho packing camera | **CÓ** — thêm `keyPrefix` tham số hoặc method `CaptureForAsync(prefix)` | Không nhân đôi pipeline validate/upload/health |
| D1-D3 | `ParkingCamera` đổi tên → `FixedCamera` (dùng chung parking+packing)? | **KHÔNG v1** — thêm field `Purpose` (`Parking`\|`Packing`) vào ParkingCamera | Đỡ migration đổi tên; đổi sau nếu thêm purpose thứ 3 |
| D1-D4 | Shipper upload qua presigned PUT thẳng R2 | **CÓ** | Giảm tải Gateway, pattern đã có trong R2 service |
| D1-D5 | QR evidence token = HMAC ngắn hạn | **CÓ** | Không cần entity token; revoke = đổi secret |
| D1-D6 | Evidence fail (camera/upload lỗi) | Không block transition — ghi `DeliveryEvidenceMissing` flag trên task | INV giống G5-3 |

---

## 5. Domain change (Gate 5)

```csharp
public class DeliveryEvidence : BaseEntity, IMustHaveTenant
{
    public DeliveryEvidenceId DeliveryEvidenceId { get; protected set; }
    public Guid OrderId { get; protected set; }
    public Guid? DeliveryTaskId { get; protected set; }
    public DeliveryEvidenceStage Stage { get; protected set; }   // Packing|ShopHandover|Delivered
    public DeliveryEvidenceSource Source { get; protected set; } // ShopCamera|ShipperPhone
    public string MediaKey { get; protected set; }               // R2 key — KHÔNG lưu URL
    public string MediaType { get; protected set; }              // "image/jpeg" | "video/mp4" (D2+)
    public Guid CapturedBy { get; protected set; }               // userId/shipperId/cameraId
    public DateTime CapturedAt { get; protected set; }
    // single-identity: Id = DeliveryEvidenceId.Value
}
public record DeliveryEvidenceId(Guid Value);
public enum DeliveryEvidenceStage { Packing = 0, ShopHandover = 1, Delivered = 2 }
public enum DeliveryEvidenceSource { ShopCamera = 0, ShipperPhone = 1, Bodycam = 2 }
```

- `ParkingCamera.Purpose` (byte/enum `Parking=0|Packing=1`) — additive, default Parking.
- Migration `AddDeliveryEvidence` — CREATE TABLE + index `(TenantId, OrderId, Stage)`.
- `DeliveryTask.EvidenceMissing` flag? — **đề xuất KHÔNG thêm field**: suy ra từ
  evidence list rỗng khi transition (tránh denormalize). Nếu cần badge nhanh →
  tính ở DTO.

---

## 6. API contract

```
POST /api/delivery/orders/{orderId}/evidence
  role: Shipper (của task) | multipart: file + stage
  → 201 { evidenceId, mediaKey }

POST /api/delivery/orders/{orderId}/evidence/capture   (staff, packing)
  body: { cameraId?, stage: "Packing" }
  → 201 { evidenceId } | 200 { evidenceId: null, missing: true } (camera lỗi — không block)

GET /api/delivery/orders/{orderId}/evidence
  role: Owner | Shipper của task | Customer của order
  → [{ evidenceId, stage, source, capturedAt, url(presigned 15') }]

GET /d/{token}   (QR — public-light)
  → 302 presigned URL | 404 token hết hạn/sai
```

Wire vào `DeliveryWorkflowService.TransitionStatusAsync`: sau `MarkPickedUp`/
`MarkDelivered` → kiểm evidence theo stage; không có → log warning + tiếp tục
(không throw — D1-D6). Shipper UI hiện nút chụp **trước** khi bấm transition,
nhưng transition không bắt buộc evidence.

---

## 7. TDD plan (~18 test)

### 7.1 Domain + repo (5)
| # | Test | Kỳ vọng |
|---|---|---|
| 1 | ctor sets Id = DeliveryEvidenceId.Value | single-identity |
| 2 | ctor reject empty MediaKey/OrderId | ArgumentException |
| 3 | repo cross-tenant → null | isolation |
| 4 | repo list by (orderId, stage) | đúng thứ tự CapturedAt |
| 5 | unique (TenantId,OrderId,Stage,MediaKey)? — dedupe retry | không trùng |

### 7.2 Upload + capture API (7)
| # | Test |
|---|---|
| 6 | Shipper upload ảnh → 201 + mediaKey `delivery-evidence/` |
| 7 | Upload >10MB / non-image → 400 |
| 8 | Shipper không phải của task → 403 |
| 9 | Capture endpoint camera lỗi → `{missing:true}` không throw |
| 10 | Capture reuses CameraCaptureService → R2 upload + health mark |
| 11 | Evidence list trả presigned GET, không lộ mediaKey thô? (lộ key cũng OK — quyết D1: trả cả hai) |
| 12 | QR token HMAC sai/hết hạn → 404 |

### 7.3 Transition wiring (3)
| # | Test |
|---|---|
| 13 | MarkPickedUp không có evidence → vẫn transition OK |
| 14 | Có evidence → list trả đúng stage |
| 15 | Customer của order đọc evidence được; user lạ → 403 |

### 7.4 UI (3)
| # | Test |
|---|---|
| 16 | Shipper page render nút chụp theo stage hiện tại |
| 17 | Sau upload → evidence count badge +1 |
| 18 | Packing page có nút "Chụp ảnh đóng gói" khi tenant có camera Purpose=Packing |

---

## 8. Acceptance

- [ ] 18 test xanh.
- [ ] Transition KHÔNG bao giờ bị chặn bởi evidence (camera hỏng/upload lỗi).
- [ ] QR trên app in/tem → scan mở được ảnh trong 15'.
- [ ] Shipper không tải được ảnh của đơn người khác.
- [ ] Ảnh packing từ camera cố định xuất hiện trong list evidence (lab GatewayDirect).

---

## 9. Ràng buộc cứng (user directive 2026-12-03)

### 9.1 Không impact ngược tính năng đang chạy (HARD)

| Nguyên tắc | Cụ thể trong D1 |
|---|---|
| Chỉ **additive** — không sửa hành vi hiện có | `TransitionStatusAsync` chỉ *mở rộng*: kiểm evidence sau transition, **không** đổi signature, không thêm throw, không đổi status flow Assigned→…→Delivered |
| Feature flag default **OFF** | `Delivery:EvidenceEnabled` (config, default `false`) — endpoint trả 503/404 khi tắt, giống `Parking:CameraEnabled`; shipper UI không render nút chụp khi flag off |
| `ParkingCamera.Purpose` | Column mới **default `Parking`=0** — mọi camera hiện có không đổi hành vi; admin UI lọc theo Purpose, parking list không lẫn packing |
| Shipper UI hiện có | Thêm nút chụp **bên cạnh** nút transition — không thay đổi flow/label/logic nút cũ |
| Migration | Chỉ CREATE TABLE + ALTER ADD COLUMN có default — **0 DROP, 0 đổi column cũ** |
| Regression gate | Full Core.Tests + ShopERP.Tests phải giữ xanh; test cũ nào đỏ do thay đổi này = revert hoặc sửa thiết kế, **không sửa test cũ** trừ khi behavior change đã duyệt |

### 9.2 TDD nghiêm chỉnh (HARD)

1. **RED trước**: viết test fail chạy được chứng minh lỗi đúng (không phải compile lỗi).
2. **GREEN tối thiểu**: implement vừa đủ pass — không viết thừa.
3. **REFACTOR sau green**, không refactor khi đang đỏ.
4. Không commit khi có test đỏ; mỗi test pin 1 invariant trong card §7.
5. Integration test bắt buộc với `VanAnDbContextTestFactory` (thật), không mock EF.

## 10. Rủi ro

| Rủi ro | Giảm thiểu |
|---|---|
| Shipper quên chụp | UI đặt nút chụp ngay nút transition; optional — không block |
| QR lộ ra public | HMAC TTL 15' + chỉ ảnh (không kèm thông tin khách) |
| R2 chi phí | Ảnh JPEG ~300KB × 3/đơn — nhỏ; retention 90d job sau |
| Packing camera = ParkingCamera reuse | Purpose field tách; query admin UI lọc theo Purpose |
