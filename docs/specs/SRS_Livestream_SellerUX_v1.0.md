# SRS — Livestream Seller UX: "Quét QR → Bấm phát" (ẩn toàn bộ kỹ thuật)
## ShopERP /live simplification (seller) · Larix Grove deep-link+QR · signal feedback · re-voice

- **Version:** 1.0
- **Date:** 2026-12-01
- **Status:** APPROVED (user duyệt phương án review 2026-12-01 — "bạn toàn quyền, duyệt phương án bạn đưa luôn")
- **Phụ thuộc:** `SRS_Livestream_HLS_BanHang_v1.0` (media plane RTMP→HLS đã production) · governance gate admin-grant-only (commit `73525a1e`)
- **Bài toán gốc:** seller bán hàng không hiểu hướng dẫn kỹ thuật. Họ chỉ cần biết "bấm nút nào để bắt đầu live" — `rtmp://`, `stream key`, `bitrate`, `GOP`, `LL-HLS` là chi tiết kỹ thuật KHÔNG được bắt họ đọc hay tự nhập.
- **Out of scope:** browser WHIP ingest (deferred — xem §8), SFU, tự viết encoder (không cần — media server có sẵn), OBS deep-link (OBS không hỗ trợ — giữ làm đường nâng cao).

---

## 1. Bối cảnh & Findings

### 1.1 Hiện trạng (có evidence)

| # | Finding | Evidence |
|---|---|---|
| F1 | Seller flow hiện tại: tạo phiên → hiện plaintext `sk_` key + `PublishUrl` (`rtmp://live.timlathay.com/live/{id}?secret=sk_...`) → seller phải **copy thủ công** vào Larix: Settings → Connections → New → paste + tự chọn res/fps/bitrate | `LiveControl.razor` L44-56 (key-once card), L127-136 (hướng dẫn `<details>`) |
| F2 | Session status là **webhook-truth**: mediamtx publish hook → `OnPublishAsync` → `StatusLive` — "đã nhận tín hiệu" đã có sẵn trong DB, chỉ thiếu UI feedback | `3_CoreHub/Services/LivestreamService.cs` L38, entity Status |
| F3 | QR render server-side có sẵn: `IQrCodeService.GenerateQRCode(url)` → PNG qua `GET /api/orders/order-qr?url={esc}` — generic, tái dùng trực tiếp cho Grove URL | `OrdersController.cs` L203-212, precedent `OrderQr.razor` L40, `BookingQrChannels.razor` |
| F4 | `LivestreamApiClient.GetPublicAsync(streamId)` trả `LivestreamPublicDto` (status, playback URL, pins) — poll status không cần endpoint mới | `Services/LivestreamApiClient.cs` L20,59-60 |
| F5 | UI chuỗi kỹ thuật còn lộ: "stream key", "server = rtmp://...", "key mới", hướng dẫn dạng checklist kỹ thuật | `LiveControl.razor` L47-56, L127-139 |
| F6 | mediamtx 1.15.3-ffmpeg hỗ trợ **WebRTC/WHIP ingest** nhưng đang `webrtc: no` — nâng cấp "1 chạm trình duyệt" khả thi sau, KHÔNG làm đợt này | `config/mediamtx.yml` |

### 1.2 Công nghệ then chốt: Larix Grove (đã xác minh tài liệu Softvelum)

`larix://set/v1/?conn[][url]=...` — deep-link/QR import connection **+ encoder settings** vào Larix Broadcaster (iOS + Android):

- Tap link trên điện thoại → Larix mở, xin confirm → connection sẵn sàng, chỉ cần bấm nút phát.
- Scan QR (iOS camera / Android scanner) → import tương tự.
- `conn[][url]` là **full RTMP URL** — publish URL của ta đã nhúng `?secret=sk_` sẵn → seller không thấy/nhập key.
- `enc[vid][res|fps|bitrate|format|keyframe|adaptiveBitrate]` + `enc[aud][*]` — preset đi kèm trong URL → **khóa cấu hình mà không cần dạy**.
- `conn[][name]`, `conn[][overwrite]=on` → import lặp lại (phiên mới) ghi đè connection cũ, không rác app.

### 1.3 Kết luận

Ba điểm rối theo thứ tự ma sát: **(1) nhập/copy URL+key thủ công** → QR+deep-link xóa hoàn toàn; **(2) không biết đã lên sóng chưa** → auto-poll status + badge; **(3) chuỗi kỹ thuật** → re-voice. Tất cả làm được trên infra hiện có, không đụng media plane.

---

## 2. Mục tiêu đo được

| ID | Mục tiêu | Chỉ số |
|---|---|---|
| O1 | Seller từ "tạo phiên" → sẵn sàng phát trong Larix | **≤ 3 thao tác**: (1) Tạo phiên, (2) Quét QR/tap "Mở Larix", (3) Bấm nút phát trong app |
| O2 | Seller không phải đọc/gõ chuỗi kỹ thuật nào | 0 lần nhập tay; key chỉ lộ trong collapsible "Nâng cao" |
| O3 | Seller biết stream đã lên sóng | Badge tự đổi "Đã nhận tín hiệu — ĐANG PHÁT" ≤ 10s sau khi app bắt đầu phát |
| O4 | Encoder preset khóa cứng | 720p · 30fps · 1500kbps · H.264 · keyframe 2s · ABR on — áp qua Grove, không cho seller chọn |
| O5 | Không regression | Governance gate (global kill-switch + tenant grant) vẫn chặn trước khi tới UX; pin/end/rotate/history nguyên vẹn |

---

## 3. Yêu cầu chức năng

### FR-UX1 — Larix Grove deep-link + QR (xóa nhập tay)

- **FR-UX1.1** Sau khi tạo phiên (hoặc rotate key), `LiveControl` hiển thị:
  - Ảnh QR encode `larix://set/v1/?...` URL (qua `/api/orders/order-qr?url=`).
  - Nút **"Mở app Larix"** (`<a href="{groveUrl}">`) — cho seller xem trang này ngay trên điện thoại.
  - 1 dòng hướng dẫn ngắn: "① Quét mã bằng camera / app Larix → ② Bấm nút phát trong app".
- **FR-UX1.2** Grove URL build bởi `LivestreamGroveLink.BuildUrl(publishUrl, connName)` (3_CoreHub, static, pure):
  - `conn[][url]` = publishUrl (URL-encoded)
  - `conn[][name]` = `VanAn Live` (+ session suffix ngắn để phân biệt); `conn[][overwrite]=on`; `conn[][active]=on`
  - `conn[][mode]=va`
  - Encoder preset (PRESET mặc định duy nhất, không tham số hóa trong v1):
    `enc[vid][res]=1280x720` · `enc[vid][fps]=30` · `enc[vid][bitrate]=1500` · `enc[vid][format]=avc` · `enc[vid][keyframe]=2` · `enc[vid][adaptiveBitrate]=1` · `enc[aud][bitrate]=128` · `enc[aud][channels]=2` · `enc[aud][samples]=48000`
- **FR-UX1.3** Tạo phiên mới/rotate → Grove URL + QR regenerate theo publish URL mới.
- **FR-UX1.4** Key plaintext + publish URL thô chuyển vào `<details>` "Thiết lập thủ công (nâng cao)" — vẫn có cho OBS/advanced.

### FR-UX2 — Signal feedback tự động (xóa "không biết đã live chưa")

- **FR-UX2.1** Khi có session ở trạng thái `created` (chưa publish): trang tự poll `GetPublicAsync` mỗi **5 giây** → đổi badge:
  - `created` → "⏳ Chưa nhận tín hiệu — quét QR rồi bấm phát trong app" (màu trung tính)
  - `live` → "🔴 Đã nhận tín hiệu — ĐANG PHÁT" (màu đỏ/live) + dừng polling
  - `ended` → "Đã kết thúc" + dừng polling
- **FR-UX2.2** Polling chỉ chạy khi `_active != null && _active.Status == "created"`; auto-stop khi: status đổi, user end phiên, rời trang (`IDisposable`/`OnDestroy`), hoặc quá **30 phút** không có tín hiệu (tránh poll vô hạn).
- **FR-UX2.3** Poll lỗi liên tiếp ≤ 3 lần → tiếp tục im lặng; > 3 → hiện "Không kiểm tra được tín hiệu — kiểm tra mạng" + dừng.
- **FR-UX2.4** (UX plus) giữ nút "Kiểm tra tín hiệu" manual → gọi poll một lần ngay.

### FR-UX3 — Re-voice tiếng người bán (xóa jargon)

| Hiện tại (kỹ thuật) | Đổi thành (tiếng bán hàng) |
|---|---|
| "🔑 Stream key — chỉ hiện 1 lần, copy ngay!" | "📱 Cài đặt phát sóng — chỉ làm 1 lần" |
| "server = rtmp://..." | ẩn trong "Nâng cao"; label "Mã kết nối (chỉ cần khi dùng máy tính/OBS)" |
| "Tạo key mới" (rotate) | "Tạo mã kết nối mới" + cảnh báo key cũ hết hạn |
| "Chưa phát — mở app broadcast với stream key" | "Chưa có tín hiệu — mở app Larix và bấm nút phát" |
| Thông báo lỗi kỹ thuật | "Không kết nối được máy chủ — kiểm tra mạng" / "Phiên hết hạn — tạo phiên mới" |
| Hướng dẫn Larix dài trong `<details>` | 3 bước ngắn + 1 dòng "Giữ nguyên cài đặt trong app để không giật lag" |

### FR-UX4 — Giữ nguyên (regression guard)

- Governance: create bị chặn khi global OFF hoặc tenant chưa được grant — lỗi hiện câu hành động ("Tính năng livestream đang tạm đóng" / "Chưa được cấp quyền — liên hệ quản trị").
- Pin ≤5 món, end, rotate, history, playback URL — không đổi.
- `key-once` security: plaintext key chỉ hiện 1 lần — vẫn đúng khi đưa vào collapsible.

---

## 4. Yêu cầu phi chức năng

- **NFR-1** Grove builder là **pure function** — deterministic, test đơn vị 100% (encoding, preset, name).
- **NFR-2** Poll interval 5s, bounded 30 phút — không leak timer khi rời trang.
- **NFR-3** QR PNG render qua endpoint có sẵn — không thêm dependency JS.
- **NFR-4** data-testid cho mọi control mới (`grove-qr-img`, `btn-open-larix`, `signal-badge`, `btn-check-signal`, `advanced-setup-details`) — phục vụ E2E/RV.
- **NFR-5** Không thay đổi API contract gateway; không migration.

---

## 5. Kiến trúc thay đổi

```
LiveControl.razor
   │ CreateSession → _keyOnce + _publishUrl
   │
   ├─ NEW: _groveUrl = LivestreamGroveLink.BuildUrl(_publishUrl, $"VanAn-{id[..6]}")
   │        → <img src="/api/orders/order-qr?url={esc groveUrl}">
   │        → <a href="{groveUrl}">Mở app Larix</a>
   │
   ├─ NEW: SignalPollLoop() — timer 5s → GetPublicAsync → cập nhật status badge
   │
   └─ Re-voice: key/server/publish URL → collapsible "Nâng cao"

3_CoreHub/Services/LivestreamGroveLink.cs (NEW, static)
   BuildUrl(publishUrl, connName, preset?) → "larix://set/v1/?conn[][url]=...&enc[vid][res]=..."
```

---

## 6. Test cases (TDD — viết trước implement)

### Unit — `LivestreamGroveLinkTests` (VanAn.Core.Tests)

- T1 Build: input `rtmp://live.timlathay.com/live/{id}?secret=sk_ABC` → output bắt đầu `larix://set/v1/?`, chứa `conn[][url]=rtmp%3A%2F%2F` (encoded), name, overwrite=on, active=on, mode=va
- T2 Preset: chứa đủ `enc[vid][res]=1280x720` `fps=30` `bitrate=1500` `format=avc` `keyframe=2` `adaptiveBitrate=1` + `enc[aud][bitrate]=128`
- T3 Encode: publishUrl chứa `?secret=sk_+&=` → encode đúng, decode ngược lại ra URL gốc nguyên vẹn
- T4 connName null/empty → default `VanAn Live`; name có space/unicode → encoded
- T5 Guard: publishUrl null/empty/không phải rtmp → ArgumentException

### UI/component (Playwright — sau implement, Gate 3)

- E1 Tạo phiên → QR img render (src chứa `order-qr?url=larix%3A%2F%2F`) + nút "Mở app Larix" href `larix://`
- E2 Badge chuyển "Chưa nhận tín hiệu" → publish thật bằng ffmpeg/OBS test → "ĐANG PHÁT" ≤10s
- E3 Key không còn lộ mặc định — nằm trong `<details>` nâng cao
- E4 Rotate key → QR/URL regenerate

### RV production

- R1 `/live` tải OK, không lỗi console; QR img 200
- R2 Deep-link `larix://set/v1/` hợp lệ — verify thủ công trên 1 máy Android/iOS (RV-5 manual)
- R3 Publish test → badge đổi ≤10s; end → badge "Đã kết thúc", polling dừng (F12 network không còn request lặp)
- R4 Governance regression: global OFF → trang báo "tạm đóng"; admin grants UI vẫn hoạt động

---

## 7. Files tạo/sửa

| Loại | File |
|---|---|
| Tạo | `3_CoreHub/Services/LivestreamGroveLink.cs` |
| Tạo | `6_Tests/VanAn.Core.Tests/Services/LivestreamGroveLinkTests.cs` |
| Sửa | `5_WebApps/ShopERP/Components/Pages/Live/LiveControl.razor` (QR card + deep-link + poll loop + re-voice) |
| Sửa | `docs/guides/livestream-guide.md` §3 (hướng dẫn 3 bước QR thay checklist dài) |

## 8. Deferred — Browser WHIP "1 chạm" (v2, quyết định sau pilot)

mediamtx hỗ trợ WebRTC/WHIP ingest sẵn (`webrtc: yes` + UDP 8189 + `/whip` proxy nginx + publisher page ~35 dòng hoặc iframe mediamtx). Auth tái dùng `authHTTPAddress` (protocol=webrtc). Quyết định sau khi pilot cho thấy Larix+QR vẫn ma sát. KHÔNG viết encoder tự chế — không cần.
