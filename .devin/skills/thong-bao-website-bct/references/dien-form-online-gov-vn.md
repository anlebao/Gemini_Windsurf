# Tài khoản, form và file đính kèm trên online.gov.vn

## Tài khoản

1. Đăng nhập https://dichvucong.moit.gov.vn bằng VNeID hoặc tài khoản.
2. Hồ sơ người dùng phải đủ các ô. Với cá nhân: loại hình CÁ NHÂN, họ tên, ngày sinh, số CCCD, file ảnh CCCD, địa chỉ, tỉnh/thành, điện thoại, email.
3. Đăng ký dịch vụ "Thủ tục thông báo, đăng ký TMĐT", chờ trạng thái "Đã duyệt".
4. Đăng nhập https://online.gov.vn. Đăng nhập ở dichvucong không tự đăng nhập luôn online.gov.vn.

Lỗi đã gặp:
- Dashboard dichvucong hiện "Thông tin hồ sơ Doanh nghiệp gửi tới DVC bị lỗi: word <". Đây là lỗi trao đổi dữ liệu giữa hai hệ thống, không phải do khai thiếu. Bấm "Lưu thông tin" để gửi lại; nếu còn lỗi thì gọi 024 22205395 hoặc email hotro@moit.gov.vn, kèm mã số thuế và nguyên văn lỗi.
- Khi đăng nhập online.gov.vn hiện thông báo "Thay đổi thông tin doanh nghiệp", nhắc sửa hồ sơ cũ trong 20 ngày làm việc. Nếu chưa có hồ sơ nào được duyệt thì chỉ cần bấm "Xác nhận".

## Mở form

Menu "Nền tảng TMĐT kinh doanh trực tiếp có đặt hàng trực tuyến", mục "1. Tạo hồ sơ mới". Đường dẫn trực tiếp: https://online.gov.vn/QLPlatform/create?type=NTThongBaoKD

Hồ sơ do Sở Công Thương tỉnh nơi người bán đăng ký xử lý. Trang danh sách hồ sơ có ghi hotline và email của Sở.

## Nội dung các ô

| Ô | Cách điền |
|---|---|
| Người chịu trách nhiệm hoạt động TMĐT | Nếu trùng người đại diện thì tích "Trùng thông tin người đại diện pháp luật" |
| Logo nền tảng, logo website | Logo thương hiệu, file ảnh vuông rõ nét |
| Hình thức hoạt động | Website, ứng dụng, hoặc cả hai |
| Địa chỉ website | Chỉ tên miền, ví dụ `ten-mien.vn`, không có `https://` |
| Chủ sở hữu tên miền | Đúng tên đứng tên tên miền |
| Đơn vị cung cấp hosting | Chọn trong danh sách. Không có thì chọn "Khác" và gõ tên vào ô "Đơn vị cung cấp hosting khác" (dhigh.net ghi "CloudFly (cloudfly.vn)") |
| Loại dịch vụ / ngành hàng | Chọn nhóm gần nhất (dịch vụ trực tuyến, phần mềm dùng "Dịch vụ Công nghệ thông tin") |
| Ngôn ngữ | Ngôn ngữ của website |
| 7 ô chính sách | Tóm tắt đúng nội dung các trang trên web, kèm đường dẫn. Mẫu có sẵn ở `assets/templates/tom-tat-7-muc-ke-khai.txt` (viết cho doanh nghiệp, sửa lại cho cá nhân) |
| Cam kết | Thường hệ thống điền sẵn câu mẫu, giữ nguyên |

## File đính kèm (8 dòng, mỗi dòng một file PDF)

| Dòng | Tên trên form | Lộ trình gọn: trang web chụp vào | Lộ trình đầy đủ: file từ build-dossier-pdfs |
|---|---|---|---|
| 1 | Chính sách bảo mật | Trang bảo mật | 01 |
| 2 | Tiếp nhận và giải quyết phản ánh, khiếu nại | Trang khiếu nại và hỗ trợ | 02 |
| 3 | Chính sách giá | Trang sản phẩm, dịch vụ và bảng giá | 03 |
| 4 | Chính sách thanh toán | Trang thanh toán | 04 |
| 5 | Điều kiện, hạn chế cung cấp hàng hoá dịch vụ | Trang điều khoản sử dụng | 05 gộp 05+08+09 |
| 6 | Giao hàng, đổi trả / cung cấp dịch vụ, chấm dứt, hoàn tiền | Gộp trang giao nhận, bảo hành, đổi trả và hoàn tiền | 06 |
| 7 | Hình thức hỗ trợ trực tuyến | Trang hỗ trợ | 07 |
| 8 | Tài liệu khác | Trang giới thiệu có thông tin người bán | 08 gộp Tờ khai + Quyết định + 08 + 09 |

Phần 1 của form có thể đã có sẵn một file do hệ thống lấy từ tài khoản (dạng `2026xxxxxxxxxx_bct.pdf`). Form không cho sửa file này, để nguyên.

## Gửi

1. Bấm "Lưu nháp" khi đã điền xong một phần, để không mất dữ liệu.
2. Người dùng đọc lại toàn bộ, nhất là 7 ô chính sách, giá, số tài khoản, số điện thoại.
3. Người dùng tự bấm "Lưu & Gửi duyệt". Hồ sơ Thông báo không bắt buộc ký số khi tải lên; hồ sơ Đăng ký sàn trung gian thì bắt buộc PDF đã ký số.

Danh sách hồ sơ có thể còn bản "Tạm lưu" cũ từ các lần thử. Nên xoá cho đỡ nhầm, nhưng để người dùng tự xoá.

## Khi tự động hoá trình duyệt (cho agent)

Rút ra từ lần điền form dhigh.net bằng tiện ích trình duyệt:
- Form viết bằng React và thư viện Ant Design. Gõ phím mô phỏng thường không cập nhật state; đặt giá trị qua native value setter rồi phát sự kiện `input` và `blur`. Ô chọn (select) mở bằng sự kiện `mousedown` rồi bấm vào lựa chọn.
- Tải file từng cái một, chờ khoảng 4 giây giữa các lần, vì tải liên tiếp nhanh có thể ghi đè nhau. Tham chiếu phần tử thay đổi sau mỗi lần render lại, nên tìm lại trước mỗi lần tải.
- File để tải lên phải nằm ở thư mục bền (không phải thư mục tạm có thể bị dọn).
- Kiểm tra lại toàn bộ trên trang sau khi điền: đủ 8/8 file, đủ ô bắt buộc, rồi mới báo xong.
- Nếu tab bị đưa về trang đăng nhập, dừng lại và nhờ người dùng đăng nhập; đừng thử đăng nhập.
