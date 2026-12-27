# Hướng dẫn Hồ sơ Đăng ký Sàn TMĐT Trung gian (Tích đỏ - Mẫu 02 & Đề án 05)

> Nguồn: dự án vbc-official/vn-tmdt-compliance (MIT). Các số điều luật do tác giả gốc trích, chưa được đối chiếu với văn bản chính thức.

## 1. Quy định kỹ thuật trên cổng `online.gov.vn`
- **Bắt buộc ký số PDF trước khi tải lên:** Hệ thống bật kiểm tra chữ ký số (`[100103] File PDF yêu cầu phải có chữ ký số nhưng chưa được ký`). Dùng USB Token doanh nghiệp ký số các file PDF trước khi upload.
- **06 dòng tài liệu (mỗi dòng 1 file PDF <= 15MB):**
  1. Tờ khai **Mẫu số 02** Phụ lục II NĐ 248/2026/NĐ-CP.
  2. Giấy phép/chứng nhận ngành nghề kinh doanh có điều kiện (nếu có) / ĐKKD.
  3. **Đề án hoạt động TMĐT** theo Điều 30 và **Mẫu số 05** Phụ lục II NĐ 248/2026/NĐ-CP.
  4. Quy chế livestream bán hàng (chỉ nộp nếu có livestream).
  5. **Hợp đồng điện tử mẫu** giữa chủ quản nền tảng và người bán (nếu giữ tiền người bán: phải có điều khoản giữ tiền, đối soát, thanh toán, rút tiền và chứng thực hợp đồng điện tử làm chứng cứ).
  6. **Tài liệu khác** (gộp Quyết định ban hành, Quy chế hoạt động, Quy trình giữ tiền kèm ảnh giao diện, Phương án xác thực điện tử 2027, và các hợp đồng đối tác đã ký).

## 2. Yêu cầu trọng tâm của Cục TMĐT trong Đề án Mẫu số 05
- **Mục II.2.1b (Tài khoản thử nghiệm):** Cấp đủ URL + tài khoản cho: (1) Quản trị hệ thống (**tạo vai trò chỉ xem `audit` khóa mọi thao tác ghi**), (2) Người bán (theo thông tin Cục yêu cầu nếu có), (3) Người mua, (4) Bên dịch vụ hỗ trợ (mô tả API/Webhook nếu không có cổng riêng).
- **Mục II.2.2 & II.2.3 (Ảnh chụp quy trình):** Trang chủ, danh mục, chi tiết sản phẩm, giỏ hàng, thanh toán, đăng ký người mua/người bán (có checkbox đồng ý), kênh người bán, tiếp thị liên kết (nếu có), trang quản trị duyệt/xử lý vi phạm/tranh chấp.
- **Mục II.3d (ATTT Cấp độ 03 & Ảnh CSDL):** Mô tả kiến trúc, luồng dữ liệu, mã hóa mật khẩu (`bcryptjs`/`SHA`) & CCCD (`AES-256-GCM`), **kèm ảnh chụp CSDL hiển thị cột mật khẩu đã mã hóa**, và hồ sơ/đề xuất cấp độ ATTT cấp độ 03 theo Nghị định `331/2026/NĐ-CP`.
- **Mục II.3đ-e:** Hạ tầng lưu trữ trực tuyến thông tin hàng hóa `>= 01 năm`, hợp đồng `>= 03 năm`.
- **Giữ tiền người bán (Khoản 2 Điều 26 NĐ 248):** Bổ sung bản chụp **hợp đồng thật đã ký** với đơn vị thanh toán, hosting/VPS, logistics và tổ chức chứng thực hợp đồng điện tử (CeCA).
- **Xác thực điện tử người bán từ 01/01/2027 (Khoản 2 Điều 52 NĐ 248):** Xây dựng lộ trình kết nối **VNeID v4.0** (Trung tâm RAR - Bộ Công an).
- **Công bố công khai trên màn hình chính (Điều 4-16 NĐ 248):** Đủ 13 nhóm thông tin/chính sách ở chân trang và trang chủ.
