# MASTER PLAN — BCT COMPLIANCE (concierge-first)

> ✅ Approved (2026-12-27) · SRS: `docs/specs/SRS_BCT_Compliance_v1.0.md`
> Execution: cloud sessions G1→G2→G3 (tuần tự, 1 PR/phase) ∥ local: tools/bct + RV sweep. Branch `feat/bct-compliance-*` → develop → demo RV → main.
> Mục tiêu: dịch vụ concierge "hồ sơ TMĐT trọn gói" cho tenant Vạn An — storefront KhachLink tự đủ điều kiện nộp Bộ Công Thương
> Nguồn quy trình: skill `.devin/skills/thong-bao-website-bct/` (đã verify thực tế: dhigh.net, Sở CT Nghệ An, 17/12/2026)

---

## CHIẾN LƯỢC

Concierge trước (doanh thu nhanh, ops làm hộ bằng script nội bộ) → productize sau khi pilot chứng minh.
Tenant tự khai legal info trong ShopERP settings (option B — không dùng form ngoài, dữ liệu ở trong hệ thống để productize sau).

## GIAI ĐOẠN

### G0 — Business prep (ops, 0 code, chạy song song)
- Đối chiếu số điều luật skill vs văn bản gốc NĐ 248/2026
- Chốt giá + điều khoản dịch vụ (đề xuất 1.5–2tr/bộ, phụ thu nếu bổ sung >2 lần)
- Tuyển 3–5 tenant pilot; sheet tracker trạng thái hồ sơ
- **Gate:** ≥3 tenant đồng ý trả tiền → G1

### G1 — Domain + Gateway (Gate 5 — entity mới)
- `TenantLegalProfile` + `TenantLegalPage` (TenantAggregate, PG) + EF config + migration
- Endpoints: tenant PUT/GET legal-profile · admin upsert/status/badge · public legal-disclosure + legal-pages
- CCCD: lưu nhưng public API không trả; admin/tenant masked ngoài owner
- Tests: entity rules (single-identity), validate logic, endpoint auth matrix

### G2 — ShopERP settings section "Hồ sơ TMĐT"
- Form tenant tự điền (pre-fill TenantSettings readonly) + validation port từ `validate_profile.py`
- Consent checkbox cho CCCD; trạng thái IntakeDone
- Gọi Gateway qua client sẵn có (pattern BizRegApiClient)

### G3 — KhachLink storefront
- `StoreLegal.razor` `/store/{Slug}/legal/{Key}` + `StoreLegalFooter` (UI Platform components)
- About/LaunchDate · checkout consent checkbox (flag per-tenant) · badge "Đã thông báo"
- NavMenu/footer link wiring; shop không có profile → không đổi gì

### G4 — Ops tooling + pilot
- 3 script nội bộ: generate-pages (template skill → admin upsert) · audit (port audit-live-site.cjs) · capture (8 PDF)
- SOP ops theo SKILL.md · tracker · chạy 3–5 dossier thật → đo effort → chốt giá cuối
- RV production đầy đủ 5 layer trên 1 storefront pilot

### DEFER
- Self-serve wizard + dashboard trạng thái cho tenant · billing Metering · NĐ30/ký số · sàn trung gian · change-detection nhắc hạn 20 ngày

---

## RỦI RO & KIỂM SOÁT

| Rủi ro | Giảm thiểu |
|---|---|
| Số điều luật skill chưa đối chiếu | G0.1 verify trước khi chạy pilot; disclaimer "không tư vấn pháp lý" |
| Yêu cầu khác nhau giữa các Sở CT | Lộ trình gọn đã verify Nghệ An; SOP có bước xử lý "cần bổ sung" |
| CCCD/ĐKDN lộ | Không lưu ảnh; số CCCD không qua public API; masked non-owner; không commit profile vào repo |
| Checkout checkbox phá flow mua | Chỉ bật khi tenant có legal profile (opt-in) |
| Legal page HTML = XSS surface | Chỉ ops upsert qua admin endpoint; render trusted; CSP giữ nguyên |
| Form online.gov.vn đổi → SOP hỏng | Concurrency là người làm, không auto-submit; cập nhật SOP định kỳ |
| Domain entity mới (Gate 5) | Chỉ thêm, không sửa entity cũ; approve trước IMPLEMENT |

## ACCEPTANCE CHUNG

- [ ] E2E concierge: tenant điền form → pages + footer → audit 0 FAIL → 8 PDF → nộp thật được xác nhận (≥1 pilot)
- [ ] Shop không mua gói: storefront/checkout y nguyên (regression 0)
- [ ] Public API không lộ CCCD/ĐKDN/STK (test âm)
- [ ] guard-check + build các project bị đụng PASS · CD + RV production
