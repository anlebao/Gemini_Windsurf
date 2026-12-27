# SRS — BCT COMPLIANCE (Thông báo website TMĐT cho tenant) v1.0

> Trạng thái: ✅ Approved (2026-12-27) — concierge-first, tenant Vạn An, giao diện KhachLink storefront
> Phạm vi: Tenant Vạn An only · giai đoạn đầu CONCIERGE (ops làm hộ, tenant tự nộp) · productize sau
> Liên quan: skill `.devin/skills/thong-bao-website-bct/` · NĐ 248/2026/NĐ-CP · Luật TMĐT 2025 · Master plan `docs/AI/plans/bct-compliance-master-plan.md`

---

## 1. MỤC ĐÍCH

Bán dịch vụ **"Hồ sơ TMĐT trọn gói"** cho tenant Vạn An: tenant tự khai thông tin pháp lý trong ShopERP, hệ thống render sẵn bộ trang chính sách + footer chuẩn trên storefront KhachLink (`/store/{slug}`), ops chạy tool audit + xuất 8 file PDF đính kèm, hướng dẫn tenant tự nộp trên online.gov.vn.

Điểm bán hàng: dữ liệu pháp lý tenant Vạn An **đã có sẵn ~60%** (TenantSettings: Name, Address, TaxCode, ContactPhone/Email, LegalForm, BusinessField) → tenant chỉ điền phần còn thiếu, storefront tự đủ điều kiện nộp.

## 2. PHÂN LOẠI THỦ TỤC (theo NĐ 248/2026 — từ skill, cần đối chiếu văn bản gốc)

| Loại | Thủ tục | Phạm vi sản phẩm này |
|---|---|---|
| Web giới thiệu, không đặt hàng | Miễn | N/A |
| Tự bán hàng + đặt hàng/thanh toán online | **Thông báo** (Mẫu 01, Sở Công Thương tỉnh) | ✅ Mục tiêu chính |
| Sàn trung gian (bên thứ 3 bán) | Đăng ký (Mẫu 02+05, Cục TMĐT, ký số) | ❌ DEFER |

Hai lộ trình tài liệu của skill: **gọn** (PDF chụp từ web — đã được Sở CT Nghệ An duyệt thực tế cho cá nhân) dùng cho concierge MVP; **đầy đủ** (NĐ 30/2020 + ký số) DEFER.

## 3. KIẾN TRÚC

```
Tenant (ShopERP) ──điền──► "Hồ sơ TMĐT" settings section
                             │ PUT /api/v1/tenants/me/legal-profile (RequireTenantAccess)
                             ▼
              Gateway PG: TenantLegalProfile (entity mới — Gate 5)
              + TenantLegalPage (10 trang chính sách, HTML render sẵn)
                             │
        ┌────────────────────┼────────────────────┐
        ▼                    ▼                    ▼
 Public: /api/tenants/    Ops admin: status,    Ops tooling (script):
 {id}/legal-disclosure   badge, đọc profile    generator → upsert pages
 (footer, KHÔNG CCCD)    (SystemAdmin)         audit → capture → 8 PDF
        │                    │
        ▼                    ▼
 KhachLink storefront:   DossierStatus tracker
 /store/{slug}/legal/*   (ops dashboard)
 StoreLegalFooter + badge + checkout checkbox
```

## 4. DOMAIN (cần approve — Gate 5)

### `TenantLegalProfile` (mới, `1_Shared/Domain/Aggregates/TenantAggregate/`)
- `BaseEntity` + `IMustHaveTenant`; `Id = TenantLegalProfileId.Value` (single-identity rule)
- SellerType (ca-nhan | doanh-nghiep) · RepresentativeName · RepresentativeTitle
- CCCD (chỉ cá nhân) · BusinessLicenseNo/IssueDate/IssuePlace (chỉ DN)
- BankName · BankAccountNumber · BankAccountHolder
- IspName (hosting) · LaunchDate (ngày chính thức hoạt động — khớp form) · WorkingHours
- DossierStatus: NotStarted|IntakeDone|AuditPassed|Submitted|SupplementRequested|Confirmed
- MoitPublicUrl · MoitBadgeHtml (ops nhập sau khi xác nhận)
- **CCCD: lưu PG, KHÔNG bao giờ trả qua public endpoint; hiển thị masked cho non-owner** (xem D2 task card)

### `TenantLegalPage` (mới — hoặc JSON blob trên profile, xem D3)
- Key: privacy|complaint|price|payment|delivery|warranty|returnService|terms|support|about (+rights optional)
- RenderedHtml (ops generate từ skill templates) · UpdatedAt · IsPublished

## 5. API (Gateway)

| Endpoint | Auth | Mục đích |
|---|---|---|
| GET/PUT `/api/v1/tenants/me/legal-profile` | RequireTenantAccess | Tenant tự điền/đọc (ShopERP form) |
| GET/PUT `/api/v1/admin/tenants/{id}/legal-profile` + `legal-pages` | SystemAdmin | Ops nhập status/badge/pages |
| GET `/api/tenants/{id}/legal-disclosure` | Anonymous | Footer KhachLink (KHÔNG CCCD/ĐKDN số) |
| GET `/api/tenants/{id}/legal-pages/{key}` | Anonymous | Trang chính sách HTML |

## 6. SHOPERP — SETTINGS SECTION "HỒ SƠ TMĐT"

- Form tự điền: pre-fill từ TenantSettings (Name/Address/TaxCode/Phone/Email — chỉ đọc, sửa ở chỗ cũ)
- Validation client-side port từ `validate_profile.py`: taxCode 10/12 số, phone VN, email, date dd/mm/yyyy
- CCCD field: input bình thường, cảnh báo "dữ liệu dùng cho hồ sơ Bộ Công Thương" + consent checkbox
- Save → Gateway tenant endpoint; trạng thái hiển thị IntakeDone

## 7. KHACHLINK — STOREFRONT

- `StoreLegal.razor` route `/store/{Slug}/legal/{Key}` → render HTML từ public endpoint (ops-trusted content)
- `StoreLegalFooter`: chủ sở hữu/người đại diện + MST + địa chỉ + SĐT + email + link legal pages + slot badge "Đã thông báo" — chỉ hiện khi tenant có legal profile
- `StoreAbout`/giới thiệu: ghi LaunchDate
- Checkout: checkbox "Tôi đồng ý điều khoản" (chưa tích sẵn) + khoá nút thanh toán — **chỉ bật khi tenant có legal profile**, shop cũ không đổi
- Badge: render `MoitBadgeHtml` khi DossierStatus=Confirmed

## 8. OPS TOOLING (concierge — script nội bộ, không UI)

- `bct-generate-pages`: render 10 trang từ skill `assets/templates/` + profile → admin endpoint upsert
- `bct-audit`: port `audit-live-site.cjs` chạy với base `/store/{slug}` (footer check, page 200/nội dung thật, checkbox checkout)
- `bct-capture`: port `capture-live-pages.cjs` + dossier-map cố định → 8 PDF
- SOP ops: theo SKILL.md 8 bước (tài khoản → intake → audit → PDF → hướng dẫn điền form → xử lý bổ sung → badge)
- **Nguyên tắc giữ nguyên:** ops không đăng nhập thay tenant, không bấm "Gửi duyệt", không nhận OTP

## 9. NGOÀI PHẠM VI (DEFER)

- Lộ trình đầy đủ NĐ 30/2020 + ký số (doanh nghiệp) · Hồ sơ sàn trung gian
- Wizard/dashboard tự phục vụ · Billing qua `8_Metering` · change-detection nhắc cập nhật 20 ngày
- Tự động hoá form online.gov.vn (auto-fill trình duyệt)

## 10. NFR & COMPLIANCE

- Không lưu ảnh CCCD — chỉ số CCCD dạng text (ảnh tenant giữ/gửi trực tiếp khi nộp)
- Public endpoint không lộ CCCD, số ĐKDN, STK chi tiết (mask)
- Nội dung chính sách do tenant/ops duyệt — hệ thống không tự sinh cam kết (SLA, hoàn tiền) chưa đồng ý
- Disclaimer: công cụ hỗ trợ kỹ thuật, không tư vấn pháp lý
- Test: unit validate profile · API contract · component test footer/page · RV positive-data (T4)

## 11. ACCEPTANCE (tổng)

- [ ] Tenant điền form ShopERP → profile lưu PG → storefront render đủ 10 trang + footer
- [ ] Ops chạy audit trên storefront pilot → 0 FAIL → capture ra đúng 8 PDF
- [ ] Checkout có checkbox consent cho tenant bật compliance; shop thường không đổi
- [ ] Badge render đúng sau khi nhập MoitBadgeHtml; trước đó KHÔNG hiện
- [ ] 1 hồ sơ thật được Sở Công Thương xác nhận (pilot)
