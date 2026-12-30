# NFC Check-in Setup — Hướng dẫn tenant (PR6B CI-B)

## Nguyên lý

Tag NFC tại cửa chỉ chứa **một URL** — giống hệt QR door hiện tại, thêm `?src=nfc`
để hệ thống đo kênh entry. Khách chạm điện thoại vào tag → trình duyệt mở URL →
check-in tự động (đúng flow QR hiện có, không cần cài app, không cần mở camera).

```
https://<khachlink-host>/priority/checkin/{tenantId}?src=nfc
```

## Phần cứng

- Tag NTAG213/215/216 (sticker chống nước, dán ngoài cửa) — vài nghìn đồng/cái.
- Nên mua loại có lớp kim loại chống nhiễu nếu dán trên cửa kính khung nhôm.

## Ghi tag (1 lần, ~2 phút)

1. Cài app **NFC Tools** (iOS/Android, miễn phí).
2. Mở app → **Write** → **Add a record** → **URL/URI**.
3. Nhập đúng URL check-in của tenant (lấy tenantId từ URL trang QR door hiện tại
   trong ShopERP — in QR cửa), thay `src=door` bằng `src=nfc`.
4. Bấm **Write** → chạm điện thoại vào tag → xong.
5. (Khuyến nghị) Bật **write-lock** sau khi ghi để chống ghi đè — lưu ý lock là
   vĩnh viễn, chỉ lock khi đã test đúng.

## Kiểm chứng

1. Chạm điện thoại (đã đăng nhập KhachLink + bật Priority Mode) vào tag.
2. Trình duyệt mở trang check-in → hiện "Check-in ưu tiên thành công".
3. Staff inbox hiển thị phiên mới; nguồn check-in ghi `nfc` trong hệ thống
   (tenant có thể đối chiếu sau trong báo cáo).

## Lưu ý vận hành

- iPhone chỉ đọc NFC tag khi màn hình sáng (không cần mở app).
- Android cần bật NFC trong Settings.
- Tag không chứa thông tin nhạy cảm — URL là public, ai chạm cũng chỉ mở được
  trang check-in của chính họ (gate consent phía server).
- Tenant có thể tắt cơ chế này trong **Cấu hình tính năng → Priority Network →
  Check-in NFC/QR cửa**; SystemAdmin có kill-switch toàn platform.
