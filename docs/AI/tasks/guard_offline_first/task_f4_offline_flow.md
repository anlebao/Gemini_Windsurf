# Task Card — F4: Offline issue / verify / checkout + sync engine

- **SRS:** §4.3–4.4, §5.1 · **Phụ thuộc:** F3 · **Chặn:** T1/T2
- **Mode:** IMPLEMENT (TDD) · **Gate 5:** không
- **Trạng thái:** ✅ DONE 2026-12-03 (offline services + JS DB/QR/print + 4 pages + 22/22 tests) — merged + deployed; RV sync flow CHƯA chạy (chờ `RV_OWNER_TOKEN` + device creds)

---

## 0. Kết quả implement

| Hạng mục | Kết quả |
|---|---|
| Models | `LocalSession`, `LocalToken`, `LocalPhoto`, `LocalSyncStatus`, `SyncReport` |
| Services | `IssueService` (consume token / vé tạm) · `VerifyService` · `CheckoutService` · `SyncEngine` (batch 50, partial, retry delay) · `GuardClock` · `QrPayloadBuilder` |
| Stores | `IndexedDbSessionStore` + `IndexedDbTokenBatchStore` (JS `guard-db.js`, JSON string) |
| Transport | `HttpOfflineSyncTransport` (device token Bearer) · `TokenReservationService` |
| Device | `DeviceSession` + `JwtPayloadReader` + `UnlockService` |
| Pages | `/unlock` · `/issue` (QR + in vé + remaining) · `/verify` (tìm + checkout) · `/today` (sync + nạp token + danh sách) |
| JS | `guard-db.js` · `guard-qr.js` (+ `qrcode.js`) · `guard-print.js` |
| Tests | 22/22 F4 (Store 8, Sync 10, QR/print 4) · tổng GuardApp.Tests **30/30** |
| Build | `dotnet build VanAn.sln` → **Build succeeded** |

**Ghi chú:** token QR lưu plaintext trong IndexedDB (cần cho sync); device token vẫn mã hoá bằng PIN. Ảnh sync upload qua Gateway; vé không ảnh dùng sentinel `offline/no-photo` (sẽ bỏ khi Domain cho phép ảnh rỗng ở T1/T2).

---

## 1. Scope

- `OfflineSessionStore` (IndexedDB CRUD, queue bền).
- `TokenBatchStore` (reserve, consume, remaining).
- `SyncEngine`: batch ≤50, idempotent, retry backoff, per-item result.
- `ClockSync`: lưu `clockOffsetMs` từ heartbeat.
- Pages: Issue, Verify, Today (offline), Sync badge.
- QR local + in vé (`window.print`).
- Xử lý: batch cạn → vé tạm; token conflict → cảnh báo; partial sync.

Ngoài scope: camera capture (T1/T2).

---

## 2. Files

| Layer | File |
|---|---|
| App | `Services/OfflineSessionStore.cs` |
| App | `Services/TokenBatchStore.cs` |
| App | `Services/SyncEngine.cs` |
| App | `Services/ClockSync.cs` |
| App | `Components/Pages/Issue.razor`, `Verify.razor`, `Today.razor` |
| App | `wwwroot/js/guard-print.js`, `guard-qr.js` |
| Tests | `6_Tests/VanAn.GuardApp.Tests/OfflineSessionStoreTests.cs` |
| Tests | `SyncEngineTests.cs`, `TokenBatchStoreTests.cs`, `ClockSyncTests.cs` |

---

## 3. TDD plan

### Store (8)
- `Save_ThenReload_Persists`
- `Queue_SurvivesSimulatedCrash`
- `Issue_ConsumesOneToken`
- `Issue_NoToken_ReturnsTemporaryTicket`
- `Consume_TokenNotReserved_Throws`
- `Remaining_Decrements`
- `Verify_LocalSession_Found`
- `Checkout_Local_UpdatesStatus`

### Sync (10)
- `Sync_BatchMax50_Splits`
- `Sync_Duplicate_NoNewSession`
- `Sync_Partial_KeepsFailedInQueue`
- `Sync_TokenConflict_MarksItem`
- `Sync_RetryBackoff_Increases`
- `Sync_ClockOffset_Applied`
- `Sync_Photos_AfterSessions`
- `Sync_Offline_NoRequest`
- `Sync_Reconnect_FlushesQueue`
- `Sync_Badge_CountsPending`

### Print/QR (4)
- `QrPayload_ContainsTokenTenantShortCode`
- `Print_RendersTicketDom`
- `Print_WorksOffline`
- `ShortCode_Displayed`

---

## 4. Acceptance

- [ ] 22 test xanh.
- [ ] Issue offline 100% (không gọi server).
- [ ] Reload giữ queue.
- [ ] Sync partial không mất item.
- [ ] In vé offline.
- [ ] Build + guard-check PASS.

---

## 5. RV

`task_rv_sweep.md` L3 (10).
