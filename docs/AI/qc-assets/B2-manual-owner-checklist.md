# B2 Manual Checklist — Owner Journey (người thực hiện: chủ shop demo)

> Mỗi mục là 1 test case QC. Khi thực hiện xin chụp màn hình tại các bước đánh dấu 📸 và ghi nhận bất kỳ điểm nào khác với "Expected".
> Môi trường: ShopERP demo `https://app2-demo.timlathay.com` — tenant **Vạn An Cafe** (`be8afcb1-bdd3-4f24-9147-c1568c90b9b9`).

---

## TC-OWN-1: Đổi cấu hình phụ thu VIP → FixedPerOrder 20.000đ

**Mục tiêu:** verify owner tự đổi được fee config + hệ thống tạo version mới (append-only, không retroactive).

| Bước | Thao tác | Expected |
|---|---|---|
| 1 | Login ShopERP demo bằng tài khoản owner | Vào được dashboard |
| 2 | Vào `/settings/priority` | Thấy config hiện tại: PercentOfOrder 5% (version 1, hiệu lực từ 20/12) 📸 |
| 3 | Đổi sang **FixedPerOrder — 20.000đ** → lưu | Lưu thành công, hiển thị version mới (v2) 📸 |
| 4 | Kiểm tra lại trang config | Config active = 20k/order; version 1 vẫn còn trong lịch sử (append-only — không bị ghi đè) |

**QC sẽ verify server-side sau khi bạn xong:** row version 2 trong `TenantPriorityConfigs` có `ServiceFeeMode=3`, `ServiceFeeFixedVnd=20000`, và row v1 đã đóng `EffectiveTo` (không bị UPDATE giá trị gốc — no retroactive).

---

## TC-OWN-2: Flag nhân viên VIP (phân luồng PR-D)

**Mục tiêu:** verify owner quản lý được danh sách nhân viên VIP — đây là bước bắt buộc trước khi inbox hoạt động.

| Bước | Thao tác | Expected |
|---|---|---|
| 1 | Vào `/admin/users` | Thấy danh sách nhân viên, mỗi người có nút/toggle **VIP** 📸 |
| 2 | Bật cờ VIP cho **ít nhất 1 nhân viên role Staff** (gợi ý: cả 2 staff đang có trong hệ thống để test linh hoạt) | Toggle đổi trạng thái rõ ràng, không lỗi 📸 |
| 3 | (Optional — test toggle ngược) Tắt cờ 1 người rồi bật lại | Hoạt động mượt, không cần refresh |

**QC sẽ verify server-side:** `VipStaffAssignments` trong SQLite có row active đúng StaffUserId; khi toggle tắt → `IsDeleted=1` (soft-delete, không mất audit).

**⚠️ Lưu ý quan trọng khi test:** hãy để ý xem UI có giải thích rõ ý nghĩa cờ VIP không — nếu owner mới nhìn không hiểu cờ này làm gì thì đó là **design friction** cần ghi nhận (guide §4.5 đã viết nhưng UI phải tự nói được phần nào).

---

## TC-OWN-3: Kiểm tra nhanh owner thấy inbox

| Bước | Thao tác | Expected |
|---|---|---|
| 1 | Vào `/priority/inbox` bằng tài khoản owner | Trang load OK (rỗng vì chưa có khách check-in — đúng, không phải lỗi) 📸 |
| 2 | Để ý có nút/dropdown assign không | Owner thấy đầy đủ điều khiển quản lý kể cả khi chưa có phiên |

---

## Sau khi xong 3 mục trên

Báo lại trong chat: **"B2 manual xong"** + ảnh chụp (hoặc mô tả bất thường nếu có). QC sẽ:
1. Verify server-side đối chiếu (DB checks)
2. Tạo khách test A (opt-in sẵn) nếu chưa có — cần thêm thao tác của bạn hoặc dùng dev-token
3. Đóng B2, xếp lịch phiên B3 (spine 2 người) + B4 (giao dịch Tingee 50k thật)

---

## Phụ lục — QR in thử tại bàn

File PNG sẵn in: `docs/AI/qc-assets/qr-checkin-vanancafe.png`
Encode URL: `https://priority-demo.timlathay.com/priority/checkin/be8afcb1-bdd3-4f24-9147-c1568c90b9b9`

In khổ nhỏ (~5x5cm) dán thử 1 bàn là đủ cho B6. Khi quét bằng điện thoại:
- Đã login KhachLink → check-in tự động 0 chạm
- Chưa login → qua màn login xong tự quay lại check-in (returnUrl)
