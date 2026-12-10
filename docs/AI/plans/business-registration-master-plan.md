# MASTER PLAN: BUSINESS REGISTRATION AUTOMATION (ĐKDN service pipeline)

> **Created:** 2026-12-08
> **SRS:** `docs/requirements/SRS_VanAn_BusinessRegistration_Automation_v1.0.md` v1.0 (DRAFT — chờ duyệt Q1–Q5) — **doc chuẩn**; `SRS_VanAn_Business_Formation_Compliance_v2.0.md` chỉ là tài liệu tham chiếu (user chốt 2026-12-09)
> **Workflow:** `newfeaturebuild.md` (ANALYZE → IMPLEMENT)
> **Domain modification:** **CÓ** — aggregate mới `BusinessRegistrationAggregate` (Gate 5 — Q1 phải được duyệt)
> **Active skills:** `domain-integrity-validation`, `outbox-pattern-implementation`, `ui-platform-compliance-review`

---

## 1. QUYẾT ĐỊNH ĐÃ CHỐT (user 2026-12-08)

| # | Quyết định |
|---|---|
| D-A | Người dùng = **đội dịch vụ (sysadmin)** — UI console trong ShopERP `/admin/business-registration`, KHÔNG self-serve public |
| D-B | Nộp hồ sơ = **chủ hộ tự nộp** — hệ thống sinh bộ hồ sơ hoàn chỉnh + hướng dẫn + checklist; KHÔNG nộp thay, KHÔNG RPA MVP |
| D-C | Phạm vi = **TNHH1/TNHH2+/CP/DNTN + HKD + HTX** (mở rộng 2026-12-09) — mỗi loại = 1 strategy trong registry: DN cấp tỉnh (điều lệ + DS/CSHL), HKD cấp xã (Mẫu 01 TT68 + quyền địa điểm), HTX cấp tỉnh (≥7 members + chương trình HĐ — NĐ 295/2026 [G10]) |

## 2. QUYẾT ĐỊNH THIẾT KẾ

| # | Quyết định | Lý do |
|---|---|---|
| D1 | Aggregate mới `BusinessRegistrationAggregate` (case root + CaseMember + CaseDocument) | Không entity hiện hữu đủ lifecycle; TenantClaimRequest chỉ 1 chiều Submitted→Approve/Reject |
| D2 | Tái dùng `DocumentTemplate`/`GeneratedDocument`/`TemplateParamFiller` + `DocumentTemplateService` | Engine mẫu tham số + versioned + snapshot SHA256 đã production (HTX) — zero new dep, đúng chuẩn legal audit |
| D3 | `RegistrationProcedureRegistry` + `IRegistrationProcedureStrategy` — mirror `VoucherTypeRegistry`/`IVoucherPostingStrategy` | 1 engine N thủ tục; cấm copy-paste form; HKD/HTX/tạm ngừng = thêm strategy, không đổi core |
| D3b | Notify console dùng `INotificationCenterService` (verified 2026-12-09 — `CreateForOwnerAsync` + `NotificationCategory.Payment=9` mới thêm) | Badge MailSuggestion + status changes ngay trong ShopERP; email Brevo giữ cho kênh ngoài |
| D4 | Timeline/audit = `AuditTrailService` với `SourceRef="BRC:{caseId}"` — không entity timeline riêng | Tái dùng infra, tránh bloat |
| D5 | Case TenantId = `LinkedTenantId` ?? platform pseudo-tenant `…c1e1` | Case pre-tenant không vi phạm IMustHaveTenant; precedent concierge |
| D6 | OCR mở rộng `OcrAssistKind.Cccd` (+ có thể `LeaseContract`) qua provider chain sẵn có | CCCD structured JSON qua Gemini prompt; PII không log (pattern sẵn) |
| D7 | Output pack = HTML in-sẵn A4 (print CSS), không dep PDF/DOCX MVP | Stability-first; QuestPDF/DOCX đánh giá sau |
| D8 | Post-issuance reuse `OnboardUnverifiedAsync`+`VerifyAsync` + `Tenant.ChangeBusinessType`/`Settings.With*` | Đóng vòng: GPKD → tenant Active đúng MST; amendment → sync Tenant.Settings |
| D9 | VSIC = JSON resource seeded (code/name/conditional/note) | Đơn giản; promote DB nếu cần admin edit |
| D10 | Trạng thái nộp cổng = **email auto-detect + sysadmin confirm** (fallback mark tay) | Cổng không API; mail phản hồi là kênh chính thức — user duyệt 2026-12-09 |
| D11 | **Email feedback loop = provider-pluggable `IRegistrationMailSource`** — `gmail` (**primary**: dedicated mailbox + IMAP poll, 0đ, mailbox thật làm kênh dự phòng) · `brevo` (inbound webhook, wildcard alias sạch — cần verify plan) · `cloudflare` (Email Worker, 0đ). **Sysadmin toggle SystemSetting** `BizReg.MailIngest.Provider` + `.Enabled` (runtime, không restart — pattern `Onboarding.*`) | User chốt 2026-12-09; đổi provider = đổi config, parser/match/suggestion provider-agnostic |
| D12 | **Per-case alias** `brc-{id8}@hs.{domain}` — email liên hệ trên cổng + Reply-To gửi pack | Mail→case match deterministic 100% (đọc To: header), bỏ fuzzy matching |
| D13 | `SubmissionMode`: `service` (đội nộp hộ — cần `DKDN_UYQUYEN` + VNeID người được ỦQ) / `owner` (chủ hộ tự nộp) | Thực tế vận hành hybrid — user mô tả 2026-12-09 |
| D14 | Mail suggestion = **human-in-the-loop** — gợi ý transition, sysadmin xác nhận; raw `.eml` lưu `CaseDocument` kind=`email` | Parse có thể sai — pháp lý không auto-apply |
| D15 | **Module-in-monolith, KHÔNG tách deploy** — chạy trong Gateway/CoreHub; nhưng giữ extraction-ready boundary (seam interfaces, bảng prefix `BusinessRegistration*`, route `/api/v1/business-registration/*`, config `BizReg.*`, không navigation property cross-aggregate — quy tắc + checklist tách: SRS §3.11) | User chốt 2026-12-09 — volume thấp, giá trị nằm ở tái dùng sâu (OCR/render/onboard); tách lại khi self-serve/data-isolation |

## 3. PHASES

> **Nguyên tắc (user 2026-12-08):** KHÔNG viết task card chi tiết trước khi audit xong —
> giả định trong SRS phải thành verified fact (file:line) trước. Chỉ BR-0 có card ngay.

| Phase | Nội dung | Card | Status |
|---|---|---|---|
| **BR-0** | **CODEBASE AUDIT** → `br0_audit_report.md` + 4 corrections + domain bundle Q1 | `task_br0_codebase_audit.md` | ✅ DONE |
| **BR-1** | Domain `BusinessRegistrationAggregate` (4 entities) + state machine + enums (`DocumentKind`/`AuditableEntityType`/`NotificationCategory.BizReg`/`OcrAssistKind.Cccd`) + `PlatformTenantId` extract + EF + migration | `task_br1_domain_case_engine.md` | ✅ DONE `9c22f8c0` + deployed |
| **BR-2** | Intake: case service + procedure registry + **6 strategies** (TNHH1/TNHH2/CP/DNTN/HKD/HTX) + OCR Cccd + VSIC + members + API | `task_br2_intake_ocr_vsic.md` | ✅ DONE `5f64a061` + deployed |
| **BR-3** | Dossier: 21+ mẫu seed (NĐ168/TT68/NĐ295) + `DossierPackService` + mini-md→HTML A4 + submission guide + metering | `task_br3_dossier_generation.md` | ✅ DONE `9284283d` + deployed |
| **BR-4** | Sysadmin console `/admin/business-registration` + bUnit + E2E (Gate 4) | `task_br4_sysadmin_console.md` | ✅ DONE `3b2b81e6` + deployed |
| **BR-5** | Email ingest: `IRegistrationMailSource` (Gmail IMAP primary/Brevo/CF) + SystemSetting toggle + parser + `MailSuggestion` + `.eml`→CaseDocument + OCR Gpdk + resync | `task_br5_mail_ingest.md` | ✅ DONE `ba97a1a7` + deployed (mail lane LIVE prod — Gmail worker poll + 3 mail ingested) |
| **BR-6** | Amendment + post-issuance (GCN→tenant) + checklist hậu kiểm + notify + retention job | `task_br6_amendment_post_issuance.md` | ✅ DONE + deployed (amendment UI `fa093dd5`, mails UI `9d72242a`) |
| **BR-7 (spike)** | Assisted submission feasibility — báo cáo go/no-go | _viết khi cần_ | ⬜ open |
| **BR-8** | Case detail UX: structured profile form + member edit + OCR base64 + VN labels + doc slots + print + stepper | `task_br8_case_detail_ux_upgrades.md` | ✅ DONE + RV PROD 56/56 |
| **BR-9** | Portal export + autofill: `GET portal-export` + `portal-fill.js` bookmarklet + `portal-maps/` | `task_br9_portal_export_autofill.md` | 🚧 Ph1 DN `1389355f` RV 64/64 · Ph2 person-details `e5a6d378` RV 66/66 · Ph3 HTX `03a39f13` (htx.json + fill v3 per-page) · **HKD ⏳ chờ login `hokinhdoanh.dkkd.gov.vn`** · còn RV thật trên cổng |

## 4. VALIDATION MỖI PHASE

`guard-check.ps1` + `dotnet build VanAn.sln` + tests của phase. E2E (Gate 4) cho BR-3 UI sau khi build xanh; Playwright chỉ bật khi IMPLEMENT xong phase.

## 5. RỦI RO & GIẢM THIỂU

| Rủi ro | Giảm thiểu |
|---|---|
| Mẫu văn bản pháp lý sai/không khớp mẫu NĐ 168 / TT 68 / NĐ 295 (HTX) | Mẫu seed PHẢI review bởi người có chuyên môn trước deploy; versioned → sửa = version mới, không break docs đã sinh; HTX gated bởi [G10] |
| OCR CCCD sai trường | Human-review bắt buộc (VerifiedByAdmin) — không auto-trust OCR (pattern OCR onboarding) |
| PII CCCD rò rỉ | Không log (OcrAssistService precedent); R2 presigned; retention xóa Completed+90d |
| Domain change Gate 5 | Q1 trong SRS — STOP nếu không duyệt |
| Cổng quốc gia đổi UI/quy trình | Submission guide là template → version theo luật; không RPA nên ít fragile |
| eSMS prod chưa config | Notify email-first (Brevo); SMS flag sau |

## 6. NEXT STEP

BR-1..BR-6 + BR-8 deployed prod. **Đang dở BR-9** (portal export + autofill): DN+HTX code xong, chờ **RV thật trên cổng trong session user đã login** (§6 checklist task card BR-9 — không auto-verify được); **HKD chờ user login được `hokinhdoanh.dkkd.gov.vn`** để survey `hkd.json`. Còn lại backlog: BR-7 spike, unmatched-mail assign UI (trigger: mail unmatched thật — đã chạm), VSIC full data [G3], HTX NĐ295 verify [G10], retention enable confirm.
