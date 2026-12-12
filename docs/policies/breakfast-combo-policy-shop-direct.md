# CHÍNH SÁCH VẬN HÀNH GÓI COMBO KHÁCH QUEN
## Mô hình A — Chủ quán bán trực tiếp cho khách hàng

> **Phiên bản:** 1.0 — ban hành ngày 2026-12-12
> **Áp dụng cho:** chủ quán/nhân viên quầy (bên bán) và khách mua gói combo (bên mua)
> **Nền tảng:** hệ thống Vạn An (ShopERP + KhachLink). Văn bản này mô tả quy tắc
> vận hành khớp với hành vi thực tế của hệ thống hiện tại.

---

## ĐIỀU 1 — ĐỊNH NGHĨA

| Thuật ngữ | Nghĩa |
|---|---|
| **Gói combo** | N suất của một món cụ thể, bán trả trước một lần với giá gói (thường thấp hơn tổng giá lẻ) |
| **Thẻ combo** | Quyền nhận N suất tại quán, thể hiện bằng **mã thẻ** (dạng link + mã QR) |
| **Suất** | Một đơn vị món trong gói; mỗi lần nhận trừ 1 suất |
| **Mã thẻ / accessCode** | Chuỗi ký tự bí mật đi kèm QR — **ai giữ mã thì dùng được** (bearer) |
| **Trang tra thẻ** | Trang công khai `/combo/{mã}` xem số dư, hạn dùng, lịch sử nhận |

---

## ĐIỀU 2 — NGUYÊN TẮC CHUNG

1. Combo là **trả trước toàn bộ** — khách thanh toán một lần cho cả gói, sau đó
   nhận dần từng suất trong thời hạn hiệu lực.
2. Thẻ là **chứng từ bearer**: hệ thống trừ suất cho người xuất trình mã hợp lệ,
   không kiểm tra danh tính. Việc giữ bí mật mã thẻ là trách nhiệm của người
   đang giữ thẻ.
3. Thẻ chỉ dùng tại **quán đã bán gói** — không dùng chéo sang cửa hàng khác
   trên nền tảng.
4. Mọi lượt giao/hoàn suất đều được hệ thống ghi log không xóa được — là căn cứ
   đối chiếu khi có tranh chấp.

---

## ĐIỀU 3 — QUYỀN VÀ NGHĨA VỤ CỦA CHỦ QUÁN

**Chủ quán có quyền:**

1. Tự quyết nội dung gói: món, số suất, giá gói, số lượng gói bán ra, hạn dùng.
2. Ngừng bán/ẩn gói bất kỳ lúc — thẻ đã bán trước đó **không bị ảnh hưởng**.
3. Khóa thẻ khi khách báo mất hoặc phát hiện gian lận, kèm ghi chú vào sổ.
4. Từ chối giao suất cho thẻ không hợp lệ: mã sai, thẻ khóa, hết suất, hết hạn,
   hoặc thẻ chờ thanh toán.

**Chủ quán có nghĩa vụ:**

1. Công bố **trung thực và đầy đủ** trước khi bán: món, số suất, giá, hạn dùng,
   điều kiện sử dụng — bằng thông tin trên trang mua và/hoặc bảng tại quầy.
2. Không sửa đổi điều khoản gói đã có khách mua (hệ thống tự chặn sửa — chủ
   quán tuân thủ nguyên tắc này cả trong giao tiếp ngoài hệ thống).
3. Giao đúng suất đã trừ — mỗi lần bấm "Giao 1 suất" phải phục vụ đúng món/suất
   trong gói; đơn giao suất giá 0đ xuất hiện trên hệ thống như order thường.
4. Thao tác trung thực: chỉ trừ suất khi thực giao; nếu trừ nhầm phải bấm
   "Hoàn lượt vừa rồi" ngay tại quầy (hệ thống chỉ cho hoàn lượt mới nhất
   trong phiên — quá phiên phải đối chiếu log và xử lý bằng bù suất).
5. Xử lý báo mất trong ngày làm việc: khóa mã cũ → cấp mã mới cho đúng chủ thẻ.
6. Bảo mật dữ liệu khách: tên + SĐT chỉ dùng để tra cứu thẻ, không dùng cho
   mục đích khác khi chưa có đồng ý.

---

## ĐIỀU 4 — QUYỀN VÀ NGHĨA VỤ CỦA KHÁCH

**Khách có quyền:**

1. Nhận đủ số suất đã mua trong thời hạn hiệu lực, đúng món ghi trên gói.
2. Tự tra số dư, hạn dùng, lịch sử nhận bất kỳ lúc qua trang `/combo/{mã}` —
   trang này không lộ SĐT/thông tin cá nhân.
3. Chuyển giao thẻ cho người khác dùng bằng cách đưa mã/QR (thẻ bearer).
4. Báo mất thẻ và yêu cầu khóa mã cũ — cấp mã mới giữ nguyên số dư.
5. Khiếu nại khi nghi trừ sai: yêu cầu đối chiếu log lượt giao tại quán.

**Khách có nghĩa vụ:**

1. **Giữ mã thẻ/QR cẩn thận** — ai có mã dùng được. Mất mã do lộ mã là rủi ro
   của khách cho tới khi báo mất được khóa.
2. Dùng thẻ **trong thời hạn hiệu lực** — suất còn lại sau hạn dùng tự hết hạn,
   không gia hạn, không quy đổi.
3. Kiểm tra số dư ngay sau mỗi lần nhận suất; phản ánh sai lệch **trong ngày**.
4. Khi báo mất: cung cấp tên + SĐT đã đăng ký để quán xác minh chủ thẻ.

---

## ĐIỀU 5 — GIÁ BÁN VÀ THANH TOÁN

1. Giá gói niêm yết tại trang mua — **chốt theo thời điểm khách thanh toán**.
   Chủ quán đổi giá cho gói mới không ảnh hưởng gói đã bán.
2. Thanh toán qua QR VietQR chuyển khoản. Thẻ chỉ **kích hoạt sau khi tiền
   được xác nhận** — tự động qua webhook ngân hàng (nếu quán đã cấu hình) hoặc
   thủ công bởi nhân viên.
3. Đơn đặt nhưng **chưa xác nhận tiền quá 24 giờ** → thẻ chờ tự hủy và giải
   phóng lượt bán — khách không mất gì nhưng phải mua lại.
4. Gói **không tách nhỏ thanh toán**, không trả góp.

---

## ĐIỀU 6 — SỬ DỤNG SUẤT

1. Mỗi lần đến quán: khách xuất trình QR/mã → nhân viên quét/tra → bấm "Giao
   1 suất" → khách nhận món + số dư giảm 1 trên trang tra thẻ.
2. Suất chỉ quy đổi **đúng món trong gói** — không đổi sang món khác, không
   quy thành tiền mặt, không trừ vào món khác.
3. Gói dùng được **cho nhiều người đi cùng** — khách đưa mã cho người đi nhận
   thay; mỗi lần quét trừ 1 suất.
4. Không bắt buộc dùng hết trong 1 lần — suất còn lại giữ đến hết hạn gói.

---

## ĐIỀU 7 — HẠN DÙNG

1. Hạn dùng tính từ lúc thẻ **kích hoạt** (xác nhận thanh toán), không tính từ
   lần nhận suất đầu tiên.
2. Gói không khai báo hạn dùng → không hết hạn (trừ trường hợp chờ thanh toán
   quá 24h ở Điều 5.3).
3. Suất còn lại sau hạn dùng → trạng thái "Hết hạn", **không hoàn tiền, không
   gia hạn** — trừ khi chủ quán tự nguyện thỏa thuận riêng ngoài hệ thống.

---

## ĐIỀU 8 — HOÀN TIỀN, HỦY, ĐỔI

1. **Hệ thống không có cơ chế hoàn tiền tự động.** Mọi hoàn/hủy tiền là thỏa
   thuận trực tiếp giữa chủ quán và khách; sau khi thống nhất, chủ quán khóa
   thẻ để vô hiệu số dư còn lại.
2. Khách đã nhận bất kỳ suất nào → phần đã dùng tính theo giá lẻ hoặc theo
   thỏa thuận khi đàm phán hoàn.
3. Không đổi gói sang gói khác sau khi mua — muốn đổi phải thỏa thuận hủy +
   mua lại.

---

## ĐIỀU 9 — BÁO MẤT, KHÓA, CẤP LẠI

1. Khách báo mất → quán **khóa thẻ** ngay: mã cũ quét vào hiện "Thẻ đã khóa —
   liên hệ quán", không trừ được nữa.
2. **Cấp mã mới**: số dư nguyên vẹn chuyển sang mã mới; mã cũ vô hiệu vĩnh viễn.
3. Xác minh chủ thẻ bằng tên + SĐT đã đăng ký lúc mua; nếu hai bên tranh chấp
   quyền sở hữu, quán tạm khóa thẻ chờ giải quyết.
4. Quán có thể in lại ảnh QR của mã đang hiệu lực cho khách tại quầy.

---

## ĐIỀU 10 — SAI SÓT VÀ ĐỐI CHIẾU

1. Trừ nhầm suất: nhân viên bấm "Hoàn lượt vừa rồi" ngay tại quầy — số dư phục
   hồi và log ghi nhận là hoàn.
2. Sai sót phát hiện sau (khác phiên/khác ngày): đối chiếu log giao tại
   `/pos/combos` → quán bù suất bằng thao tác phù hợp; không chỉnh sửa lịch
   sử.
3. Mọi tranh chấp về số dư giải quyết bằng **log hệ thống** (append-only) +
   trang tra thẻ của khách — hai nguồn độc lập cùng ghi nhận.

---

## ĐIỀU 11 — DỮ LIỆU CÁ NHÂN

1. Hệ thống chỉ thu thập **tên + số điện thoại** khi mua — dùng duy nhất để tra
   cứu thẻ và liên hệ.
2. Trang tra thẻ công khai **không hiển thị** SĐT, địa chỉ hay danh tính khách.
3. Khách có quyền yêu cầu xóa thông tin sau khi thẻ hết hạn/khóa — quán xử lý
   theo quy định bảo vệ dữ liệu hiện hành.

---

## ĐIỀU 12 — GIỚI HẠN HỆ THỐNG (CÔNG KHAI)

- Thẻ chỉ dùng **tại quán đã bán** — 1 gói 1 quán.
- "Quán: Đang mở/Nghỉ" trên trang thẻ phản ánh trạng thái nhận đơn của hệ
  thống, không thay giờ mở cửa thực.
- Trạng thái thẻ: Chờ thanh toán → Đang dùng → Hết suất / Hết hạn / Đã khóa.
- Chủ quán và khách đều có thể tra lịch sử nhận — sự minh bạch hai chiều là
  thiết kế có chủ đích.

---

## ĐIỀU 13 — HIỆU LỰC

1. Chính sách áp dụng cho mọi gói combo tạo từ ngày ban hành.
2. Chủ quán đăng tải chính sách này tại quầy/trang cửa hàng — khách mua gói
   được xem là đã đọc và đồng ý.
3. Tranh chấp vượt ngoài hệ thống giải quyết theo thỏa thuận; không thỏa thuận
   được thì theo pháp luật hiện hành.
