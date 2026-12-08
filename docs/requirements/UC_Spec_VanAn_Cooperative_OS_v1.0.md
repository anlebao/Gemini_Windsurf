# USE CASE SPECIFICATION — VẠN AN COOPERATIVE OS

## Đặc tả Actor & Use Case cho Cooperative OS v1.0

**Phiên bản:** 1.0
**Ngày:** 2026-12-07
**Trạng thái:** DRAFT — chờ chủ dự án review/approve
**Requirement gốc:** `BOM_VanAn_Cooperative_OS_v1.0.md` (CONSOLIDATED)
**Tài liệu kỹ thuật liên quan:**
- `htx_economic_governance_spec.md` — boundary Economic Engine
- `SRS — Vạn An Membership Infrastruct.md` — member registry (deployed)
- `federated_htx_scale/master_plan.md` — delivery track & gates

---

## 1. Mục đích & phạm vi

Tài liệu này đặc tả **toàn bộ actor** tham gia Cooperative OS và **toàn bộ use case** theo 8 package, đồng thời ghi rõ:

- Use case nào **đã có trong hệ thống** (reuse — không xây lại).
- Use case nào **một phần** (cần mở rộng).
- Use case nào **hoàn toàn mới** (phải xây từ đầu).

Trạng thái ký hiệu: **✅ DEPLOYED** · **⚠️ PARTIAL** · **❌ MISSING** · **🔒 GATED** (có gate pháp lý/kinh doanh trước khi mở).

Mọi UC đều tuân thủ Phụ lục B của BOM (Module 00 requirements): human approval gates, multi-HTX scoping, reuse-first, idempotency, immutable audit.

---

## 2. ACTOR MODEL

### 2.1. Actor con người — vòng đời HTX

| ID | Actor | Mô tả | Vai trò pháp lý | Hiện trạng trong hệ thống |
|---|---|---|---|---|
| A-FND | **Người sáng lập (Founder/Initiator)** | Cá nhân khởi xướng ý tưởng HTX, dùng Formation Wizard, điều phối hồ sơ | Người đại diện dự kiến / ủy quyền nộp hồ sơ | ❌ Mới — chưa có khái niệm founder pre-formation |
| A-PFM | **Thành viên sáng lập tiềm năng** | Người được mời tham gia sáng lập, đang trong phễu "quan tâm → đăng ký → sáng lập hợp lệ" | Chưa là thành viên (UC-11 BOM: KHÔNG coi là thành viên hợp lệ) | ❌ Mới — MembershipApplication chỉ cover post-formation |
| A-OMM | **Thành viên chính thức** | Member `MembershipType.OfficialMember` — có thể là cá nhân (customer/salesman/shipper) hoặc pháp nhân (shop tenant) | Đủ quyền: sử dụng dịch vụ, biểu quyết, hưởng phân phối 60%+40% | ✅ `Member` entity — polymorphic Customer XOR Tenant |
| A-LCM | **Thành viên liên kết góp vốn** | `LinkedCapitalMember` | Hưởng phần 40% theo vốn góp; KHÔNG vào pool 60% | ✅ enum đã có |
| A-LNM | **Thành viên liên kết không góp vốn** | `LinkedNonCapitalMember` | Ưu đãi theo Điều lệ; KHÔNG phân phối | ✅ enum đã có |
| A-BOM | **Ban quản trị HTX (HĐQT/Giám đốc)** | Người quản lý HTX: duyệt member, nhập nghị quyết, phê duyệt phân phối, ký chứng từ | Thẩm quyền theo Điều lệ & Luật HTX | ⚠️ Chưa có role riêng — hiện dùng tenant owner/admin của HTX tenant |
| A-CTL | **Kiểm soát viên** | Kiểm tra giám sát hoạt động HTX, đọc audit trail, ký biên bản kiểm soát | Độc lập với ban quản trị (separation of duties #15) | ❌ Mới — cần role + quyền read-only audit |
| A-ACC | **Kế toán HTX** | Nhập liệu, đối soát, lập báo cáo B01/B02/B09-HTX, quản lý chứng từ | Kế toán theo TT71 | ✅ Tenant staff trên ShopERP (TT71 deployed) |
| A-ASM | **Đại hội thành viên** | Collective actor — ra nghị quyết phân phối, sửa Điều lệ, bầu ban quản trị | Thẩm quyền cao nhất (Điều 64.2) | ❌ Mới — v1 ghi ResolutionRef thủ công |

### 2.2. Actor con người — vai trò kinh tế (có thể trùng tư cách thành viên)

| ID | Actor | Mô tả | Hiện trạng |
|---|---|---|---|
| A-SHP | **Chủ shop** | Tenant owner bán hàng qua ShopERP/storefront | ✅ Tenant + ShopERP deployed |
| A-CUS | **Khách hàng** | Người mua qua KhachLink | ✅ Customer entity + IdentityLevel |
| A-SAL | **Salesman/CTV** | Bán hộ qua QR/referral, nhận hoa hồng | ✅ CommissionRule/CommissionLedgerEntry |
| A-DLV | **Shipper** | Giao hàng, nhận phí ship, remittance COD | ✅ Wallet DeliveryFee/Remittance |
| A-SUP | **Nhà cung cấp** | Cung ứng hàng/dịch vụ cho HTX/member | ⚠️ ExpectedRole có, entity chưa |
| A-COL | **Cộng tác viên nền tảng** | CTV của Vạn An (không nhất thiết của HTX) | ✅ Customer+CommunityRole |

### 2.3. Actor hệ thống & bên ngoài

| ID | Actor | Mô tả | Hiện trạng |
|---|---|---|---|
| A-AI | **Vạn An AI Assistant** | Conversational surface: formation wizard, hỏi đáp Điều lệ, hướng dẫn thủ tục — KHÔNG có thẩm quyền quyết định | ✅ AssistantLink + `/a/{slug}` + widget (prod) |
| A-GOV | **Cơ quan đăng ký** | ĐKKD cấp xã, Cổng dịch vụ công quốc gia — external | ❌ Filing connector mới (assistive only) |
| A-PAY | **Payment gateway cấp phép** | payOS/9Pay/VNPay — thu hộ, chi trả | ❌ A3 planned — hiện VietQR thủ công |
| A-MTR | **vanan-metering** | Billing phí nền tảng/SaaS, wallets, rate-cards | ✅ Deployed (VPS riêng) |
| A-INV | **E-invoice provider** | MISA/Viettel — xuất HĐĐT | ✅ Adapter factory deployed |
| A-ADM | **Vạn An Platform Admin** | SystemAdmin: quản trị tenant, HTX profile, feature flags, fleet | ✅ `/admin/*` console |
| A-LBA | **LBA Tech** | Vendor SaaS — ký hợp đồng, xuất hóa đơn phí nền tảng cho HTX | ✅ Mô hình tenant + metering billing |

**Quan hệ actor:** một người có thể đồng thời nhiều actor (ví dụ chủ shop vừa là A-SHP vừa A-OMM vừa A-BOM). Tư cách thành viên (`A-OMM/LCM/LNM`) quyết định quyền kinh tế; role hệ thống (`A-BOM/CTL/ACC/ADM`) quyết định quyền thao tác. Hai trục này TÁCH BIỆT — không suy ra từ nhau.

---

## 3. USE CASE PACKAGES — TỔNG QUAN

| Package | Phạm vi | Số UC | Trạng thái chung |
|---|---|---|---|
| **UC-FRM** Formation & Filing | Ý tưởng → HTX được cấp phép | 12 | ❌ Mới hoàn toàn |
| **UC-MBR** Membership Registry | Gia nhập/vòng đời thành viên | 8 | ✅ Đa số deployed |
| **UC-CAP** Capital & Vốn góp | Cam kết, góp, sổ vốn | 5 | ⚠️ Status-only → cần ledger |
| **UC-GOV** Governance | Hội nghị, nghị quyết, quản trị | 7 | ❌ Mới (v1 manual-resolution) |
| **UC-ECO** Economic Engine | Phân loại, điểm đóng góp, phân phối | 9 | ❌ Mới — spec drafted |
| **UC-ACC** Accounting & Compliance | TT71, chứng từ, thuế | 5 | ✅ TT71 deployed; A1/A2 pending |
| **UC-POR** Portal & Member-facing | Portal HTX, member statement | 4 | ⚠️ Portal live, statement thiếu |
| **UC-ADM** Platform Administration | Quản trị nhiều HTX, CaaS ops | 5 | ⚠️ Một phần |

---

## 4. UC-FRM — FORMATION & FILING (mới hoàn toàn)

**BOM ref:** Phần III §11–§16. **Status:** ❌ — không UC nào tồn tại. Đây là phần mở rộng lớn nhất.

### Bảng use case

| ID | Tên | Actor chính | Tóm tắt | Gates/Rules |
|---|---|---|---|---|
| UC-FRM-01 | **Khởi tạo hồ sơ HTX bằng hội thoại** | A-FND, A-AI | Founder chat với assistant → khai báo ngành nghề, địa bàn, mô hình, quy mô → hệ thống tạo `CoopFormationCase` (draft) | AI chỉ hỏi/gợi ý — không quyết định. Idempotent: resume được khi bỏ dở |
| UC-FRM-02 | **Kiểm tra điều kiện thành lập** | A-FND, system | Legal Eligibility Engine đánh giá: số thành viên sáng lập tối thiểu, tư cách, vốn điều lệ, cơ cấu quản trị → `CoopEligibilityChecks` kèm evidence | Rule theo `CoopLegalRuleVersions` hiện hành; warn không block khi Điều lệ cho phép |
| UC-FRM-03 | **Mời & tuyển thành viên sáng lập** | A-FND → A-PFM | Phát hành link mời → người quan tâm xác thực danh tính → chọn tư cách → đăng ký vốn góp → đọc Điều lệ dự thảo → xác nhận + ký evidence → `CoopFounders` | Phễu 4 trạng thái: quan tâm / đăng ký / sáng lập hợp lệ / thành viên chính thức. KHÔNG được gộp bước |
| UC-FRM-04 | **Đăng ký & theo dõi vốn góp cam kết** | A-PFM, A-BOM | Capital Subscription Engine ghi cam kết góp → theo dõi thanh toán → trạng thái committed/paid → cấp giấy xác nhận góp vốn | KHÔNG giữ tiền trong ví nội bộ (SRS §23) — chỉ ghi sổ + chứng từ |
| UC-FRM-05 | **Soạn Điều lệ tự động** | A-FND, A-AI | Constitution Builder: chọn mô hình kinh doanh → sinh bộ điều khoản theo template versioned → founder review → freeze version | Output phải gắn `CoopLegalRuleVersion` + Điều lệ version → consent versioning về sau |
| UC-FRM-06 | **Sinh phương án sản xuất kinh doanh** | A-FND, A-AI | AI draft dự toán doanh thu/chi phí/dòng tiền từ dữ liệu khai báo → founder chỉnh → đóng gói vào hồ sơ | Số liệu = projection, đánh dấu "dự kiến" — không là cơ sở kế toán |
| UC-FRM-07 | **Tổ chức hội nghị thành lập** | A-FND, A-PFM | Digital Founding Assembly: triệu tập → xác nhận tham dự → biểu quyết các nội dung bắt buộc → sinh biên bản + nghị quyết → `CoopAssemblies/CoopResolutions/CoopVotes` | Cấu hình quorum/tỷ lệ theo Luật+Điều lệ dự thảo. **v1: hội nghị offline + nhập kết quả; e-voting deferred** |
| UC-FRM-08 | **Ký điện tử hồ sơ** | A-PFM, A-FND | E-Signature & Document Vault: yêu cầu ký → evidence (method, timestamp, doc hash, version) → vault | Chữ ký số thật (CA) = phase sau; v1 signature evidence + ký giấy scan |
| UC-FRM-09 | **Sinh bộ hồ sơ đăng ký** | system → A-FND | Document Generator xuất bộ hồ sơ theo biểu mẫu hiện hành (TT 43/2025): giấy đề nghị, Điều lệ, phương án, DS thành viên, DS góp vốn, biên bản, nghị quyết | Biểu mẫu theo legal rule version — verify citations trong P0 |
| UC-FRM-10 | **Điều phối nộp hồ sơ** | A-FND, A-GOV | Filing Assistant: checklist nộp → deep-link cổng chính thức → ghi mã tiếp nhận → theo dõi phản hồi → `CoopFilingCases/Submissions/Responses` | ASSISTIVE ONLY: không tự nộp, không dùng credential/ký số của member, không bot CAPTCHA |
| UC-FRM-11 | **Xử lý hồ sơ bị trả về** | A-FND, A-AI | Nhận phản hồi yêu cầu bổ sung → AI phân tích lý do → đề xuất sửa → sinh hồ sơ phiên bản mới → vòng lặp UC-FRM-10 | Version history đầy đủ; không ghi đè hồ sơ đã nộp |
| UC-FRM-12 | **Kích hoạt HTX sau cấp phép** | A-FND, system | Activation: có GCN → tạo Tenant (Type=HTX, TT71_2024) + HtxProfile + seed chart + checklist nghĩa vụ → chuyển founders → Member chính thức | Checklist §16 BOM — TNCN + invoice-obligation = hard gate trước giao dịch thật |

### Flow chi tiết: UC-FRM-01 (Wizard)

```
Precondition:  Founder đã xác thực danh tính tối thiểu (L0/L1 identity tier)
Main flow:
  1. Founder mở Assistant → "Tôi muốn thành lập HTX"
  2. Assistant hỏi tuần tự: địa bàn → ngành nghề → mô hình → quy mô → nguồn thu dự kiến
  3. Mỗi câu trả lời ghi vào CoopFormationCase (step, versioned answer)
  4. Assistant đề xuất mô hình phù hợp + checklist điều kiện (UC-FRM-02)
  5. Founder xác nhận → case chuyển Draft → InProgress
Alternate:
  4a. Điều kiện chưa đạt → assistant liệt kê gap + gợi ý cách đạt → case giữ Draft
  3a. Founder bỏ dở → case persist → resume tại step cũ (Recovery req #7)
Postcondition: CoopFormationCase InProgress, đủ dữ liệu để sang founder onboarding
```

---

## 5. UC-MBR — MEMBERSHIP REGISTRY (đa số deployed)

**BOM ref:** §3, §14, §16. **Reuse:** `MembershipAggregate` đầy đủ.

| ID | Tên | Actor chính | Tóm tắt | Trạng thái |
|---|---|---|---|---|
| UC-MBR-01 | **Đăng ký gia nhập HTX** | A-CUS/A-SHP → A-BOM | Application Draft → Submit → HTX review (NeedInfo↔Resubmit) → Approve/Reject | ✅ `MembershipApplication` + `MembershipRegister.razor` + admin `/admin/membership` |
| UC-MBR-02 | **Duyệt & kích hoạt thành viên** | A-BOM | Approve → `Member.CreateActive` (MemberNumber, exactly-one party, no self-membership) → MemberActivatedEvent | ✅ Deployed |
| UC-MBR-03 | **Quản lý vòng đời** | A-BOM | Suspend ⇄ Reactivate · Resign · Terminate — có reason + audit + domain events | ✅ Deployed — cấm xóa vật lý |
| UC-MBR-04 | **Consent & tài liệu gia nhập** | member, A-BOM | ConsentRecord theo Charter/Terms version + MembershipDocument (signature evidence, paper app, charter) | ✅ Deployed |
| UC-MBR-05 | **Hồ sơ HTX & versioning Điều lệ** | A-ADM/A-BOM | `HtxProfile` per tenant: CharterVersion/TermsVersion/CharterUrl + update | ✅ Deployed |
| UC-MBR-06 | **Portal HTX công khai** | public | List HTX active + member shops + by-domain resolve (`hoptacxa.timlathay.com`) | ✅ `CooperativesController` + `HoptacxaPortal` |
| UC-MBR-07 | **Founder → Member chuyển đổi** | system | Sau UC-FRM-12: founder hợp lệ → `Member.CreateActive` + MemberNumber + capital carried over | ❌ Mới — bridging formation→membership |
| UC-MBR-08 | **Tra cứu tư cách tại thời điểm giao dịch** | system | Effective-dated membership lookup cho classifier (ECO) — member status tại T | ⚠️ Member có JoinedAt/EffectiveAt/TerminatedAt — cần query service point-in-time |

## 6. UC-CAP — CAPITAL & VỐN GÓP

**BOM ref:** §3, §5, §8.3 `CoopMembershipCapital`.

| ID | Tên | Actor chính | Tóm tắt | Trạng thái |
|---|---|---|---|---|
| UC-CAP-01 | **Khai báo vốn góp cam kết** | member, A-BOM | Số vốn cam kết tại application → snapshot `Member.CapitalContributionAmount` | ⚠️ Snapshot only |
| UC-CAP-02 | **Ghi nhận góp vốn thực** | A-ACC, A-BOM | HTX xác nhận đã thu → `CapitalFeeStatus` Satisfied | ⚠️ Status only — chưa có chứng từ/ledger |
| UC-CAP-03 | **Sổ vốn góp effective-dated** | system | `CoopMembershipCapital`: mọi thay đổi vốn (góp thêm/rút/chuyển nhượng) là entry mới có ngày hiệu lực → `V_i` tại kỳ phân phối | ❌ Mới — bắt buộc cho K_i (BOM §5) |
| UC-CAP-04 | **Chứng nhận/điều chỉnh vốn** | A-BOM, A-ACC | Cấp xác nhận vốn góp; điều chỉnh qua reversal entry; member exit → xử lý vốn theo Điều lệ | ❌ Mới — chứng từ qua VoucherTypeRegistry |
| UC-CAP-05 | **Báo cáo vốn điều lệ** | A-BOM, A-CTL | Tổng vốn điều lệ, đã góp, còn cam kết — phục vụ Đại hội + báo cáo | ❌ Mới |

## 7. UC-GOV — GOVERNANCE

**BOM ref:** §17. **v1: manual-resolution — e-voting deferred.**

| ID | Tên | Actor chính | Tóm tắt | Trạng thái |
|---|---|---|---|---|
| UC-GOV-01 | **Ghi nhận nghị quyết Đại hội** | A-BOM | Nhập `DistributionResolution`/nghị quyết: Period, số liệu, ResolutionRef, EffectiveDate — từ biên bản ngoài đời | ❌ Mới — spec đã định nghĩa entity |
| UC-GOV-02 | **Quản lý chức danh & nhiệm kỳ** | A-BOM | `CoopGovernancePositions/Terms`: HĐQT, Giám đốc, kiểm soát — bổ nhiệm/mãn nhiệm | ❌ Mới |
| UC-GOV-03 | **Công khai báo cáo tài chính** | A-ACC → members | B01/B02/B09-HTX công khai cho thành viên theo Luật | ⚠️ Reports có (TT71) — cần channel publish cho member |
| UC-GOV-04 | **Theo dõi kiến nghị/khiếu nại** | member, A-BOM | Hòm thư kiến nghị + trạng thái xử lý | ❌ Mới — có thể reuse Conversation/realtime |
| UC-GOV-05 | **Quản lý thay đổi Điều lệ** | A-ASM → A-BOM | Đại hội duyệt bản mới → `HtxProfile.UpdateCharter` → consent version mới cho member mới | ⚠️ UpdateCharter có sẵn — cần approval workflow |
| UC-GOV-06 | **Hội nghị trực tuyến + e-voting** | A-ASM | Assemblies, quorum check, CoopVotes, sinh biên bản tự động | 🔒 DEFERRED — mở khi ≥1 HTX pilot yêu cầu + legal review |
| UC-GOV-07 | **Xung đột lợi ích** | A-BOM, A-CTL | Khai báo + đánh dấu giao dịch liên quan bên có xung đột | ❌ Mới — có thể defer cùng GOV-06 |

## 8. UC-ECO — ECONOMIC ENGINE

**BOM ref:** Phần II §4–§8. **Spec:** `htx_economic_governance_spec.md`. **Lưu ý:** mọi UC scope `TenantId` = HTX tenant.

| ID | Tên | Actor chính | Tóm tắt | Trạng thái |
|---|---|---|---|---|
| UC-ECO-01 | **Phân loại giao dịch nội bộ/ngoại** | system | Khi order/fee settle: tra member status tại T (UC-MBR-08) → `INTERNAL/EXTERNAL/MIXED` + evidence → reconcile với TK 511/512. **INTERNAL = HTX cung cấp SP/DV cho `OfficialMember` tại T + thỏa thuận văn bản (Đ4.1)** — thành viên liên kết KHÔNG tính nội bộ | ❌ Mới |
| UC-ECO-02 | **Ghi nhận doanh thu dịch vụ HTX** | system | Từ platform fee/commission/ship fee → `CoopRevenueEntries` (chỉ phần HTX giữ lại — không ghi doanh số shop) | ❌ Mới — nguồn: metering + CommissionLedgerEntry + WalletTransaction |
| UC-ECO-03 | **Phân bổ chi phí** | A-ACC, system | Chi phí trực tiếp (payment fee, xử lý giao dịch) + chi phí chung phân bổ → `CoopCostEntries`; phí LBA/SaaS = chi phí theo hợp đồng | ❌ Mới |
| UC-ECO-04 | **Tính điểm đóng góp (patronage)** | system | `PatronageReport` computed per kỳ: ServiceUsageShare + LaborShare theo công thức Điều lệ (70/30) — chỉ OfficialMember | ❌ Mới — spec chọn computed, KHÔNG event ledger |
| UC-ECO-05 | **Trích quỹ** | A-ACC theo nghị quyết | `HtxCommonFund` + `FundEntry` append-only theo tỷ lệ Điều lệ — tách riêng cho miễn TNDN | ❌ Mới — KHÔNG reuse `CommunityFund=8` wallet |
| UC-ECO-06 | **Lập phương án phân phối** | system → A-BOM | Từ Resolution (UC-GOV-01) + PatronageReport + Capital ledger → sinh `CoopDistributionDetails` per member: R_i + K_i | ❌ Mới |
| UC-ECO-07 | **Phê duyệt & chi trả phân phối** | A-BOM (maker) → A-BOM khác/A-ASM (checker) | Approval workflow: tính xong ≠ trả; separation of duties → chứng từ chi → link payout | ❌ Mới — human gate #10/#19 |
| UC-ECO-08 | **Khấu trừ TNCN trước chi** | system | Thù lao cá nhân ≥ ngưỡng → khấu trừ 10% tại nguồn + ghi nhận + report | 🔒 GATED — task card A1 PLANNED, phải xong trước payout thật |
| UC-ECO-09 | **Chạy lại kỳ phân phối (re-run)** | A-BOM | Idempotent re-run: rerun không sinh entry/payment trùng; chênh lệch = adjustment entry | ❌ Mới — BOM gate bắt buộc |

### Flow chi tiết: UC-ECO-06+07 (Distribution — trọng tâm)

```
Precondition:  Kỳ đã đóng sổ tạm · DistributionResolution đã nhập (UC-GOV-01)
               · PatronageReport computed · Capital ledger cập nhật
Main flow:
  1. System đọc Resolution {TotalDistributable, FundPct, PatronagePoolPct, CapitalPoolPct}
  2. Validate: patronage pool ≥ 51% phần nội bộ còn lại → WARN (không block — Điều lệ có thể đã chuẩn)
  3. Trích quỹ trước (UC-ECO-05) → phần còn lại P
  4. 60%·P chia theo D_i/ΣD (chỉ OfficialMember) · 40%·P chia theo V_i/ΣV (Official + LinkedCapital)
  5. Sinh CoopDistributionDetails (draft) + snapshot công thức version
  6. A-BOM (người lập) submit phê duyệt → người duyệt KHÁC approve → Approved
  7. Sinh chứng từ chi (VoucherTypeRegistry) + khấu trừ TNCN nếu cá nhân (UC-ECO-08)
  8. Chi trả → mark Paid per detail → truy ngược về giao dịch gốc
Alternate:
  2a. Mixed transactions thiếu chứng từ → loại khỏi pool nội bộ, liệt kê exception
  6a. Reject → draft quay về, ghi reason
Postcondition: DistributionRun Approved/Paid; mọi detail truy ngược được; quỹ + sổ khớp
```

## 9. UC-ACC — ACCOUNTING & COMPLIANCE

**BOM ref:** §8.2 Cooperative Accounting, §16 Tax&Invoice.

| ID | Tên | Actor chính | Tóm tắt | Trạng thái |
|---|---|---|---|---|
| UC-ACC-01 | **Sổ kế toán HTX TT71** | A-ACC | Chart 89 TK, phiếu thu/chi đúng TK, chứng từ 01-TT/02-TT | ✅ Deployed S1–S4 |
| UC-ACC-02 | **Báo cáo B01/B02/B09-HTX** | A-ACC, A-BOM, members | B02 tách nội bộ/ngoại bộ | ✅ Deployed |
| UC-ACC-03 | **Hóa đơn điện tử** | A-ACC | Adapter MISA/Viettel; invoice-obligation map ai-xuất-cho-ai | ⚠️ Adapter có; obligation map = task A2 PLANNED |
| UC-ACC-04 | **Khấu trừ TNCN tại nguồn** | system, A-ACC | Thù lao CTV/member ≥2tr → 10% withheld + report | 🔒 GATED — A1 PLANNED |
| UC-ACC-05 | **Khai báo quỹ miễn TNDN** | A-ACC | Báo cáo quỹ chung không chia tách riêng làm evidence kê khai | ❌ Mới — phụ thuộc UC-ECO-05 |

## 10. UC-POR — PORTAL & MEMBER-FACING

**BOM ref:** §5 Member Statement, §6 portal.

| ID | Tên | Actor chính | Tóm tắt | Trạng thái |
|---|---|---|---|---|
| UC-POR-01 | **Portal liên HTX** | public | Landing multi-HTX: HTX cards + member shops + search | ✅ `hoptacxa.timlathay.com` live |
| UC-POR-02 | **Member statement hàng tháng** | A-OMM/LCM | Trang quyền lợi: vốn góp, điểm đóng góp, giao dịch, quyền lợi dự kiến (rõ nhãn "chưa quyết toán") | ❌ Mới — KhachLink page |
| UC-POR-03 | **Đăng ký thành viên từ KhachLink** | A-CUS/A-SHP | Flow MembershipRegister → application → trạng thái | ✅ Deployed |
| UC-POR-04 | **Thông báo quyền lợi & nghị quyết** | system → member | Push/thông báo khi có statement mới, nghị quyết phân phối được duyệt | ❌ Mới — reuse notification center |

## 11. UC-ADM — PLATFORM ADMINISTRATION & CaaS OPS

**BOM ref:** §16, §22.

| ID | Tên | Actor chính | Tóm tắt | Trạng thái |
|---|---|---|---|---|
| UC-ADM-01 | **Quản trị HTX tenant** | A-ADM | Tạo/chuyển TenantType.HTX + TT71 + HtxProfile + feature flags | ✅ Deployed (admin tenants + "Chuyển thành HTX") |
| UC-ADM-02 | **Quản trị member registry** | A-ADM/A-BOM | `/admin/membership/members` CRUD + bật flagship features | ✅ Deployed |
| UC-ADM-03 | **Billing CaaS SKU** | A-LBA, A-MTR | SKU: formation fee, SaaS subscription, legal docs, accounting, member platform, economic engine theo giao dịch → rate-cards metering | ⚠️ Metering có; SKU catalog mới |
| UC-ADM-04 | **Hợp đồng LBA↔HTX & chứng từ** | A-LBA, A-BOM | SaaS contract + hóa đơn phí nền tảng → chi phí HTX (UC-ECO-03) | ⚠️ Cần contract management mới |
| UC-ADM-05 | **Giám sát sức khỏe đa HTX** | A-ADM | Fleet-level: tenants per HTX, transaction volume, classification ratio, fund balances | ❌ Mới — CaaS ops dashboard |

---

## 12. TRACEABILITY — UC ↔ BOM ↔ HIỆN TRẠNG

| Package | BOM § | Deployed | Partial | Missing | Deferred/Gated |
|---|---|---|---|---|---|
| UC-FRM | Phần III | 0 | 0 | 11 | 0 |
| UC-MBR | §3,§14,§16 | 6 | 1 | 1 | 0 |
| UC-CAP | §3,§5,§8.3 | 0 | 2 | 3 | 0 |
| UC-GOV | §17 | 0 | 2 | 3 | 2 (e-voting, conflict) |
| UC-ECO | §4–§8 | 0 | 0 | 8 | 1 (ECO-08 = A1 gate) |
| UC-ACC | §8.2,§16 | 2 | 1 | 1 | 1 (A1) |
| UC-POR | §5–§6 | 2 | 0 | 2 | 0 |
| UC-ADM | §16,§22 | 2 | 2 | 1 | 0 |
| **Tổng** | | **12** | **8** | **29** | **4** |

**Đọc nhanh:** ~22% UC đã deployed (membership + TT71 + portal + commission/metering nền), ~15% partial, ~55% mới — tập trung ở Formation (FRM) và Economic Engine (ECO). Phù hợp roadmap: E0 audit gần như xong; E1 cần UC-CAP-03; Formation Studio là package lớn nhất chưa đụng tới.

---

## 13. RÀNG BUỘC CHUNG ÁP DỤNG MỌI UC

Mọi use case implementation phải thỏa (trích Phụ lục B BOM):

- **Multi-HTX:** mọi entity/query scope `TenantId` = HTX tenant; không singleton.
- **Config theo Điều lệ:** tỷ lệ, ngưỡng, quorum — versioned per-HTX, không hardcode.
- **Human gates:** approve member, phê duyệt phân phối, ký hồ sơ, nộp hồ sơ nhà nước — luôn có evidence (ai/khi nào/phiên bản nào).
- **Idempotency & immutability:** ghi sổ append-only; re-run không trùng; điều chỉnh = reversal.
- **Separation of duties:** maker ≠ checker trên mọi quyết định tiền/quyền lợi.
- **Two-axis actor model:** tư cách thành viên (quyền kinh tế) ≠ role hệ thống (quyền thao tác) — không suy ra lẫn nhau.
