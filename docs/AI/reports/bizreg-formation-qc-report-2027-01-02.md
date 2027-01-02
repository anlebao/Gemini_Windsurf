# QC Report — Business Formation & ĐKDN (BizReg) — 2027-01-02

**Scope:** 3 guides — `business-formation-onboarding-guide.md`, `business-registration-sysadmin-guide.md`, `bct-tmdt-user-guide.md` (regression).
**Plan:** `docs/AI/plans/bizreg-formation-qc-test-plan.md` · **Evidence:** `docs/AI/qc-assets/bizreg-qc-findings-log.md`
**Host:** demo 192.168.1.146 · images `:dev` @ `d8fc16ff` · PG VanAnCoreHub (demo-postgres-1)

## Verdict: **GO có điều kiện**

Toàn bộ spine 3 kịch bản + mail lane + PII boundary verify đậu trên demo. Không có P0/P1 blocker. 2 bug P2 + 1 P3 (error-mapping) khuyến nghị fix trước pilot thật; các còn lại là ops notes.

## Kết quả theo phase

| Phase | Kết quả | Điểm chính |
|---|---|---|
| PR-1..5 | PASS | dev-watch paused→restored, webhook token set, customer tokens minted (dev-token window — **đã đóng**), R2 configured, OCR env absent (503 by-design) |
| B1 smoke | PASS | BizReg API SystemAdmin-only (owner 403 / customer 401 / anon 401); procedures registry 12 loại hình |
| B2 data | PASS | claim-target Pending+slug+phone masking `09****01`; HTX register page 200; test images local |
| B3 Claim→Approve→Live | PASS | vault attach → claim → sysadmin approve → owner `qc-claim-owner` login được, tenant Active; dedup sha256; reject requires reason; anonymous claim không tạo vault doc (design) |
| B4 Case lifecycle ×4 | PASS | DN: full state machine + terminal guard + provision→Active tenant + watermark + portal-export + submission-guide. HKD: per-doc gate + checklist riêng. HTX: ≥5 member (Luật 17/2023). Amendment: linkedTenantId gate + prefill + sync-tenant đổi tên thật |
| B5 Membership | PASS | create (IDOR-safe) → vault-reuse attach + fresh upload → submit → officer NeedInfo⇄resubmit → approve → Member `MEM-HTX-000001`; cross-customer submit → Forbid |
| B6 Mail lane | PASS | token gate 404 · dedup Message-ID · alias/dossierRef/MST 3-tier match · classify supplement/issued/receipt/other · apply → transition `Source=mail:{id}` · unmatched queue + assign |
| B7 PII boundary | PASS | 10/10 boundary enforce: cross-customer url/download/delete/replace → Forbid; cross-HTX officer-download → 403; anon/garbage → 401; owner/admin đúng |
| B8 negatives | PASS | dup membership → 409 friendly; Withdrawn reason gate; invalid docKind reject; profile JSON → 422 đúng; claim rate-limit 429 |
| B9 BCT regression | PASS | `audit-site.cjs` live: 12/12 legal pages 200 · footer MST/phone/email/address · 12/12 links · badge online.gov.vn hiện khi confirmed · **0 FAIL**; disclosure API không leak CCCD/licenseNo/bankAccount |
| B10 ops | PASS | `templates/seed` idempotent; templates v1+v2 versioned; 8/8 mails có EmlR2Key trên R2; retention workers configured; metering pipeline alive |

## Findings

### Bug (khuyến nghị fix trước pilot)

| ID | Severity | Mô tả |
|---|---|---|
| BUG-B4-1 | **P2** | `ValidateCaseAsync` ≠ `GeneratePackAsync` completeness — case pass validation nhưng generate-pack fail "Thiếu params … P.1" (pack cần `profile.legalRepresentativeName`, validation chỉ check `member.IsLegalRepresentative`). UX: nút "Tạo hồ sơ" lỗi dù form báo hợp lệ. |
| BUG-B6-1 | **P2** | MST fallback trong mail-match **không bao giờ match MST chi nhánh `XXXXXXXXXX-NNN`** — regex `\d{10}(\d{3})?` không bắt chuỗi có gạch, matcher so exact `mstInBody.Contains(c.IssuedTaxCode)` → mail về hồ sơ chi nhánh luôn rơi unmatched. Fix: normalize IssuedTaxCode hoặc regex bắt `\d{10}-\d{3}`. |
| BUG-B4-2 | **P3** | Domain validation → generic 500-style envelope (`errorId`/"Required argument is missing") thay vì 422 — Rejected thiếu closeReason, complete thiếu checklist, amendment thiếu linkedTenantId, apply-invalid mail. Enforced đúng nhưng API contract mơ hồ (khớp pattern accounting QC). |

### Doc bug — đã patch

- **GUIDE-BUG-B4-1:** sysadmin guide ghi HTX "≥7 thành viên" → code enforce **≥5** (khoản 7 Điều 4 Luật HTX 17/2023/QH15, comment BR-10). Đã sửa guide 2 chỗ (bảng §1 + G10 §9).

### Ops / notes (không chặn)

- **OCR:** `OcrAssist__*` env trống trên gateway → `POST docs/{id}/ocr` → 503 designed-degrade; manual verify path hoạt động. Cần set GeminiApiKey nếu muốn OCR live.
- **Vault encryption:** `IdentityDocs:EncryptionKey` chưa set → vault docs **plaintext trên R2** (opt-in design). Quyết định ops trước PII thật.
- `provision-tenant` không round-trip `charterCapital`/`vsicCodes` vào Tenant.Settings → prefill amendment mất 2 field này.
- `memberCount` trên portal `/api/cooperatives` = member-**shop** count (`MemberTenantId != null`), không phải tổng thành viên — by design.
- `Forbid()` → 302 AccessDenied (cookie scheme) thay vì JSON 403 — enforced nhưng API-consumer thấy redirect.
- `POST` path sai (vd `/api/v1/claims` thay vì `/tenants/{id}/claims`) → 502 YARP fallback thay vì 404.
- Profile PATCH được sau Issued (không lock) — cần cho sync-tenant; nên có audit riêng.
- Consent checkbox checkout = client-side gate (`HasPendingLegalConsent` disable nút); order API không yêu cầu flag — phù hợp burden UX nhưng không có server-side record của "đã tick".

## Cleanup đã thực hiện

- `dev-watch.timer` re-enabled (active, 2ph/poll).
- `DevToken__Secret` — xóa khỏi `.env.demo`, shoperp recreated, **dev-token endpoint 404** (env var còn tồn tại nhưng rỗng). Lưu ý: `.env.demo.bak.*` còn chứa giá trị cũ — rotate nếu cần.
- `BizReg.MailIngest.WebhookToken` giữ lại trong SystemSettings (by-design, cần cho mail ingest thật).

## Test artifacts trên demo (có thể dọn)

- Cases: DN `b25bd8f2` (Completed), HKD `bce643ca` (SupplementRequested), HTX `e144ae6f` (PackGenerated), AMD `c20255d8` (Issued), CP `d87e4616` (Withdrawn)
- Tenants: `f632c012` (provisioned), `00c4`/`00c5`/`00c6` claim shops, `00a1`/`00b2`/`00c3`/`00d0` QC regime tenants
- Member `MEM-HTX-000001`; application `eb9328a2` (Approved) + draft C2
- Mails 8 rows (7 test + 1 probe); vault docs; claims `5cc0c509`(Approved)/`3c0cb267`/`rejected`
