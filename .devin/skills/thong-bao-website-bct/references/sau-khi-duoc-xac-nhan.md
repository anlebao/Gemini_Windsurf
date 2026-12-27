# Sau khi hồ sơ được xác nhận

## Lấy logo và mã nhúng

Mở hồ sơ (Tùy chọn → Xem chi tiết). Mục "Thông tin xác nhận & Liên kết công khai" có:
- Logo đã xác nhận, nút tải logo.
- Đường dẫn tra cứu công khai dạng `https://online.gov.vn/nen-tang/<mã hồ sơ>`.
- Mã nhúng HTML, dạng:

```html
<a href="https://online.gov.vn/nen-tang/<mã hồ sơ>" target="_blank" title="Đã xác nhận với Bộ Công Thương"><img src="https://fileserver.online.gov.vn/uploads/Resources/iconxacnhan/DaThongBao.png" alt="Đã xác nhận" style="height:44px;" /></a>
```

Lấy đúng mã trong hồ sơ của người dùng, không tự ghép mã hồ sơ.

## Gắn vào website

- Đặt ở chân trang chung để mọi trang đều có.
- Giữ link tới trang tra cứu công khai; thêm `rel="noopener noreferrer"` cho link mở tab mới.
- Có thể lưu link và ảnh vào file cấu hình người bán cùng chỗ với thông tin chân trang.
- Nếu website có Content-Security-Policy với `img-src`, thêm `https://fileserver.online.gov.vn`.
- Deploy rồi mở trang thật kiểm tra logo hiện và bấm vào ra đúng hồ sơ. Ảnh chụp trên bản chạy local không chứng minh web thật đã có logo.

Ví dụ React (dhigh.net):

```jsx
export const MOIT_BADGE = {
  href: 'https://online.gov.vn/nen-tang/<mã hồ sơ>',
  img: 'https://fileserver.online.gov.vn/uploads/Resources/iconxacnhan/DaThongBao.png',
};

<a className="footer-moit" href={MOIT_BADGE.href} target="_blank" rel="noopener noreferrer" title="Đã xác nhận với Bộ Công Thương">
  <img src={MOIT_BADGE.img} alt="Đã thông báo Bộ Công Thương" height="44" />
</a>
```

## Mở bán

Bật lại chức năng mua hàng đã khoá trong lúc chờ duyệt.

## Duy trì

- Khi đổi thông tin đã khai (giá, chính sách, tài khoản thanh toán, hosting, địa chỉ, chủ sở hữu, tên miền), cập nhật trên online.gov.vn bằng "Chỉnh sửa hồ sơ". Hệ thống nhắc thời hạn 20 ngày làm việc.
- Sửa chính sách trên web thì tạo lại PDF tương ứng khi cập nhật hồ sơ.
- Ngừng hoạt động thì dùng "Đề nghị chấm dứt" (người dùng tự bấm).
