# Task BR-0: CODEBASE AUDIT — Business Registration Automation (W0-style)

> **SRS:** `docs/requirements/SRS_VanAn_BusinessRegistration_Automation_v1.0.md` (DRAFT)
> **Master plan:** `docs/AI/plans/business-registration-master-plan.md`
> **Mode:** REVIEW_ONLY — **KHÔNG sửa code, KHÔNG viết task card chi tiết khác**
> **Output:** audit report + giải quyết từng giả định [G#]/quyết định D# trong SRS bằng evidence file:line. CHỈ sau audit mới viết task cards BR-1..
> **Pattern:** `docs/AI/tasks/universal_ai_assistant/w0_audit/` + `task_p0_audit.md` (voice) — audit trước, card sau.

## 1. OBJECTIVE

SRS hiện chứa giả định kiến trúc chưa verify (tái dùng DocumentTemplate pipeline, OcrAssistKind mở rộng, OnboardUnverifiedAsync reuse, platform pseudo-tenant, VSIC json, upload R2 path...). Audit chứng minh từng giả định = **verified fact** (file:line) hoặc **đánh dấu sai → sửa SRS**. Gate 6 ACS: Assumptions ≥ Verified Facts → cấm implement.

## 2. AUDIT CHECKLIST (mỗi mục → evidence file:line)

### A. DocumentTemplate pipeline — có reuse được không?
| # | Câu hỏi audit |
|---|---|
| A1 | `DocumentKind`/`HtxSector` enums: thêm kinds ĐKDN (`GiayDeNghi`, `DsThanhVien`, `DsCshl`...) vào enum hiện có hay cần Kind mới? `HtxSector` có bắt buộc cho mẫu ĐKDN không (Common OK?)? |
| A2 | `DocumentTemplateService` thuộc DbContext nào (VanAnDbContext Gateway PG hay ShopERP SQLite)? `ResolveAsync`/`RenderAsync` có tenant-filter? Case platform-level (TenantId=pseudo) render được platform templates? |
| A3 | `GeneratedDocument` lưu ở đâu, query theo `SourceRef` được không (có index?) — lấy "pack mới nhất per case" bằng query nào? |
| A4 | `TemplateParamFiller` xử lý bảng động (N dòng thành viên) thế nào — param table-string có đủ hay cần mở rộng renderer? Markdown → HTML print view: repo có Markdig/renderer sẵn không? |

### B. OCR — mở rộng kind Cccd
| B1 | `OcrAssistKind` enum + `GeminiOcrProvider.ExtractAsync` — prompt per-kind ở đâu, thêm `Cccd` chạm mấy file? |
| B2 | Endpoint `/api/v1/ocr-assist` tồn tại? Auth policy? Sysadmin gọi được trực tiếp từ ShopERP admin page? |
| B3 | PII guard: verify thật không log extraction (đọc provider code), CCCD image qua R2 presigned + AllowedUrlHost flow — host hiện cấu hình gì trên prod? |

### C. Upload giấy tờ
| C1 | `POST /api/v1/images/upload` — auth policy, rate-limit, trả R2 key hay URL? Folder/kind param? Max size? |
| C2 | Có API upload **file** (PDF scan) khác `images/upload` không — `AttachmentService` dùng DbContext nào, có reusable cho case docs? |

### D. Onboarding reuse (post-issuance)
| D1 | `OnboardUnverifiedAsync` signature đầy đủ — `businessType`/`hkdGroup` optional? `CrawlListingDto` fields nào bắt buộc (SourceUrl sentinel `brc://` chấp nhận không — validation `SourceSite.StartsWith("OCR-")` chỉ skip OCR-*, BRC-* cần URL?) |
| D2 | Dedup MST hard-block trong `OnboardUnverifiedAsync`/OCR service — khi issued-case MST trùng tenant hiện → hành vi nào? Có path link-tenant-sẵn? |
| D3 | `VerifyAsync` → `VerifyTenantRequest` — fields bắt buộc, owner creds auto-gen hay nhập? TrustHint/VerifiedChannel semantics? |
| D4 | `Tenant.UpdateProfile` + `Settings.WithTaxCode` — MST đổi được trên Active tenant? Guard nào? `ChangeBusinessType` — ai gọi, reason param, event? |

### E. Tenancy & audit
| E1 | Platform pseudo-tenant `00000000-…-c1e1` — verify tồn tại trong code/constants (grep), cách dùng ở concierge. `BaseEntity.TenantId` khi case chưa link: Empty được không hay bắt buộc non-empty? Global query filter xử lý platform rows thế nào (`.IgnoreQueryFilters()` cần ở mọi admin query?) |
| E2 | `AuditTrailService`/`AuditLogQueue` — signature `Log*` chính xác, SourceRef format, admin query endpoint theo SourceRef có sẵn không? |

### F. Registry pattern
| F1 | `VoucherTypeRegistry` + `AddVoucherType` — signature DI extension, nơi wire `Program.cs` — mirror `AddRegistrationProcedure` đặt ở đâu? |
| F2 | `ITenantSearchService`/`/api/tenants/search` — reuse cho dedup tên/MST internal được không (subsystem rule bắt buộc dùng cho tenant search)? |

### G. Admin UI patterns
| G1 | `/admin/tenants` paged endpoint `GET /tenants/paged` — filter/sort/export pattern để mirror cho case list |
| G2 | `ImageUploadService` client ShopERP/KhachLink — method signature, R2 key return |
| G3 | SystemAdmin Bearer: page `/admin/*` lấy token thế nào (`MintSystemAdminTokenAsync`?) — client pattern |
| G4 | bUnit + E2E spec conventions hiện có cho admin page (spec mẫu gần nhất) |

### H. Notification + metering
| H1 | `BrevoEmailService` send signature; `CompositeNotificationService` channels; eSMS flag config |
| H2 | `IMeteringClient.RecordUsageAsync` signature + `MeteringServiceCodes` — thêm `feature.bizreg.dossier` code ở đâu (bảng codes file nào)? |

### I. Pháp lý — data seeds
| I1 | VSIC catalog: repo có `IndustrySector` enum/industry data sẵn không (`IndustryCode` trong CrawlListingDto đi đâu)? Nguồn mã cấp 4 chuẩn (QĐ 27/2018) + ngành có điều kiện mới nhất — file data nhập từ đâu? |
| I2 | Mẫu biểu NĐ 168/2025 + TT 68/2025 — nguồn mẫu chính thức để soạn `BodyMarkdown` (Phụ lục I/II) — ai cung cấp/review? |

## 3. OUTPUT

`docs/AI/tasks/business_registration/br0_audit_report.md`:
1. Bảng evidence từng mục A–I (file:line).
2. Giải quyết `[G1]–[G7]` + SRS Q1–Q5 → verified/sai/mở.
3. Sửa SRS nếu giả định sai (sửa SRS, KHÔNG sửa code).
4. Đề xuất điều chỉnh phase plan nếu audit đổi kiến trúc (vd: dossier ở ShopERP SQLite thay Gateway).
5. **Chỉ sau report được duyệt** → viết task cards BR-1+ chi tiết.

## 4. STOP RULES

- Phát hiện cần sửa Domain cho case engine → báo user (Gate 5 đã có trong SRS Q1).
- Nếu `DocumentTemplate` pipeline không reuse được → đề xuất thiết kế thay thế trong report, user duyệt trước khi sửa SRS.
