# BOM — VẠN AN COOPERATIVE OS

## Federated Cooperative Network · Formation → Governance → Economic Engine → CaaS

**Phiên bản:** 1.0 (CONSOLIDATED)
**Ngày:** 2026-12-07
**Trạng thái:** DRAFT — chờ chủ dự án review/approve
**Supersedes:**
- `BOM Federated Cooperative Network.md` (vòng đời HTX + Cooperative OS architecture)
- `BOM_VanAn_Cooperative_Economic_Engine_v1.0.md` (mô hình tài chính & phân phối thu nhập)

**Tài liệu kỹ thuật liên quan (không bị thay thế):**
- `docs/AI/tasks/federated_htx_scale/htx_economic_governance_spec.md` — technical boundary Economic Engine
- `docs/AI/tasks/federated_htx_scale/master_plan.md` + `implementation_roadmap.md` — delivery track G0→G5
- `docs/requirements/SRS — Vạn An Membership Infrastruct.md` — member registry (đã deploy)
- `docs/AI/plans/tt71-htx-accounting-master-plan.md` — cooperative accounting TT71 (đã deploy S1–S4)

---

# PHẦN I — TẦM NHÌN & MÔ HÌNH TỔNG

## 1. Tầm nhìn: Vạn An Cooperative OS

**Digital Cooperative Formation, Governance & Economic Operating System**

Mục tiêu không chỉ là tự động hóa hoạt động của một HTX đã thành lập, mà còn tự động hóa tối đa toàn bộ vòng đời:

**Từ ý tưởng thành lập → tập hợp thành viên sáng lập → chuẩn bị hồ sơ → đăng ký HTX → vận hành → quản trị → kế toán → phân phối thu nhập → mở rộng mạng lưới.**

Định hướng chiến lược: người dân không cần hiểu hết thủ tục pháp lý, kế toán, công nghệ hay quản trị HTX mới có thể tham gia. Vạn An biến những quy trình phức tạp thành các luồng hội thoại, hướng dẫn và thao tác trực tuyến đơn giản.

Đây cũng là cơ hội để Vạn An tạo ra một sản phẩm SaaS độc lập: **Cooperative-as-a-Service (CaaS)**, phục vụ không chỉ HTX Vạn An mà còn các HTX khác — mô hình **Federated Cooperative Network**: nhiều HTX liên kết trên cùng một hạ tầng công nghệ, mỗi HTX có sổ kế toán, vốn góp, quản trị và phân phối thu nhập riêng, chia sẻ hạ tầng nhưng không hợp nhất tài sản hay dữ liệu pháp lý.

**Thực tế nền tảng:** hệ thống đã vận hành multi-HTX (portal `hoptacxa.timlathay.com`, HTX = `Tenant + HtxProfile`, member = `Member.MemberTenantId`). Mọi thiết kế trong BOM này PHẢI giữ giả định multi-HTX — không có "HTX duy nhất" trong kiến trúc.

## 2. Mô hình kinh tế nền tảng: Cooperative Platform – Member-Owned Local Commerce Network

Các thành viên cùng sở hữu HTX, cùng sử dụng hạ tầng kinh tế, cùng tạo ra giao dịch và được hưởng lợi ích theo mức độ tham gia.

Điểm khác biệt với sàn thương mại điện tử thông thường:

- Shop không chỉ là người bán hàng mà có thể là thành viên sở hữu HTX.
- Salesman và shipper không chỉ là người cung cấp dịch vụ mà có thể trở thành thành viên.
- Khách hàng cũng có thể là thành viên chính thức, nếu đáp ứng điều kiện gia nhập.
- HTX không chỉ thu phí giao dịch mà còn tạo ra thu nhập để phân phối lại cho thành viên.
- Hệ thống ghi nhận minh bạch đóng góp, chi phí và quyền lợi.

**Nguyên tắc thiết kế:** vốn góp tạo quyền sở hữu; giao dịch và lao động tạo ra quyền lợi kinh tế; thành viên cùng phát triển thì cùng hưởng thành quả.

**Ràng buộc tuyệt đối:** HTX không được chia ngay một phần doanh thu của từng đơn hàng thành lợi nhuận cá nhân. Phải ghi nhận giao dịch, hạch toán chi phí, xác định thu nhập cuối kỳ và phân phối theo Luật HTX.

## 3. Mô hình tổ chức thành viên

HTX có ba nhóm thành viên, nhưng hai tư cách pháp lý chính cần được quản lý riêng.

| Nhóm         | Tư cách                                     | Quyền lợi                                             |
| ------------ | ------------------------------------------- | ----------------------------------------------------- |
| Chủ shop     | Thành viên chính thức                       | Sử dụng dịch vụ, phân phối theo đóng góp, vốn góp     |
| Chủ shop     | Thành viên liên kết góp vốn                 | Phân phối theo vốn góp theo Điều lệ                   |
| Khách hàng   | Thành viên chính thức                       | Sử dụng dịch vụ, phân phối theo giao dịch và đóng góp |
| Salesman     | Thành viên chính thức nếu đủ điều kiện      | Hoa hồng hợp đồng và phân phối theo đóng góp          |
| Shipper      | Thành viên chính thức nếu đủ điều kiện      | Phí giao hàng và phân phối theo đóng góp              |
| Nhà cung cấp | Thành viên chính thức hoặc liên kết góp vốn | Quyền lợi theo tư cách thành viên                     |

**Đề xuất vốn góp:**

- Vốn góp tối thiểu: 100.000 đồng.
- Chủ shop: có thể góp cao hơn.
- Khách hàng, salesman, shipper: có thể bắt đầu từ 100.000 đồng.
- Không có mức vốn góp nào tự động bảo đảm được hưởng nhiều giao dịch hơn.

**Lưu ý quản trị:** khách hàng thành viên chính thức phải thực sự đáp ứng điều kiện thành viên, có nhu cầu sử dụng sản phẩm, dịch vụ của HTX và thực hiện nghĩa vụ thành viên. Không biến việc mua một gói thành viên thành cách bán quyền hưởng lợi nhuận.

**Mapping với hệ thống hiện có:** `MembershipType { OfficialMember = 1, LinkedCapitalMember = 2, LinkedNonCapitalMember = 3 }` + `ExpectedRole { Seller, Ctv, Shipper, Supplier, Customer }` (MembershipAggregate — đã deploy). Thành viên liên kết không góp vốn không hưởng phần 60% phân phối theo đóng góp; họ hưởng ưu đãi giá/điểm theo Điều lệ — UI/marketing không dùng từ "chia lãi" cho nhóm này.

---

# PHẦN II — KINH TẾ HTX (ECONOMIC ENGINE)

## 4. Cấu trúc nguồn thu của HTX

Chia nguồn thu thành 5 nhóm để kế toán và hệ thống không nhầm doanh số của shop với doanh thu của HTX.

| Nguồn thu     | Ví dụ                                             |
| ------------- | ------------------------------------------------- |
| Phí giao dịch | Phần phí nền tảng thu từ salesman, shipper, shop  |
| Phí SaaS      | ShopERP, CRM, AI, Booking                         |
| Phí dịch vụ   | Kế toán, quảng cáo, thiết kế, in ấn               |
| Phí cung ứng  | Dịch vụ mua hàng, bảo trợ tiêu thụ                |
| Thu nhập khác | Thu nhập từ hoạt động kinh doanh, đầu tư hợp pháp |

Cần phân biệt:

- Tiền hàng 1 triệu đồng thuộc doanh thu của shop, không mặc nhiên là doanh thu HTX.
- Hoa hồng 50.000 đồng là nghĩa vụ thanh toán theo hợp đồng với salesman.
- Phí ship 100.000 đồng là nghĩa vụ thanh toán theo hợp đồng với shipper.
- Phần 15.000 đồng giữ lại mới là doanh thu dịch vụ nền tảng của HTX trong ví dụ.

### Phân biệt giao dịch nội bộ và bên ngoài

Đây là điểm quyết định việc áp dụng tỷ lệ 60/40.

Theo Điều 20 Nghị định 113/2024/NĐ-CP, giao dịch nội bộ phải thuộc các hoạt động cụ thể phục vụ sản xuất, kinh doanh hoặc đời sống của thành viên chính thức, chẳng hạn HTX cung cấp dịch vụ phục vụ sản xuất, tiêu thụ sản phẩm của thành viên hoặc bảo trợ thành viên với nhà cung cấp, bên thu mua. Không phải cứ người mua và người bán đều là thành viên thì giao dịch tự động trở thành giao dịch nội bộ.

Vì vậy hệ thống phải có trường phân loại:

- `INTERNAL_MEMBER_TRANSACTION`
- `EXTERNAL_TRANSACTION`
- `MIXED_TRANSACTION`

Với giao dịch hỗn hợp, phải có quy tắc phân bổ và chứng từ chứng minh, không tự động gắn nhãn nội bộ cho toàn bộ đơn hàng.

**Yêu cầu kỹ thuật:** phân loại transaction-level (phục vụ patronage/distribution) PHẢI reconcile với tách nội bộ/ngoại bộ ở accounting-level đã có trong TT71 (TK 511/512, B02-HTX) — một nguồn derive, không hai nơi ghi tay mâu thuẫn. Tư cách thành viên đánh giá theo effective-dating tại thời điểm giao dịch.

## 5. Mô hình phân phối 60/40

Áp dụng 60/40 cho phần thu nhập nội bộ còn lại sau các nghĩa vụ và trích lập quỹ.

**Thu nhập nội bộ còn lại đủ điều kiện phân phối = 100%**

| Phần | Nội dung |
|---|---|
| **60% — Đóng góp kinh tế** | Phân phối cho thành viên chính thức theo mức độ sử dụng sản phẩm, dịch vụ và góp sức lao động |
| **40% — Vốn góp** | Phân phối cho thành viên chính thức và thành viên liên kết góp vốn theo tỷ lệ vốn góp |

Cơ cấu đề xuất theo Điều 86 khoản 3 điểm a Luật HTX 2023. 60% cao hơn mức tối thiểu 51% theo luật.

Đối với thu nhập từ giao dịch bên ngoài, Luật cho phép HTX phân phối cho thành viên chính thức và thành viên liên kết góp vốn theo Điều lệ. Đề xuất cũng sử dụng cơ chế 60/40 làm chính sách chung nếu Đại hội thành viên thông qua, nhưng phải quy định riêng cách phân phối quỹ bên ngoài, không mặc nhiên áp dụng công thức 60/40 nội bộ cho nguồn này.

**Quan trọng — config per-Điều-lệ:** mọi tỷ lệ (60/40, 70/30, vốn góp tối thiểu, sàn trích quỹ) là cấu hình per-HTX versioned theo Điều lệ và ngày hiệu lực — KHÔNG hardcode. Con số trong BOM là chính sách đề xuất cho HTX Vạn An, không phải hằng số hệ thống.

### Cách tính phần 60%

Tách thành hai chỉ số:

- 70% điểm sử dụng sản phẩm, dịch vụ.
- 30% điểm đóng góp sức lao động.

Đây là tỷ trọng nội bộ trong quỹ 60%, không phải tỷ lệ do luật quy định.

Công thức:

```
D_i = 0,7·U_i + 0,3·L_i
```

Trong đó:

- `U_i`: điểm sử dụng dịch vụ của thành viên.
- `L_i`: điểm lao động được xác nhận.
- `D_i`: điểm đóng góp tổng hợp.

Phần phân phối của thành viên:

```
R_i = 0,6·P × D_i / ΣD
```

Trong đó `P` là tổng thu nhập nội bộ đủ điều kiện phân phối.

### Cách tính phần 40%

```
K_i = 0,4·P × V_i / ΣV
```

Trong đó `V_i` là vốn góp thực tế được ghi nhận của thành viên đủ điều kiện tại kỳ xác định phân phối.

Không dùng số vốn cam kết nhưng chưa góp đủ. Việc xác định vốn góp đủ điều kiện phải tuân theo Điều lệ và pháp luật.

## 6. Ví dụ một đơn hàng trị giá 1 triệu đồng

| Thành phần                | Số tiền    |
| ------------------------- | ---------- |
| Giá trị hàng hóa shop     | 1.000.000  |
| Hoa hồng salesman         | 50.000     |
| Phí shipper               | 100.000    |
| HTX thu từ salesman       | 5.000      |
| HTX thu từ shipper        | 10.000     |
| **Doanh thu dịch vụ HTX** | **15.000** |

Giả định shop, salesman, shipper và khách hàng đều là thành viên chính thức. Đồng thời giả định khoản phí nền tảng này thuộc giao dịch nội bộ hợp lệ và không có khoản thu nào khác từ đơn hàng.

### Bước 1: Hạch toán doanh thu và chi phí

| Khoản mục               | Số tiền    |
| ----------------------- | ---------- |
| Doanh thu dịch vụ HTX   | +15.000    |
| Phí thanh toán          | -1.000     |
| Hạ tầng công nghệ       | -500       |
| CSKH và đối soát        | -1.000     |
| Chi phí xử lý giao dịch | -500       |
| **Lãi đóng góp**        | **12.000** |
| Chi phí quản lý phân bổ | -4.000     |
| **Thu nhập trước thuế** | **8.000**  |

Đây là số liệu mô phỏng, không phải định mức chi phí Vạn An đã được xác nhận.

### Bước 2: Xác định thu nhập còn lại để phân phối

Giả sử 8.000 đồng là thu nhập trước thuế:

| Khoản mục | Số tiền |
|---|---|
| Thu nhập trước thuế | 8.000 |
| Thuế và nghĩa vụ tài chính (giả định) | -800 |
| Quỹ chung không chia (giả định 5% để minh họa) | -400 |
| Quỹ khác theo quyết định Đại hội | -800 |
| **Còn lại để phân phối** | **6.000** |

Lưu ý: 400 đồng quỹ chung không chia là giả định 5% thu nhập nội bộ trước phân phối để minh họa. Luật quy định HTX xác định tỷ lệ trích lập đối với thu nhập nội bộ trong Điều lệ; mức tối thiểu 5% được quy định đối với thu nhập bên ngoài, không phải mức tối thiểu chung cho mọi nguồn thu nội bộ.

### Bước 3: Chia 6.000 đồng theo 60/40

| Quỹ phân phối        | Số tiền   |
| -------------------- | --------- |
| 60% đóng góp kinh tế | 3.600     |
| 40% vốn góp          | 2.400     |
| **Tổng**             | **6.000** |

Giả định điểm đóng góp hợp lệ của bốn thành viên:

| Thành viên | Điểm đóng góp |
| ---------- | ------------- |
| Shop       | 40            |
| Salesman   | 25            |
| Shipper    | 20            |
| Khách hàng | 15            |
| **Tổng**   | **100**       |

Phần 3.600 đồng:

| Thành viên | Tỷ trọng | Thu nhập  |
| ---------- | -------- | --------- |
| Shop       | 40%      | 1.440     |
| Salesman   | 25%      | 900       |
| Shipper    | 20%      | 720       |
| Khách hàng | 15%      | 540       |
| **Tổng**   | **100%** | **3.600** |

Phần 2.400 đồng sẽ chia theo tỷ lệ vốn góp của toàn bộ thành viên đủ điều kiện trong quỹ này, không chỉ bốn người tham gia đơn hàng.

**Điểm rất quan trọng:** phần 60% có thể phản ánh đóng góp của người tham gia giao dịch; phần 40% phản ánh quyền lợi vốn góp của các thành viên toàn HTX. Không tính riêng 40% cho từng đơn hàng rồi chỉ trả cho những người có mặt trong đơn đó.

## 7. Cơ chế quyết toán hàng tháng

Chu kỳ tháng được chọn vì thành viên cần nhìn thấy lợi ích kinh tế thường xuyên, không phải chờ đến cuối năm mới biết mình được hưởng gì. Phân biệt ba thời điểm:

1. **Hàng ngày – Ghi nhận:** hệ thống ghi nhận giao dịch, doanh thu dịch vụ, phí, chi phí, điểm đóng góp và công nợ.
2. **Hàng tháng – Đối soát và công bố:** HTX công bố báo cáo thu nhập tạm tính, điểm thành viên, quyền lợi dự kiến và các khoản đang chờ xử lý.
3. **Cuối năm tài chính – Quyết toán phân phối:** xác định thu nhập thực tế, nghĩa vụ thuế, xử lý lỗ, trích quỹ, phê duyệt và thanh toán phân phối theo quy định.

Không khuyến nghị tự động chuyển tiền lợi nhuận cho thành viên mỗi tháng như một khoản lợi tức cố định. Có thể thiết kế tạm ứng phân phối nếu đã có cơ sở kế toán, tài chính và thẩm quyền phê duyệt phù hợp; cuối năm phải đối soát, điều chỉnh. Điểm đóng góp hàng tháng là dữ liệu tích lũy, không phải cam kết lợi nhuận.

### Bảng quyền lợi thành viên hàng tháng (Member Statement)

Mỗi thành viên có một trang riêng trong KhachLink:

```
Vạn An Cooperative — Thành viên chính thức — VA-000128
Kỳ báo cáo: Tháng 12/2026

Vốn góp                500.000đ
Điểm đóng góp          1.250
Giao dịch sử dụng      42
Đóng góp lao động      18

Quyền lợi kinh tế
  Phần theo đóng góp dự kiến   125.000đ
  Phần theo vốn góp dự kiến     75.000đ
  Tổng quyền lợi dự kiến       200.000đ

Số liệu minh họa – chưa quyết toán
```

Quyền lợi dự kiến được ghi nhận, không phải số dư tiền gửi, ví điện tử hay khoản lợi nhuận được bảo đảm. Đây là trải nghiệm rất có giá trị: thành viên nhìn thấy mình đang sử dụng HTX, đóng góp cho HTX và được ghi nhận như thế nào.

**Ranh giới bắt buộc:** điểm đóng góp (cơ sở pháp lý phân phối Điều 86) và loyalty points / AllianceWallet (khuyến khích marketing) là HAI hệ thống tách biệt — không dùng chung ledger, không quy đổi, không reuse entity.

## 8. Kiến trúc Economic Engine

Phân hệ riêng, không nhúng thuật toán phân phối lợi nhuận vào ShopERP hoặc Loyalty.

Tên module: **Cooperative Economic Engine (CEE)** — một trong các engine của Cooperative OS (xem §14).

### 8.1. Sơ đồ kiến trúc

```
ECOSYSTEM TRANSACTION SOURCES
ShopERP · KhachLink · Booking · Marketplace · TimLaThay · Delivery
        │
  1. Transaction Ledger
     Đơn hàng, mã thành viên, giao dịch, phí, hoa hồng, thanh toán, hoàn tiền
        │
  2. Financial Classification & Cost Engine
     Phân loại nội bộ/bên ngoài · Hạch toán doanh thu · Chi phí trực tiếp · Chi phí chung
        │
  3. Cooperative Income Engine
     Xác định thu nhập · Thuế · Quỹ chung không chia · Quỹ khác · Thu nhập phân phối
        │
  4A. Contribution Engine          4B. Capital Engine
     Điểm sử dụng, lao động         Vốn góp đủ điều kiện, tỷ lệ sở hữu
     và đóng góp
        │
  5. Profit Distribution Engine
     60% đóng góp · 40% vốn góp · báo cáo · phê duyệt · quyết toán
        │
ACCOUNTING & MEMBER PORTAL
ShopERP Accounting · Báo cáo HTX · KhachLink Member Dashboard
```

### 8.2. Các module và trách nhiệm

| Module                       | Trách nhiệm                                | Nền tảng hiện có để reuse |
| ---------------------------- | ------------------------------------------ | ------------------------- |
| Member Registry              | Tư cách thành viên, vốn góp, ngày hiệu lực | `MembershipAggregate` (Member/HtxProfile/Application — đã deploy) |
| Transaction Ledger           | Ghi nhận giao dịch kinh tế                 | Orders (Gateway PG) + WalletTransaction + CommissionLedgerEntry |
| Fee & Commission Engine      | Hoa hồng, phí nền tảng, phí vận chuyển     | CommissionRule/CommissionLedgerEntry + vanan-metering (phí nền tảng) |
| Cost Allocation Engine       | Phân bổ chi phí trực tiếp và gián tiếp     | Chưa có — mới |
| Internal/External Classifier | Phân loại giao dịch theo pháp luật         | Chưa có per-transaction; TT71 tách ở account-level (511/512) |
| Contribution Scoring         | Tính điểm sử dụng và lao động              | Chưa có — đề xuất computed report (xem governance spec) |
| Capital Allocation           | Xác định quyền lợi theo vốn góp            | Một phần: CapitalContributionAmount snapshot — cần Capital Ledger effective-dated |
| Profit Distribution          | Tính phân phối 60/40                       | Chưa có — spec `htx_economic_governance_spec.md` (HtxCommonFund, PatronageReport, DistributionResolution) |
| Cooperative Accounting       | Sổ kế toán, quỹ, nghĩa vụ tài chính        | TT71_2024 + TenantType.HTX + chart 89 TK + B01/B02/B09-HTX (đã deploy S1–S4) |
| Member Statement             | Công khai quyền lợi thành viên             | Chưa có — KhachLink page mới |

### 8.3. Thiết kế dữ liệu cốt lõi (Economic Engine)

| Bảng                            | Dữ liệu                        |
| ------------------------------- | ------------------------------ |
| `CoopMembershipCapital`         | Lịch sử vốn góp (effective-dated) |
| `CoopTransactions`              | Giao dịch kinh tế              |
| `CoopTransactionParties`        | Shop, khách, salesman, shipper |
| `CoopRevenueEntries`            | Doanh thu HTX                  |
| `CoopCostEntries`               | Chi phí                        |
| `CoopTransactionClassification` | Nội bộ/bên ngoài               |
| `CoopContributionEvents`        | Sự kiện đóng góp               |
| `CoopContributionScores`        | Điểm đóng góp                  |
| `CoopFundEntries`               | Trích lập và sử dụng quỹ       |
| `CoopProfitPeriods`             | Kỳ tài chính                   |
| `CoopDistributionRuns`          | Phiên tính phân phối           |
| `CoopDistributionDetails`       | Quyền lợi từng thành viên      |
| `CoopApprovals`                 | Phê duyệt                      |
| `CoopAuditLogs`                 | Lịch sử kiểm toán              |

Lưu ý thiết kế (reconcile với `htx_economic_governance_spec.md`): `PatronageReport` đề xuất dạng **computed report** từ Orders + WalletTransactions thay vì event ledger riêng — quyết định ledger-vs-computed chốt khi viết task cards; `CommunityFund=8` (WalletTransactionType Reseller) KHÔNG được reuse làm quỹ chung HTX (Điều 84) — quỹ chung là entity riêng.

## 9. Quan hệ HTX Vạn An và LBA Tech

Phân định rạch ròi:

```
HTX Vạn An                              LBA Tech
Tổ chức kinh tế của thành viên          Chủ sở hữu IP · Công nghệ
Giao dịch · Dịch vụ · Phân phối         Hạ tầng phần mềm
        │                                       ▲
        └──── Hợp đồng cung cấp & cấp phép ─────┘
              SaaS · License · Hosting · Bảo trì
```

HTX có thể thuê LBA Tech cung cấp nền tảng và công nghệ. Chi phí này là chi phí hợp lệ nếu có dịch vụ thực tế, hợp đồng, chứng từ và đáp ứng điều kiện pháp luật về kế toán, thuế.

Lợi nhuận của HTX sau khi thanh toán dịch vụ cho LBA mới được xác định để phân phối.

Điều này giúp:

- HTX tập trung phục vụ thành viên.
- LBA Tech phát triển tài sản trí tuệ và kinh doanh công nghệ.
- Không nhầm lẫn tài sản chung không chia của HTX với IP thuộc LBA.
- Hai tổ chức có thể phát triển độc lập nhưng hợp tác lâu dài.

**Nguyên tắc doanh thu (khóa):** phí SaaS LBA/Vạn An = chi phí HTX trước phân phối thu nhập (Điều 86) — không đụng phần chia lãi → không xung đột pháp lý. Phí gia nhập HTX không trở thành nguồn thu bắt buộc của LBA; phí dịch vụ tách khỏi vốn góp thành viên.

## 10. Các điểm cần khóa trong Điều lệ HTX

| Nội dung              | Chính sách đề xuất                              |
| --------------------- | ----------------------------------------------- |
| Vốn góp tối thiểu     | 100.000 đồng                                    |
| Chủ shop              | Có cả thành viên chính thức và liên kết góp vốn |
| Khách hàng            | Có thể là thành viên chính thức                 |
| Salesman, shipper     | Có thể gia nhập thành viên chính thức           |
| Phân phối nội bộ      | 60% đóng góp, 40% vốn góp                       |
| Điểm đóng góp         | 70% sử dụng dịch vụ, 30% lao động               |
| Phân phối bên ngoài   | Theo cơ chế riêng trong Điều lệ                 |
| Đối soát              | Hàng tháng                                      |
| Quyết toán chính thức | Theo kỳ kế toán và phê duyệt hợp lệ             |
| Quỹ chung không chia  | Theo Điều lệ, tuân thủ Điều 84                  |
| Kiểm soát             | Có phê duyệt và kiểm toán dữ liệu               |

Lưu ý pháp lý: thành viên liên kết góp vốn không được hưởng phần 60% phân phối theo giao dịch và lao động như thành viên chính thức. Họ có thể hưởng phần phân phối theo vốn góp thuộc phần 40% của giao dịch nội bộ. Với giao dịch bên ngoài, quyền hưởng thực hiện theo Điều lệ.

---

# PHẦN III — VÒNG ĐỜI HTX (LIFECYCLE AUTOMATION)

## 11. Cooperative Lifecycle Automation

1. **Khởi tạo HTX trực tuyến** — khai báo nhu cầu, ngành nghề, địa bàn, mô hình hoạt động, quy mô thành viên.
2. **Tập hợp thành viên sáng lập** — mời thành viên, xác thực danh tính, thu thập thông tin, đăng ký vốn góp, ghi nhận sự đồng thuận.
3. **Tự động chuẩn bị hồ sơ pháp lý** — sinh Điều lệ, phương án sản xuất kinh doanh, danh sách thành viên, biên bản và nghị quyết theo biểu mẫu hiện hành.
4. **Quản trị quá trình thành lập** — hội nghị thành lập, biểu quyết, ký hồ sơ, kiểm tra điều kiện và theo dõi tiến độ.
5. **Đăng ký trực tuyến** — chuẩn bị hồ sơ điện tử, kết nối quy trình nộp hồ sơ chính thức nếu có API hoặc tích hợp được cơ quan có thẩm quyền cho phép.
6. **Kích hoạt HTX** — thiết lập mã HTX, thành viên, vốn góp, tài khoản kế toán, quy chế và phân quyền.
7. **Vận hành tự động** — giao dịch, kế toán, hóa đơn, hợp đồng, quản trị, báo cáo, thuế và phân phối thu nhập.
8. **Phát triển HTX** — tuyển thành viên, mở rộng địa bàn, kết nối shop, nhà cung cấp, salesman, shipper và khách hàng.

**Mức tự động hóa mục tiêu:** tự động xử lý những công việc có quy tắc rõ ràng; con người phê duyệt các quyết định pháp lý, quản trị và tài chính bắt buộc.

## 12. Cooperative Formation Studio — 10 phân hệ

Không chỉ làm một chức năng sinh hồ sơ PDF.

1. **Smart Formation Wizard:** hội thoại AI xác định mô hình HTX, ngành nghề, quy mô và nhu cầu.
2. **Legal Eligibility Engine:** kiểm tra điều kiện thành lập, thành viên sáng lập, vốn góp, cơ cấu quản trị.
3. **Founder & Member Onboarding:** mời thành viên, xác minh danh tính, thu thập thông tin và xác nhận tham gia.
4. **Capital Subscription Engine:** đăng ký vốn góp, cam kết góp vốn, theo dõi thanh toán và cấp chứng nhận.
5. **Digital Constitution Builder:** tự động soạn Điều lệ HTX theo mô hình kinh doanh đã chọn.
6. **Business Plan Generator:** lập phương án sản xuất kinh doanh, dự toán doanh thu, chi phí, dòng tiền.
7. **Digital Founding Assembly:** tổ chức hội nghị thành lập, lấy ý kiến, biểu quyết, lập biên bản và nghị quyết.
8. **E-Signature & Document Vault:** ký điện tử, quản lý phiên bản, lưu trữ và kiểm tra tính toàn vẹn hồ sơ.
9. **Government Filing Assistant:** tạo bộ hồ sơ theo mẫu, hướng dẫn nộp trực tuyến, theo dõi phản hồi, hỗ trợ sửa đổi bổ sung.
10. **Post-Incorporation Activation:** kích hoạt kế toán, thành viên, vốn góp, quản trị, thuế, hóa đơn, ngân hàng và hoạt động kinh doanh.

### Cập nhật pháp lý quan trọng

Tại thời điểm tháng 12/2026, không xây dựng quy trình theo Nghị định 92/2024/NĐ-CP như tài liệu pháp lý hiện hành duy nhất:

- Nghị định 295/2026/NĐ-CP ban hành ngày 23/07/2026 đã thay thế Nghị định 92/2024/NĐ-CP về đăng ký HTX.
- Quyết định 1998/QĐ-BTC ngày 24/07/2026 công bố các thủ tục hành chính đã sửa đổi.
- Cơ quan đăng ký kinh doanh cấp xã là cơ quan giải quyết thủ tục theo quy định mới.
- Hồ sơ có thể được nộp trực tuyến qua Cổng dịch vụ công quốc gia hoặc ứng dụng định danh quốc gia theo quy trình hiện hành.

Legal Engine phải hỗ trợ cập nhật văn bản pháp luật và biểu mẫu theo phiên bản, không hardcode biểu mẫu vào code. **Các trích dẫn pháp lý trên PHẢI được verify lại trong P0 audit** trước khi viết Legal Engine.

**Mục tiêu:** người sáng lập hoàn thiện 90–95% công việc chuẩn bị trên Vạn An, sau đó xác thực, ký và nộp hồ sơ theo đúng quy trình pháp luật. Không quảng cáo rằng Vạn An có thể tự cấp giấy chứng nhận hoặc tự phê duyệt thành lập HTX thay cơ quan nhà nước.

## 13. Trải nghiệm thành lập HTX bằng hội thoại

Thay vì bắt người dùng đọc tài liệu dài, điền 20 biểu mẫu và tự tìm hiểu luật, họ bắt đầu bằng một cuộc hội thoại:

```
Vạn An Cooperative Assistant — Trợ lý thành lập HTX (Online)

Xin chào! Tôi có thể giúp bạn thành lập một HTX kinh doanh trực tuyến.
Bạn muốn tập hợp những ai cùng tham gia?

> Tôi có cửa hàng và muốn tập hợp các chủ shop, khách hàng,
  người bán hàng và shipper.

Rất phù hợp với mô hình HTX kinh tế nền tảng. Tôi sẽ giúp bạn:
- Xây dựng mô hình kinh doanh.
- Tính toán vốn góp.
- Mời thành viên sáng lập.
- Soạn Điều lệ và phương án kinh doanh.
- Chuẩn bị hội nghị thành lập.
- Hoàn thiện hồ sơ đăng ký.

[Bắt đầu thành lập HTX]        Tiến độ minh họa 1/10
```

Trợ lý phải có khả năng hỏi tiếp dựa trên câu trả lời trước đó, không bắt người dùng nhập lại thông tin.

**Nền tảng sẵn có:** Universal AI Assistant đã deploy (AssistantLink + `/a/{slug}` + AiChatWidget trên KhachLink production) — Formation Wizard nên là một assistant surface/profile trên nền này, không xây chat stack riêng.

## 14. Tự động tập hợp thành viên sáng lập

Ví dụ một người muốn thành lập HTX thương mại địa phương:

1. Tạo một trang giới thiệu HTX.
2. Phát hành đường dẫn mời tham gia.
3. Người quan tâm truy cập bằng điện thoại.
4. Xác thực danh tính và khai báo thông tin.
5. Chọn tư cách thành viên dự kiến.
6. Đăng ký vốn góp.
7. Đọc Điều lệ dự thảo.
8. Xác nhận ý chí tham gia và thực hiện ký theo yêu cầu.
9. Hệ thống tổng hợp danh sách sáng lập.
10. Kiểm tra điều kiện trước khi chuyển sang hội nghị thành lập.

**Founder Recruitment Dashboard (minh họa):**

```
25 Người quan tâm · 12 Đã xác thực · 8 Đã xác nhận tham gia · 800.000đ Vốn góp đã thanh toán
```

Hệ thống phải phân biệt người quan tâm, người đăng ký, thành viên sáng lập hợp lệ và thành viên chính thức sau khi HTX được thành lập.

Xác nhận trên ứng dụng không tự động thay thế nghị quyết, biên bản hội nghị hay chữ ký cần thiết. Hệ thống phải lưu được bằng chứng, phiên bản nội dung được đồng ý, thời điểm, danh tính và phương thức ký.

**Nền tảng sẵn có:** `MembershipApplication` (Draft→Submitted→NeedInfo→Approved/Rejected) + `ConsentRecord` (consent versioning theo Charter/Terms) + `MembershipDocument` (signature canvas-capture evidence, paper application, charter) — reuse cho founder flow; bổ sung tầng `Founder` pre-formation (người quan tâm/đăng ký/sáng lập hợp lệ).

## 15. Tự động hóa hồ sơ pháp lý và đăng ký trực tuyến

### 15.1. Bộ hồ sơ tự động

Legal Document Generator phải tạo được các tài liệu theo hồ sơ và mô hình HTX cụ thể:

| Tài liệu                      | Cách tự động hóa                         |
| ----------------------------- | ---------------------------------------- |
| Giấy đề nghị đăng ký HTX      | Tự điền từ dữ liệu đã xác minh           |
| Điều lệ HTX                   | Sinh theo bộ điều khoản đã được lựa chọn |
| Phương án sản xuất kinh doanh | AI hỗ trợ lập, tài chính engine kiểm tra |
| Danh sách thành viên          | Sinh từ Member Registry                  |
| Danh sách thành viên góp vốn  | Lấy từ Capital Ledger                    |
| Biên bản hội nghị thành lập   | Sinh từ dữ liệu hội nghị                 |
| Nghị quyết hội nghị           | Sinh từ kết quả biểu quyết               |
| Hồ sơ người đại diện          | Thu thập và kiểm tra thông tin           |
| Tài liệu bổ sung              | Sinh theo tình huống pháp lý             |

Bộ mẫu phải lấy từ văn bản hiện hành, đặc biệt Thông tư 43/2025/TT-BTC và các văn bản sửa đổi, bổ sung có hiệu lực.

### 15.2. Quy trình nộp hồ sơ

1. AI kiểm tra hồ sơ và cảnh báo thiếu thông tin.
2. Người sáng lập kiểm tra nội dung cuối cùng.
3. Các bên thực hiện chữ ký điện tử hoặc chữ ký số theo yêu cầu.
4. Người có thẩm quyền đăng nhập hệ thống đăng ký HTX chính thức.
5. Vạn An hỗ trợ nhập dữ liệu, tải tài liệu và thanh toán lệ phí.
6. Người nộp xác thực và gửi hồ sơ.
7. Hệ thống ghi nhận mã tiếp nhận, thông báo và kết quả.
8. Nếu bị yêu cầu bổ sung, AI phân tích lý do, đề xuất chỉnh sửa và tạo bộ hồ sơ phiên bản mới.

Theo thủ tục trực tuyến hiện hành, người nộp hồ sơ sử dụng tài khoản định danh điện tử để truy cập hệ thống đăng ký HTX; hồ sơ có những giấy tờ phải được ký số hoặc ký trực tiếp theo quy định. Vạn An hỗ trợ chuẩn bị và điều phối quy trình nhưng **không được tự ý sử dụng thông tin đăng nhập hoặc chữ ký số của thành viên**.

**Kiến trúc ưu tiên:**

- API chính thức nếu cơ quan nhà nước cung cấp và cho phép tích hợp.
- Deep-link đến cổng chính thức khi chưa có API.
- Import/export dữ liệu theo định dạng được chấp nhận.
- Human-assisted filing khi phải thực hiện xác thực hoặc thao tác trên cổng.
- Không sử dụng bot vượt CAPTCHA, giả lập chữ ký hoặc tự động gửi hồ sơ trái quyền hạn.

## 16. Post-Incorporation Activation

Ngay khi có giấy chứng nhận đăng ký HTX và xác nhận các điều kiện liên quan, hệ thống khởi tạo:

| Phân hệ                     | Công việc                                | Nền tảng hiện có |
| --------------------------- | ---------------------------------------- | ---------------- |
| Cooperative Registry        | Mã HTX, thông tin pháp lý                | Tenant + HtxProfile |
| Member Registry             | Danh sách thành viên, tư cách            | MembershipAggregate (deploy) |
| Capital Ledger              | Vốn điều lệ và vốn góp                   | Cần bổ sung effective-dated |
| Governance                  | Hội đồng quản trị, Giám đốc, kiểm soát   | Mới |
| Cooperative Accounting      | Hệ thống kế toán                         | TT71_2024 + chart 89 TK (deploy) |
| Tax & Invoice               | Thiết lập nghĩa vụ thuế, hóa đơn         | E-invoice adapter MISA/Viettel + A1/A2 gates |
| Contract Management         | Hợp đồng thành viên, nhà cung cấp        | Mới |
| ShopERP                     | Kích hoạt các cửa hàng                   | Deploy — member tenants |
| KhachLink                   | Kích hoạt khách hàng thành viên          | Deploy — Customer + MembershipRegister |
| Sales & Delivery            | Kích hoạt salesman, shipper              | Commission + DeliveryFee/Remittance wallet |
| Cooperative Economic Engine | Ghi nhận đóng góp và phân phối thu nhập  | Phần II của BOM này |
| Reporting                   | Báo cáo hoạt động, tài chính và quản trị | TT71 B01/B02/B09-HTX |

Không được mặc định rằng HTX có giấy chứng nhận là đã hoàn thành mọi nghĩa vụ để kinh doanh. Phải có checklist riêng về thuế, tài khoản ngân hàng, hóa đơn, giấy phép chuyên ngành, bảo hiểm và các điều kiện kinh doanh liên quan — trong đó **khấu trừ TNCN tại nguồn và invoice-obligation mapping là hard gate** trước giao dịch/chi trả thật đầu tiên.

## 17. Digital Cooperative Governance

- Hội nghị thành viên trực tuyến.
- Gửi thông báo và tài liệu trước hội nghị.
- Xác nhận tham dự.
- Biểu quyết điện tử với kiểm tra tư cách và quyền biểu quyết.
- Tạo biên bản, nghị quyết.
- Quản lý nhiệm kỳ và bổ nhiệm.
- Quản lý xung đột lợi ích.
- Công khai báo cáo tài chính.
- Theo dõi kiến nghị và khiếu nại.
- Quản lý thay đổi Điều lệ.

Không phải mọi quyết định đều có thể thay bằng một nút bấm. Hệ thống phải cấu hình được điều kiện triệu tập, tỷ lệ tham dự, tỷ lệ thông qua, hình thức biểu quyết và hồ sơ lưu trữ theo Luật HTX và Điều lệ. Chữ ký, nghị quyết và quy trình hợp lệ vẫn phải được bảo đảm.

**Quyết định phạm vi v1:** e-voting/hội nghị trực tuyến **deferred** — v1 ghi `ResolutionRef` thủ công (manual-resolution theo `htx_economic_governance_spec.md`). E-voting chỉ mở khi có yêu cầu từ ≥1 HTX pilot + legal review chứng cứ biểu quyết.

---

# PHẦN IV — KIẾN TRÚC & DỮ LIỆU TỔNG HỢP

## 18. Kiến trúc Cooperative OS

```
Conversational Experience Layer
Web · Mobile · Zalo entry point · Voice · AI Assistant
        │
Cooperative Orchestration Engine
Workflow · State Machine · Task Scheduler · Notification · Approval
        │
┌─────────────┬───────────┬───────────┬──────────┐
│ Formation   │ Legal     │ Member    │ Capital  │
│ Engine      │ Engine    │ Engine    │ Engine   │
├─────────────┼───────────┼───────────┼──────────┤
│ Governance  │ Document  │ Filing    │ Economic │
│ Engine      │ Engine    │ Connector │ Engine   │
└─────────────┴───────────┴───────────┴──────────┘
        │
CoreHub Platform Services
PostgreSQL · Identity · RBAC · Audit · Event Bus · File Storage · API Gateway
```

### Database cần bổ sung

**Nhóm Formation & Governance (mới):**

| Nhóm        | Bảng đề xuất                                                      |
| ----------- | ----------------------------------------------------------------- |
| Formation   | `CoopFormationCases`, `CoopFormationSteps`                        |
| Founders    | `CoopFounders`, `CoopFounderInvitations`                          |
| Eligibility | `CoopEligibilityChecks`                                           |
| Legal       | `CoopLegalRules`, `CoopLegalRuleVersions`                         |
| Documents   | `CoopDocuments`, `CoopDocumentVersions`                           |
| Signature   | `CoopSignatureRequests`, `CoopSignatureEvidence`                  |
| Assembly    | `CoopAssemblies`, `CoopResolutions`, `CoopVotes` *(deferred v1)*  |
| Filing      | `CoopFilingCases`, `CoopFilingSubmissions`, `CoopFilingResponses` |
| Governance  | `CoopGovernancePositions`, `CoopGovernanceTerms`                  |
| Activation  | `CoopActivationTasks`, `CoopActivationStatus`                     |

**Nhóm Economic Engine:** xem §8.3 (14 bảng `Coop*` kinh tế).

**Quy ước đặt tên:** các bảng trên là tên logic trong spec; khi implement vào codebase, entity đặt trong `1_Shared/Domain.cs` theo aggregate riêng (đề xuất `CooperativeFormationAggregate`, `CooperativeEconomicAggregate`) và theo naming convention hiện có (`Htx*`/`Member*` đã dùng cho membership) — không bắt buộc prefix `Coop` ở tên entity vật lý. Mọi entity: single-identity pattern, `IMustHaveTenant` = tenant HTX, Domain pure.

## 19. Yêu cầu kỹ thuật không được giản lược

1. **Multi-tenant isolation:** mỗi HTX là một tổ chức độc lập, dữ liệu không bị lẫn — `TenantId` scope ở mọi layer.
2. **Legal rules versioning:** văn bản mới không làm thay đổi hồi tố hồ sơ đã lập.
3. **Immutable audit trail:** lưu lịch sử thay đổi và bằng chứng phê duyệt.
4. **Document hash:** kiểm tra tính toàn vẹn của tài liệu.
5. **Role-based access:** người sáng lập, thành viên, người đại diện, kế toán, kiểm soát viên có quyền khác nhau.
6. **Consent management:** lưu bằng chứng đồng ý và mục đích xử lý dữ liệu (reuse `ConsentRecord` + `HtxProfile` charter/terms versioning).
7. **Recovery:** có khả năng tiếp tục quy trình khi người dùng bỏ dở.
8. **Idempotency:** không tạo trùng thành viên, vốn góp, hồ sơ, nghị quyết, doanh thu hoặc điểm đóng góp; distribution run chạy lại không sinh thanh toán trùng.
9. **Security:** mã hóa dữ liệu nhạy cảm, kiểm soát truy cập và nhật ký truy cập.
10. **Human approval gates:** không cho AI tự ký, tự biểu quyết, tự phê duyệt những quyết định thuộc thẩm quyền con người.
11. **Ledger append-only:** không sửa/xóa giao dịch đã ghi sổ; điều chỉnh bằng reversal entry (pattern `AccountingEntry`/`CommissionLedgerEntry`).
12. **Double-entry:** mọi bút toán cân bằng Nợ/Có; không làm sai số dư kế toán.
13. **Versioned rules (economic):** mỗi kỳ phân phối lưu phiên bản công thức áp dụng.
14. **Effective dating:** thay đổi tư cách thành viên hoặc vốn góp phải có thời điểm hiệu lực.
15. **Separation of duties:** người tạo quy tắc không đồng thời tự phê duyệt và thanh toán.
16. **Reconciliation:** đối soát đơn hàng, thanh toán, hoa hồng, công nợ và sổ kế toán; truy ngược mọi khoản phân phối về giao dịch gốc.
17. **Không ghi điểm/phân phối** cho giao dịch giả, đơn hủy, hoàn tiền chưa xử lý.
18. **CEE không sửa dữ liệu gốc** của ShopERP hay các module nguồn.
19. **Voucher discipline:** mọi chứng từ sinh ra (trích quỹ, phân phối, thu phí) đăng ký qua `VoucherTypeRegistry` — cấm form copy-paste.

---

# PHẦN V — TRIỂN KHAI & THƯƠNG MẠI HÓA

## 20. Roadmap triển khai tổng hợp

Không xây toàn bộ trong một phase. Roadmap sản phẩm (vision):

| Phase | Nội dung                                                      | Mục tiêu                                |
| ----- | ------------------------------------------------------------- | --------------------------------------- |
| P0    | Audit pháp lý + codebase                                      | Xác định hiện trạng (phần lớn đã có)    |
| P1    | Formation Wizard + Member/Founder Onboarding                  | Tạo HTX trên môi trường số              |
| P2    | Legal Engine + Document Generator                             | Tự động chuẩn bị hồ sơ                  |
| P3    | Digital Assembly + E-Signature                                | Hội nghị và ký điện tử *(e-voting deferred)* |
| P4    | Government Filing Assistant                                   | Nộp và theo dõi trực tuyến              |
| P5    | Cooperative Activation                                        | Kích hoạt toàn bộ hoạt động             |
| P6    | Digital Governance                                            | Quản trị HTX online                     |
| P7    | Economic Engine (sub-roadmap E0–E4 bên dưới)                  | Kế toán, chi phí, phân phối thu nhập    |
| P8    | Cooperative SaaS                                              | Nhân rộng cho các HTX khác              |

**Sub-roadmap Economic Engine (P7):**

| Sub | Phạm vi                                                    | Kết quả                                |
| --- | ---------------------------------------------------------- | -------------------------------------- |
| E0  | Audit kế toán + Member Registry hiện có                    | Xác định nền tảng và gap               |
| E1  | Member Registry hoàn thiện + Capital Ledger effective-dated | Quản lý thành viên, vốn góp            |
| E2  | Transaction Ledger + Cost Allocation                       | Hạch toán từng giao dịch               |
| E3  | Contribution Scoring + Internal/External Classification    | Tính điểm và phân loại                 |
| E4  | Profit Distribution + Accounting + Member Dashboard        | Tính, phê duyệt và công khai quyền lợi |

### Sequencing thực tế (reconcile với `federated_htx_scale` master plan)

- Roadmap P0–P8 là **product vision CaaS**; thứ tự giao hàng theo delivery track `federated_htx_scale` (nguyên tắc: bán được trước → chứng minh lặp lại → scale, gates A/B/C).
- **Gate cứng:** không onboard HTX thật khi chưa xong TNCN withholding (A1) + invoice-obligation (A2); không thu hộ scale khi chưa có payment gateway cấp phép (A3).
- **Formation Studio (P1–P4)** là product line riêng — gate sau Gate A (pilot HTX #1 chứng minh tuần-có-giao-dịch). HTX Vạn An pilot onboard thủ công qua Membership Infrastructure + TT71 hiện có, không cần chờ Formation Studio.
- **P0 đã hoàn thành phần lớn:** membership infra deploy 2026-09-29, TT71 S1–S4, metering phí nền tảng live, portal multi-HTX live — chỉ audit bổ sung: legal citations 2026, filing integration feasibility, e-signature path.

### Các Gate bắt buộc (Economic Engine)

- Không tính trùng doanh thu.
- Không phân phối từ doanh thu chưa trừ chi phí.
- Không chia phần 60% cho người không đủ tư cách.
- Không chia quỹ chung không chia.
- Không làm sai số dư kế toán.
- Có thể truy ngược mọi khoản phân phối về giao dịch gốc.
- Có thể chạy lại kỳ phân phối mà không tạo thanh toán trùng.

## 21. Chỉ số đánh giá (KPI mục tiêu)

```
90–95%  công việc chuẩn bị được tự động hóa
1       hồ sơ số xuyên suốt
0       nhập lại dữ liệu không cần thiết
100%    có lịch sử và bằng chứng kiểm toán
```

Đây là KPI mục tiêu thiết kế, không phải cam kết về thời gian cấp phép hoặc kết quả xử lý của cơ quan nhà nước.

## 22. Định hướng thương mại hóa (CaaS)

| Sản phẩm                  | Cách thu phí                                              |
| ------------------------- | --------------------------------------------------------- |
| Cooperative Formation     | Phí khởi tạo hồ sơ                                        |
| Cooperative SaaS          | Thuê bao hàng tháng                                       |
| Legal Document Automation | Gói tạo và quản lý hồ sơ                                  |
| Cooperative Accounting    | Thuê bao kế toán                                          |
| Member Platform           | Phí nền tảng theo quy mô                                  |
| Economic Engine           | Phí sử dụng theo giao dịch                                |
| Professional Services     | Dịch vụ tư vấn, kế toán, pháp lý qua đối tác đủ điều kiện |

Hạ tầng billing sẵn có: vanan-metering (rate-cards, wallets, MeterOnly/Deny gates) + subscription tenant model — phần trên chỉ là định nghĩa SKU mới.

## 23. Kết luận chiến lược

Mô hình này có thể tạo ra lợi thế cạnh tranh đáng kể cho Vạn An:

- Một khách hàng không nhất thiết chỉ là người mua hàng — có thể trở thành thành viên HTX.
- Một salesman không nhất thiết chỉ nhận hoa hồng — có thể trở thành thành viên cùng sở hữu.
- Một shipper không nhất thiết chỉ nhận phí giao hàng — có thể tham gia nền kinh tế chung.
- Một chủ shop không chỉ trả phí nền tảng — có thể trở thành người đồng sở hữu tổ chức kinh tế cung cấp nền tảng đó.
- Một nhóm người có thể tự khởi tạo HTX trên Vạn An; một HTX có thể tập hợp hàng trăm shop; một shop kết nối hàng nghìn khách hàng thành viên; các HTX kết nối nhau để mua chung, bán chung.

**Định hướng cuối cùng:** Vạn An không chỉ số hóa một HTX. Vạn An xây dựng một hệ điều hành giúp cộng đồng có thể thành lập, sở hữu, quản trị và vận hành HTX trực tuyến — một trụ cột kinh doanh độc lập bên cạnh ShopERP, KhachLink, AI và Marketplace.

---

# PHỤ LỤC A — QUAN HỆ TÀI LIỆU

| Tài liệu | Vai trò | Quan hệ với BOM này |
|---|---|---|
| **BOM này — Vạn An Cooperative OS v1.0** | VISION umbrella: vòng đời HTX đầy đủ + mô hình kinh tế + CaaS | Tài liệu gốc cấp cao nhất cho mảng Cooperative |
| `htx_economic_governance_spec.md` | Technical boundary Economic Engine: "phần mềm tính/ghi/xuất chứng từ — Đại hội quyết định", PatronageReport computed, DistributionResolution nhập tay, quỹ chung Đ84, Non-goals | Spec kỹ thuật bắt buộc tuân thủ khi implement Phần II. Nâng status DRAFT → APPROVED sau reconcile |
| `federated_htx_scale/master_plan.md` + `implementation_roadmap.md` | DELIVERY TRACK: gate kinh doanh G0→G5, task cards A0–A5 / B1–B3, kill criteria | Sequencing chính thức — xem §20 |
| `SRS — Vạn An Membership Infrastruct.md` | Member registry/lifecycle (DEPLOYED) | Formation Studio PHẢI reuse — source of truth cho member/founder records |
| `tt71-htx-accounting-master-plan.md` | Cooperative Accounting (DEPLOYED S1–S4) | Activation §16 gọi lại — KHÔNG xây accounting riêng cho HTX |

**Quy tắc đọc khi tài liệu xung đột:**

1. Business model & tỷ lệ phân phối → theo BOM này (map vào Điều lệ, config per-HTX).
2. Ranh giới tự động hóa & Non-goals → theo `htx_economic_governance_spec`.
3. Thứ tự giao hàng & gate → theo `federated_htx_scale` master plan.
4. Legal citations (NĐ 295/2026, QĐ 1998/QĐ-BTC, TT 43/2025) → verify trong P0 audit.

# PHỤ LỤC B — YÊU CẦU BẮT BUỘC ĐỐI VỚI DEVIN (MODULE 00)

**Module 00 – Cooperative Formation & Lifecycle Automation.** Các yêu cầu sau áp dụng cho mọi phase:

1. Không được chỉ làm chức năng sinh PDF.
2. Không được coi người đăng ký quan tâm là thành viên hợp lệ.
3. Không được bỏ qua hội nghị thành lập và thẩm quyền phê duyệt.
4. Không hardcode quy định pháp luật năm 2024.
5. Phải audit quy trình đăng ký theo Nghị định 295/2026/NĐ-CP.
6. Phải có Legal Rules Engine cập nhật được mà không cần sửa toàn bộ ứng dụng.
7. Phải hỗ trợ tạo, ký, lưu trữ và theo dõi hồ sơ trực tuyến.
8. Phải có cơ chế xử lý hồ sơ bị trả về.
9. Phải có khả năng tạo HTX mới từ một template nhưng dữ liệu pháp lý và tài chính phải độc lập.
10. Phải liên kết với Member Registry, Capital Ledger, Cooperative Accounting và Economic Engine đã thiết kế.
11. **Gate pháp lý-thuế trước onboarding thật:** không kích hoạt HTX thật khi chưa có (a) khấu trừ TNCN tại nguồn cho thù lao cá nhân; (b) invoice-obligation mapping. Activation checklist §16 chứa 2 mục này như hard gate.
12. **Multi-HTX scoping:** mọi entity scope `TenantId` = tenant HTX (`IMustHaveTenant`) ở mọi layer; không thiết kế singleton "HTX Vạn An". Mọi hằng số nghiệp vụ là config per-HTX versioned theo Điều lệ + ngày hiệu lực.
13. **Ranh giới điểm đóng góp vs loyalty:** hai hệ thống tách biệt; thành viên liên kết không góp vốn không vào pool đóng góp; copy UI không dùng "chia lãi/lợi nhuận" cho nhóm này.
14. **Reuse-first, cấm entity song song:** đối chiếu tài sản đã deploy (membership, TT71, metering, commission, wallet, consent/signature evidence, AI assistant) trước khi tạo bảng mới — chỉ tạo entity cho phần thật sự thiếu.
15. **Classifier nội bộ/ngoại:** reconcile với tách 511/512 TT71 — một nguồn derive, không hai nơi ghi tay mâu thuẫn; tư cách đánh giá theo effective-dating tại thời điểm giao dịch.
16. **Conventions kiến trúc:** (a) entity mới → `1_Shared/Domain.cs` aggregate riêng, Domain pure, single-identity, Gate 5; (b) bảng mới trên Gateway PG; (c) chứng từ qua `VoucherTypeRegistry`; (d) ledger append-only + reversal; (e) idempotency mọi write path.
17. **Không vượt thẩm quyền tự động hóa:** AI/system không tự ký, tự biểu quyết, tự phê duyệt phân phối, tự nộp hồ sơ nhà nước, tự quyết tư cách thành viên. Mọi bước có thẩm quyền con người = approval gate có evidence (ai, khi nào, phiên bản nào).

**Phase 0 phải audit trước khi phát triển:** rà soát codebase, dữ liệu, module hiện có, quy định pháp luật và khả năng tích hợp hệ thống đăng ký HTX chính thức.

# PHỤ LỤC C — NGUỒN PHÁP LÝ THAM CHIẾU

- Luật HTX 17/2023/QH15 (sửa 142/2025): Điều 4.9–4.10, Điều 84, Điều 86, Điều 101, Điều 64.2
- Nghị định 113/2024/NĐ-CP: Điều 20 (giao dịch nội bộ)
- Nghị định 295/2026/NĐ-CP (23/07/2026): đăng ký HTX — thay thế NĐ 92/2024
- Quyết định 1998/QĐ-BTC (24/07/2026): thủ tục hành chính HTX
- Thông tư 43/2025/TT-BTC: biểu mẫu hồ sơ
- Thông tư 71/2024/TT-BTC: chế độ kế toán HTX (đã implement)
- Nghị định 52/2024/NĐ-CP: trung gian thanh toán (gate thu hộ scale)
