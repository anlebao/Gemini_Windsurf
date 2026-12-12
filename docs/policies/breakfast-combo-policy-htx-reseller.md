# CHÍNH SÁCH VẬN HÀNH GÓI COMBO QUA HỢP TÁC XÃ
## Mô hình B — HTX mua sỉ từ quán, bán lẻ cho người mua (hưởng chênh lệch)

> **Phiên bản:** 1.0 — ban hành ngày 2026-12-12
> **Áp dụng cho:** hợp tác xã/bên mua sỉ (HTX), chủ quán (bên cung cấp suất),
> và người mua cuối (bên dùng suất)
> **Nền tảng:** hệ thống Vạn An (ShopERP + KhachLink). Văn bản này mô tả quy
> tắc vận hành khớp với hành vi thực tế của hệ thống hiện tại — **hệ thống chỉ
> có 2 vai kỹ thuật (quán và người mua)**; vai "HTX bán lẻ" là mô hình kinh
> doanh được tổ chức bằng chính sách này.

---

## ĐIỀU 1 — MÔ HÌNH VÀ CÁC BÊN

```
        Quan hệ B2B (thỏa thuận)              Quan hệ B2C
┌──────────┐   HTX mua gói theo giá sỉ   ┌──────────┐   bán mã thẻ giá lẻ   ┌──────────┐
│ CHỦ QUÁN │ ─────────────────────────── │   HTX    │ ────────────────────→ │ NGƯỜI MUA│
│ (cung    │                             │ (bán lẻ, │   (đưa QR/mã thẻ)     │  CUỐI    │
│  cấp     │ ←──────── quán giao suất ── │ hưởng    │ ←──── đến quán nhận ─ │ (dùng    │
│  suất)   │    cho mọi mã hợp lệ        │ chênh    │      suất (bearer)    │  suất)   │
└──────────┘                             │  lệch)   │                       └──────────┘
                                         └──────────┘
```

- **Quan hệ HTX ↔ quán:** HTX mua gói combo theo giá thỏa thuận hai bên; việc
  thanh toán/đối soát giá sỉ diễn ra theo hợp đồng riêng.
- **Quan hệ HTX ↔ người mua cuối:** HTX bán mã thẻ cho người mua theo **giá lẻ
  do HTX tự quyết** — chênh lệch giá sỉ/lẻ là doanh thu hợp pháp của HTX.
- **Quan hệ quán ↔ người mua cuối:** quán giao suất cho **mọi người xuất trình
  mã hợp lệ**, không phân biệt mã mua trực tiếp hay mua qua HTX.

---

## ĐIỀU 2 — CÁCH HỆ THỐNG THỂ HIỆN MÔ HÌNH

Do hệ thống hiện tại chỉ có 2 vai kỹ thuật, mô hình HTX vận hành như sau:

1. **HTX mua thẻ** qua luồng mua thường (`/combo-buy/{gói}` hoặc theo thỏa
   thuận với quán) — mỗi gói mua tạo **1 thẻ có mã riêng**, đăng ký dưới
   **tên + SĐT của HTX** (HTX là "chủ thẻ" trên hệ thống).
2. **HTX chuyển giao mã** (ảnh QR/link `/combo/{mã}`) cho người mua cuối khi
   bán lẻ — vì thẻ là bearer, người cầm mã đến quán nhận suất bình thường.
3. **Giá sỉ/lẻ và chênh lệch** nằm ngoài hệ thống — hệ thống không tự chia sẻ
   doanh thu, không tính hoa hồng, không xuất hóa đơn thay HTX.
4. Bảng "Combo đã bán" trên `/pos/combos` của quán hiển thị chủ thẻ là **HTX**
   (không phải người mua cuối) — đây là cơ sở đối soát của hai bên.

> ⚠️ **Hệ quả quan trọng:** hạn dùng thẻ chạy **từ lúc thẻ kích hoạt** (xác
> nhận thanh toán của HTX) — không phải từ lúc HTX bán lại cho người mua.
> Tồn kho thẻ của HTX vẫn tính tuổi → HTX phải quản hạn tồn trong chính sách
> giá và cam kết với người mua cuối.

---

## ĐIỀU 3 — QUYỀN VÀ NGHĨA VỤ CỦA HTX

**HTX có quyền:**

1. Tự quyết **giá bán lẻ** cho người mua cuối (miễn không vi phạm cam kết với
   quán và pháp luật).
2. Giữ và chuyển giao mã thẻ cho người mua cuối theo cách phù hợp kênh bán
   của HTX.
3. Yêu cầu quán khóa/cấp lại mã cho các thẻ HTX là chủ sở hữu trên hệ thống.
4. Được quán cung cấp dữ liệu đối soát các thẻ HTX đã mua (trạng thái, số dư).

**HTX có nghĩa vụ:**

1. **Thanh toán đầy đủ, đúng hạn** với quán theo thỏa thuận giá sỉ — không được
   bán thẻ chưa thanh toán/chưa kích hoạt.
2. **Chỉ bán thẻ hợp lệ**: còn hạn dùng, chưa khóa, chưa từng giao cho bên khác.
   Bán thẻ hết hạn/đã khóa cho người mua là vi phạm nghĩa vụ bán hàng.
3. **Công khai minh bạch với người mua cuối:** tên quán sẽ giao suất, món,
   số suất, **hạn dùng còn lại** (tính từ ngày kích hoạt — có thể ngắn hơn
   hạn gốc), điều kiện báo mất qua HTX.
4. Bảo mật mã thẻ chưa bán — thẻ bearer nên lộ mã = mất tài sản của HTX.
5. **Là đầu mối hỗ trợ lớp 1** cho người mua cuối: hướng dẫn dùng thẻ, nhận
   báo mất, tiếp nhận khiếu nại số dư → chuyển yêu cầu hợp lệ tới quán.
6. **Đối soát định kỳ** với quán (tối thiểu hàng tuần): thẻ nào còn bán được,
   thẻ nào đã kích hoạt/dùng một phần, thẻ nào hết hạn/khóa.
7. Không mạo danh quán, không hứa điều khoản khác với công bố của quán (món,
   suất, hạn). Vi phạm → quán có quyền chấm dứt hợp tác + khóa thẻ chưa bán.

---

## ĐIỀU 4 — QUYỀN VÀ NGHĨA VỤ CỦA CHỦ QUÁN

**Chủ quán có quyền:**

1. Thỏa thuận giá sỉ, số lượng, điều kiện hợp tác với từng HTX.
2. Chấm dứt cấp gói cho HTX vi phạm chính sách (bán thẻ đã khóa, mạo danh,
   khiếu nại dây chuyền).
3. Khóa thẻ theo yêu cầu chính chủ (HTX — chủ thẻ trên hệ thống) hoặc khi phát
   hiện gian lận.
4. Từ chối mở lại thẻ khi không chứng minh được chuỗi chuyển giao hợp lệ.

**Chủ quán có nghĩa vụ:**

1. **Giao suất đồng đều** cho mọi mã hợp lệ — không phân biệt mã qua HTX hay
   khách trực tiếp; không từ chối mã hợp lệ vì lý do "mua qua trung gian".
2. Đảm bảo thẻ kích hoạt đúng sau xác nhận thanh toán của HTX.
3. Cung cấp thông tin đối soát trung thực: trạng thái thẻ, số dư, lịch sử giao
   suất của các thẻ HTX đăng ký.
4. Chỉ thực hiện khóa/cấp lại khi yêu cầu đến từ **chủ thẻ ghi trên hệ thống**
   (HTX) — không khóa/cấp theo yêu cầu trực tiếp của người mua cuối (trừ khi
   HTX ủy quyền văn bản).
5. Thông báo trước cho HTX khi thay đổi điều kiện gói chưa bán hoặc ngừng
   chương trình — thẻ đã kích hoạt vẫn phải phục vụ đến hết suất/hạn.

---

## ĐIỀU 5 — QUYỀN VÀ NGHĨA VỤ CỦA NGƯỜI MUA CUỐI

Người mua cuối có **đầy đủ quyền lợi như khách mua trực tiếp** (tham chiếu
Chính sách mô hình A, Điều 4): dùng đủ suất trong hạn, tra số dư trên trang
`/combo/{mã}`, đưa thẻ cho người nhà dùng thay, khiếu nại sai sót.

Khác biệt do mua qua HTX:

1. **Hỗ trợ lớp 1 qua HTX** (điểm bán): báo mất, đổi thông tin, khiếu nại giá —
   liên hệ HTX; HTX chuyển yêu cầu khóa/cấp tới quán.
2. **Tra số dư trực tiếp** qua mã thẻ — người mua tự giám sát được, không lệ
   thuộc lời nói của HTX.
3. Nghĩa vụ: giữ mã cẩn thận (bearer), dùng trong hạn **còn lại** (đã trừ
   khoảng thời gian HTX lưu kho), phản ánh sai lệch trong ngày.

---

## ĐIỀU 6 — TIỀN, GIÁ VÀ HẠCH TOÁN

1. **Quán ghi nhận doanh thu** khi HTX thanh toán gói — hóa đơn/chứng từ bán
   hàng xuất cho HTX theo giá thỏa thuận.
2. **HTX ghi nhận doanh thu** khi bán mã cho người mua cuối theo giá lẻ của
   HTX — HTX tự xuất chứng từ/hóa đơn cho người mua; hệ thống quán không chịu
   trách nhiệm chứng từ tầng này.
3. Đơn giao suất tại quán là **đơn giá 0đ đã thanh toán** — không phát sinh
   doanh thu lần hai ở bất kỳ bên nào.
4. Mọi chênh lệch giá, hoa hồng, chiết khấu HTX↔quán do hai bên tự hạch toán —
   hệ thống không tự chia doanh thu.

---

## ĐIỀU 7 — HOÀN, HỦY VÀ RỦI RO TỒN KHO

1. **Hệ thống không có cơ chế hoàn tiền tự động** — mọi hoàn/hủy xử lý bằng
   thỏa thuận + khóa thẻ trên hệ thống.
2. **Người mua cuối ↔ HTX:** hoàn tiền/hủy giao dịch lẻ do HTX quyết; HTX thu
   hồi mã và có thể yêu cầu quán khóa để ngừng số dư.
3. **HTX ↔ quán:** hoàn/trả gói chưa kích hoạt theo hợp đồng hai bên; thẻ đã
   kích hoạt chỉ "hủy" được bằng cách khóa — phần đã trừ không hoàn nguyên.
4. **Rủi ro tồn kho thuộc HTX:** thẻ chưa bán hết hạn → giá trị mất, không
   gia hạn; khuyến nghị HTX mua theo lô nhỏ khớp nhu cầu bán thực.
5. **Rủi ro mất mã:** bên nào đang giữ mã khi lộ mã chịu rủi ro — HTX giữ mã
   chưa bán, người mua giữ mã đã nhận; điểm giao mã nên có xác nhận hai chiều
   (tin nhắn/biên nhận).

---

## ĐIỀU 8 — BÁO MẤT, KHÓA, CẤP LẠI TRONG CHUỖI

| Tình huống | Đường xử lý |
|---|---|
| Người mua mất mã | Báo **HTX** → HTX xác minh giao dịch → HTX yêu cầu quán khóa + cấp mã mới → HTX giao mã mới cho người mua |
| HTX mất lô mã chưa bán | HTX báo quán → quán khóa hàng loạt mã lô đó → cấp lại mã mới cho HTX |
| Tranh chấp quyền sở hữu | Quán tạm khóa thẻ → hai bên xuất trình bằng chứng chuyển giao → quán giải quyết theo log + bằng chứng |
| Người mua liên hệ trực tiếp quán | Quán hướng dẫn tra số dư được, nhưng **khóa/cấp phải qua HTX** (chủ thẻ trên hệ thống) — trừ khi có ủy quyền |

---

## ĐIỀU 9 — ĐỐI SOÁT ĐỊNH KỲ

Hai bên thống nhất đối soát **tối thiểu hàng tuần**:

| Nội dung đối soát | Nguồn |
|---|---|
| Danh sách thẻ HTX đăng ký + trạng thái + số dư | Bảng "Combo đã bán" `/pos/combos` của quán |
| Thẻ HTX đã chuyển giao vs. còn tồn | Sổ bán lẻ của HTX |
| Lượt giao suất bất thường | Log append-only của hệ thống |
| Thẻ sắp hết hạn trong tồn kho HTX | Trang tra thẻ / hạn kích hoạt |

Chênh lệch phát hiện → báo trong **48 giờ**; quá hạn không báo mặc định chấp
nhận số liệu đối soát.

---

## ĐIỀU 10 — CẤM VÀ XỬ LÝ VI PHẠM

Cấm mọi bên:

1. Bán/chuyển mã thẻ đã khóa, hết hạn, hoặc đã giao cho bên thứ ba khác.
2. Sao chép/phát tán mã thẻ cho nhiều người (1 mã = 1 quyền — hệ thống trừ
   theo số dư, người đến sau hết suất).
3. Mạo danh bên kia trong giao tiếp với người mua cuối.
4. Dùng trang tra thẻ để dò quét mã của người khác (rate-limit hệ thống chặn,
   nhưng hành vi này là vi phạm chính sách).

Vi phạm → bên bị hại có quyền yêu cầu khóa thẻ liên quan + chấm dứt hợp tác;
thiệt hại giải quyết theo thỏa thuận hoặc pháp luật.

---

## ĐIỀU 11 — GIỚI HẠN HỆ THỐNG (CÔNG KHAI CHO CẢ 3 BÊN)

- **Hệ thống không có vai "đại lý" riêng** — HTX là chủ thẻ, người mua cuối là
  người cầm mã; mọi phân quyền HTX↔người mua do chính sách này quy định.
- **Không cơ chế giá sỉ trên hệ thống** — giá gói niêm yết là một; chênh lệch
  sỉ/lẻ và settlement là hợp đồng ngoài hệ thống.
- **Hạn dùng tính từ kích hoạt** — HTX phải tự quản tuổi tồn kho (Điều 2.4).
- **Tra SĐT tại quầy tìm thấy thẻ của HTX**, không tìm thấy người mua cuối —
  người mua cuối luôn nhận suất bằng mã, hoặc nhờ HTX tra.
- Thẻ chỉ dùng tại quán đã phát hành; "Quán đang mở" trên trang tra là trạng
  thái nhận đơn hệ thống, không thay giờ mở cửa.

---

## ĐIỀU 12 — HIỆU LỰC

1. Chính sách là phần không tách rời của thỏa thuận cung cấp combo HTX↔quán;
   hai bên ký/xác nhận trước khi phát sinh gói đầu tiên.
2. HTX có nghĩa vụ **phổ biến phần quyền/nghĩa vụ của người mua cuối** (Điều 5)
   tại điểm bán — người mua cuối sử dụng mã được xem là chấp nhận.
3. Điều khoản nào xung đột với hành vi hệ thống thực tế thì **hành vi hệ thống
   là cơ sở đối chiếu cuối cùng**; hai bên điều chỉnh chính sách ở phiên bản sau.
