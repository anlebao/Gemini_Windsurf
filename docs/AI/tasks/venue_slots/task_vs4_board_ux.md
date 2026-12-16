# Task VS4 — Venue Slots: Auto-Seed + Board UX

- **Sprint:** venue-slots (branch `feature/venue-slots`, worktree `Gemini_Windsurf-venue-slots`)
- **Status:** IN PROGRESS
- **Depends:** VS1 (SlotCode/VenueType), VS2 (registry + board), VS3 (đổi bàn) — đã merge main
- **Yêu cầu:** user 2026-08 — ① nút auto-seed trên `/settings/slots` (vd 10 thường + 5 VIP) rồi owner tự chỉnh; ② nâng cấp `/pos/tables`: filter (Trống/Chưa TT/Chờ dọn/Đặt trước) + chọn số cột (2/4); card trống click → lên đơn; card đang dùng mặc định zip mode.

## Quyết định

| # | Quyết định | Lý do |
|---|---|---|
| D1 | Seed = "ensure N tồn tại": code `B1..Bn` (thường) + `V1..Vn` (VIP), bỏ qua mã đã có (kể cả inactive) | Idempotent, không đè label owner đã chỉnh; VIP `SortOrder` base 1000 để xếp sau block thường |
| D2 | Filter derive thuần — **Chờ dọn** = đang dùng && mọi đơn mở đã TT; **Đặt trước** = đang dùng && mọi đơn mở status `pending` (QR/đặt trước chưa xác nhận) | Không thêm cột/trạng thái lưu trữ — giữ nguyên D2-VS2 "derive, không lifecycle hook" |
| D3 | Zip mode = trạng thái mặc định của card (chỉ code/badge/số đơn/tổng/phút); toggle "Chi tiết" mở panel đơn + đổi chỗ (UI VS3 giữ nguyên bên trong) | Không cần chế độ zip toggle toàn board — zip là default, expand là opt-in per card |
| D4 | Bàn trống click → `/pos?slot={code}`; `Create.razor` nhận `[SupplyParameterFromQuery] slot` prefill `tableNumber` | Reuse đúng pipeline VS1 — order tạo với SlotCode → board derive ngay |
| D5 | Column chooser: Tự động (auto-fill hiện tại) / 2 / 4 cột — CSS grid class; ≤576px ép 4→2 | Giữ responsive mặc định, user chọn layout cố định khi màn hình lớn |

## Phạm vi

- `VenueSlotService`: `SeedSlotsAsync(normalCount, vipCount, prefixes)` + `VenueSlotStatusDto.HasOnlyPendingOrders` (query thêm `Status`)
- `Settings/VenueSlots.razor`: card "Tạo nhanh" (2 input số lượng, clamp 0–50)
- `POS/Tables.razor`: filter chips (Tất cả/Trống/Chưa TT/Chờ dọn/Đặt trước), column chooser, free card "+ Lên đơn" → `/pos?slot=`, toggle "Chi tiết/Thu gọn"
- `POS/Create.razor`: `SupplyParameterFromQuery slot` → prefill `tableNumber` (không đè giá trị đã nhập)
- Tests: seed create/skip-existing/tenant-isolation + pending-only flag
- Mock `IVenueSlotService` ở `ComponentTestBase` — `Mock<>` object tự implement method mới (T2 không vỡ)

## RV sau deploy (bổ sung checklist venue-slots)

- `/settings/slots` → Tạo nhanh 10/5 → 15 slot xuất hiện; chạy lại → "không có mã mới"
- `/pos/tables`: filter Chờ dọn sau khi đơn TT; Đặt trước với đơn QR pending; đổi 2/4 cột
- Bấm bàn trống → POS mở sẵn mã bàn → tạo đơn → board chuyển Đang dùng
