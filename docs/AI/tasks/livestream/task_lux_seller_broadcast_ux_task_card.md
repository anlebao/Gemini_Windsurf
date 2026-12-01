# TASK CARD LUX — LIVESTREAM SELLER UX "QUÉT QR → BẤM PHÁT"

> Status: 🔶 IN PROGRESS (2026-12-01)
> SRS: `docs/specs/SRS_Livestream_SellerUX_v1.0.md` · Phụ thuộc: governance gate `73525a1e` · media plane RTMP→HLS đã production
> Bài toán: seller KHÔNG đọc/gõ kỹ thuật — ≤3 thao tác tới "sẵn sàng phát"; tự động báo đã lên sóng.
> Phạm vi: W1 Grove builder · W2 LiveControl UX (QR+deep-link+poll+re-voice) · W3 tests · W4 RV. KHÔNG làm WHIP browser (deferred sau pilot).
> TDD: viết test T1-T5 trước implement builder (§5).

---

## 1. MỤC TIÊU

Seller tạo phiên → **quét QR / tap "Mở app Larix"** → connection + preset tự đổ vào app → bấm phát → badge tự báo "ĐANG PHÁT". Xóa hoàn toàn copy-paste `rtmp://`/`sk_`, khóa encoder preset 720p30/1500kbps qua Grove URL, re-voice mọi chuỗi kỹ thuật.

**KHÔNG làm trong phase này:** WHIP browser ingest · OBS deep-link (không tồn tại) · endpoint mới trên gateway · thay đổi auth/key model.

## 2. THIẾT KẾ

### 2.1 `LivestreamGroveLink` (3_CoreHub, static, pure — testable)

```csharp
public static class LivestreamGroveLink
{
    // Preset duy nhất v1 — KHÔNG tham số hóa (seller không được chọn):
    // 720p · 30fps · 1500kbps · h264 · keyframe 2s · ABR log · audio 128k/2ch/48k
    public static string BuildUrl(string publishUrl, string? connName = null);
    // → "larix://set/v1/?conn[][url]={enc(publishUrl)}&conn[][name]={enc(name)}"
    //   + "&conn[][overwrite]=on&conn[][active]=on&conn[][mode]=va"
    //   + enc[vid][*] + enc[aud][*] (tất cả param giá trị phải Uri.EscapeDataString)
    // Guard: publishUrl null/empty/not-rtmp(s):// → ArgumentException; connName null → "VanAn Live"
}
```

### 2.2 `LiveControl.razor` — UX mới

- Sau create/rotate: `_groveUrl = LivestreamGroveLink.BuildUrl(_publishUrl, $"VanAn Live {_active.StreamId.ToString()[..6]}")`
- Card "📱 Cài đặt phát sóng — chỉ làm 1 lần":
  - `<img src="/api/orders/order-qr?url={esc _groveUrl}" data-testid="grove-qr-img">`
  - `<a href="{_groveUrl}" data-testid="btn-open-larix">Mở app Larix</a>` (VanAButton/link)
  - 3 dòng hướng dẫn ngắn + "Giữ nguyên cài đặt trong app để không giật lag"
  - `<details data-testid="advanced-setup-details">`: key plaintext + publish URL thô + copy button (giữ cho OBS/nâng cao)
- Signal poll (FR-UX2): timer 5s khi `_active.Status=="created"` → `GetPublicAsync` → cập nhật badge `data-testid="signal-badge"`; stop khi live/ended/rời trang/30ph; >3 lỗi liên tiếp → câu lỗi + stop. Nút "Kiểm tra tín hiệu" `data-testid="btn-check-signal"` = poll 1 lần.
- Re-voice theo bảng SRS FR-UX3 (key→"mã kết nối", rotate→"Tạo mã kết nối mới", error→câu hành động).

### 2.3 Wiring check

- `LivestreamGroveLink` nằm `VanAn.CoreHub.Services` — ShopERP đã reference (`LivestreamApiClient` using cùng ns) → chỉ `@using`/gọi trực tiếp, không DI.
- QR endpoint `/api/orders/order-qr` tồn tại trên ShopERP (không phải gateway) — URL-relative dùng được trong `img src`.

## 3. FILES TẠO/SỬA

- Tạo: `3_CoreHub/Services/LivestreamGroveLink.cs` · `6_Tests/VanAn.Core.Tests/Services/LivestreamGroveLinkTests.cs`
- Sửa: `5_WebApps/ShopERP/Components/Pages/Live/LiveControl.razor` · `docs/guides/livestream-guide.md` §3

## 4. ACCEPTANCE CRITERIA

- [ ] AC1 Seller flow ≤3 thao tác: Tạo phiên → quét QR/tap Mở Larix → bấm phát (không màn nào bắt nhập URL/key)
- [ ] AC2 Grove URL đúng spec Softvelum: prefix `larix://set/v1/` + conn url/name/overwrite/active/mode + enc vid/aud preset — T1-T5 PASS
- [ ] AC3 Badge "Chưa nhận tín hiệu" → "ĐANG PHÁT" tự đổi ≤10s sau publish hook; polling dừng (không còn request lặp)
- [ ] AC4 Key/`sk_` không lộ mặc định — chỉ trong collapsible nâng cao
- [ ] AC5 Không chuỗi "rtmp/stream key/server/bitrate" ngoài collapsible + guide
- [ ] AC6 Governance regression: global OFF/grant thu → create vẫn chặn + câu lỗi tiếng người bán
- [ ] AC7 Rời trang khi đang poll → timer dispose (không leak)
- [ ] AC8 guard-check + build 0 errors + Core.Tests sweep PASS

## 5. TEST CASES (TDD — viết trước)

- T1 Build cơ bản: prefix + `conn[][url]` encoded + name + overwrite/active/mode
- T2 Preset đủ: res=1280x720 fps=30 bitrate=1500 format=avc keyframe=2 ABR=1 + aud 128/2/48000
- T3 Encode round-trip: publishUrl chứa `?secret=sk_+&=` → decode lại nguyên vẹn
- T4 connName default + unicode/space encode
- T5 Guard: null/empty/non-rtmp → ArgumentException
- T6 (page, tay/Playwright sau): QR img src chứa groveUrl encoded; href nút = groveUrl; badge đổi khi status live

## 6. RV CHECKLIST (production, sau deploy)

- [ ] R1 `/live` load sạch console; `grove-qr-img` HTTP 200
- [ ] R2 `btn-open-larix` href parse được `larix://set/v1/` + decode conn url = publish URL + secret đúng
- [ ] R3 Scan QR bằng máy thật (iOS camera + Android Larix Grove scan) → connection import + preset áp
- [ ] R4 Publish ffmpeg test `rtmp://live.timlathay.com/live/{id}?secret=` → badge đổi ≤10s; end → polling stop
- [ ] R5 Governance: `/admin/livestreams` vẫn list + force-end; grant OFF → /live báo chưa cấp
- [ ] R6 Extend `6_Testing/rv-scripts/livestream-infra-sweep.mjs` nếu có check tĩnh được (route/UI 200)

## 7. LOG

- 2026-12-01: card created — SRS v1.0 approved by user (bypass mode, "duyệt phương án bạn đưa luôn")
