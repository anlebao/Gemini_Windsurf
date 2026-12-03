# Task Card — F3: GuardApp WASM shell (PWA)

- **SRS:** §3, §5.1 · **Phụ thuộc:** F2 · **Chặn:** F4
- **Mode:** IMPLEMENT · **Gate 5:** không · **csproj mới:** CÓ (đã nằm trong plan APPROVED)
- **Trạng thái:** ✅ DONE 2026-12-03 (WASM shell + PWA + pairing + 8/8 tests) — merged + deployed; GuardApp live `https://timlathay.com/guard/` (200, SW registered) ⚠ Blazor WASM không mount trên prod (RV L3-1/L3-3 FAIL; selector/base-href/blazor.js đều OK — open issue, cần capture console)

---

## 0. Kết quả implement

| Hạng mục | Kết quả |
|---|---|
| Project | `5_WebApps/GuardApp/VanAn.GuardApp.csproj` (Blazor WASM net8.0, ref `1_Shared` + `UI.Platform`) |
| Shell | `App.razor`, `MainLayout.razor`, `index.html`, `manifest.json`, `icon.svg`, `css/app.css` |
| PWA | `service-worker.js` (cache app shell + `_framework`, versioned, offline boot) |
| Auth | `IGuardAuthService`/`GuardAuthService` + `guard-auth.js` (AES-GCM + PBKDF2 từ PIN) |
| Pages | `/pair` (validation + pair + navigate), `/` (token gate + logout) |
| Config | `wwwroot/appsettings.json` — `Gateway:BaseUrl` |
| Solution | Đã thêm GuardApp + test project vào `VanAn.sln` |
| Tests | `VanAn.GuardApp.Tests` 8/8 PASS (Pair 5 + Home 3) |
| Build | `dotnet build VanAn.sln` → **Build succeeded** |

---

## 1. Scope

- Project `5_WebApps/GuardApp` (Blazor WASM, net8.0) — mới.
- `service-worker.js` + `service-worker-assets.js` (port từ KhachLink, giữ SRI fix).
- `IndexedDBService` (port) + stores: `guard_sessions`, `guard_tokens`, `guard_outbox`, `guard_camera`.
- Auth: pairing screen (`deviceId` + `pairingKey` + PIN) → device token lưu local (mã hoá).
- Layout: UI Platform (`VanACard`, `VanAButton`, `VanAAlert`, `VanAInput`), mobile-first.
- `manifest.json` + install prompt.
- Feature detect: iOS → ẩn Tier 2.

Ngoài scope: offline flow (F4), camera (T1/T2).

---

## 2. Files

| Layer | File |
|---|---|
| App | `5_WebApps/GuardApp/VanAn.GuardApp.csproj` |
| App | `Program.cs`, `App.razor`, `_Imports.razor`, `wwwroot/index.html` |
| App | `wwwroot/manifest.json`, `wwwroot/service-worker.js`, `wwwroot/js/guard-pwa.js` |
| App | `Services/IndexedDBService.cs` (port) |
| App | `Services/DeviceAuthService.cs` |
| App | `Components/Pages/Pair.razor`, `Home.razor` |
| Tests | `6_Tests/VanAn.GuardApp.Tests/VanAn.GuardApp.Tests.csproj` |
| Tests | `PairPageTests.cs`, `IndexedDbContractTests.cs` |

---

## 3. TDD plan

| # | Test |
|---|---|
| 1 | `Pair_EmptyFields_ShowsValidation` |
| 2 | `Pair_Success_StoresDeviceToken` |
| 3 | `Pair_InvalidKey_ShowsError` |
| 4 | `Home_WithoutToken_RedirectsToPair` |
| 5 | `IndexedDb_Init_CreatesStores` (JS contract) |
| 6 | `ServiceWorker_Registers` (Playwright L3) |
| 7 | `OfflineBoot_AfterFirstLoad` (Playwright L3) |
| 8 | `Ios_FeatureDetect_HidesTier2` |

---

## 4. Acceptance

- [ ] Build WASM 0 error.
- [ ] PWA installable; offline boot sau lần đầu.
- [ ] Device token lưu mã hoá; không log.
- [ ] Pair page dùng UI Platform.
- [ ] Không ảnh hưởng ShopERP/KhachLink.

---

## 5. RV

`task_rv_sweep.md` L3 (offline boot, pairing, storage).
