# Chuẩn bị website trước khi nộp hồ sơ Thông báo

Danh sách chia ba mức:
- **Bắt buộc (đã bị Sở yêu cầu):** dhigh.net bị trả hồ sơ vì thiếu những mục này.
- **Nên có:** bộ mẫu VBC coi là bắt buộc theo cách họ đọc NĐ 248/2026; dhigh.net được duyệt khi chưa có. Làm thêm thì hồ sơ chắc hơn và có lợi cho người mua.
- **Doanh nghiệp:** chỉ áp dụng cho tổ chức có giấy ĐKDN.

## 1. Chân trang (hiện trên mọi trang)

Bắt buộc:
- Tên chủ sở hữu hoặc người đại diện. Cá nhân ghi rõ "cá nhân kinh doanh".
- Mã số thuế.
- Địa chỉ đầy đủ đến xã/phường và tỉnh/thành theo địa giới hiện hành.
- Số điện thoại và email liên hệ.
- Link tới tất cả các trang chính sách ở mục 2.

Doanh nghiệp:
- Tên doanh nghiệp đúng như giấy ĐKDN, số ĐKDN, ngày cấp lần đầu, nơi cấp.
- Tên và chức danh người đại diện theo pháp luật.

Sau khi được duyệt:
- Logo "Đã thông báo" bằng mã nhúng hệ thống cấp. Không gắn trước.

## 2. Các trang cần có (mỗi trang một đường dẫn riêng, trả về HTTP 200)

| Trang | Mức | Nội dung tối thiểu |
|---|---|---|
| Sản phẩm, dịch vụ và bảng giá | Bắt buộc | Mô tả từng sản phẩm/dịch vụ, giá bằng VNĐ, đơn vị tính, giá đã gồm VAT hay chưa, chi phí phát sinh nếu có |
| Chính sách bảo mật | Bắt buộc | Thu thập gì, dùng làm gì, lưu bao lâu, chia sẻ với ai, cách người dùng yêu cầu sửa hoặc xoá dữ liệu |
| Chính sách thanh toán | Bắt buộc | Phương thức, tài khoản nhận tiền, các bước thanh toán, phí, xử lý khi chuyển sai hoặc thiếu |
| Chính sách giao nhận | Bắt buộc | Cách giao (kể cả giao qua mạng), thời gian, phí, khu vực |
| Chính sách bảo hành | Bắt buộc | Cam kết, phạm vi, trường hợp không áp dụng, cách yêu cầu |
| Đổi trả và hoàn tiền | Bắt buộc | Điều kiện, thời hạn, cách hoàn, bao lâu nhận lại tiền |
| Điều khoản sử dụng | Bắt buộc | Điều kiện sử dụng, hạn chế, chấm dứt tài khoản hoặc dịch vụ |
| Tiếp nhận và giải quyết khiếu nại | Bắt buộc | Kênh tiếp nhận, các bước xử lý, thời hạn trả lời |
| Hỗ trợ trực tuyến | Bắt buộc | Điện thoại, email, chat, giờ làm việc |
| Giới thiệu | Bắt buộc | Người bán là ai, thông tin liên hệ, ngày website chính thức hoạt động |
| Quyền và nghĩa vụ của các bên | Nên có | Trang riêng, link ở chân trang |
| Quy trình xoá dữ liệu cá nhân theo từng bước | Nên có | Nằm trong chính sách bảo mật: tiếp nhận, xác minh, xử lý, báo kết quả, kèm thời hạn |
| Bảng thời hạn xử lý khiếu nại theo loại sự cố | Nên có | Nằm trong trang khiếu nại |

Đường dẫn tiếng Anh hay tiếng Việt đều được (dhigh.net dùng /pricing, /privacy-policy…). Điều quan trọng là link từ chân trang mở được và nội dung khớp với form.

## 3. Luồng đặt hàng

- Nên có: người mua xem lại gói, số lượng và tổng tiền trước khi xác nhận.
- Nên có: ô tích "Tôi đồng ý với điều khoản" mặc định chưa tích, có link mở điều khoản, và nút thanh toán bị khoá cho tới khi tích. Bộ VBC cho rằng một dòng chữ kiểu "bấm Đặt hàng là đồng ý" không đủ.
- Nên làm: trong lúc chờ duyệt, tạm khoá mua hàng bằng một công tắc trong trang quản trị, để không phải sửa code khi được duyệt.

## 4. Nhất quán

- Thông tin người bán đặt ở một chỗ trong code (file cấu hình hoặc hằng số), chân trang và mọi trang chính sách đọc từ đó.
- Ngày "chính thức hoạt động" trên trang giới thiệu khớp ngày khai trong form.
- Giá, tài khoản, số điện thoại trên web, trong 8 file PDF và trong 7 ô chính sách của form phải giống nhau.
- Sửa web xong thì tạo lại PDF.
