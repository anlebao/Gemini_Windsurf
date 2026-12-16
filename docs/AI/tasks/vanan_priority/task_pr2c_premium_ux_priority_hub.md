# TASK CARD PR2C — PREMIUM UX + PRIORITY HUB + VANITY ENTRY

> Status: ✅ RV PRODUCTION PASS (2026-12-16, commit `cc52a249`, CD deploy SUCCESS) — T1–T34: 4346/4346 Core · 402/403 Integration (1 fail = Docker/Testcontainers env, pre-existing) · 764/764 ShopERP · E2E spec `priority-hub-vanity.spec.ts` gated `isTierEnabled('e2e')` · SRS §8/AC-12 · Master plan Phase 2/PR2C
>
> **RV evidence (prod, tenant pilot a5b6c7d8):**
> - Vanity: DNS wildcard `*`.khachvip.online + `priority` A→136.85.94.119 (GoDaddy API); wildcard cert `*.khachvip.online` issued via DNS-01; `KhachLinkInstance` profile=Priority registered; `https://priority.khachvip.online` + `/priority` → 200; manifest premium theme `#0A0A0A`; by-domain API → profile `Priority`.
> - `GET /api/v1/priority/me/experience` → elevation `PriorityPremium`, `canGeneratePresentationPass:true`, `canUseConcierge:true`.
> - `POST /me/presentation-pass` → 200 `passToken` + `qrPayload` `vanan-priority-pass:v1:` + `ttlSeconds:120` + QR PNG.
> - Staff scan `POST /api/v1/priority/staff/presentation-checkin` (ShopERP, Bearer staff JWT) → 200 session `29c8cfeb`, `displayNameMasked:"R***"`, method Qr; dedup → `deduped:true` same sessionId; invalid → 400 `INVALID_PASS`; wrong tenant → 403 `TENANT_MISMATCH`; expired (>120s) → 410 `PASS_EXPIRED`; mint rate-limit → 429 sau 5 req/phút. Outbox `PriorityPresentationPassScanned` processed ×2.
> - Session lifecycle: ack→complete `ok:true`; DB `Active→Completed`.
>
> **Findings:**
> - Consent revoked customer: `/me/experience` vẫn báo `canGeneratePresentationPass:true` (flags-only) nhưng mint 403 `PRIORITY_NOT_ELIGIBLE` — capability check không đánh giá consent → over-promise ở UI. Minor UX inconsistency, backlog candidate.
> - Ops note: `Customers.PhoneNumber` encrypted at-rest (DataProtection value converter) ở CẢ SQLite lẫn PG — cấm UPDATE plaintext trực tiếp vào cột này (gây CryptographicException khi enumerate). Dev-token chỉ tạo customer ở SQLite (không sync PG) → opt-in Gateway yêu cầu customer tồn tại ở PG.
> Phạm vi: premium visual elevation bằng UI Platform tokens, Priority Hub `/priority`, vanity entry `priority.khachvip.online` qua KhachLinkInstance, digital membership card + QR cá nhân ngắn hạn, concierge 1-chạm reuse conversation layer, service moments ở Profile/Checkout. KHÔNG xây app/csproj mới, KHÔNG voice/video concierge (PR4A), KHÔNG AI guidance (PR4B), KHÔNG phụ thu/checkout pricing (PR2D), KHÔNG privacy dashboard đầy đủ (PR1C).
>
> **CARD NHẠY CẢM — UX nhưng security/privacy vẫn là gate:**
> - Premium elevation quyết định bởi server (`Priority Mode ON`), không tin class/flag client tự set.
> - Vanity host chỉ là entry/acquisition surface; không tự cấp quyền Priority. Khách chưa đủ điều kiện phải thấy marketing + lối gia nhập, không dead-end.
> - QR cá nhân tuyệt đối không chứa `customer_token`, `CustomerId` plaintext, phone hay full identity. Chỉ chứa opaque signed pass ngắn hạn.
> - Mass-market regression là acceptance gate: khách không Priority trên domain thường không đổi theme/journey.
> - **TDD bắt buộc:** viết test T1–T34 (§6) TRƯỚC, xem fail, mới implement. bUnit cho UI token/elevation; integration/API cho pass + eligibility; E2E cho vanity + regression mass-market.

---

## 1. QUYẾT ĐỊNH ĐÃ CHỐT (không tranh luận lại)

| # | Quyết định | Hệ quả |
|---|---|---|
| C1 | Premium UX là **elevation trong cùng KhachLink PWA**, không app riêng | Một codebase, một install, một identity. Không tạo csproj/host mới (D-ARCH1/D-UX1). |
| C2 | Visual elevation implement bằng **UI Platform token scope mới**, không dùng `ThemeType.Premium`/CSS tenant theme hiện có làm giải pháp chính | Audit cho thấy `ThemeType.Premium` đã có nhưng là tenant theme CSS (`premium.css`) còn `UI.Platform/Services/ThemeProvider.cs` chỉ là provider tối thiểu. PR2C phải thêm token/scope đúng UI Platform, không copy CSS rời vào KhachLink. |
| C3 | Ngoài vanity entry, **Priority Mode ON là đủ** để elevate Hub/Profile/Checkout — không phụ thuộc tier | Chốt Q4. Tier chỉ hiển thị trên thẻ thành viên, không là điều kiện visual. |
| C4 | Vanity entry được phép premium-styled cho marketing/anonymous surface, nhưng không cấp priority data/action | Host chỉ quyết định landing route + marketing shell. Mọi membership/action vẫn qua token + server eligibility. |
| C5 | `priority.khachvip.online` là một `KhachLinkInstance` platform-level với profile mới `Priority = 6` | Không hardcode host trong Blazor. Host detection reuse chain by-domain đã có. `OwnerTenantId=null`, `TenantId=Guid.Empty` theo pattern platform instance. |
| C6 | Không thêm nginx server block nếu wildcard hiện có đã match subdomain | Audit: `nginx/templates/vanan.multivps.conf.template` wildcard `~^(?!api2\.|app2\.|www2\.|diemthuong2\.).+\.${VANAN_DOMAIN}$` đã route subdomain còn lại về KhachLink. Q5 còn lại là DNS + cert SAN/expand + instance registration + verify. Chỉ thêm block nếu thực tế cert/nginx không cover. |
| C7 | QR cá nhân là **presentation pass ngắn hạn** (120 giây), signed/encrypted server-side, opaque | Không dùng customer token trong QR. Payload bảo vệ chứa customerId/tenant/expires/nonce nhưng ciphertext opaque; client/QR không hiển thị plaintext. |
| C8 | QR cá nhân phải dùng được cho staff check-in, không chỉ là hình trang trí | PR2C thêm staff scan/check-in consumer tối thiểu trong ShopERP. Dùng cùng session creation service của PR2A; nếu PR2B inbox chưa merge thì mount action ở `/counter/customer-context` hiện có, không đợi PR2B. |
| C9 | Concierge 1-chạm reuse **RealtimeChatPanel/conversation layer hiện có**, không xây concierge backend mới | Gateway `api/public/concierge` hiện phục vụ platform/directory pseudo-context, không phải tenant service. Hub dùng conversation Shop/{tenantId} giống Store.razor; voice/video là PR4A. |
| C10 | Service moments ưu tiên correctness hơn visual | Hub phải chào đúng greeting server-computed. Checkout badge chỉ informational, không tính/hiển thị phụ thu (PR2D). Staff-facing name/preference thuộc PR2B, không duplicate. |
| C11 | Profile/checkout visual elevation là scoped, additive, không global reskin | Non-priority không được nhận class/token scope. Không đổi layout mass-market hoặc theme tenant hiện có. |
| C12 | Privacy dashboard chỉ là lối tắt trong Hub | PR1C mới implement dashboard/audit. PR2C không fake dashboard. Nếu endpoint chưa có, link tới privacy settings/consent surface hiện có hoặc ẩn với trạng thái "sắp ra mắt" được product duyệt — không dùng dead button. |
| C13 | Additive schema/API/enum only | `KhachLinkProfile` append value 6; không reorder. `CustomerIdentityResponse` chỉ additive fields. Không alter bảng cũ ngoài nullable nếu thật sự thiếu từ PR1D/PR2A. |
| C14 | Không hardcode tenant/customer/domain trong production code | `priority.khachvip.online` chỉ xuất hiện ở ops checklist/seed script môi trường hoặc test fixture rõ ràng, không trong UI logic. |

---

## 2. AUDIT HIỆN TRẠNG / CODE REUSE (evidence đã verify)

| Nhu cầu | Hiện có | Cách reuse / hệ quả |
|---|---|---|
| UI Platform tokens | `UI.Platform/Tokens/ColorTokens.cs`, `UI.Platform/Tokens/Theme.cs` | mở rộng token model; không tạo CSS ad hoc trong page |
| ThemeProvider hiện tại | `UI.Platform/Services/ThemeProvider.cs` chỉ list default/dark/light/blue/green | không giả vờ đã có theme engine đầy đủ; implement scope/token mới thay vì phụ thuộc provider hiện tại |
| Tenant themes | `ThemeType` trong `1_Shared/Domain.cs` + `1_Shared/Extensions/ThemeTypeExtensions.cs` (`ToCssClass`) + `5_WebApps/KhachLink/Components/DynamicThemeProvider.razor` | Premium tenant theme đã tồn tại nhưng là tenant theme, không phải VIP eligibility elevation. Không dùng làm cơ chế chính. |
| Layout theme/class + instance style | `5_WebApps/KhachLink/Components/Layout/KhachLinkLayout.razor` | reuse `GetThemeClass`, instance style override, `_navFlags`; thêm priority-entry detection + root redirect (không wrap toàn layout) |
| Instance routing | `KhachLinkInstance` entity `1_Shared/Domain/Aggregates/KhachLinkAggregate/KhachLinkInstance.cs` | platform sentinel `TenantId=Guid.Empty`, canonical lowercase host-only, OwnerTenantId nullable |
| Instance nav presets | `KhachLinkNavFlags.ForProfile` `1_Shared/Domain/Aggregates/KhachLinkAggregate/KhachLinkNavFlags.cs` | append Priority preset; mặc định vẫn full commerce để không làm mất chức năng khách VIP |
| Client instance cache | `KhachLinkInstanceHttpService.GetByCurrentDomainAsync` | reuse — không query domain thủ công từng page |
| Manifest/head-meta per host | `2_Gateway/Controllers/PublicKhachLinkIconController.cs`; nginx KhachLink rewrite `/manifest.json` + `/api/public/khachlink-instances/head-meta` | chỉ cần thêm profile description/icon fallback; chain đã tự động theo host |
| Wildcard nginx | `nginx/templates/vanan.multivps.conf.template` wildcard block | không duplicate server block trừ khi cert/DNS thực tế fail |
| Customer token validation | `2_Gateway/Services/CustomerTokenValidationHelper.cs` | priority experience/pass endpoints validate phân biệt 401 vs downstream 503 |
| Customer self identity | ShopERP `CustomerIdentityController.GetMe` + Gateway forward `api/customer-identity/me` | additive greeting fields cho self-service moment; không endpoint song song nếu không cần |
| Membership tier/points | `CustomerIdentityResponse.Tier/PointBalance` đã có | membership card dùng lại, không xây loyalty mới |
| Active session | PR2A `PriorityVisitSession` + customer `GET /api/v1/priority/sessions/active` | Hub hiển thị phiên hiện tại qua read endpoint, không suy từ `StoreVisitEvent` |
| QR generation | QRCoder server-side đã có trong `3_CoreHub/Services/QrCodeService.cs` + `VanAn.ShopERP.csproj` | ShopERP render PNG base64/data URI khi mint pass; KhachLink chỉ hiển thị ảnh, không thêm generator WASM mới |
| QR scanner staff | ShopERP đã có `5_WebApps/ShopERP/wwwroot/js/qr-scanner.js` + `5_WebApps/ShopERP/wwwroot/js/lib/qr/html5-qrcode.min.js`, dùng bởi Guard `5_WebApps/ShopERP/Components/Pages/Guard/Scan.razor` | reuse interop/static assets sẵn có trong ShopERP; không copy từ KhachLink và không extract UI.Platform trừ khi cả hai app cần một contract chung sau này |
| Conversation human chat | `UI.Platform/Components/Realtime/RealtimeChatPanel.razor`; Store.razor SubjectType `Shop` | concierge card mount/navigation reuse đúng pattern identity customer/device |
| Unified inbox route | `5_WebApps/KhachLink/Pages/Inbox.razor` | có thể deep-link thread nếu conversationId đã có; không bắt buộc MVP |
| Booking/store context | LastInteraction/active tenant patterns trong KhachLink | concierge target tenant resolution phải deterministic; không query cross-tenant |
| Customer greeting fields | `Customer.PreferredName/Salutation/NameSource`, guard `CanDisplayPreferredName` | server compute greeting cho self response; không để UI tự suy diễn privacy rules |

---

## 3. DATA MODEL / API CONTRACT — ADDITIVE ONLY

### 3.1. Append enum `KhachLinkProfile`

File: `1_Shared/Domain/Aggregates/KhachLinkAggregate/KhachLinkProfile.cs`

```csharp
public enum KhachLinkProfile
{
    FullCommerce = 0,
    Directory = 1,
    Logistics = 2,
    JobMarket = 3,
    Reseller = 4,
    Hoptacxa = 5,
    /// <summary>Type 7 — priority/premium entry point. Commerce vẫn available; hub là home.</summary>
    Priority = 6
}
```

`KhachLinkNavFlags.ForProfile(Priority)` trả `new KhachLinkNavFlags()` (all commerce defaults). Không hide cart/orders/scan vì priority member vẫn là khách mua hàng. Nếu product muốn khác sau, override từng instance — không hardcode.

### 3.2. Không tạo table cho theme/pass

- Premium elevation là runtime/server-driven state, không persist per-user ngoài `Customer.PriorityMode` từ PR1D.
- Presentation pass là signed protected token ngắn hạn, không persist. Vì TTL 120s và replay scan trả về cùng open session nhờ PR2A `OpenSessionKey`, không cần revocation table ở MVP. Nếu threat model yêu cầu revoke, thêm bảng ở PR security riêng — không âm thầm mở scope.
- Không thêm cột vào `KhachLinkInstances`; profile/style/icon fields hiện đủ.

### 3.3. Priority experience API — Gateway public

`GET /api/v1/priority/me/experience?tenantId={guid?}`

Headers: `X-Customer-Token`. Query `tenantId` optional nhưng bắt buộc nếu caller muốn `activeSession`/capabilities tenant-specific.

Response 200:

```json
{
  "isPriority": true,
  "priorityMode": true,
  "elevation": "PriorityPremium",
  "activeSession": {
    "sessionId": "guid",
    "tenantId": "guid",
    "checkedInAtUtc": "...",
    "expiresAtUtc": "...",
    "status": "Active"
  },
  "capabilities": {
    "canUsePriorityHub": true,
    "canGeneratePresentationPass": true,
    "canUseConcierge": true
  }
}
```

Rules:
- 401 khi token invalid/expired; 503 khi downstream unavailable như pattern `CustomerTokenValidationHelper`.
- `isPriority=false` vẫn 200 nếu token hợp lệ nhưng chưa enroll; `elevation="None"`, capabilities false. Không 403 vì Hub cũng là acquisition surface.
- `activeSession` có thể null. Chỉ đọc khi `tenantId` hợp lệ được truyền vào; forward tới `GET /api/v1/priority/sessions/active` của PR2A. Không scan/aggregate active sessions cross-tenant trong PR2C vì mỗi tenant có thể nằm trên ShopERP/VPS khác nhau.
- `capabilities.canGeneratePresentationPass` là tenant-specific: nếu thiếu `tenantId` hoặc tenant `Priority_Enabled=false` thì false. `canUsePriorityHub/canUseConcierge` là membership-level theo Priority Mode; việc resolve concierge target tenant là trách nhiệm Hub/flow sau, không làm capability này false chỉ vì chưa có tenant context.
- Không trả CustomerId, phone, full name trong experience response. Identity/greeting lấy qua self endpoint riêng.

### 3.4. Customer self greeting additive fields

Mở rộng `CustomerIdentityResponse` trong `5_WebApps/ShopERP/Controllers/CustomerIdentityController.cs` (additive):

```csharp
public string? PreferredName { get; set; }
public string? Salutation { get; set; }
public string GreetingDisplayName { get; set; } = string.Empty;
```

Rules:
- `GreetingDisplayName` server-computed: nếu `PreferredName` hợp lệ theo `NameSource/CanDisplayPreferredName` thì dùng preferred; nếu không thì dùng `FullName` cho **self surface**.
- Không trả `NameSource` ra client trừ khi product/privacy yêu cầu — MVP không cần.
- Vì đây là self endpoint, full name hiện đã trả sẵn; không tạo privacy exposure mới. Staff projection vẫn do PR2B server-side filter, không reuse response này cho staff.
- Gateway forward hiện có pass-through nên không cần thay shape.

### 3.5. Presentation pass APIs

#### Customer tạo pass

`POST /api/v1/priority/me/presentation-pass`

Headers: `X-Customer-Token`; body `{ "tenantId": "guid" }`.

Response 200:

```json
{
  "passToken": "opaque-protected-token",
  "qrPayload": "vanan-priority-pass:v1:opaque-protected-token",
  "qrImageDataUri": "data:image/png;base64,...",
  "expiresAtUtc": "...",
  "ttlSeconds": 120
}
```

Rules:
- Gateway validate customer token + tenant Priority enabled + customer priority mode/consent theo PR1B/PR1D rồi forward internal ShopERP.
- ShopERP tạo protected payload purpose riêng, ví dụ `PriorityPresentationPass.v1`, fields `{customerId, tenantId, expiresAtUtc, nonce}`; render QR PNG server-side bằng QRCoder ECC-Q theo precedent `QrCodeService`.
- TTL 120s cố định MVP. Không config per-tenant để tránh attack surface/config drift.
- Response không bao giờ là `CustomerToken` hiện có.
- Nếu customer không eligible → **403 `PRIORITY_NOT_ELIGIBLE`** vì đây là action, không phải browse marketing.

#### Validate/resolve pass — internal service only, KHÔNG public endpoint

MVP không expose public resolve/verify API. QR payload là operational credential cho staff scanner, không phải link công khai. Staff check-in endpoint gọi `IPriorityPresentationPassService.Validate` nội bộ để lấy `{customerId, tenantId, expiresAtUtc, nonce}` rồi enforce tenant/role/session.

Rules privacy/security:
- Invalid/expired/tampered/wrong-purpose → fail chung, không leak chi tiết cho attacker.
- Masked display chỉ trả trong response staff authenticated, đủ đối chiếu người đang đưa điện thoại. Nếu preferred name hợp lệ thì ưu tiên preferred + mask phần còn lại; nếu không dùng first token + mask.
- Không trả CustomerId/phone/full name qua API staff scan response.
- Rate-limit cả customer create pass (per customer+tenant) và staff check-in (per staff+tenant/IP). Token entropy cao và TTL ngắn.
- Không log full token ở Information level.

#### Staff scan check-in — authenticated ShopERP

`POST /api/v1/priority/staff/presentation-checkin`

Headers/auth: staff/owner ShopERP hiện có. Body `{ "qrPayload": "...", "tenantId": "guid" }`.

Response 200/201:

```json
{
  "sessionId": "guid",
  "customerDisplayNameMasked": "A. L***",
  "checkInMethod": "Qr",
  "status": "Active",
  "deduped": false,
  "expiresAtUtc": "..."
}
```

Rules:
- Chỉ Owner/Staff tenant hiện tại. Tenant trong JWT/context phải khớp body tenant.
- Validate protected pass; wrong tenant/expired/tampered → 400/410/403 rõ ràng.
- MVP coi presentation pass là **short-lived capability**: consent/eligibility đã được enforce khi tạo pass tối đa 120s trước đó. Scan-time không recheck lại bằng một endpoint riêng trong MVP; rủi ro revocation trong cửa sổ ≤120s phải được security/privacy sign-off (OQ-9). Nếu không được chấp nhận, phải bổ sung internal purpose-check của PR1B trước khi implement staff scan.
- Gọi cùng application service tạo `PriorityVisitSession` của PR2A với `PriorityCheckInMethod.Qr`; không duplicate session logic.
- Nhờ `OpenSessionKey`, scan lặp trong TTL trả `deduped=true` + session hiện có, không tạo visit/outbox duplicate.
- Audit server-side: staffUserId, tenantId, sessionId, pass nonce hash, timestamp. Không log token.

### 3.6. Priority Hub client contracts

KhachLink service mới (không csproj mới):
- `Services/Http/PriorityExperienceHttpService.cs` — gọi experience/pass/active session.
- `Services/PriorityElevationState.cs` hoặc scoped service cache ngắn (30–60s) để tránh gọi API lặp mỗi component.
- Không persist priority eligibility vào localStorage như truth; chỉ cache display tạm nếu cần offline, có expiry rõ. Quyền action luôn server check lại.

---

## 4. IMPLEMENTATION

### 4.1. UI Platform premium token scope — trái tim của AC-12(c)

Mục tiêu: implement visual elevation hoàn toàn qua token system, không custom CSS rời trong KhachLink.

Thêm trong `UI.Platform/Tokens`:

```csharp
public static class PriorityElevationTokens
{
    public const string Background = "#0A0A0A";
    public const string Surface = "#141414";
    public const string SurfaceRaised = "#1D1A12";
    public const string Border = "#3A321E";
    public const string Accent = "#D4AF37";
    public const string AccentSoft = "#F0E68C";
    public const string TextPrimary = "#F8F5EA";
    public const string TextSecondary = "#C7C0AA";
    public const string Success = "#8CCB9B";
    public const string Warning = "#E4C56A";
    public const string Error = "#E98A8A";
    public const string RadiusCard = "1rem";
    public const string ShadowRaised = "0 12px 32px rgba(0,0,0,.45)";
    public const string FontDisplay = "Georgia, 'Times New Roman', serif";
}
```

Thêm component UI Platform, ví dụ `UI.Platform/Components/Theming/PriorityElevationScope.razor`:

```razor
<div class="vanan-priority-elevation" style="@BuildCssVariables()">
    @ChildContent
</div>
```

Requirements:
- `BuildCssVariables()` render CSS custom properties từ C# constants (`--vanan-priority-bg`, `--vanan-priority-accent`, ...). C# là single source of truth; không duplicate giá trị vào static CSS riêng.
- CSS scoped của component chỉ consume variables (`color: var(--vanan-priority-text-primary)`), không hardcode palette lần hai.
- New Hub/Profile/Checkout surfaces dùng atomic `VanAnButton/VanAnCard/VanAnAlert` (Bootstrap adapter). `PriorityElevationScope` được phép map token vào Bootstrap CSS variables cho descendants (`.btn-primary`, `.card`, `.alert`...) trong chính scoped CSS của scope component. Không sửa core atomic components nếu cascade này đủ — điều đó giảm regression.
- Chỉ sửa một core component khi nó hardcode màu và không thể nhận cascade (đặc biệt legacy `VanA*`). Mọi sửa như vậy phải dùng fallback đúng giá trị hiện tại, ví dụ `background-color: var(--vanan-priority-accent, #0d6efd);`, và phải nằm trong list test T5/T6. Không ép toàn bộ UI Platform đổi trong PR này.
- Không reuse `theme-premium` CSS tenant làm eligibility. Có thể tồn tại song song cho tenant theme cũ; regression test phải chứng minh tenant Premium vẫn như cũ.
- Motion tinh tế nếu thêm phải respect `prefers-reduced-motion` và token duration hiện có/mới.

### 4.2. Server-driven elevation service

Implement `GET /api/v1/priority/me/experience` ở Gateway:
- Validate token qua helper hiện có.
- Resolve canonical customer flags do PR1D sở hữu (`PriorityEnabled`, `PriorityMode`). Không tạo duplicate flags.
- Tenant feature `Priority_Enabled` chỉ ảnh hưởng active session/pass theo tenant, không ảnh hưởng membership global visual nếu customer Priority Mode ON.
- `elevation = PriorityPremium` iff `priorityMode=true` (và customer active/enrolled theo PR1D). Không tier threshold.
- Nếu active session read cần ShopERP multi-VPS, reuse resolver pattern `ProductsController.ResolveShopErpClientAsync` hoặc extract shared helper nếu đã có; timeout ngắn, fail-open activeSession=null nhưng vẫn trả eligibility. Lỗi downstream không được làm khách Priority mất visual.

KhachLink `PriorityExperienceHttpService`:
- cache scoped 30–60s, invalidate sau check-in/checkout/priority mode change.
- API fail transient: giữ theme neutral, không nhầm thành eligible; Hub vẫn hiện retry.
- API 401: không logout user ở đây — auth flow hiện có quyết định.

### 4.3. Vanity KhachLinkInstance profile + routing

#### Enum/nav consumers

Sau khi append `KhachLinkProfile.Priority`, cập nhật tất cả consumers (T5 mandatory):
1. `KhachLinkNavFlags.ForProfile` — preset all-commerce.
2. `KhachLinkLayout.GetProfileLabel` — `"Priority"`.
3. `PublicKhachLinkIconController.ProfileDescription` — mô tả premium/priority.
4. `PublicKhachLinkIconController.DefaultIconBytes` — MVP fallback `fullcommerce.png` nếu chưa có `priority.png`; ops upload icon riêng qua `UpdateKhachLinkIconRequest`. Không block release vì binary icon.
5. Growth/search filters hiện exclude Directory (`GrowthController`, `TenantSearchService`) — xác nhận Priority không bị loại ngoài ý muốn.
6. Onboarding/profile-change direction helper — enum mới không được crash; có thể coi như commerce-like nếu chưa có journey riêng.
7. SystemAdmin instance editor enum serialization — phải cho chọn Priority nếu UI dùng enum list.
8. Tests/config EF nếu enum conversion là string/int — đảm bảo giá trị mới roundtrip.

#### Host detection + landing

Trong `KhachLinkLayout`:
- Sau `_instanceStyle` load, nếu `_instanceStyle.Profile == KhachLinkProfile.Priority` và path hiện tại là `/` (không query deep-link) → `Navigation.NavigateTo("/priority", replace: true)`.
- Deep link `/cart`, `/scan`, `/store/...` không redirect. Vanity chỉ đổi landing root, không phá user intent.
- `/priority` tự wrap nội dung trong `PriorityElevationScope`. Vì root vanity redirect vào `/priority`, marketing/anonymous surface vẫn premium mà không cần wrap toàn `<main>`/deep-link pages. Không inject class vào `body` global.
- Header/footer của vanity dùng instance style override hiện có (`HeaderColor`, `FooterColor`, `NavColor`) từ registration ops; không hardcode black/gold trong layout. Deep link `/cart`, `/scan`, `/store/...` giữ theme thông thường trừ khi user đủ điều kiện và surface đó thuộc scope eligible.

#### Instance registration (runtime data, không hardcode)

SysAdmin tạo/cập nhật instance:
- `Label`: `Vạn An Priority`
- `Profile`: `Priority`
- `CustomDomain`: `priority.khachvip.online` (canonical lowercase host-only)
- `OwnerTenantId`: `null`
- `IsActive`: `true`
- Style override: `HeaderColor=#0A0A0A`, `FooterColor=#0A0A0A`, `NavColor` theo token nếu hợp lý; `Theme=null` để không ép tenant `ThemeType.Premium`
- Icon: upload priority icon qua endpoint hiện có; nếu chưa upload fallback default.

Manifest/head-meta chain sẽ tự động đổi theo host nhờ `PublicKhachLinkIconController` + nginx rewrite. Test phải assert `themeColor` trả `#0A0A0A` khi HeaderColor set.

### 4.4. Ops checklist Q5 — DNS/cert/nginx

Production verification checklist:
1. DNS: confirm wildcard `*.khachvip.online` hoặc thêm A/CNAME `priority.khachvip.online` trỏ edge VPS đúng.
2. nginx edge: wildcard server block hiện có phải match `priority.khachvip.online` (explicit exclusions không chứa priority). Không thêm block nếu không cần.
3. TLS cert: inspect SAN cert hiện tại. Nếu chưa cover `priority.khachvip.online` và không phải wildcard cert, expand certbot SAN. Không echo private key/log sensitive. Reload nginx sau expand.
4. Remote KhachLink nginx không cần server_name riêng vì edge proxy giữ Host header; verify theo template.
5. Tạo/cập nhật KhachLinkInstance qua SysAdmin/API production.
6. Verify `GET /api/v1/khachlink-instances/by-domain/priority.khachvip.online` trả profile Priority.
7. Verify `/manifest.json` trên vanity host trả name/theme/icon priority, `/api/public/khachlink-instances/head-meta` không lộ sai tenant.
8. Nếu wildcard DNS/cert không thật sự tồn tại, dừng và cập nhật runbook; không workaround bằng hardcode redirect domain trong app.

### 4.5. Priority Hub `/priority`

Tạo page `5_WebApps/KhachLink/Pages/PriorityHub.razor` hoặc tương đương theo naming hiện có. Bắt buộc UI Platform components; không custom CSS rời ngoài component scoped/token scope.

States:
1. **Loading:** skeleton/spinner UI Platform.
2. **Logged out:** hero premium + CTA đăng nhập/gia nhập; không fake membership data.
3. **Logged in nhưng chưa eligible:** marketing/acquisition state, giải thích Priority, lối gia nhập/liên hệ. Không hiển thị thẻ thành viên/QR/concierge actions.
4. **Eligible Priority Mode ON:** full hub.

Full hub layout mobile-first:
- Greeting: `Xin chào, {Salutation} {GreetingDisplayName}` khi có; fallback lịch sự không lộ dữ kiện sai.
- Membership card: display greeting name, tier/points hiện có từ `/api/customer-identity/me`, membership label Priority, expiry/pass countdown. Đây là loyalty tier hiện hữu, **không** tự xây Tenant VIP rank; khi PR2E merge, PR2E thay/augment bằng `VIPRankBadge` theo contract của PR2E. PR2C không duplicate rank computation.
- QR cá nhân: nút "Hiện mã check-in" → gọi pass endpoint, render QR payload, countdown 120s, auto refresh hoặc yêu cầu bấm refresh. Không cache pass lâu.
- Active session card: tenant/shop display nếu resolve được, thời gian còn lại, status. Nếu không có session, empty state positive.
- Concierge 1-chạm: xem §4.6.
- Benefits đang hưởng: danh sách thật từ config/benefit contract. Nếu PR benefit catalog chưa có, hiển thị tối thiểu các benefit đã thật sự implement (priority service, concierge, faster acknowledgement) — không bịa voucher/discount.
- Lối tắt privacy: link surface hiện có hoặc disabled copy rõ "Privacy dashboard sắp ra mắt" chỉ khi product duyệt; không button dead.
- Shortcut Profile/Orders/Stores vẫn dùng routes hiện có.

Eligibility security:
- Hub UI có thể ẩn actions nhưng backend pass/concierge vẫn phải authorize. UI hiding không phải security boundary.
- Nếu priority mode OFF trong lúc page đang mở, refresh state invalidate và rút actions. Không cần realtime revocation ở PR này.

### 4.6. Concierge 1-chạm — reuse conversation layer

MVP không xây voice/video/AI concierge.

Tenant resolution order deterministic:
1. active priority session tenant;
2. tenant hiện tại của KhachLink layout/last interaction nếu hợp lệ;
3. nếu không có tenant, hiển thị picker chọn shop đã tương tác — không query cross-tenant.

Action:
- Nếu có customer token/device identity theo pattern Store.razor, render/open `RealtimeChatPanel SubjectType="Shop" SubjectId=tenantId` trong Hub hoặc navigate tới storefront `#shop-chat`. Khi mount inline trong PR2C phải set `VoiceCallEnabled=false` và không bật voice-note/video params vì voice/video concierge thuộc PR4A.
- Ưu tiên inline panel nếu component mount không phá layout; nếu phức tạp, MVP cho phép navigate one-tap tới storefront anchor vì vẫn là 1 chạm từ Hub.
- Không dùng `api/public/concierge` pseudo-platform tenant cho tenant service; endpoint đó phục vụ directory/concierge platform khác.
- Copy phải thật: "Chat với cửa hàng" nếu là human chat. Không gọi là "concierge 24/7" hay cam kết SLA chưa implement.
- Voice/video là PR4A; Hub chỉ để extension point.

### 4.7. Staff QR scan consumer — QR cá nhân phải dùng được

Thêm reusable staff scan UI tối thiểu:
- Component `PriorityPresentationScanPanel` trong ShopERP. Reuse trực tiếp `5_WebApps/ShopERP/wwwroot/js/qr-scanner.js` + html5-qrcode asset hiện có của ShopERP; không copy scanner từ KhachLink.
- Mount MVP ở `/counter/customer-context` sau feature flag `Priority_Enabled` để nhân viên quầy có thể mở camera/manual paste payload. Nếu PR2B `/priority/inbox` đã merge, có thể mount thêm button ở inbox nhưng không phụ thuộc.
- Flow scan: camera/manual payload → parse prefix `vanan-priority-pass:v1:` hoặc URL wrapper → gọi `IPriorityPresentationCheckinService` server-side. Blazor Server panel inject service trực tiếp (không self-HTTP để tránh vấn đề cookie/JWT propagation); controller `POST /api/v1/priority/staff/presentation-checkin` cũng chỉ thin-wrap cùng service cho integration/API consumer. Service phải nhận `staffUserId/tenantId` từ auth context đã verify, không trust client → hiển thị kết quả session/masked name → staff tiếp tục flow inbox/context hiện có.
- Manual paste là accessibility/fallback bắt buộc vì camera permission có thể fail.
- Không cho scan pass cross-tenant; staff tenant mismatch → lỗi rõ.
- Không hiển thị CustomerId/full name sau scan.

### 4.8. Profile + Checkout service moments

#### Profile

- Khi `elevation=PriorityPremium`, wrap priority/account summary section trong `PriorityElevationScope`.
- Greeting hiển thị từ self endpoint server-computed.
- Thêm entry "Priority Hub" trong profile nếu eligible; không hiện cho non-priority trên domain thường.
- Không thay tenant theme toàn trang ngoài scope. Nếu wrap cả main content, regression visual mass-market vẫn phải pass khi không eligible.

#### Checkout

- Thêm component `PriorityCheckoutBadge` (KhachLink component dùng UI Platform): hiển thị khi eligible và có active priority session hoặc Priority Mode ON theo matrix dưới.
- Copy MVP: "Ưu tiên Priority đang được áp dụng cho trải nghiệm phục vụ của bạn." Không nói miễn phí/giảm giá/skip queue nếu chưa implement.
- Nếu active session tenant trùng checkout tenant: có thể hiển thị "Phiên phục vụ ưu tiên đang mở".
- Badge informational only. Mọi dòng phụ thu, order total, checkout behavior thuộc PR2D; PR2C không chạm pricing logic.
- Failure experience API → không render badge; checkout không chậm/block. Timeout client ngắn và không retry loop.

### 4.9. Theme/mass-market regression integration

- Không thay đổi `DynamicThemeProvider`, `ThemeType`, tenant CSS hiện có ngoài additive nếu cần token compatibility.
- `ThemeType.Premium` tenant theme hiện có vẫn load `premium.css` như cũ.
- Priority token scope và tenant theme có thể cùng tồn tại; trong trường hợp conflict, scope VIP thắng trong surface VIP, còn ngoài surface tenant theme thắng. Test snapshot/class presence phải khóa.
- Không dùng user tier local để bật theme; tier chỉ label.

### 4.10. Consumers affected / format mới (T5)

Format/API/enum mới:
1. `KhachLinkProfile.Priority=6` — consumers enum switch/listing/search/manifest/onboarding như §4.3.
2. `GET /api/v1/priority/me/experience` — consumer KhachLink Hub/Profile/Checkout; không consumer legacy.
3. Additive fields `PreferredName/Salutation/GreetingDisplayName` trong customer identity response — consumers login/profile hiện có phải ignore an toàn; KhachLink Hub dùng.
4. `POST /api/v1/priority/me/presentation-pass` + QR payload prefix `vanan-priority-pass:v1:` — consumers Hub generator và ShopERP staff scanner/manual parser. Payload này **không phải** customer-scan payload, không mở rộng Scan.razor allowlist trừ khi có consumer chung được approve và test cùng commit.
5. `POST /api/v1/priority/staff/presentation-checkin` — consumer ShopERP staff scan panel.
6. UI Platform `PriorityElevationScope` — consumers Hub/Profile/Checkout; vanity nhận premium shell gián tiếp qua Hub + instance chrome.
7. Không thay đổi payload `CustomerArrived`, order/checkout totals, conversation schema hay manifest schema ngoài profile metadata.

---

## 5. REGRESSION GUARDS

1. Mass-market non-priority trên domain thường: Home/Profile/Cart/Checkout/Scan visual và routes không đổi; không xuất hiện `vanan-priority-elevation`.
2. Tenant `ThemeType.Premium/Classic/Lady/Teen` vẫn load đúng CSS/theme class như trước.
3. Vanity deep links `/cart`, `/scan`, `/store/...` không redirect về `/priority`; chỉ root `/` redirect.
4. Khách chưa eligible vào vanity thấy marketing + lối gia nhập; không thấy QR/thẻ/concierge actions, không dead-end.
5. Token invalid/expired → experience 401; downstream down → không crash Hub và không tự logout.
6. Pass không bao giờ chứa customer token/CustomerId plaintext/phone; scan tampered/expired fail an toàn.
7. Staff tenant A không check-in được pass tenant B.
8. Scan lặp trong TTL không duplicate session/visit/outbox nhờ idempotency/open-session guard PR2A.
9. Checkout total/order payload không thay đổi trong PR2C; badge không ảnh hưởng submit order.
10. RealtimeChatPanel hiện có trên Store không đổi behavior khi Hub reuse.
11. Manifest/head-meta domain cũ (`diemthuong2`, timlathay, instances khác) không đổi.
12. Không hardcode domain/tenant/customer trong production logic.
13. UI Platform only; không thêm CSS page-local rời ngoài component scoped consume tokens.
14. T2: mọi `[Inject]` mới trong bUnit components phải mock/stub trong ComponentTestBase cùng commit.

---

## 6. TESTS — TDD: VIẾT TRƯỚC, XEM FAIL, MỚI IMPLEMENT

| # | Test |
|---|---|
| T1 | `KhachLinkProfile.Priority=6` roundtrip enum serialization/EF config; numeric values 0–5 không đổi |
| T2 | `KhachLinkNavFlags.ForProfile(Priority)` giữ commerce essentials: cart/orders/scan/profile true; không hide functionality |
| T3 | Layout/GetProfileLabel và ProfileDescription không crash, trả label/mô tả Priority đúng |
| T4 | Default icon fallback cho Priority không throw và trả icon hợp lệ khi chưa upload custom |
| T5 | `PriorityElevationScope` render CSS variables đúng từ C# token constants; không hardcode hex duplicate trong scoped CSS |
| T6 | Trong scope, atomic components nhận visual qua Bootstrap/token cascade; ngoài scope computed/class contract không đổi. Nếu có component hardcode phải sửa, fallback ngoài scope bằng đúng màu hiện tại |
| T7 | Experience API eligible customer PriorityMode ON → `elevation=PriorityPremium`, capabilities true |
| T8 | Experience API PriorityMode OFF/enrolled false → `elevation=None`, actions false, vẫn 200 |
| T9 | Experience API token invalid/expired → 401; downstream unavailable → 503/contract phân biệt đúng helper |
| T10 | Experience response JSON không chứa CustomerId/phone/fullName keys |
| T11 | Active session downstream fail → experience vẫn trả eligibility, `activeSession=null` (fail-open display, fail-closed action) |
| T12 | `CustomerIdentityResponse` additive greeting: preferred hợp lệ → `GreetingDisplayName=PreferredName` |
| T13 | PreferredName invalid/NameSource sai → fallback FullName cho self response; không crash legacy consumers |
| T14 | Presentation pass create eligible → token opaque, TTL 120s, payload prefix đúng, `qrImageDataUri` PNG hợp lệ; plaintext QR không chứa CustomerId/phone/customer token |
| T15 | Pass tampered/expired/wrong purpose → validate internal fail chung; staff endpoint deny, không leak reason chi tiết cho attacker |
| T16 | Staff endpoint hợp lệ trả masked display/session/tenant cần thiết, không CustomerId/fullName/phone keys |
| T17 | Create pass non-eligible → 403 `PRIORITY_NOT_ELIGIBLE`; tenant flag OFF → deny |
| T18 | Staff scan check-in hợp lệ tạo session method Qr qua PR2A service, visit/outbox đúng một lần |
| T19 | Staff scan cùng pass lần 2 → `deduped=true`, cùng sessionId, không duplicate StoreVisitEvent/outbox |
| T20 | Staff tenant mismatch → 403/409, không tạo session |
| T21 | Staff role Guard/Masterchef/StoreKeeper không được scan-checkin nếu permission matrix chốt Staff/Owner only |
| T22 | Manual paste malformed payload → validation error friendly, không camera/JS crash |
| T23 | Rate limit create-pass/staff scan brute force theo customer+tenant và staff+tenant/IP (integration hoặc unit policy test) |
| T24 | bUnit Hub logged-out vanity → marketing/login CTA, không membership card/QR |
| T25 | bUnit Hub ineligible → acquisition content positive-data, không actions; không dead-end |
| T26 | bUnit Hub eligible → greeting đúng `Salutation/GreetingDisplayName`, tier/points positive-data, QR button visible |
| T27 | bUnit Hub QR flow mock pass → render countdown/payload, expiry ẩn hoặc yêu cầu refresh; không persist pass localStorage |
| T28 | bUnit Hub active session positive-data → tenant/time/status hiển thị đúng; không có session → empty state positive |
| T29 | Concierge resolution active session tenant wins; no tenant → picker/CTA chọn shop, không cross-tenant query |
| T30 | Checkout badge render khi eligible/active session đúng tenant; noneligible không render; checkout submit payload không đổi |
| T31 | Profile priority section elevated chỉ khi server elevation; mass-market snapshot/class regression pass |
| T32 | Vanity root redirect `/` → `/priority`; deep link `/cart` không redirect |
| T33 | Vanity ineligible shell dùng token scope nhưng backend actions vẫn deny — test UI+API tách rõ |
| T34 | Legacy QR Scan.razor payload allowlist không thay đổi ngoài contract được approve; test consumer scan hiện có pass |

E2E `6_Testing/e2e-tests/priority-hub-vanity.spec.ts` (Gate 4):
- configure instance test host/fixture → root mở Hub premium;
- login customer eligible positive-data → thấy greeting/tier/QR button; tạo pass và scan staff trong ShopERP tạo session;
- customer non-priority vào vanity → marketing/join, không dead-end;
- customer non-priority trên domain thường → checkout/profile regression visual/flow pass;
- logout/expired token không lộ membership data.

---

## 7. RV 5-LAYER (positive-data assert, rule T4)

1. **API:** trên tenant pilot, customer Priority thật gọi experience → assert `elevation=PriorityPremium`; tạo pass → staff authenticated scan trả masked display đúng fixture (assert text cụ thể, không chỉ 200) và tạo session thật.
2. **Static assets:** mở vanity host, `/manifest.json` trả label/theme đúng instance Priority; `_content/VanAn.UI.Platform` assets và scanner assets không 404; service worker không stale.
3. **Playwright runtime:** vanity root `/` redirect `/priority`, không console error; token scope xuất hiện đúng; domain thường không có scope cho non-priority.
4. **UI flow:** login customer pilot → thấy greeting/tier/points thật; hiện QR, staff ShopERP scan/manual paste tạo session; Hub active session cập nhật sau refresh; checkout badge xuất hiện mà total không đổi.
5. **Manual/browser:** test trên mobile thật camera permission allow/deny + manual fallback; install PWA từ vanity có name/icon priority; deep link `/cart` trên vanity không redirect.

STOP ở layer fail đầu tiên. Không dùng `200 []`/empty render làm pass.

---

## 8. ROLLBACK PLAN

1. Deactivate `KhachLinkInstance` vanity hoặc remove DNS/instance mapping → domain không còn priority entry; app domain thường không ảnh hưởng.
2. Tắt `Priority_Enabled` hoặc Priority Mode customer → pass/action endpoints deny; visual elevation rút theo server experience.
3. Nếu token scope gây visual regression: remove scope mount ở Hub/Profile/Checkout nhưng vẫn giữ backend endpoints; rollback app không cần drop schema vì additive enum/schema.
4. Nếu presentation pass bị nghi abuse: disable endpoint bằng config/feature flag, staff quay lại customer self check-in QR/geofence hiện có; signed passes hết hạn trong ≤120s.
5. Nếu enum Priority gây consumer cũ crash: rollback binary app; dữ liệu instance Priority vẫn additive nhưng cần chuyển profile về FullCommerce trước khi downgrade nếu consumer DB strict.
6. Không rollback bằng cách xóa Customer/Session/Visit data. Không down migration hot trừ khi owner duyệt.

---

## 9. DEPENDENCIES & OPEN QUESTIONS

### Hard dependencies
- PR1D customer priority flags + priority mode merged.
- PR1B consent enforcement sufficient for pass/check-in eligibility.
- PR2A session creation service + open-session idempotency + `GET /api/v1/priority/sessions/active` merged. PR2C không đọc SQLite trực tiếp hay tự suy session từ StoreVisitEvent.
- Realtime conversation layer production đủ stable cho Store chat hiện có.
- DNS/cert edge VPS access cho ops Q5.
- Nếu pilot multi-VPS: quyết định customer token portability/identity authority từ PR2A OQ-5 phải có trước, vì experience/pass endpoints đều bắt đầu bằng `X-Customer-Token`.

### Open questions

| # | Câu hỏi | Đề xuất/card đang chọn | Block? |
|---|---|---|---|
| OQ-1 | Active session đọc ở đâu? | Đã chốt trong PR2A: customer `GET /api/v1/priority/sessions/active?tenantId` shape `{active:...}`. PR2C chỉ consume/aggregate, không bypass. | Không — dependency rõ |
| OQ-2 | Vanity shell elevate toàn `<main>` hay chỉ `/priority`? | Chốt: chỉ `/priority` tự wrap token scope; chrome header/footer dùng instance style. Deep-link pages không bị reskin ngoài eligibility rules — giảm regression mass-market. | Không — đã chốt |
| OQ-3 | Icon priority mặc định có cần asset `priority.png` ngay MVP? | Không — fallback fullcommerce + ops upload icon. Tránh binary asset không review được trong card; product có thể bổ sung trước production. | Không |
| OQ-4 | Có cần public verify cho người lạ quét QR không? | Chốt MVP: không. QR là staff-scan operational credential; không public resolve endpoint → giảm privacy/attack surface. Nếu product muốn verification công khai sau, thiết kế security riêng. | Không |
| OQ-5 | Concierge inline panel hay navigate storefront `#shop-chat`? | Card cho phép navigate one-tap nếu inline reuse phức tạp; không được xây backend mới. UX chọn inline nếu cost thấp. | Không |
| OQ-6 | “Benefits đang hưởng” lấy từ đâu khi benefit catalog chưa có? | MVP chỉ hiển thị benefits thật đã implement; không hardcode discount/voucher. Nếu product yêu cầu catalog, tách PR sau. | Không block MVP |
| OQ-7 | Public marketing vanity có cần SEO/prerender riêng? | MVP dùng head-meta instance hiện có; SSR/prerender SEO là enhancement sau, không block acquisition PWA. | Không |
| OQ-8 | Customer token portability multi-VPS cho `/me/experience` + tạo pass? | Kế thừa PR2A OQ-5. Presentation pass sau khi tạo chỉ validate trong cùng tenant ShopERP nên không cần cross-VPS; nhưng customer token ban đầu vẫn cần validate đúng authority trước khi tạo pass. | Có cho multi-VPS pilot; không block same-instance pilot |
| OQ-9 | Có chấp nhận presentation pass như short-lived capability không recheck consent lúc scan? | MVP chọn có, vì pass TTL 120s và revocation cache PR1B đã là eventual consistency. Nếu security/privacy yêu cầu revoke-effective-at-scan thì PR1B phải expose thêm internal purpose-check trước khi staff scan go-live. | Có thể block production pilot; không block coding nếu owner chấp nhận rủi ro |
