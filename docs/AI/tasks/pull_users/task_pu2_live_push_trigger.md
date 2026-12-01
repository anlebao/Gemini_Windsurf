# TASK CARD PU2 — TRIGGER "ĐANG LIVE" → PUSH/EMAIL

> Status: ⬜ TODO · SRS: FR-PU2 · Audit: P4/M1-dep · Phụ thuộc: **PU1 phải pass trước (NFR-4)** + nên sau PU3 (có subscriber mà gửi)
> Bài toán: khách đã opt-in cần biết khi shop mở live — kênh re-engage thay Zalo/FB reach. Hiện KHÔNG có trigger nào (LivestreamService không gọi push).
> Phạm vi: CoreHub service + ShopERP setting + tests. KHÔNG viết lại push/email sender.

---

## 1. MỤC TIÊU

Session chuyển Live (publish hook) → khách của tenant đã opt-in nhận push "🔴 {Shop} đang live — vào xem ngay" → tap → `/live/{id}`. Rate-cap chống spam.

**KHÔNG làm:** scheduled streams · push cho khách chưa opt-in · SMS · viết sender mới (reuse R5/R8).

## 2. THIẾT KẾ

### 2.1 Hook điểm kích hoạt

`LivestreamService.OnPublishAsync` — sau khi mark `Status=Live` + `StartedAt` thành công → fire-and-forget `_liveNotify.NotifyLiveAsync(session)` (KHÔNG block webhook response — mediamtx đang chờ).

### 2.2 `ILiveNotifyService` / `LiveNotifyService` (CoreHub)

```
NotifyLiveAsync(session):
  ├─ flag Livestream_PushNotify của tenant OFF → return (FR-PU2.4)
  ├─ rate-cap (FR-PU2.2): last "live push" cho tenant < 6h → return
  │   (lưu SystemSettings key "livepush:last:{tenantId}" hoặc cột trên session — chốt khi implement)
  ├─ query customers của tenant có active PushSubscription (repo đã có)
  ├─ PushNotificationService.SendBulkNotificationAsync(ids, title, body, url=/live/{id})
  │   title: "🔴 {tenantName} đang live"  body: "{sessionTitle} — vào xem ngay"
  └─ (Phase 2 trong card) khách EmailOptIn && !push-sub → BrevoEmailService.SendAsync(template đơn giản)
```

- Failure push/email → log + swallow (NFR-3 fail-open, KHÔNG ảnh hưởng mark-Live).
- `CampaignPushJob` record? — reuse nếu muốn track; tối thiểu log structured (sent/failed). Chốt: log only v1.

### 2.3 Setting

`ShopFeatureSettingsEntity.Livestream_PushNotify` (bool, default true) — pattern giống các flag khác (xuyên entity→DTO→service→`TenantFeatureFlags`). Admin/owner tắt được.

## 3. FILES TẠO/SỬA

- Tạo: `3_CoreHub/Services/LiveNotifyService.cs` (+interface trong `1_Shared/Services/`) · `6_Tests/.../LiveNotifyServiceTests.cs`
- Sửa: `LivestreamService.cs` (gọi notify sau mark Live, fire-and-forget) · `ShopFeatureSettingsEntity`+DTO+migration? (flag mới — check pattern flag trước có cần migration ShopERP SQLite không) · `Program.cs` DI

## 4. TDD — viết trước

- T1 tenant flag OFF → notify bỏ qua, không gọi sender
- T2 rate-cap: 2 session Live trong 6h → chỉ 1 lần gửi (fake clock/repo)
- T3 chỉ gửi customer có subscription (filter đúng repo query — fake trả list)
- T4 sender throw → mark-Live vẫn thành công (fail-open)
- T5 payload đúng: title chứa tên shop, url `/live/{id}` tuyệt đối

## 5. ACCEPTANCE CRITERIA

- [ ] AC1 Publish hook → subscriber nhận push ≤30s, tap vào `/live/{id}`
- [ ] AC2 Live lại trong 6h → không push lần 2
- [ ] AC3 Flag OFF → không push; khách không opt-in → không nhận
- [ ] AC4 Sender lỗi → session vẫn Live bình thường
- [ ] AC5 Tests T1-T5 pass

## 6. RV

- Seed 1 customer test có push-sub → publish session thật trên staging/prod pilot → thiết bị nhận push → tap mở đúng trang.
