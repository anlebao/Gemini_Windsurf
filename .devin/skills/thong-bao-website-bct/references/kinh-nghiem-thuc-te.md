# Kinh nghiệm thực tế: dhigh.net (DreamHigh Voice)

dhigh.net là website chuyển văn bản tiếng Việt thành giọng nói, bán gói credit trả trước, thanh toán chuyển khoản/VietQR. Chủ sở hữu là cá nhân kinh doanh ở Nghệ An. Phần lớn code được viết cùng AI.

## Dòng thời gian

| Thời điểm | Việc |
|---|---|
| 10/12/2026 | Soạn nội dung từ code website, sửa trang Giới thiệu ghi ngày chính thức hoạt động 19/12/2026, điền form lần đầu |
| 11/12/2026 | Kiểm tra tài khoản dichvucong (gặp lỗi "word <"), điền lại form với hosting "Khác: CloudFly", người dùng gửi duyệt |
| Trước 15/12/2026 | Hồ sơ chuyển "Cần bổ sung thông tin" |
| 15/12/2026 | Bổ sung website, deploy, tạo lại 8 PDF, thay vào hồ sơ, lưu, người dùng gửi lại |
| 17/12/2026 | "Đã xác nhận", có logo và mã nhúng |
| 19/12/2026 | Ngày website chính thức hoạt động đã khai |

Danh sách hồ sơ trên online.gov.vn ghi "Ngày gửi gần nhất: 10/12/2026". Mốc chính xác của từng lần gửi xem ở tab "Lịch sử xử lý" của hồ sơ.

Tổng thời gian: khoảng một tuần, gồm một lần bổ sung. Khi ở trạng thái bổ sung, hệ thống cho còn 80 ngày.

## Sở yêu cầu bổ sung gì

Website phải tự hiển thị:
1. Chủ sở hữu, người đại diện, địa chỉ, số điện thoại, mã số thuế.
2. Chính sách bảo mật, bảo hành, giao nhận và thanh toán, đổi trả.
3. Sản phẩm, dịch vụ và giá cả chi tiết.

Đã làm: đưa thông tin người bán vào chân trang mọi trang và thêm mục "Thông tin người bán" ở mỗi trang chính sách; thêm các trang /pricing, /payment-policy, /delivery-policy, /warranty-policy; đổi trang hoàn tiền thành "Đổi trả và hoàn tiền" (/refund-policy); tạo lại 8 PDF từ các trang mới.

## Những điều rút ra

- Chuẩn bị website kỹ trước khi nộp tiết kiệm nhiều thời gian nhất. Lần đầu bị trả là vì website, không phải vì form.
- Lộ trình gọn (PDF chụp từ web, không Quyết định ban hành, không ký số) đã được duyệt cho cá nhân ở Nghệ An.
- Lưu nháp sớm. Lần đầu tải lại trang làm mất toàn bộ dữ liệu đã điền.
- Form hosting không có nhà cung cấp nhỏ; "Khác" kèm tên là đủ.
- Trong lúc chờ duyệt, trang giá hiển thị "Đang bảo trì" và có công tắc mở bán trong trang quản trị, nên khi được duyệt không phải sửa code.
- Khi gắn logo, commit logo phải thực sự lên bản production. Một lần PR đã merge trước khi commit logo được đẩy lên, nên web thật chưa có logo dù đã "xong" ở local.
