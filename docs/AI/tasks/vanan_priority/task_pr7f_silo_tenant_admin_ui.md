# TASK CARD PR7F — VIP SILO: ShopERP owner UI (enable toggle, plan CRUD, sales/burn report) + SystemAdmin oversight

> Status: ✅ DONE — merged develop (PR7A–F `4be414c6`…`97f56694`, docs `494302e5`) + **RV demo PASS 2026-12-27**: full lifecycle mint→opt-in→buy `rv-silo-tuan` 45k→Tingee paid→sub active+ScopedTenantId→check-in burn silo lot (45k→35k, platform untouched)→order→paid→accounting reconcile. Browser RV: CTA shop page→picker 2 nhóm ĐỀ XUẤT→Mua→Tingee checkout 45.000đ live→wallet scopedBalance đúng. Depends: PR7B (API endpoints `/api/priority/plans*` + config fields).
> Phạm vi: `5_WebApps/ShopERP` pages + sitemap wiring + 1 section read-only SystemAdmin. UI Platform components bắt buộc (hard rule).
>
> **TDD:** bUnit tests cho component mới trước khi implement.
> **Gate 4:** trang mới → NavMenu/Sitemap + E2E spec — đây chính là lỗi PR5C phải vá sau, không lặp lại.

---

## 1. TRANG MỚI: `Owner → VIP Silo` (`/owner/vip-silo` hoặc route theo convention owner pages hiện có — locate thật)

### 1.1 Section enable/config

- Toggle "Bán gói VIP riêng của quán" → `PATCH /api/tenant-priority-config { vipSiloEnabled }`
- Field "% settle" (`vipSiloSettlementPercent`, 0–100, optional — placeholder "Mặc định hệ thống") — label + tooltip giải thích: "Phần trăm doanh thu gói quyết toán về quán"
- Hiện trạng thái hiệu lực (version/EffectiveFrom) theo pattern config versioned hiện có — đọc UI `TenantPriorityConfig` admin hiện có để mirror

### 1.2 Section plan CRUD

- List plans của tenant: code, tên, giá, duration, expiry policy, isActive, đã bán (count subs — endpoint trả thêm `soldCount` nếu PR7B chưa có thì add query nhẹ, không thì skip count v1)
- Form tạo/sửa plan: NameVi, PriceVnd (cap hiển thị "tối đa 500.000đ" — đọc cap từ PR7A const qua response hoặc hardcode label sync với server), DurationDays (cap 90), ExpiryPolicy (reuse enum select — mirror string enum!), GrantsAnnualDiscount checkbox, Mechanism chỉ cho VipTicket+Subscription (không cho chọn mechanism tenant-scoped khác — staff onboarding là flow khác)
- Deactivate button + confirm — không xóa (precedent)
- Validation client-side + error mapping từ server codes (`silo_not_enabled` → banner "Bật bán gói riêng ở phần cấu hình trước")

### 1.3 Section report (settlement-ready, read-only v1)

- Tổng quan: plans active, tổng credit đã bán (sum lots AttributedTenantId=mình), tổng burn tại quán
- Data source: cần endpoint aggregate — nếu chưa có thì v1 chỉ hiện count subs + sum từ `/api/priority/plans` + note "báo cáo settlement đầy đủ ở phase sau"; KHÔNG tự query DB
- Decide trong implement: nếu gateway có sẵn query attribution theo tenant (ledger AttributedTenantId=tenant) thì thêm endpoint `GET /api/tenants/{id}/priority/report` trả {soldVnd, burnedVnd} — 1 endpoint nhỏ, chấp nhận trong scope

## 2. SYSTEMADMIN — oversight read-only

- Trong `/admin/priority-mechanisms` (trang catalog hiện có): thêm cột/nhóm "Tenant" — platform plans hiện "Platform", silo plans hiện tên tenant; filter theo tenant
- Chỉ read — SystemAdmin không sửa silo plan của tenant (ownership boundary); deactivate khẩn cấp có thể defer — ghi debt nếu cần

## 3. NAVIGATION (Gate 4)

- Sitemap/NavMenu: link `/owner/vip-silo` trong nhóm owner settings — cùng guard `TenantRole.Owner` như các trang owner khác + chỉ hiện khi tenant `priorityEnabled` (mirror điều kiện link priority inbox hiện có)
- E2E spec: owner mở trang → toggle on → tạo plan → plan xuất hiện list (positive-data)

## 4. MODELS CLIENT (ShopERP http services)

- `SiloPlanInfo` DTO + http service methods `GET/POST/PATCH/deactivate`
- `TenantPriorityConfigDto` thêm 2 field mới
- Enum `ExpiryPolicy`/`PriorityMechanism` mirror string (F18 lesson — contract test deserialize payload thật)

## 5. TESTS

- bUnit: toggle off → POST/PATCH đúng payload; plan form validate giá > cap → error hiển thị; list render plan items
- bUnit: response `silo_not_enabled` → banner hướng dẫn (không phải generic error)
- Contract tests payload thật (string enums)
- E2E spec như §3

## 6. ACCEPTANCE (RV trên demo)

- [ ] Owner mở `/owner/vip-silo` → toggle on → config version tăng (đối chiếu API)
- [ ] Tạo plan "VIP Tuần Cafe" 60k/7d → `GET /plans` customer API trả plan `issuingTenant` — **positive-data assert cả phía PG**
- [ ] Report hiện số sau khi có ≥1 purchase (test bằng seed/manual buy QC)
- [ ] Staff role (non-owner) vào URL trực tiếp → bị chặn
- [ ] SystemAdmin catalog list thấy silo plans kèm tenant

## 7. NON-GOALS

- KHÔNG settlement payout flow, KHÔNG export CSV phase này (ghi debt)
- KHÔNG tenant branding upload (logo) — badge text là đủ v1
- KHÔNG SystemAdmin edit silo plans
