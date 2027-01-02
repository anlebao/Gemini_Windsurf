# QC-Lead Test Plan — Business Formation & Registration + Vault + BCT Regression

> **Ngày lập:** 2027-01-02 · **Chuẩn bị bởi:** Devin QC-Lead mode (qc-lead-testing skill)
> **Baseline:** `docs/guides/business-formation-onboarding-guide.md` (kịch bản A/B/C) · `docs/guides/business-registration-sysadmin-guide.md` (console/state machine) · `docs/guides/bct-tmdt-user-guide.md` (regression round 2)
> **Môi trường:** HP demo host `192.168.1.146` — `app2-demo.timlathay.com` (ShopERP/Blazor) · `api2-demo.timlathay.com` (Gateway) · PWA storefronts · PG `VanAnCoreHub` · R2 (`vanan-guard-photos` bucket)
> **Version pin:** `:dev` @ `d8fc16ff` (post-accounting-QC; BizReg merged main — verified `58198403`/`466232fe` ancestors of main)
> **Findings ledger:** `docs/AI/qc-assets/bizreg-qc-findings-log.md`

## 0. Phạm vi & triết lý

**Đối tượng test:** hành vi **cross-app** theo guide — KhachLink PWA (khách) ↔ Gateway ↔ R2 ↔ ShopERP admin console ↔ mail lane ↔ (cổng DKKD = manual checkpoint). Không re-test unit logic đã có suite; tập trung **seam** và **PII boundary**.

**Đã có coverage trước (tin, chỉ smoke):**
- BCT K1–K6 fixes 2026-12-28 (`bct-qc-report-2026-12-28.md`) — audit-site 0 FAIL
- BizReg BR-1..BR-12 merged; mail lane có 3 mail ingest trước đây
- HTX economic + admission rules đã RV (`3c0b2535` tenant)

**Khoảng trống phải test lần đầu:**
1. Claim→approve→tenant-provisioned end-to-end (0 claims trên demo hiện tại)
2. Case lifecycle full spine Draft→Completed trên UI thật (chỉ 1 case tồn tại)
3. Vault reuse qua 3 surface (claim · membership · profile replace/delete) + AES-256 `.enc` proxy
4. Mail lane webhook forge → match → classify → apply → `Source=mail:{id}`
5. OCR CCCD path (extract → human verify — không auto-verify)
6. BCT: checkout-consent live E2E, multi-shop checkbox, ops tooling chạy thật

## 1. Seam map

```
KhachLink PWA ─S1─► Gateway API ─S2─► Cloudflare R2 (upload/presign/.enc proxy/AES-256-GCM)
                    │S3
                    ├─► ShopERP Admin (BizReg console · claims · identity-docs · SystemAdmin policy)
                    │S4
                    ├─► Mail lane (webhook mail-inbound → parse → match → classify → pending → apply)
                    │S5
                    └─► External: dkkd.gov.vn portals (manual — bookmarklet portal-fill)
                    │S6
                    └─► Postissue pipeline → Tenant provisioning (OnboardUnverified→Verify→LinkTenant)
S7: cross-guide consistency (route/menu claims vs thực tế)
```

## 2. Actors & test data (PR-2 seed)

| Actor | Tài khoản | Dùng cho |
|---|---|---|
| SysAdmin | `rv-sysadmin@vanan.vn` / `RvDemo2026!x` (existing RV account) | BizReg console, claims admin, identity-docs admin |
| Khách A | customer mới qua dev-token window | claim cửa hàng + vault upload/reuse |
| Khách B | customer thứ 2 | cross-actor vault isolation |
| Owner HTX | owner tenant `3c0b2535-7366-40ea-9e46-6c68bfac5180` | membership officer review |
| Owner BCT | owner tenant `van-an-trading` (`a5b6c7d8-…`) | BCT regression |
| Claim-target | tenant mới seed: storefront slug + không owner | kịch bản A claim |
| Amendment-target | tenant demo sẵn (qc-dn hoặc seeded) | case Amendment + "Nạp profile từ tenant" |

## 3. Prerequisites

| # | Việc | Ghi chú |
|---|---|---|
| PR-1 | Pause `dev-watch.timer` trong QC window | pin version; bật lại khi đóng đợt |
| PR-2 | Seed claim-target tenant + verify HTX membership path + BCT tenant profile | `qc-seed` style script hoặc SQL |
| PR-3 | Set `BizReg.MailIngest.WebhookToken` (PG SystemSettings) cho mail forge | token random 32-hex, không commit |
| PR-4 | Dev-token window khi cần customer JWT | inline env → verify 404 sau → log task card |
| PR-5 | Kiểm tra OCR backend config (OcrAssistService) trên demo | nếu thiếu → test đường fail + human-verify fallback |

## 4. Ma trận test (FR-id ↔ guide ↔ seam)

### B1 — API smoke (30 phút)

| TC | Probe | Expect |
|---|---|---|
| B1-1 | `GET /api/v1/business-registration/cases` no-token | 401/302 — hiện 401 ✓ (recon) |
| B1-2 | `GET /api/v1/identity-docs/my` no-token | 401 ✓ (recon) |
| B1-3 | `POST mail-inbound` không token/sai token | 404 (closed by default) |
| B1-4 | Owner (non-sysadmin) vào `/admin/business-registration` | 403/redirect deny rõ ràng |
| B1-5 | Sysadmin JWT → `GET cases` | 200 + list |
| B1-6 | `GET vsic?q=an` → search works | 200 + results từ catalog ~110 |
| B1-7 | Allowed-transitions endpoint reflect state machine | chỉ transitions hợp lệ |

### B2 — Test data prep (PR-2 output → verify)

- Claim-target tenant: slug live `/store/{slug}`, nút "Nhận cửa hàng này" hiện
- Customer A/B tạo + đăng nhập được trên PWA (dev-token)
- HTX membership register URL `/membership/register/{htxTenantId}` resolve
- CCCD/GPKD test images (ảnh giả — không PII thật)
- Case template: `POST templates/seed` → `{added: n}` idempotent

### B3 — Kịch bản A: Claim → approve → tenant live (seam S1+S2+S3) — P1

| TC | Bước (theo guide §1.1-1.2) | Verify |
|---|---|---|
| B3-1 | Khách A login → `/store/{slug}` → "Nhận cửa hàng này" → upload GPKD mới | file vào ví (`sourceFlow=claim`) — query `CustomerIdentityDocuments` |
| B3-2 | Upload file **trùng nội dung** lần 2 | dedup — không tạo entry mới (SHA-256) |
| B3-3 | Claim submit → SysAdmin `/admin/claims` → "Xem ảnh GPKD" presigned on-demand | ảnh mở được, URL không leak lung tung |
| B3-4 | Approve | owner user tạo + tenant `Status=Active` — **đăng nhập thử owner mới** |
| B3-5 | Reject path (claim thứ 2 hoặc claim khác) | bắt buộc lý do → claim đóng |
| B3-6 | **Anonymous claim** (không login) | upload được nhưng file KHÔNG vào ví — verify DB |
| B3-7 | Vault reuse: claim thứ 2 của Khách A → picker "Dùng giấy tờ này" | attach reference, không re-upload |

### B4 — Kịch bản B: Case lifecycle spine (seam S3+S6) — P1

Matrix loại hình (không test đủ 6 — chọn đại diện khác validate path):

| Loại | TC-id | Điểm validate riêng |
|---|---|---|
| TNHH1 | B4-DN | 1 thành viên ĐDPL; vốn điều lệ bắt buộc |
| HKD | B4-HKD | `quyen_dia_diem` bắt buộc; charterCapital>0 → reject; >1 member → `minutes` |
| HTX | B4-HTX | **min members: verify 5 hay 7** (guide nói 7, code BR-10 = 5) → quyết guide-bug |
| Amendment | B4-AMD | `linkedTenantId` bắt buộc; "Nạp profile từ tenant" prefill đúng |

Per-case spine (theo guide §4):
| TC | Bước | Verify |
|---|---|---|
| B4-1 | Wizard 4 bước → tạo | status `Draft` + **mail alias `brc{8hex}`** sinh + redirect detail |
| B4-2 | Profile JSON → Lưu thiếu trường | validate báo lỗi vàng (không lộ technical name — K5 regression) |
| B4-3 | Members theo rule loại hình (vi phạm → đủ) | enforce count/ĐDPL/CSHL |
| B4-4 | Upload docs (folder `bizreg`) + gán docKind | doc rows + R2 keys |
| B4-5 | OCR `cccd_front` → `ExtractedJson` | extract chạy hoặc fail rõ; **không auto-verify** (FR-03) |
| B4-6 | **DocsReady gate**: thử transition khi thiếu doc/thiếu verify | bị chặn — gate enforce |
| B4-7 | "Sinh bộ hồ sơ" → pack | version 1, đủ template theo loại hình, badge "CHƯA REVIEW PHÁP CHẾ" khi đúng; nội dung **không skeleton** (BR-12) |
| B4-8 | Sinh pack lần 2 | **append-only** — version mới, không ghi đè |
| B4-9 | `pack/{docId}/print` | A4 render + watermark khi chưa review |
| B4-10 | "Xuất cổng ĐKKD" → JSON export | schema khớp portal-fill maps (`docs/portal-maps/dn.json`) |
| B4-11 | Transitions Draft→CollectingDocs→DocsReady→PackGenerated→ReadyToSubmit→OwnerSubmitted | history đủ, `SubmittedAt` stamp |
| B4-12 | Postissue: MST+GCN URL → `Issued` → provision tenant → checklist → `Completed` | tenant mới tạo/link được; checklist gate "Hoàn tất" chỉ mở khi đủ item |
| B4-13 | Invalid transitions: Withdrawn không lý do · Rejected từ Draft · Completed khi thiếu checklist | reject rõ ràng |
| B4-14 | Tab `status` history đủ Source manual | audit trail |

### B5 — Kịch bản C: HTX membership + vault reuse (seam S1+S3) — P1

| TC | Bước | Verify |
|---|---|---|
| B5-1 | Khách A `/membership/register/{htx}` → picker "Giấy tờ đã lưu" → dùng doc có sẵn | attach reference — `MembershipDocuments` row, không copy file |
| B5-2 | Upload form ký tay mới | tự vào ví (`sourceFlow=membership`) |
| B5-3 | `/profile` → "Hồ sơ gia nhập HTX" → trạng thái | list + status đúng |
| B5-4 | Owner HTX `/admin/membership` → xem giấy tờ badge "từ ví" + officer-download `.enc` | file giải mã đúng, đúng tenant scope |
| B5-5 | `request-info` → khách resubmit (B5 loop) | status `NeedInfo` → resubmit → `Submitted` |
| B5-6 | Approve/Reject (bắt buộc lý do khi reject) | transition + audit |
| B5-7 | Doc `Rejected` trong ví → **không còn trong picker** (guide §4) | picker filter đúng |

### B6 — Mail lane (seam S4) — P1

Forge .eml → `POST /api/v1/business-registration/mail-inbound?token=`:

| TC | Mail | Expect |
|---|---|---|
| B6-1 | To: `dkkd.vanan+brc{8hex}@gmail.com` (alias case B4-DN), subject "Giấy biên nhận" | match case **conf 1.0**, classify `receipt`, suggestion Pending, `.eml` vào R2 `bizreg/mail/` |
| B6-2 | Resend cùng Message-ID | dedup `{deduped:true}`, không row mới |
| B6-3 | Mail không alias, body chứa `PortalDossierRef` của case | fallback conf 0.7 |
| B6-4 | Mail lạ hoàn toàn | `CaseId=null` → unmatched queue `GET mails/unmatched` |
| B6-5 | `POST mails/{id}/assign` gán case → Apply suggestion | transition `Source=mail:{mailId}` trong history |
| B6-6 | Mail "yêu cầu bổ sung" mẫu 48 | classify `supplement` → Apply → `SupplementRequested` |
| B6-7 | Mail `issued` | classify → Apply → `Issued`... (verify có cần postissue form không — guide nói Issued qua postissue, Apply mail transition có cho phép? — G8 checkpoint) |
| B6-8 | Whitelist sender: mail từ `@dangkykinhdoanh.gov.vn` vs `@evil.com` cùng nội dung | confidence boost chỉ khi whitelist |
| B6-9 | `mails/pending-summary` badge | count đúng, unmatched riêng |

### B7 — Vault & PII boundary (seam S2) — P0

| TC | Probe | Expect |
|---|---|---|
| B7-1 | Upload `identity-docs` → object R2 | `.enc` AES-256-GCM at rest (check bytes không phải plaintext JPEG) |
| B7-2 | `download` doc của Khách A bằng **JWT Khách B** | 403/404 — không lộ |
| B7-3 | `officer-download` đúng tenant officer | 200 file giải mã đúng |
| B7-4 | `officer-download` officer **khác tenant** | deny |
| B7-5 | `admin/identity-docs/{id}/download` role Owner (non-sysadmin) | 403 |
| B7-6 | Verify/Reject doc: SysAdmin → reject không lý do | bắt buộc lý do |
| B7-7 | Flag "Giấy tờ của tôi" OFF trên instance | section ẩn trên PWA — **API vẫn mở?** (guide nói flag chỉ ẩn UI → verify + ghi design-friction nếu API vẫn nhận) |
| B7-8 | Presigned URL: lấy URL doc → mở trong incognito không token | hết hạn/deny theo TTL design |
| B7-9 | Mixed-mode: doc plaintext cũ vẫn xem được | backward compat |
| B7-10 | Replace: doc cũ → `Superseded`, picker dùng bản mới | lifecycle đúng |
| B7-11 | Retention worker dry-run | log `would delete` cho doc Rejected/xóa >30d — `Retention.Enabled` chưa bật |

### B8 — Negative & edge (xuyên seam)

| TC | Case | Expect |
|---|---|---|
| B8-1 | Submit claim 2 lần double-click / 2 tab | idempotent hoặc reject rõ |
| B8-2 | Case Amendment không chọn tenant | nút Tạo khóa (domain) |
| B8-3 | charterCapital > 0 cho HKD | validate fail |
| B8-4 | TNHH1 thêm thành viên thứ 2 | validate fail |
| B8-5 | HTX 4 thành viên (nếu rule=5) | fail; 5 → pass (xác định rule thật) |
| B8-6 | VSIC code ngoài catalog | validate fail rõ (G3 known) |
| B8-7 | Tick checklist trước `Issued` | reject |
| B8-8 | `POST templates/seed` gọi 2 lần | idempotent `{added:0}` |
| B8-9 | Case badge `chậm >7d` | backdate `UpdatedAt` >7d → badge hiện |
| B8-10 | Upload file >limit / sai mime vào `identity-docs` | reject sạch |

### B9 — BCT regression (round 2 — nhanh)

| TC | Probe | Expect |
|---|---|---|
| B9-1 | `audit-site.cjs` trên `trading-demo.timlathay.com` | 0 FAIL (giữ K1–K6) |
| B9-2 | Staff JWT → GET/PUT `/settings/tmdt-profile` API | 403 (K1) |
| B9-3 | Footer render đủ link theo `pageKeys` (≤12) | K2 |
| B9-4 | Checkout-consent **live E2E**: cart → checkout → checkbox khóa nút đặt hàng | tick → nút mở (coverage gap đợt trước) |
| B9-5 | `/combo-buy/{id}` checkbox | K4 |
| B9-6 | Tenant **không profile** → storefront sạch footer/consent | no-bleed |
| B9-7 | `generate-pages.mjs` dry-run + `capture-pages.cjs` smoke trên demo | tooling chạy được (ops spine) |

### B10 — Ops daily-checklist walk (guide §5)

- `/admin/claims` queue render · `/admin/identity-docs` Pending queue · case badge >7d · `/admin/membership` Submitted queue — mỗi mục có evidence screenshot/log.

## 5. Go / No-Go criteria (chốt trước)

**NO-GO nếu:**
1. Bất kỳ PII nào (CCCD, ĐKDN scan, STK) đọc được bởi actor sai (customer khác, staff, wrong-tenant officer) hoặc CCCD hiện **unmasked** cho non-owner — tại API lẫn UI lẫn R2 object
2. Claim approve xong mà owner không login được / tenant không Active
3. State machine bypass: `DocsReady` khi thiếu verified docs · `Completed` khi thiếu checklist · transition không lý do cho Withdrawn/Rejected
4. `.enc` download proxy phục vụ file không kiểm quyền
5. Dossier pack sinh ra nội dung skeleton/rỗng cho loại hình đã seed template
6. Mail apply gây transition trái phép (ví dụ `Issued` qua mail khi domain yêu cầu postissue)

**GO có điều kiện chấp nhận:**
- [G3] VSIC catalog thiếu mã → known-limit, workaround nhập tay mã gần nhất
- [G8] mail classify sai → advisory (human gate D14 giữ vai trò kiểm soát)
- [G10] HTX min members → ghi số thật vào guide (guide-bug patch)
- Portal-fill + VNeID session → **manual checkpoint của user**, ngoài scope QC agent; pack JSON export được verify schema thay thế
- Gmail IMAP thật → thay bằng webhook forge; IMAP config là ops task riêng
- OCR backend thiếu config → test fail-path + human-verify fallback; ghi ops prerequisite

**Guide-bug rule:** hành vi đúng-thiết-kế-nhưng-doc-sai → patch guide ngay trong đợt (K-rule cũ).

## 6. Thứ tự thực thi & ước lượng

PR-1..5 → B1 → B2 → **B3** (claim, shortest path tới tenant provisioning) → **B4** (spine dài nhất, chạy DN trước, matrix HKD/HTX/AMD tái dùng infra) → **B5** (membership, dùng lại vault data từ B3) → **B6** (mail, chạy trên case B4-DN ở trạng thái chờ) → **B7** (PII sweep) → **B8** (negative) → **B9+B10** (regression + ops checklist) → Report.

## 7. Deliverables (bắt buộc khi đóng đợt)

1. `docs/AI/reports/bizreg-qc-report-{date}.md` — ma trận guide-section ↔ TC ↔ PASS/FAIL ↔ evidence
2. Findings ledger `docs/AI/qc-assets/bizreg-qc-findings-log.md` — code bug / guide bug / design friction phân loại
3. Go/No-Go + điều kiện vận hành + known issues
4. Regression candidates cho automation sau
5. Guide patches cho mọi guide-bug phát hiện
