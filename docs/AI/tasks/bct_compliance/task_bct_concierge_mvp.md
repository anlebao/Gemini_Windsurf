# TASK CARD — BCT COMPLIANCE CONCIERGE MVP (G1–G4)

> Status: ✅ **G1+G2+G3 + QC FIX K1–K6 MERGED + DEPLOYED DEMO + RV/audit 0 FAIL (2026-12-28)** — còn G0 business (verify luật + giá + pilot) & G4
> QC fix: PR #229 (`8edd47c1`→dev `46e945b2`) — owner-only profile, 12 canonical pages, combo consent, friendly errors; K6 re-seed 12 trang NĐ30 thật lên demo. QC report: `docs/AI/reports/bct-qc-report-2026-12-28.md`
> PRs: G1 #225 (`859eb25f`) · G2 #227 (`236da9ca`) · G3 #228 (`0126471e`) · tools #226 (`b643a08f`) — tất cả cherry-pick → develop (`9f0bee3f`/`85371e4c`/`2da3eee5`/`0ad8b0bf`)
> RV demo: 16 PASS + 4 struct — seed `van-an-trading` trên `trading-demo.timlathay.com` · report `6_Testing/rv-scripts/bct-rv-report.json`
> SRS `docs/specs/SRS_BCT_Compliance_v1.0.md` · Master plan `docs/AI/plans/bct-compliance-master-plan.md` · User guide `docs/guides/bct-tmdt-user-guide.md`
> Phạm vi: Domain entity mới + Gateway endpoints + ShopERP settings form + KhachLink legal pages/footer + ops scripts
> **Gate 5: CÓ — entity mới `TenantLegalProfile` + `TenantLegalPage`**

---

## 1. MỤC TIÊU

1. Tenant tự khai hồ sơ pháp lý trong ShopERP settings → lưu Gateway PG
2. Storefront KhachLink `/store/{slug}` tự render footer chuẩn + 10 trang chính sách + checkbox consent checkout
3. Ops có script: generate pages → audit storefront → capture 8 PDF → theo SOP nộp hồ sơ
4. ≥1 hồ sơ pilot được Sở Công Thương xác nhận

## 2. FILES

### Tạo mới
- `1_Shared/Domain/Aggregates/TenantAggregate/TenantLegalProfile.cs` + `TenantLegalPage.cs` (+ VO `TenantLegalProfileId`, `TenantLegalPageId`, enum `SellerType`, `DossierStatus`)
- `2_Gateway/Controllers/TenantLegalProfileController.cs` (tenant-scoped) · `TenantLegalAdminController.cs` (SystemAdmin) · public actions trong `TenantsController` hoặc controller mới `StoreLegalController`
- Gateway EF: `TenantLegalProfileConfiguration` + `TenantLegalPageConfiguration` + migration PG
- `5_WebApps/ShopERP/Components/Pages/Settings/TmdtProfile.razor` + service `TmdtProfileApiClient.cs`
- `5_WebApps/KhachLink/Components/StoreLegalFooter.razor` + `Pages/StoreLegal.razor`
- `tools/bct/` — `generate-pages.mjs` (render skill templates → admin upsert) · `audit-site.cjs` (port) · `capture-pages.cjs` (port) · `dossier-map.json` · `SOP.md`
- Tests: `TenantLegalProfileTests` (Domain rules) · endpoint auth/contract tests · component test footer

### Sửa
- `2_Gateway` DbContext + `Program.cs` (DI, nếu cần service)
- `5_WebApps/ShopERP` NavMenu/Sitemap (mục "Hồ sơ TMĐT" nhóm Cài đặt)
- `5_WebApps/KhachLink/Pages/Store.razor` (+TakeawayStore nếu có footer riêng): mount `StoreLegalFooter`
- `5_WebApps/KhachLink/Pages/Checkout.razor`: consent checkbox gated theo legal profile
- `.gitignore`: `tools/bct/out/` nếu chưa có pattern

### KHÔNG
- TenantSettings (dùng readonly pre-fill) · entity cũ · Metering/billing · NĐ30/ký số · sàn trung gian

## 3. CHI TIẾT

### 3.1 Domain
- `TenantLegalProfile : BaseEntity, IMustHaveTenant` — constructor set `Id = TenantLegalProfileId.Value` (single-identity); EF `Ignore(e => e.ProfileId)`
- Fields per SRS §4; `DossierStatus` transitions ops-driven (admin endpoint), không state machine phức tạp ở MVP
- `TenantLegalPage`: TenantId + Key (10 giá trị) + RenderedHtml + IsPublished — unique (TenantId, Key)

### 3.2 Validation (port `validate_profile.py` → C# shared hoặc service)
- taxCode: `^\d{10}(-\d{3})?$|^\d{12}$` · phone: `(\+84|0)\d{9,10}` · email regex · launchDate dd/mm/yyyy
- sellerType=doanh-nghiep → bắt buộc BusinessLicense*; ca-nhan → bắt buộc CCCD 12 số

### 3.3 KhachLink
- Legal page keys: privacy, complaint, price, payment, delivery, warranty, returnService, terms, support, about (+rights optional)
- Footer chỉ hiện khi `legal-disclosure` trả có profile; badge chỉ khi `MoitBadgeHtml != null`
- Checkout checkbox: default unchecked, khoá nút đặt hàng, link mở `/store/{slug}/legal/terms` — flag `HasLegalProfile` từ store-info payload (thêm field vào ShopDto — không đổi shape khi absent)

### 3.4 Ops scripts (`tools/bct/`)
- Node 18+; `playwright`, `pdf-lib` cài trong `tools/bct/`; chrome channel fallback `--chrome`
- `generate-pages.mjs --profile <json|tenantId> --admin-token <jwt>` → render templates skill → PUT admin endpoint
- `audit-site.cjs --base https://<host>/store/<slug>` → exit 1 nếu FAIL
- `capture-pages.cjs --base ... --map dossier-map.json --out out/<tenant>` → 8 PDF
- `SOP.md`: 8 bước theo SKILL.md (tài khoản dichvucong → intake → audit → PDF → điền form → bổ sung → badge), nguyên tắc không-login-thay/không-bấm-gửi

### 3.5 Tests (theo test-ci-discipline)
- T1: suite mới vào CI cùng commit · T2: `[Inject]` mới → mock ở ComponentTestBase cùng commit
- T4: RV positive-data — audit storefront thật phải assert nội dung, không chỉ 200

## 4. ACCEPTANCE

- [x] ShopERP: tenant điền + lưu profile (validate chặn sai CCCD); pre-fill TenantSettings đúng ✅ QC live 2026-12-28 (owner save round-trip; staff-write = known issue K1)
- [x] KhachLink: `/store/{slug}/legal/privacy` render nội dung ✅ RV; footer đủ tên/MST/địa chỉ/SĐT/email + link ✅ RV; shop không profile → không footer ✅ RV negative
- [x] Checkout tenant có profile: nút thanh toán khoá tới khi tick consent ✅ QC live 2026-12-28 (đơn `#01a2bb08`, multi-tenant cart đúng 1 checkbox) — *combo-buy bypass = known issue K4*
- [x] Public API không trả CCCD/ĐKDN/STK ✅ RV negative-leak (admin cũng masked `********1122`)
- [ ] Ops: generate → audit 0 FAIL → 8 PDF đủ dòng trên storefront pilot — *generate dry-run 12/12 + audit chạy thật OK (bắt đúng K2); capture PDF chưa chạy*
- [x] Badge hiện đúng sau khi admin nhập MoitBadgeHtml; trước đó không hiện ✅ RV (Disclosure gate `Confirmed`)
- [x] guard-check + build PASS · test suite vào CI (22 G1 + 6 G2 + G3 tests) · CD demo + RV ✅

## 5. QUYẾT ĐỊNH (chốt trước IMPLEMENT)

| # | Q | Đề xuất |
|---|---|---|
| D1 | Entity mới hay mở rộng TenantSettings? | Entity mới `TenantLegalProfile` — blast radius nhỏ, hồ sơ là object vòng đời riêng |
| D2 | Lưu CCCD? | CÓ trong PG (tenant tự nhập, cần khi điền form); KHÔNG qua public API, masked non-owner; không lưu ảnh |
| D3 | Legal pages = entity riêng hay JSON trên profile? | Entity `TenantLegalPage` riêng (upsert từng trang, audit UpdatedAt) |
| D4 | Checkbox checkout bắt buộc mọi shop? | KHÔNG — chỉ tenant có legal profile (opt-in) |
| D5 | Ops auth | SystemAdmin JWT sẵn có; script nhận token qua env, không hardcode |
| D6 | HTML sanitization | Ops-trusted content (admin endpoint) — render nguyên, không sanitize; KHÔNG cho tenant tự nhập HTML |

## 6. DEPENDENCY ORDER

```
G1 (Domain+Gateway) → G2 (ShopERP form) ┐
                    → G3 (KhachLink)    ├→ G4 (ops scripts + pilot)
                                        ┘   (generate-pages cần admin endpoint của G1)
```

## 7. OPEN QUESTIONS — ĐÃ CHỐT (2026-12-27)

- **Storefront domain:** prod `app2.khachvip.online` (Gateway `api2.khachvip.online`); pilot/RV chạy trước trên demo `app2-demo.timlathay.com` / `*-demo.timlathay.com` (by-domain routing đã có sẵn — deploy/demo/vanan.demo.http.conf.template)
- **Tenant pilot:** khuyến nghị cá nhân kinh doanh trước (lộ trình gọn đã verify thực tế ở Nghệ An); DN xử lý sau khi SellerType=doanh-nghiep ổn
- **Ops auth:** dùng SystemAdmin JWT sẵn có cho MVP; role `ComplianceOps` riêng → DEFER (productize phase)

## 8. DEVIN CLOUD EXECUTION

| Hạng mục | Cloud session | Human/local |
|---|---|---|
| G1 Domain + Gateway + migration | ✅ | — |
| G2 ShopERP settings form | ✅ | — |
| G3 KhachLink legal pages/footer/checkout | ✅ | — |
| Unit/contract/component tests + `dotnet build` + `guard-check.ps1` | ✅ | — |
| `tools/bct/` scripts — **viết code** | ✅ | — |
| `tools/bct/` scripts — **chạy test/audit/capture** (cần prod/demo URL + Playwright GUI) | — | ✅ máy ops |
| G0 business prep (verify luật, giá, tuyển pilot) | — | ✅ |
| Nộp hồ sơ online.gov.vn, gọi Sở CT | — | ✅ tenant + ops |
| Deploy + RV production + demo | — | ✅ (CI/CD hiện hữu) |

**Cloud session rules:**
- Không upload prod secrets (SystemAdmin JWT, VPS SSH, DB conn prod) — ops scripts chạy local.
- `gh` CLI cần `GH_TOKEN` trong Devin secrets để đọc `gh run view --log-failed` khi CI đỏ (push qua repo integration sẵn có).
- Integration test cần Postgres → để CI làm gate; cloud chỉ chạy unit/component tests không cần DB thật.
- EF migration scaffold design-time OK (`dotnet ef` đã có trong environment.yaml); apply migration là việc của CD/deploy.
- Mỗi phase = 1 session + 1 PR riêng theo thứ tự G1 → G2 → G3 → tools/bct; gom 1 session dễ vỡ context (repo lớn).
