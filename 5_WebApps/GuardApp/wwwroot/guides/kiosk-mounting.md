# Hướng dẫn gắn kiosk (Tầng 1 — device camera)

## Vị trí

- Gắn ở **lối vào**, phía bên phải chiều xe đi vào (tay lái VN).
- Camera hướng **về phía biển số sau** của xe khi xe dừng tại điểm cấp vé.
- Khoảng cách đến điểm dừng xe: **1.5–2.5 m**.

## Độ cao & góc

- Tâm camera cao **80–110 cm** (ngang biển xe máy; ô tô vẫn trong khung).
- Nghiêng xuống nhẹ **10–15°** — tránh ngược sáng trời.

## Điểm dừng xe

- Kẻ vạch/dán decal "DỪNG — LẤY VÉ" ngay tầm camera.
- Xe dừng đúng vạch → biển rơi vào khung guide → auto-capture chuẩn.

## Ánh sáng

- Tránh lắp ngược hướng mặt trời mọc/lặn chiếu thẳng.
- Ban đêm: cần đèn soi biển (LED trắng nhỏ 5–10W hướng xuống điểm dừng).

## Thiết bị

- Tablet Android ≥ 8" hoặc điện thoại cũ chuyên dụng — Chrome mới nhất.
- Cài PWA từ `/guard/` → "Add to Home Screen" → mở full-screen.
- Vào `/kiosk` → bấm "Vào chế độ kiosk" (fullscreen + wake lock).
- Sạc cố định; bật "stay awake while charging" trong Developer options nếu có.

## Vận hành

- PIN thiết bị chỉ guard trưởng biết; kiosk khóa app (guided access/pin app)
  nếu thiết bị hỗ trợ.
- Offline hoàn toàn hoạt động — vé cấp & ảnh sync khi có mạng.
