# TASK CARD RB1 — KHÁM PHÁ: RESOURCE-BASED BOOKING (PHÒNG KARAOKE + HOTEL)

> Status: 🔍 EXPLORATION — card khám phá, CHƯA vào IMPLEMENT. Tạo 2026-12-16.
> Câu hỏi gốc (user): "khi khách booking phòng karaoke, room hotel thì họ có chọn slot đang trống không? có tính năng này chưa?"
> Trả lời đã xác minh trong code: chọn **khung giờ trống CÓ**, chọn **phòng/tài nguyên vật lý cụ thể CHƯA CÓ**.

## 0. HIỆN TRẠNG (đã verify — đừng khảo sát lại)

**Booking module hiện tại model resource = staff × time:**
- `Booking` (1_Shared/Domain.cs ~8165): `OfferingId` snapshot + `StaffId` (0..1, nullable) + `StartAt/EndAt` — KHÔNG có RoomId/ResourceId.
- `IAvailabilityService` (3_CoreHub/Services/Booking/): `AvailableSlot(StartAt, EndAt, StaffId, StaffName)` — availability = staff active ∧ skill match ∧ working interval ∧ không break/leave ∧ không booking conflict. Slot step 30 phút, same-day (`DateOnly`).
- Conflict guard: `ValidateSlotAsync` + `FindConflictAsync` (PG `SELECT FOR UPDATE`) + unique index `BookingStaffSlot` filtered. Message thân thiện "Khung giờ này vừa có người đặt".
- Flow khách (KhachLink): Offering → `BookingTime.razor` (chỉ hiển thị slot trống) → optional chọn staff "Bất kỳ ai" → Note → Confirm.
- Booking sống ở **Gateway/PG** (PublicBookingController → BookingService). ShopERP chỉ có entry point/queue hiển thị.

**VenueSlot (VS2, đã merge-ready trên feature/venue-slots):**
- Entity SQLite-only ở ShopERP: `Code`/`Label`/`Tier`/active, phục vụ POS dine-in + status board + đổi bàn (VS3).
- **Chưa nối Booking** — 2 thế giới tách biệt (PG vs SQLite).

## 1. KHOẢNG TRỐNG THEO NGÀNH

| Ngành | Nhu cầu booking | Khớp model hiện tại? |
|---|---|---|
| Nail/barber/massage/spa | ghế = nhân viên phục vụ, khung giờ | ✅ Đúng chuẩn — resource là staff |
| Karaoke | book **phòng** (P1 VIP, P2 thường...) theo khung giờ; nhân viên phục vụ không phải resource ràng | ⚠️ Workaround: tạo mỗi phòng = 1 "staff" ảo — chạy được nhưng sai semantic (hiển thị tên phòng trong ô "nhân viên", availability matrix staff) |
| Cafe/nhà hàng đặt bàn trước | book **bàn** trước giờ đến | ⚠️ Tương tự karaoke — chưa có |
| **Hotel/homestay** | book **phòng theo ĐÊM** (check-in/out nhiều ngày), giá theo đêm, phòng loại → phòng cụ thể | ❌ Không khớp — model khung-giờ-trong-ngày (`DateOnly`, step 30 phút), không có overnight/multi-day, không có housekeeping status |

## 2. HAI CÂU HỎI KHÁM PHÁ RIÊNG — ĐỪNG GỘP

**RB1-A: Resource booking theo giờ (karaoke, bàn ăn đặt trước)** — mở rộng Booking hiện có.
**RB1-B: Stay booking theo đêm (hotel)** — khác lifecycle hẳn, nhiều khả năng là module mới.

## 3. RB1-A: PHÒNG KARAOKE / BÀN ĐẶT TRƯỚC — OPTIONS

**Option A1 — Generic resource dimension trên Booking (đề xuất khám phá chính):**
- Entity mới `BookingResource` phía PG (CoreHub): `Code/Label/Type/Tier/IsActive` — tương tự VenueSlot nhưng lên PG vì Booking ở đó.
- `Booking.ResourceId` (nullable) — resource OR staff OR cả hai tùy offering config.
- `BookingOffering.ResourceMode`: `StaffOnly` (default, giữ nguyên) | `ResourceOnly` | `StaffAndResource`.
- Availability engine mở rộng: `AvailableSlot` + `ResourceId`; conflict key `(resource, time)` thay `(staff, time)`; unique index mới.
- UI: `BookingTime` chọn phòng trước/sau giờ; admin availability matrix theo resource.
- Effort ước tính: **M+** — đụng availability core + create path + 2 UI + conflict index + migration PG.

**Option A2 — Promote VenueSlot lên PG làm resource luôn:**
- Tránh entity trùng nghĩa (VenueSlot SQLite vs BookingResource PG). Nhưng VenueSlot là edge-local ops state (POS), còn resource booking cần ở PG — sync 2 chiều phức tạp.
- Trade-off cần đánh giá: có thể VenueSlot chỉ là projection của BookingResource về edge (PG → SQLite sync qua outbox — đã có kênh sẵn).
- Effort: **M+** giống A1 nhưng thêm sync VenueSlot ↔ resource.

**Option A3 — Workaround "staff ảo = phòng" chính thức hóa:**
- Không đụng Domain: khai báo staff "Phòng VIP 1"...; tenant tự hiểu.
- Chi phí ~0 nhưng sai semantic, báo cáo nhân viên bị bẩn, không tier/VIP, không kết nối board `/pos/tables`.

**Karaoke đặc thù cần note thêm:** billing thường là **metered** (giờ vào → giờ ra thực tế × đơn giá phòng), không phải duration cố định của offering → nếu yêu cầu này thật thì đó là session billing (liên quan P3 đã defer trong card VS2), KHÔNG phải booking-duration.

## 4. RB1-B: HOTEL — KHÁC BIỆT CẤU TRÚC

Khác biệt so với slot model, đây là lý do nên tách module:
- Đơn vị booking = **đêm** (check-in date → check-out date), không phải giờ.
- Phòng có **loại phòng** (Standard/Deluxe) → gán phòng cụ thể lúc check-in; overbooking policy.
- Lifecycle: Reserved → CheckedIn → CheckedOut + **housekeeping** (dirty/cleaning/inspected) — không có trong Booking state machine hiện tại.
- Giá theo đêm × số đêm, có thể seasonal rate; không snapshot-duration của offering.
- Effort nếu làm: **L** — module `StayReservation` riêng (entity Room + RoomType + StayReservation + housekeeping), tái dùng được: deposit/payment plumbing của Booking, idempotency guard, public code pattern.

## 5. QUYẾT ĐỊNH CẦN CHỐT TRƯỚC KHI IMPLEMENT (Gate 5 nếu đụng Domain)

- **Q1:** Resource có tồn tại song song với Staff không? (karaoke phòng vẫn có nhân viên phục vụ — `StaffAndResource` mode?)
- **Q2:** Resource entity mới trên PG (`BookingResource`) hay promote `VenueSlot`? Nếu resource PG → VenueSlot SQLite có nên trở thành replica/projection?
- **Q3:** Check-in tạo Order như thế nào — booking karaoke check-in → mở order trên `/pos/tables` board luôn? (nối RB1 ↔ VenueSlot thật sự)
- **Q4:** Hotel có trong scope roadmap không hay chỉ karaoke/bàn? (quyết định split RB1-B thành card riêng)
- **Q5:** Metered karaoke billing (tính theo giờ thực dùng) có phải yêu cầu ngay không — nếu có, phải scope session billing, không phải booking.

## 6. KHẢO SÁT BỔ SUNG KHI VÀO ANALYZE

- `BookingService.CreateAsync` + `FindConflictAsync` — điểm cắm resource conflict.
- `PublicBookingController` create command — thêm `ResourceId` vào contract (T5: list consumers — KhachLink `BookingModels.cs`, `BookingPublicHttpService`).
- `AppointmentOffering` — thêm `ResourceMode`.
- Check `VenueSlot` entity có thể reuse được phần nào cho `BookingResource` (Code/Label/Tier giống hệt).
- Check-in flow: `Booking.CheckedInAt` đã có — nối sang `Order.SlotCode`/VenueSlot occupy.

## 7. KHUYẾN NGHỊ SƠ BỘ (đổi được khi khám phá xong)

1. **RB1-A karaoke/bàn đặt trước:** Option A1 — `BookingResource` trên PG + `ResourceMode` trên offering. Bước đầu chỉ `ResourceOnly` (karaoke thuần), `StaffAndResource` phase sau.
2. **VenueSlot:** giữ SQLite ops-state; nếu A1 đi tiếp, đánh giá sync resource PG→edge thay vì 2 registry.
3. **RB1-B hotel:** card riêng, module mới — KHÔNG ép vào Booking slot-model.
4. **Metered billing:** tách scope, không vào RB1-A MVP.

## 8. ACCEPTANCE (cho phase khám phá)

- [ ] Câu trả lời có evidence cho Q1–Q5 (survey user + code)
- [ ] Ước lượng effort cuối cho A1/A2/A3 + hotel module
- [ ] Quyết định entity + nơi đặt (PG/SQLite/both) được chốt → lập task card IMPLEMENT riêng
