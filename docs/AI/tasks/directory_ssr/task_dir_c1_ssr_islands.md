# Task DIR-C1 — Directory SSR-first + interactive islands

> Created: 2026-12-13 · Status: **DONE — deployed + RV PROD 17/17 PASS + restart-drill PASS (2026-12-13)** · Incident gốc: timlathay.com treo sau deploy (2026-12-12)
> Related: `task_i5_platform_ai_migration.md` · `docs/design/mobile-search-ux-pattern.md`

## 1. Mục tiêu

Đổi Directory từ `<Routes @rendermode="InteractiveServer" />` (toàn trang 1 circuit) sang
**SSR tĩnh mặc định + đảo `InteractiveServer` chỉ ở component cần thiết** → deploy/restart
không còn giết cả trang; chỉ đảo (chat widget, QR dialog) chết trong khung riêng của nó.

**Kết quả kỳ vọng:** lặp lại incident 2026-12-12 → trang vẫn browse/search bình thường,
chỉ chat widget + QR dialog hiện reconnect toast nội bộ.

## 2. Audit findings (2026-12-13 — ĐÃ KIỂM CHỨNG, không đoán)

### Interactive surface thực tế

| File | Interactive bits | SSR-convert được |
|---|---|---|
| `Home.razor` | Mode toggle (store/product), `VanAnPublicSearchBar` (@bind+OnSearch), voice (JSInvokable ×4 + DotNetRef), chips ×3 nhóm, QR btn, `NavigateToStore`, `Corrections` (localStorage), metering | Hầu hết → GET form `/?q=&mode=` |
| `StoreFinder.razor` | Đã có `[SupplyParameterFromQuery] Q` (`/stores?q=`) nhưng apply sau first-render qua circuit · search bar, voice, radius chips, geolocation, map JS-interop | GET `?q=&lat=&lng=&r=` + map pure-JS |
| `Audit.razor` | 1 input + `RunAudit` + keyup; `GoClaim`/`GoRegister` navigate | Trivially: `?q=` form + `<a>` links |
| `OnboardCta.razor` | `FlagsClient` fetch (server-side OK) + `Navigation.NavigateTo` | Chỉ đổi `VanAnButton OnClick` → `<a>` |
| `DirectoryLayout.razor` | Instance/ShopConfig fetch server-side ✓; `InstallAppAsync` → `JSRuntime.InvokeVoidAsync("vananDirInstall")` | `onclick="window.vananDirInstall&&vananDirInstall()"` — **JS global ĐÃ tồn tại** (`directory-pwa.js:74`), zero work logic |
| `App.razor` | `Routes @rendermode` + reconnect modal (đã fix CSS) | `<Routes />` bỏ rendermode |
| `AiChatWidget` (UI.Platform) | Interactive thật — chat session, SignalR không nhưng cần circuit cho EventCallback | Giữ `InteractiveServer` island |
| `QrScanDialog.razor` | Camera + JS scanner + callbacks | Giữ `InteractiveServer` island |

### Code/pattern có sẵn — TÁI SỬ DỤNG, KHÔNG viết mới logic

- **`StoreFinder` đã có `?q=` pattern** (`SupplyParameterFromQuery` line 205) — mở rộng, không invent.
- **`window.vananDirInstall`** global trong `directory-pwa.js` → layout button đổi `onclick` là xong.
- **`directoryMap.render(el, stores, lat, lng)`** nhận data thuần → thêm 1 hàm nhỏ đọc `<script type="application/json">` embed trong page → map init DOMContentLoaded, không cần Blazor.
- **`vananVoiceInput.start(ref, targetId)`** đã fill interim trực tiếp vào DOM input (V2b fix backlog) → final transcript chỉ cần `form.submit()` thay DotNetCallback → **voice sống được không cần circuit** (JS thêm nhánh "no-ref mode").
- **Reconnect modal + keepalive** đã ship — vẫn cần cho 2 đảo còn lại.
- Search backend (`ITenantSearchService`/`CatalogService`) HTTP-call bình thường trong SSR prerender — **không đổi backend gì**.

### Pattern cần thêm mới (nhỏ)

- **`VanAnPublicSearchForm`** — UI.Platform composite SSR: `<form method="get">` bọc input+submit, giữ nguyên pill/markup của `VanAnPublicSearchBar`. Bắt buộc vì rule "public search PHẢI qua UI.Platform component" — `VanAnPublicSearchBar` hiện EventCallback-only (chết trong SSR). Reusable cho mọi SSR surface sau này.
- **`directory-ssr.js`** (~100 dòng): progressive-enhancement nhỏ — (a) voice-fill→submit, (b) geo→hidden fields→submit, (c) recent-searches từ localStorage render `<a>` chips, (d) map init từ embedded JSON. Không framework, vanilla.
- `VanAnDidYouMeanChip`: thêm `Href` param → render `<a>` thay button (SSR mode); giữ EventCallback path cho consumers hiện tại (open-closed).
- `IsPending` "Xem thông tin" → `<details>/<summary>` thuần HTML (zero JS).

## 3. Thiết kế

```
App.razor:  <Routes />                        ← SSR mặc định, không rendermode
Home.razor: <form method="get" action="/">     ← VanAnPublicSearchForm
             ?q={kw}&mode={store|product}      → OnParametersSetAsync → CatalogService → render SSR
             chips/didYouMean/suggestions → <a href="/?q=X">
             featured stores → <a href="{domain}/store/{slug}?chat=...">
             QR nút → mở island; voice/geo/recent → directory-ssr.js
StoreFinder: ?q=&lat=&lng=&r= → SSR render; map = embedded JSON + JS init
Audit:      ?q= → RunAudit trong OnParametersSet → SSR results; claim/register → <a>
OnboardCta: OnInitialized giữ → <a href> thay VanAnButton
Layout:     install → onclick JS; nav/footer đã là <a> ✓
Đảo:        <AiChatWidget @rendermode="InteractiveServer" ... />
            <QrScanDialog @rendermode="InteractiveServer" ... />
```

`AiChatWidget`/`QrScanDialog` render tại usage site với `@rendermode` → mỗi cái 1 circuit
riêng; circuit chết → component đó show reconnect state, **phần còn lại của trang vẫn sống**.

## 4. Decisions cần duyệt

| ID | Quyết định | Đề xuất | Alt |
|---|---|---|---|
| D-C1-1 | Search → GET form `?q=` thay `@onclick` | **Có** — SEO/share URL + sống qua deploy | Giữ island (kém hơn) |
| D-C1-2 | Voice input | **Pure JS** (`vananVoiceInput` no-ref mode → fill input + submit form) | Giữ trong island |
| D-C1-3 | Map StoreFinder | **Embedded JSON + JS init** (thêm `renderFromScriptTag`) | Giữ island |
| D-C1-4 | Recent searches | **Pure JS** đọc localStorage render links | Bỏ tính năng |
| D-C1-5 | `Corrections` (learned DidYouMean, localStorage) | Giữ qua **JS fetch bridge trong ssr.js**? — hoặc accept: resolve/record chỉ chạy trong island context → **đề xuất: recent/correction giữ nguyên qua JS, không island** | … |
| D-C1-6 | AiChatWidget island mode | `InteractiveServer` (đơn giản, đủ); WASM island = phase C2 sau | WASM ngay |
| D-C1-7 | `?q=` trên Home (`/`) | **Dùng luôn `/` với `?q=`** — không route mới | `/search` riêng |

## 5. Scope

**IN:**
- `App.razor`, `Home.razor`, `StoreFinder.razor`, `Audit.razor`, `OnboardCta.razor`, `DirectoryLayout.razor`
- `VanAnPublicSearchForm` + `VanAnDidYouMeanChip.Href` (UI.Platform, additive)
- `directory-map.js` += `renderFromScriptTag`; `voice-input.js` += no-ref submit mode; `directory-ssr.js` mới
- Tests: cập nhật bUnit/E2E bị ảnh hưởng + verify SSR HTML chứa kết quả (`curl /?q=cafe` → HTML có store cards — **positive-data assert**, không cần browser)

**OUT:**
- C2 WASM island cho AiChatWidget (card riêng nếu làm)
- Đổi backend API (không cần)
- `Audit.razor` full redesign (chỉ convert form+links)

## 6. Verify

1. `curl 'https://timlathay.com/?q=cafe'` → HTML tĩnh chứa store cards **trong markup** (không chờ circuit)
2. `curl 'https://timlathay.com/stores?q=spa'` → tương tự; `?lat=&lng=&r=` → nearby results
3. `docker restart vanan-directory-1` trong lúc page mở → trang vẫn search/navigate được; chỉ chat widget + QR dialog hiện toast reconnect
4. bUnit/E2E suite Directory pass
5. `guard-check.ps1` + build 0 errors

## 7. Rủi ro

- **`@onclick` sót → nút chết im lặng trong SSR** (không lỗi, chỉ không làm gì) — checklist audit §2 + E2E smoke mọi nút trên 3 trang.
- `VanAnPublicSearchForm` divergence với `VanAnPublicSearchBar` style → tái dùng markup/CSS y hệt, chỉ đổi mechanism.
- `?q=` XSS: render qua `@(...)` escaping mặc định của Razor — OK; verify không `MarkupString` unescaped từ q.
- Voice no-ref mode: `vananVoiceInput` API thay signature → regression voice trên Home/StoreFinder + nơi khác dùng (check callers).

## 8. Kết quả deploy + RV (2026-12-13)

**Commits:** `60f7866b` (impl 14 files) · `cf6ba16e` (fix learned-rewrite compare + RV sweep) · `e9aa3d34` (RV sweep hardening) · CD runs `49053073071`+`49055503580` SUCCESS.

**RV PROD `6_Testing/rv-scripts/directory-ssr-rv.mjs` — 17/17 PASS:** SSR `?q=` render kết quả thật trong HTML · GET form submit → URL · store card → `/go` metered 302 · `/go?to=evil` → 400 · AiChatWidget island circuit live (click bubble mở panel) · QrScanLauncher island · voice-btn khớp `isSupported()` · learned-correction rewrite `?from=` + note + undo forget · recent searches · map JSON embed + Leaflet init · zero page errors.

**Restart-drill PASS (chính là incident gốc):** `docker restart vanan-directory-1` khi page mở → DOM SSR nguyên vẹn (store-card vẫn render, không blank), reconnect modal → `components-reconnect-rejected` + toast "Tải lại" (CSS rejected-state fix `957845c6` hoạt động). Container healthy lại sau ~18s.

**Bug thật bắt được qua RV:** `resolveCorr` trả display nhưng code so sánh `norm(learned) != norm(raw)` → "ca phe"→"cà phê" bị skip (cùng norm) — fix so sánh display `OrdinalIgnoreCase` mirror C# (`cf6ba16e`).

**Learned (RV infra):** `.leaflet-container` là class L.map() add lên chính container (không phải descendant) · `<script type="application/json">` luôn hidden → wait `state:'attached'` · SSR markup island prerender sẵn → presence check ≠ circuit live, phải click · click trong gap prerender→upgrade = dead click (Blazor không queue) · hard-navigate abort SignalR negotiate → console noise cố hữu.

**Còn lại (ngoài C1):** C2 WASM island cho AiChatWidget (optional, card riêng) · CI `DirQr` 3 fails pre-existing (`c6728837`).
