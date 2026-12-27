# VANAN CAPABILITY MAP — "feature → owner file" index

> **Mục đích:** tránh viết lại tính năng đã có (duplication) và giảm thời gian trace code.
> **Lazy-load:** đọc khi ANALYZE feature mới hoặc trước khi viết service/component mới.
> **Duy trì:** khi thêm capability mới → thêm 1 dòng vào bảng trong cùng commit.
> Anti-dup được enforce thêm bởi `AntiDuplicationTests` (Architecture.Tests) + rule T5.

## Search & Discovery

| Capability | Owner (single source) | Consumers / ghi chú |
|---|---|---|
| Tenant/member search (fuzzy, didYouMean) | `2_Gateway/Services/TenantSearchService.cs` (`ITenantSearchService`) → endpoint `/api/tenants/search` | **CẤM** implement matcher/normalize/fuzzy riêng (rule governance). Controller: `PublicSearchController.cs` |
| Search UI public (pill bar + "Ý bạn là") | `UI.Platform/Components/Composite/VanAnPublicSearchBar.razor` + `VanAnDidYouMeanChip.razor` | Mọi search UI trên public surface PHẢI dùng — KhachLink/Directory/portal |
| Search correction store (client) | `UI.Platform/Services/SearchCorrectionStore.cs` | Undo "Ý bạn là" state |
| Semantic search | `3_CoreHub/Infrastructure/SemanticSearch/SemanticSearchService.cs` | Khác domain với tenant search — embedding-based |
| Featured product search | `2_Gateway/Services/FeaturedProductSearchService.cs` | Catalog feature, không phải tenant search |
| Order-item preference hint | `5_WebApps/ShopERP/Services/CustomerPreferenceService.cs` (`PreferenceHintMatcher`) | Match item↔preference, KHÔNG phải text search |

## QR / Deep-link / Payload

| Capability | Owner | Consumers / ghi chú |
|---|---|---|
| QR scan handler (in-app) | `5_WebApps/KhachLink/Pages/Scan.razor` — `HandleQRCodeDetected` + `TryGetLocalRoute` | Parse: `/qr/claim`, `?ref=`, `QRCodePayload` JSON, **local URL routes** (whitelist `LocalRoutePrefixes`) |
| Combo-buy QR | emit từ ShopERP (`/combo-buy/{guid}`) | Consumer: `Scan.razor` (đã fix T5) + camera OS → URL |
| Referral `?ref=` | `Scan.razor` + salesman referral flow | BC2 reuse, không viết attribution mới |
| Store deep-link | `/store/{slug}` → `Store.razor` | Instance context resolve server-side |

## Orders & Checkout

| Capability | Owner | Consumers / ghi chú |
|---|---|---|
| Order creation + source of truth | `2_Gateway` (PG) — ORDER CREATOR + ROUTED ASYNC DELIVERY (Option C) | KhachLink gửi ProductName+VatRate snapshot; Gateway KHÔNG query Products |
| Order delivery to kitchen/POS | NATS `vanan.cloud.order.created.{shopInstId}` → ShopERP replica (SQLite) | Routed by ShopInstances table — multi-VPS |
| Order status sync back | SQLite→PG (kitchen/POS updates) | Chiều ngược chỉ status |
| Cart/order-type shared state | `SetOrderTypeAsync` + `LoadCartFromStorageAsync` (KhachLink) | Mọi write path PHẢI stamp shared state (pattern L4 probe) |
| Product catalog (per-tenant) | ShopERP SQLite | Gateway PG không chứa Products |
| Venue slots (bàn/phòng/ghế) | `5_WebApps/ShopERP/Services/VenueSlotService.cs` — registry SQLite-only; `Order.SlotCode` free-form (shared) | Board `/pos/tables` derive status từ Orders; admin `/settings/slots`; pickers POS/OrderQr; label theo `ShopFeatureSettings.VenueType` → `VenueTerminology` |

## Accounting / Vouchers

| Capability | Owner | Consumers / ghi chú |
|---|---|---|
| Phiếu chứng từ (voucher framework) | `3_CoreHub/Services/Vouchers/VoucherFramework.cs` — `VoucherTypeRegistry` + `IVoucherPostingStrategy` | **CẤM** form riêng copy-paste; 5 bước đồng bộ bắt buộc (governance §VOUCHER PLATFORM) |
| Accounting DB | `IAccountingDbContext` → PostgreSQL (ADR-001, always online) | ShopERP đăng ký qua `UseNpgsql` trong Program.cs |
| Smart Entry (NL → phiếu) | `ResolveByIntent` trong voucher framework | Không hardcode route trong ApplyParse |
| Registration procedure framework | `3_CoreHub/Services/BusinessRegistration/RegistrationProcedureFramework.cs` | |

## Instance / Tenant / Profile

| Capability | Owner | Consumers / ghi chú |
|---|---|---|
| KhachLink instance config + NavFlags | Gateway `/api/v1/khachlink-instances/by-domain/{domain}` → `KhachLinkNavFlagsDto` | Public endpoint — verify flag qua đây trước khi đoán gating bug |
| Instance profile presets | Reseller preset = all-true NavFlags | `ShowScan`, `ShowQrClaim`... cascade `NavFlags` trong KhachLink |
| Multi-tenancy enforcement | `IMustHaveTenant` + `TenantId` (TEXT via TenantIdConverter) | Cấm `EF.Property<Guid>` cho TenantId (Pattern #1) |
| Hồ sơ pháp lý TMĐT (BCT) + trang chính sách storefront | `3_CoreHub/Services/Compliance/TenantLegalComplianceService.cs` + validator `1_Shared/.../TenantAggregate/TenantLegalProfileValidator.cs` | PG-only; public endpoint `StoreLegalController` không trả CCCD/số ĐKDN/STK |
| Hồ sơ TMĐT (BCT) — ShopERP settings UI | `5_WebApps/ShopERP/Components/Pages/Settings/TmdtProfile.razor` + `5_WebApps/ShopERP/Services/TmdtProfileApiClient.cs` (`/settings/tmdt-profile`) | Thin UI Platform form gọi `GET/PUT /api/v1/tenants/me/legal-profile` (giữ role thật trong JWT cho masking CCCD); validate ở API |
| ShopInstances routing table | Gateway PG | Route orders → đúng VPS |
| Storefront pháp lý TMĐT (footer + legal pages + checkout consent) | `5_WebApps/KhachLink/Services/Http/StoreLegalHttpService.cs` + `Components/StoreLegalFooter.razor` + `Pages/StoreLegal.razor` | HTTP-only qua Gateway `StoreLegalController`; opt-in khi `legal-disclosure` trả 200 |

## Auth / Identity

| Capability | Owner | Consumers / ghi chú |
|---|---|---|
| JWT | `3_CoreHub/Services/JwtTokenService.cs` (`IJwtTokenService`) | Mock trong ComponentTestBase cho bUnit |
| Login (no MFA — RV path) | `/api/platform/login` → `PlatformUserLoginController` (riêng, không qua UI page) | UI `/Login` mới có MFA step-2 |
| DevLoginController | DEBUG-build only (compile-out Release) | KHÔNG dùng được trên prod |
| DevToken__Secret | Inline env var only — xem `.devin/rules/dev-token-secret.md` | CẤM persist; unset mặc định |
| Customer token (KhachLink) | `IDataProtector`, purpose `CustomerToken.v1`, app `VanAnShopERP` | Mint qua tool trên VPS (RV rule file) |
| MFA trusted-device cookie | `va_mfa_trust` (30 ngày) | storageState reuse trong specs |

## Test / CI / Tooling

| Capability | Owner | Consumers / ghi chú |
|---|---|---|
| Test-discipline checks (T1/D2) | `scripts/test-discipline-check.ps1` | pre-commit hook + ci.yml guard-check + guard-check.ps1 |
| Test slicing (local) | `scripts/test-slice-map.json` | Core.Tests slices theo changed files |
| Pre-push smoke | `scripts/ci-smoke.ps1` | Incremental build map file→csproj; `SMOKE_TESTS=1` targeted tests |
| Full local pipeline | `scripts/ci-full.ps1` (CI_FULL=1) | `ci-quick.ps1`, `ci-local.ps1` = variants |
| Full guard | `guard-check.ps1` (root) | Build + analyzers + sliced tests |
| CI exclusions (test suites) | `.devin/test-ci-exclusions.txt` | E2E/Load deliberately off push-gate |
| Component test base | `6_Tests/.../ComponentTestBase.cs` | Mock mặc định cho service phổ biến (rule T2) |
| bUnit suites | ShopERP.Tests (426+) + GuardApp.Tests | Wired vào ci.yml |

## RV / Deploy

| Capability | Owner | Consumers / ghi chú |
|---|---|---|
| RV methodology (5 layers) | `.devin/rules/runtime-verification.md` | +Positive-Data Assertion (T4) |
| RV scripts | `6_Testing/rv-scripts/*.mjs` + `rv-*.js` root | Sweep-first, re-run được |
| E2E specs | `6_Testing/e2e-tests/*.spec.ts` | Gate 4: UI layout change → bắt buộc spec |
| CD multi-VPS | `.github/workflows/cd-multivps.yml` — rule `.devin/rules/cd-deployment.md` | `*_REMOTE_HOST` 3-chỗ wiring |
| Metering "Phí nền tảng" | `8_Metering/` + `MeteringApiClient` (per-app: Gateway/Directory/ShopERP) | Rule `.devin/rules/metering.md` — wallet/topup semantics |

## Domain single-source

| Capability | Owner |
|---|---|
| Mọi domain entity | `1_Shared/Domain.cs` + `1_Shared/Domain/` — Single Source of Truth |
| Single-Identity pattern | `BaseEntity.Id` = business key value (constructor sync `Id = FooId.Value`, `Ignore(e => e.FooId)`) |
| AccountingEntry | 100% immutable — reversal only |

---
*v1 — 2026-12-13. Chưa đầy đủ: mở rộng khi đụng feature chưa có dòng (rule: 1 commit thêm feature = 1 dòng thêm vào map).*
