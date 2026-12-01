# 🔴 Livestream Bán Hàng — Hướng dẫn vận hành

> **Dành cho:** chủ quán & nhân viên (seller), khách xem live (viewer)
> **Spec:** `docs/specs/SRS_Livestream_HLS_BanHang_v1.0.md` · **Kiến trúc:** `docs/design/livestream-architecture.md`
> Cập nhật: 2026-12-01 v2 (QR thông minh cài app + auto-resume · phiên tự nối lại khi rớt mạng ≤15' · chốt đơn trong live ＋Giỏ/MUA NGAY · Larix free ~60'/phiên + app thay thế miễn phí) · Trạng thái: **production-deployed** (`live.timlathay.com` — global flag đang TẮT, cần SystemAdmin bật)

---

## 📑 MỤC LỤC

1. [Tổng quan nhanh](#1-tổng-quan-nhanh)
2. [Bật tính năng (feature flag)](#2-bật-tính-năng)
3. [Phát live lần đầu — Seller](#3-phát-live-lần-đầu)
4. [Trong phiên live — rớt mạng tự nối · pin sản phẩm · theo dõi](#4-trong-phiên-live)
5. [Kết thúc phiên & phí](#5-kết-thúc-phiên--phí)
6. [Dành cho khách xem (viewer)](#6-dành-cho-khách-xem)
7. [Sự cố thường gặp](#7-sự-cố-thường-gặp)
8. [FAQ](#8-faq)

---

## 1. Tổng quan nhanh

- Seller phát live bằng **điện thoại + app Larix Broadcaster** (miễn phí ~60 phút/phiên) hoặc app RTMP khác (Prism Live Studio, IRL Pro, OBS — miễn phí không giới hạn giờ) — không cần thiết bị đặc biệt.
- Khách xem qua **link web `/live/{id}`** — không cần cài app; **guest xem được luôn**, muốn chat thì đăng nhập.
- Trong live có thể **pin tối đa 5 sản phẩm** — khách bấm **＋ Giỏ / MUA NGAY** chốt đơn **ngay trong trang live** (video không gián đoạn), đơn tự gắn nhãn nguồn live.
- Trang cửa hàng `/store/{slug}` tự hiện badge **🔴 ĐANG LIVE** khi đang phát.
- Phí tính theo **phút phát thật** (`live.minutes`) — **100 phút đầu mỗi tháng MIỄN PHÍ**, vượt mới trừ ví. Xem/playback **không tính phí**.

## 2. Bật tính năng — do quản trị nền tảng cấp

⚖️ **Livestream là tính năng có điều tiết pháp lý** — tenant **không tự bật được**. Cần 2 lớp phê chuẩn:

| Lớp | Ai | Cách |
|---|---|---|
| Kill-switch toàn cục `Livestream_GlobalEnabled` | SystemAdmin | `/admin/livestreams` hoặc `/admin/valcn-features` — **mặc định TẮT** |
| Grant per-tenant `Livestream_Enabled` | SystemAdmin | `/admin/livestreams` → mục "Grant per-tenant" (hoặc `PUT /api/v1/tenants/{id}/livestream`) |

Trang **`/settings/shop-features`** của tenant chỉ hiển thị toggle **read-only "do quản trị cấp"** — tenant xin qua quản trị nền tảng (kèm cam kết điều khoản nội dung §2.1).

Sau khi được cấp: menu **"🔴 Live"** (`/live`) xuất hiện trong Sitemap — dùng ngay.

> Admin cũng có thể **force-end** phiên đang phát ngay lập tức từ `/admin/livestreams` (ngắt publisher + viewers, thu hồi key, chốt phí tới điểm cắt).

### 2.1 Điều khoản nội dung (seller cam kết)

Khi được cấp quyền livestream, seller chịu trách nhiệm nội dung phát sóng theo pháp luật VN (NĐ 147/2024 về quản lý internet, NĐ 52/2013 TMĐT):

- **Không** phát nội dung vi phạm pháp luật: hàng cấm/giả, kích động, đồi trụy, cờ bạc, vi phạm bản quyền.
- **Không** quảng cáo sản phẩm/dịch vụ bị cấm kinh doanh hoặc cần giấy phép mà chưa có.
- Nội dung live có thể bị **giám sát và cắt ngay** (force-end) nếu vi phạm; lịch sử phiên (thời gian, thời lượng, viewers) được lưu lại phục vụ đối chiếu.
- Vi phạm → thu hồi grant + có thể khóa tài khoản tenant.

## 3. Phát live lần đầu

### 3.1 Tạo phiên trên ShopERP

1. Vào **`/live`** → nút **"Tạo phiên live mới"**.
2. Nhập tiêu đề buổi live (vd: "Live tối T5 — combo cuối tuần").
3. ShopERP hiện **mã QR thông minh** + nút **"Mở app Larix / Cài app"** — chỉ hiện **1 lần**.

> ⚠️ Mã QR chứa "mã kết nối" bí mật — **không gửi qua Zalo/chat**, không share cho người ngoài. Lộ → dùng **"Tạo mã kết nối mới"** — mã cũ vô hiệu ngay.

### 3.2 Phát bằng Larix Broadcaster — 1 QR lo tất (khuyến nghị)

| Trường hợp | Điều gì xảy ra khi quét QR / bấm nút |
|---|---|
| **Đã cài Larix** | QR quét → app mở sẵn cấu hình phát → chỉ cần bấm **nút tròn đỏ** |
| **Chưa cài Larix** | QR quét → tự mở **đúng cửa hàng ứng dụng** (Play Store/App Store) → cài → **quay lại trang là cấu hình tự nạp** — không phải quét lại |
| **Đang xem ShopERP trên điện thoại phát** | Bấm **"Mở app Larix / Cài app"** — cùng kết quả: có app thì mở app, chưa có thì đi store |

App tự cài đặt sẵn đường truyền + chất lượng (720p · 30fps · ~1500kbps — tự hạ khi mạng yếu). **Không cần nhập gì, giữ nguyên cài đặt để không giật lag.**

> **Giới hạn Larix miễn phí: ~60 phút/phiên** — hết giờ app tự cắt stream giữa live. Buổi live dài hơn 60 phút: (a) dùng app khác miễn phí không giới hạn — **Prism Live Studio** (Android+iOS) hoặc **IRL Pro** (hỗ trợ SRT chống rớt mạng tốt hơn): mở mục **"Thiết lập thủ công"** trên `/live` → **quét QR thứ 2 bằng điện thoại phát** → trang có nút **"Sao chép đường dẫn phát"** (đưa link qua điện thoại, không phải gõ tay) + link cài app đúng hệ điều hành → dán vào ô Custom RTMP → phát. Hoặc (b) nâng Larix Premium (~$9.99/tháng ≈ 250kđ) giữ nguyên trải nghiệm quét QR.

> **OBS (máy tính — nâng cao):** mở mục "Thiết lập thủ công" trên `/live` → copy RTMP URL → Settings → Stream → Service `Custom` → Server `rtmp://live.timlathay.com/live` → Stream Key `{session-id}?secret=sk_...` → Output 720p30 CBR ~1500kbps.

ShopERP tự kiểm tra mỗi **5 giây** — khi tín hiệu lên, badge **⏳ Chưa nhận tín hiệu** tự chuyển **🔴 Đã nhận tín hiệu — ĐANG PHÁT** (không cần F5) + storefront gắn badge ĐANG LIVE. Muốn kiểm tra ngay thì bấm nút **"Kiểm tra tín hiệu"** cạnh badge.

### 3.3 Khi nào cần chuẩn bị trước

- Dùng **Wi-Fi/4G ổn định ≥5 Mbps upload** — mạng yếu vẫn chạy được nhờ cơ chế tự nối lại (xem §4.1), nhưng rớt liên tục khách sẽ thấy gián đoạn nhiều.
- Phiên live **tự kết thúc sau 3 giờ** (watchdog chống treo — quên tắt vẫn chốt phí đúng giờ).
- Kiểm tra quota còn lại trong ví trước khi live dài (xem §5).

## 4. Trong phiên live

### 4.1 Rớt mạng / app bị ngắt — phiên TỰ NỐI LẠI trong 15 phút

Seller **không cần làm gì** — đây là cơ chế tự động:

| Diễn biến | Seller thấy | Khách thấy |
|---|---|---|
| App phát rớt kết nối (tắt app, rớt 4G, màn hình khóa) | Badge **"⚠️ Mất tín hiệu — đang chờ kết nối lại"** | Overlay **"Tín hiệu tạm gián đoạn — shop đang kết nối lại…"** |
| App reconnect **trong ≤15 phút** (Larix tự retry, hoặc bật app lại) | Badge tự về **🔴 ĐANG PHÁT** — phiên tiếp tục, không mất | Video tự quay lại trong vài giây |
| Quá **15 phút** không reconnect | Phiên chốt **Ended** thật — muốn phát tiếp phải tạo phiên mới | Trang "đã kết thúc" |

- Phí tính tới thời điểm rớt kết nối cuối cùng — không bị tính thời gian chờ vô ích quá 15 phút.
- Viewer **không cần reload** trong lúc gián đoạn — trang tự thử lại mỗi vài giây.
- Kiểm tra nhanh bằng cách tắt sóng/mạng điện thoại phát ~30 giây rồi bật lại — video phải tự nối tiếp.

### 4.2 Pin sản phẩm (tối đa 5)

- Trên `/live` → mục sản phẩm → chọn **pin** — thẻ sản phẩm hiện ngay trên trang xem của khách (realtime, không cần refresh).
- Khách bấm **＋ Giỏ** (thêm vào giỏ, xem tiếp) hoặc **MUA NGAY** (mở giỏ hàng ngay trên màn hình live) — video của khách **không bị gián đoạn**. Đơn hàng ghi `[Live: {id}]` trong ghi chú để đối chiếu nguồn.
- Món **⚡ CHỈ TRONG LIVE** (giá riêng) chỉ mua được khi đang live — hệ thống tự kiểm tra lúc checkout.
- Unpin bất cứ lúc nào → thẻ biến mất khỏi trang khách ngay.

### 4.3 Theo dõi

- **Số người đang xem** hiện trên trang `/live` (đếm kết nối đang mở trang — không đếm qua player).
- Chat của khách đổ về realtime trên cùng trang — seller đọc trực tiếp.

## 5. Kết thúc phiên & phí

| Cách kết thúc | Điều gì xảy ra |
|---|---|
| Seller bấm **"Kết thúc live"** trên `/live` | Phiên → Ended ngay; media server kick publisher nếu app còn bật |
| Tắt app/mất mạng | Phiên chuyển **"Mất tín hiệu"** chờ reconnect — chưa Ended. Quá **15 phút** không nối lại → watchdog chốt Ended + chốt phí (xem §4.1) |
| Quá 3 giờ | Watchdog tự end + chốt phí |
| Admin force-end từ `/admin/livestreams` | Ngắt publisher + viewers ngay, thu hồi key, chốt phí tới điểm cắt |

**Cách tính phí (`live.minutes`, 1000đ/phút):**
- Phút tính từ **publish → rớt kết nối cuối/kết thúc** (thời gian stream thật, không tính thời gian tạo phiên hay thời gian chờ reconnect quá hạn).
- **100 phút đầu mỗi tháng miễn phí** — chỉ phần **vượt 100** mới trừ ví.
- Ví dụ: đã dùng 80ph trong tháng, phiên này 40ph → trừ ví 20ph × 1000đ = 20.000đ.
- **Deny-gate:** khi đã vượt 100ph và ví không đủ tiền → publish bị từ chối (seller thấy lỗi rõ trên `/live`).

## 6. Dành cho khách xem

| | |
|---|---|
| **Vào xem** | Link `/live/{id}` (seller share) hoặc badge **🔴 ĐANG LIVE** trên trang cửa hàng → chạm là vào |
| **Cần đăng nhập?** | ❌ Không — guest xem video + đọc chat bình thường |
| **Chat** | Cần **đăng nhập KhachLink** (chống spam) — input hiện CTA đăng nhập cho guest |
| **Mua hàng — ＋ Giỏ** | Bấm **＋ Giỏ** trên thẻ món ghim → thêm vào giỏ ngay, toast xác nhận — **video vẫn chạy**, xem tiếp không gián đoạn |
| **Mua hàng — MUA NGAY** | Bấm **MUA NGAY** → giỏ hàng bung lên ngay trên màn hình live → kiểm tra → bấm đặt hàng khi sẵn sàng (lúc này mới rời live để thanh toán) |
| **Món ⚡ CHỈ TRONG LIVE** | Giá ưu đãi riêng — chỉ chốt được khi shop đang live; hết live checkout sẽ báo lại |
| **Xem menu đầy đủ** | Link "Xem menu đầy đủ của shop →" dưới dãy món ghim — rời trang live để browse toàn bộ menu |
| **Share** | Nút share trên trang xem → gửi link cho bạn bè |
| **Shop rớt mạng** | Overlay "Tín hiệu tạm gián đoạn — shop đang kết nối lại…" — **không cần reload**, video tự quay lại khi shop nối lại |
| **Kết thúc** | Trang hiện "Phiên đã kết thúc" + link về cửa hàng |

## 7. Sự cố thường gặp

| Triệu chứng | Nguyên nhân hay gặp | Xử lý |
|---|---|---|
| Larix "connection failed" | QR cũ (đã tạo phiên/mã mới) · mất mạng | Tạo mã kết nối mới trên `/live` → quét lại QR; kiểm tra 4G/Wi-Fi |
| Larix bị từ chối ngay khi phát | Mã kết nối hết hạn/đã đổi · chưa được cấp quyền · hết ví khi quá 100ph | Tạo mã mới · liên hệ quản trị cấp quyền · nạp ví |
| Larix tự cắt giữa live | **Bản miễn phí giới hạn ~60 phút/phiên** | Bật app lại trong 15' để nối tiếp phiên — hoặc đổi Prism/IRL Pro (miễn phí không giới hạn) / nâng Larix Premium (xem §3.2) |
| Quét QR không mở app được | Chưa cài app — QR giờ tự đưa tới store; QR cũ (trước bản mới) thì cần cài app trước | Quét lại QR mới trên `/live`; hoặc cài Larix từ store rồi quét |
| Đang phát tự nhiên mất sóng | Rớt 4G/Wi-Fi, màn hình khóa, app bị hệ điều hành ngủ | **Bật app/mạng lại trong 15 phút** — phiên tự nối tiếp, badge seller chuyển "Mất tín hiệu"→"ĐANG PHÁT"; khách tự thấy video lại |
| Đã bấm phát nhưng badge vẫn "Chưa nhận tín hiệu" | App chưa gửi được stream | Badge tự refresh mỗi 5s; bấm "Kiểm tra tín hiệu" để check ngay; đổi mạng; thử lại |
| Khách vào link nhưng thấy màn đen | Stream vừa lên chờ buffer · shop đang rớt mạng | Trang tự thử lại mỗi vài giây — không cần reload; nếu overlay "tạm gián đoạn" thì chờ shop nối lại |
| Video giật/lag | Upload yếu | Đổi chỗ mạng mạnh hơn; app đã cài ABR tự hạ chất lượng — nếu vẫn lag giảm 540p trong app |
| Quên end live | Watchdog tự end sau 3h + chốt phí đúng | Không cần làm gì — phí tính đúng theo thời gian stream |
| Chat không gửi được | Chưa đăng nhập / gửi quá nhanh | Đăng nhập KhachLink; throttle 1 tin/2s/người |

## 8. FAQ

**Có xem lại (VOD) không?** Không — MVP không lưu recording (tiết kiệm storage). Cân nhắc khi pilot có nhu cầu.

**Giới hạn số người xem?** Serve trực tiếp chịu được ~150-200 viewer đồng thời (200Mbps). Gắn CDN khi cần vượt ngưỡng — đã vào backlog.

**1 tenant phát được mấy phiên cùng lúc?** 1 phiên active tại 1 thời điểm.

**Khách ở nước ngoài xem được không?** Được — HLS qua HTTPS chuẩn. Latency ~8-15s (đủ cho bán hàng, không phải realtime).

**Free 100 phút reset khi nào?** Theo **tháng UTC** — sang tháng mới reset về 100.

**Stream key khác nhau giữa các phiên?** Có — mỗi phiên 1 key riêng, rotate được bất cứ lúc nào.
