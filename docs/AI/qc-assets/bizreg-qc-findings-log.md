# QC Findings Log — Business Formation & Registration (BizReg + Vault + BCT regression)

> Plan: `docs/AI/plans/bizreg-formation-qc-test-plan.md` · Env: HP demo `192.168.1.146` (`:dev` @ `d8fc16ff`, dev-watch PAUSED) · Mở: 2027-01-02

## PR setup evidence

| Item | Evidence |
|---|---|
| dev-watch.timer stopped | `sudo systemctl stop dev-watch.timer` — timer listed, no NEXT trigger |
| Claim-target tenant | `0c0ffee0-0000-4000-8000-0000000000c4` "QC Claim Target Shop" Status=5 Pending, slug `qc-claim-target` → `by-slug` 200, `isPending:true`, `claimUrl:/store/qc-claim-target/claim`, phone hidden (M3) |
| Actors | `sysadmin@vanan.vn` (PlatformUser) · `qc-owner-htx` (tenant 00b2 HTX) · `trading-owner`/`demo-owner` · customers 54 rows PG (dev-token mint when needed) |
| Mail webhook | `BizReg.MailIngest.WebhookToken` seeded (32-hex, trong file cục bộ) — probe .eml → `{deduped:false, id, caseId:null, classification:"other"}` pipeline hoạt động |
| OCR | `OcrAssist.Provider=gemini`, model `gemini-3.5-flash`, key SET trong image appsettings |
| R2 | Endpoint+AccessKey+SecretKey+Bucket trong image appsettings |
| HTX tenant | `QC HTX TT71` `0c0ffee0-…00b2` (thay `3c0b2535` đã mất khỏi Tenants — orphan membership rows ghi nhận) |

## Recon notes (đã quan sát trước test)

- **OPS-B1:** MembershipApplications ×4 tham chiếu tenant `3c0b2535` không còn trong `Tenants` (orphan — tenant có lẽ bị xóa). Không block; dùng `00b2` cho B5.
- **OPS-B2:** `Users` PG rỗng — owner/staff nằm trong ShopERP SQLite `/app/keys/vanan_shoperp.db` (PlatformUsers + Users tables).
- **Guide bug suspect:** `business-registration-sysadmin-guide.md` §1 ghi HTX "≥7 thành viên [G10]" nhưng commit `b31c414a` (BR-10) đổi thành 5 (Luật HTX 2023) — verify B4-HTX.
- TenantStatus: **Pending=5** (không phải 0 — EF sentinel, ghi chú H1 trong enum). Claim chỉ nhận Pending.
- `mail-inbound`: AllowAnonymous + token query; thiếu token → 404 (closed by default).
- `RegistrationMailIngestWorker` chỉ chạy khi `BizReg.MailIngest.Enabled=true` VÀ provider=gmail — webhook không cần worker.

## Test log

### B1 — API smoke (2027-01-02) — PASS 7/7
| TC | Kết quả |
|---|---|
| B1-1 | `cases` no-token → 401 ✓ |
| B1-2 | `identity-docs/my` no-token → 401 ✓ |
| B1-3 | `mail-inbound` no token + wrong token → **404** (closed by default) ✓ |
| B1-4 | Owner JWT → `cases` → **403** (SystemAdmin policy) ✓ |
| B1-5 | SysAdmin → 200, 1 case hiện có: HTX Tân Tiến `b166b5af` CollectingDocs, alias `brcb166b5af` |
| B1-6 | `vsic?q=an` → 200, trả mã thật (1391/4690/9411/6419…) — catalog sống |
| B1-7 | `allowed-transitions` → `{status:CollectingDocs, allowed:[DocsReady,Withdrawn]}` khớp state machine |
| Note | **JWT mint phải dùng `Jwt__Secret` env của container gateway** (khác secret trong notes cũ — mint on-host qua `docker exec printenv`) |

### B3 — Kịch bản A: Claim → approve → tenant live — PASS 7/7
| TC | Evidence |
|---|---|
| B3-1 | Upload → `identity-docs/9353a750…png` → attach vault `43c0ae15` (Pending, sourceFlow=claim, sha256 lưu) → claim `5cc0c509` Submitted |
| B3-2 | Attach cùng sha256 → `{documentId:43c0ae15, deduplicated:true}` — không row mới |
| B3-3 | `GET /api/v1/claims/{id}` → presigned on-demand (7200s) — ResolveGpkdRef hoạt động |
| B3-4 | Approve → `ownerUserId:155c88b4` + 4 permission groups + `Pending→Active` + `UserUpserted` NATS → SQLite synced (xác nhận qua WAL copy) → **browser login `qc-claim-owner` → sitemap "QC Claim Target Shop"** |
| B3-5 | Reject không lý do → reject (generic error shape — note OPS-B3); reject có lý do → Status=2+reason |
| B3-6 | Anonymous claim → `gpkd-claims/` + **0 vault doc** (guide đúng) |
| B3-7 | Claim#2 reuse r2Key vault → claim tạo, doc count vẫn 1 |
| UI | `/store/qc-claim-reuse/claim` render form đầy đủ; anonymous → không picker "Giấy tờ đã lưu" |
| OPS-B3 | Error mapping generic `{"errorId","message":"Invalid argument provided"}` cho domain validation (giống pattern accounting QC — nên map 4xx) |

## Findings

_(code bug / guide bug / design friction — phân loại tại đây)_

## B4 — Case lifecycle ×4 loại hình (2027-01-02)

### PASS
- **B4-DN (TNHH1, case `b25bd8f2`, Service mode):** full lifecycle Draft→CollectingDocs→DocsReady→PackGenerated→ReadyToSubmit→OwnerSubmitted→SupplementRequested⇄→Issued→Completed. Gates: DocsReady khi thiếu doc / doc chưa verify → 422 rõ lý do; Rejected/Complete thiếu điều kiện → reject; terminal Completed → no transitions. `POST /issued` stamp IssuedTaxCode+IssuedAt; `provision-tenant` → tenant `f632c012` **Active** đúng name+TaxCode+slug; checklist 6 items tick→done→Completed. generate-pack auto-transition DocsReady→PackGenerated (design). Pack 6 docs (5 tpl + UYQUYEN auto cho Service mode), tất cả `pendingLegalReview:true` → print page có watermark "CHƯA REVIEW PHÁP CHẾ" + blockquote DRAFT + dữ liệu profile/member fill đúng. portal-export đủ keys (portalForm/dn, fields, vsicCodes, legalRep, members, docs, warnings). submission-guide render markdown đúng cơ quan/lệ phí. CaseMailAlias auto `dkkd.vanan+brc{8kýtự}@gmail.com`.
- **B4-HKD (case `bce643ca`, Owner mode):** doc gate **per-doc** — thiếu `quyen_dia_diem` → 422 nêu đúng kind; đủ 2 doc verified → DocsReady. Fail-fast validation: thiếu vsicCodes → generate-pack từ chối "Chưa chọn mã ngành nghề VSIC cấp 4". Pack 4 tpl HKD. Checklist hậu kiểm HKD riêng: `treo_bien/khai_thue_dau/dang_ky_mst` (không khac_dau/cks/gop_von — đúng pháp lý).
- **B4-HTX (case HTX, Service):** member count 4 → lỗi "≥5 thành viên (hiện 4) [G10]"; =5 → hết lỗi → **code đúng Luật HTX 17/2023 khoản 7 Đ.4**. Thiếu `chuong_trinh_hd` → validation bắt đúng. Pack 7 docs (6 tpl + UYQUYEN). Checklist HTX riêng.
- **B4-Amendment (case `c20255d8`, linked `f632c012`):** LinkedTenantId bắt buộc (thiếu → reject); `prefill` kéo đúng name/địa chỉ/email/phone/**existingTaxCode** từ tenant; pack 4 tpl TBDK_*; Issued → `sync-tenant` với `amendmentTypes:["name"]` → **tenant đổi tên thật** "CONG TY TNHH QC DEMO DOI TEN" (canonical keys UI: name/address/industry/capital/legal_rep/members/legal_form).

### FINDINGS
- **GUIDE-BUG-B4-1 [doc, confirmed]:** sysadmin guide ghi HTX "≥7 thành viên"; code enforce **≥5** (Luật HTX 17/2023, comment BR-10). Guide sai → patch B11.
- **BUG-B4-1 [P2 — FIXED `29341ccd`]:** `ValidateCaseAsync` và `GeneratePackAsync` **không đồng nhất độ đầy đủ** — case HKD pass validation nhưng generate-pack fail "Thiếu params cho mẫu HKD_GIAYDENNGHI: P.1" (P.1=chu_ho ← profile.legalRepresentativeName; validation chỉ check member.IsLegalRepresentative). UX: nút "Tạo hồ sơ" lỗi dù form "hợp lệ". **Fix:** `AddCommonProfileErrors` giờ require `legalRepresentativeName` (label "Chủ hộ kinh doanh" cho HKD / "Đại diện pháp luật" loại khác) — validation chặn sớm khớp template-required param. Test: `Profile_MissingLegalRepName_Error` (HKD, `capital:null` vì HKD cấm charterCapital). Unit test 157/157 PASS.
- **BUG-B4-2 [P3]:** domain validation errors → **generic 500-style error envelope** (`errorId`/"Required argument is missing"/"Operation is not valid") thay vì 422 với lý do — Rejected thiếu closeReason, complete thiếu checklist, amendment thiếu linkedTenantId, invalid transitions trong một số path (khớp pattern accounting AT-012/013 — cùng middleware).
- **NOTE-B4-1 [ops]:** `POST docs/{id}/ocr` → 503 "OCR không khả dụng" — Gateway container thiếu `OcrAssist__*` env (shoperp có provider=gemini nhưng ApiKey rỗng). Degrade đúng design (manual verify vẫn hoạt động); cần set key nếu muốn OCR live.
- **NOTE-B4-2:** prefill amendment không round-trip `charterCapital`/`vsicCodes` (Tenant.Settings không lưu → về null/[]) — dữ liệu mất chiều case→tenant→case; chấp nhận được nhưng nên ghi docs.
- **NOTE-B4-3:** profile PATCH được sau khi case Issued (không lock) — cần thiết cho sync-tenant amendment, nhưng không audit riêng.

## B5 — HTX membership + vault reuse (2027-01-02)

### PASS
- Applicant flow: `POST /api/membership/applications` (X-Customer-Token, applicant lấy từ token — IDOR-safe) → Draft; attach 2 docs: **vault reuse** (`vaultDocumentId` → doc `8bda8f47`, hash giữ nguyên sha256, officer thấy presigned R2 7200s) + **fresh upload** (`Signature` → storageReference presigned 604800s); `submit` → Submitted.
- Officer flow (Owner+tenant_id `00b2` policy `HtxMembershipOfficer`): list/get/documents đầy đủ; `rule-check` → 204 khi chưa có rule set (no-op đúng); `request-info` → NeedInfo + reason (gọi lại → 409 guard); applicant `resubmit` → Submitted; `approve` → **Member `MEM-HTX-000001` tạo** (TenantId=HTX `00b2`, MemberCustomerId=customer1, type OfficialMember).
- IDOR negative: customer2 `submit` app customer1 → **302 AccessDenied** (Forbid — enforced, không leak).
- Schema: `CK_Members_SingleParty` XOR MemberCustomerId/MemberTenantId đúng design; unique (TenantId,MemberCustomerId).
- My-applications: cross-HTX read theo customer đúng "hồ sơ của tôi".

### NOTES
- **NOTE-B5-1:** `Forbid()` trả 302 redirect `/Account/AccessDenied` thay vì 403 JSON — ASP.NET cookie-scheme behavior; API client thuần sẽ thấy redirect, enforce vẫn đúng.
- **NOTE-B5-2:** application create với htxTenantId không tồn tại → 500 "Lỗi hệ thống" (FK violation được catch → 500 thay vì 404/422 — UX mơ hồ nhưng không leak lỗi raw; khớp comment code "JSON error parse thay 500 trắng").

## B6 — Mail lane (webhook forge, không cần Gmail) (2027-01-02)

### PASS
- **Token gate:** `mail-inbound?token=wrong` → 404 (closed by default, không lộ surface) ✓
- **Ingest 2 dạng body:** raw `message/rfc822` + JSON `{rawEmail}` (brevo shape) đều ingest; thiếu rawEmail → 400 rõ lỗi ✓
- **Dedup:** cùng Message-ID → `deduped:true`, không duplicate row ✓
- **Match 3 tầng:** alias `+brc{id}` → case (conf 1.0) ✓; dossierRef "ma so: 987654321" trong body → case (0.7) ✓; MST 10 số "0109999777" khớp IssuedTaxCode → case ✓
- **Classify:** "yeu cau sua doi, bo sung" → `supplement`/suggest SupplementRequested; "cap giay chung nhan" → `issued`; "giay bien nhan" → `receipt` (no status change); mail rác → `other`. Whitelist sender `@dangkykinhdoanh.gov.vn` boost conf ✓
- **Apply:** sysadmin apply suggestion → transition thật (OwnerSubmitted→SupplementRequested), history `Source=mail:{mailId}` + note "mail suggestion confirmed" ✓; apply invalid transition (PackGenerated→Completed) → reject ✓
- **Unmatched queue:** mail lạ → `mails/unmatched`; `assign` manual gán case ✓; `pending-summary` đếm đúng ✓
- `.eml` lưu R2 `bizreg/mail/` ✓

### FINDINGS
- **BUG-B6-1 [P2 — FIXED `29341ccd`]:** MST fallback **không bao giờ match MST dạng chi nhánh `XXXXXXXXXX-NNN`** — `ExtractTaxCodes` regex `\d{10}(\d{3})?` không bắt được chuỗi có gạch, còn matcher so exact `mstInBody.Contains(c.IssuedTaxCode)` → IssuedTaxCode dạng "0109999888-001" không thể khớp bất kỳ mail nào. Mail về hồ sơ chi nhánh/vpđd luôn rơi unmatched queue. **Fix:** regex capture optional `-NNN` suffix + matcher normalize dấu gạch 2 phía trước khi so `IssuedTaxCode`. Tests: ExtractTaxCodes dash variants + ingest match `0109999888-001` trong body → case có dashed IssuedTaxCode. Unit test 157/157 PASS.
- **NOTE-B6-1:** apply-invalid → generic error envelope (cùng issue BUG-B4-2).

## B7 — Vault & PII boundary sweep (2027-01-02)

### PASS — tất cả boundary enforce đúng
| Probe | Kết quả |
|---|---|
| C2 `GET /identity-docs/my` | 0 docs — không thấy doc C1 |
| C2 `url`/`download`/`delete` doc C1 (`43c0ae15`) | 302 AccessDenied (Forbid — IDOR blocked) |
| C2 `replace` doc C1 | 400 (rejected) |
| C2 attach `vaultDocumentId` của C1 vào membership app mới | **302 AccessDenied** — vault-reuse cũng IDOR-guarded |
| anon / token rác | 401 |
| Officer HTX khác (owner `00d0`) `officer-download` doc C1 | **403** — cross-HTX blocked |
| Officer HTX `00b2` (doc đã attach vào app) `officer-download` | 200 |
| Owner C1 `download` own doc | 200 |
| SysAdmin `admin/identity-docs/{id}/download` | 200 |

### NOTES
- **NOTE-B7-1 [ops/security decision]:** `IdentityDocs:EncryptionKey` **chưa config trên demo** → vault docs stored **plaintext trên R2** (opt-in AES-256-GCM design — `.enc` suffix chỉ khi key set). Đúng design DV-1, nhưng production PII nên bật key; cần quyết định ops.
- **NOTE-B7-2:** `my` endpoint trả metadata docs (không URL inline — URL phải xin riêng qua `/url` hoặc `/download`, TTL 60'/presign-on-demand) — giảm rủi ro leak URL dài hạn.
- Forbid → 302 redirect (cookie scheme) — cùng NOTE-B5-1; enforced đúng, API consumer sẽ thấy redirect thay vì JSON 403.

## B8 — Negative & edge cases (2027-01-02)

### PASS
- BizReg console API SystemAdmin-only: owner JWT → **403**, customer token → **401** ✓
- **Dup membership application** (customer đã là member) → 409 + message tiếng Việt "Bạn đã là thành viên của hợp tác xã này" ✓ (UX tốt, không phải stack trace)
- Withdrawn thiếu closeReason → reject; có reason → OK (record vào CloseReason) ✓
- docKind không hợp lệ → reject ✓; profileJson không phải JSON → **422 errors tiếng Việt** (path này map lỗi đúng — tương phản với transition path dùng generic envelope) ✓
- Claim endpoint rate-limited: **429 "Quá giới hạn yêu cầu… thử lại sau 1 giờ"** sau nhiều submit — limiter per-customer hoạt động ✓

### NOTES
- **NOTE-B8-1:** `POST /api/v1/claims` (path sai, thật là `/tenants/{id}/claims`) → **502 nginx** qua YARP fallback — không map 404. Cùng pattern NOTE accounting (bare POST trúng fallback → khachlink → 502). Client-side URL sai sẽ thấy 502 mơ hồ.
