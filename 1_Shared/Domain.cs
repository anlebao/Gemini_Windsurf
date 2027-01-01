using System.Collections.ObjectModel;
using VanAn.Shared.Domain.Common;

// REMOVED: EF Core dependencies violate Domain purity
// using Microsoft.EntityFrameworkCore;
// using Microsoft.EntityFrameworkCore.Metadata.Builders;
// using System.ComponentModel.DataAnnotations;
// using System.ComponentModel.DataAnnotations.Schema;

namespace VanAn.Shared.Domain
{
    // Accounting Foundation - VAT 2026 Compliant
    public enum AccountingEntryType
    {
        Revenue = 1,        // Doanh thu
        Expense = 2,        // Chi phí
        TaxPayment = 3,     // Thuế
        Adjustment = 4,     // Điều chỉnh
        DepositOffset = 5   // Issue #195 follow-up (2026-10-29, user approve): đối trừ cọc 3387 → doanh thu
    }

    // Financial Safety Infrastructure
    public enum EventStatus
    {
        Pending = 1,
        Processed = 2,
        Failed = 3
    }

    public enum OperationPriority
    {
        Low = 0,
        Normal = 1,
        High = 2,
        Critical = 3
    }

    /// <summary>
    /// Business Type Classification - Company vs Household Business
    /// </summary>
    public enum BusinessType
    {
        Company = 1,           // Doanh nghiệp (Company)
        HouseholdBusiness = 2  // Hộ kinh doanh (Household Business)
    }

    /// <summary>
    /// Household Business Groups - 3 sub-groups per Vietnamese regulations
    /// </summary>
    public enum HKDGroup
    {
        Group1 = 1,  // S1a-HKD: Không chịu thuế GTGT, không nộp thuế TNCN
        Group2 = 2,  // S2a-HKD, S2b-HKD, S2c-HKD, S2d-HKD, S2e-HKD: Nộp thuế GTGT và TNCN
        Group3 = 3   // S3a-HKD: Hộ kinh doanh có hoạt động thuộc diện chịu các loại thuế khác
    }

    /// <summary>
    /// Accounting Book Types - Company vs HKD (7 types for HKD per Thông tư 152/2025/TT-BTC)
    /// </summary>
    public enum AccountingBookType
    {
        // COMPANY BOOKS
        RevenueBook = 1,    // Sách chi doanh thu
        ExpenseBook = 2,    // Sách chi chi phí
        CashBankBook = 3,   // Sách chi tiền mặt ngân hàng
        TaxDeclarationBook = 4,  // Sách chi kê khai thuế

        // HKD BOOKS - 7 types per Thông tư 152/2025/TT-BTC
        S1a_HKD = 5,        // Sổ theo dõi hàng hóa, dịch vụ cung ứng (không chịu thuế GTGT)
        S2a_HKD = 6,        // Sổ theo dõi hàng hóa, dịch vụ cung ứng (nộp thuế GTGT theo tỷ lệ %)
        S2b_HKD = 7,        // Sổ doanh thu bán hàng hóa, dịch vụ
        S2c_HKD = 8,        // Sổ chi tiết doanh thu, chi phí
        S2d_HKD = 9,        // Sổ chi tiết vật liệu, dụng cụ, sản phẩm, hàng hóa
        S2e_HKD = 10,       // Sổ chi tiết tiền
        S3a_HKD = 11,       // Sổ theo dõi hoạt động thuộc diện chịu các loại thuế khác

        // DNSN BOOKS - Doanh nghiệp siêu nhỏ per Thông tư 58/2026/TT-BTC (hiệu lực 01/07/2026)
        // Danh mục sổ phụ thuộc DnsnTaxMethod (Điều 5-8). S4a tùy chọn (Điều 9); S4b/S4c/S4d defer.
        S1_DNSN = 12,       // Sổ doanh thu (GTGT % + TNDN % — Điều 5)
        S2a_DNSN = 13,      // Sổ doanh thu (GTGT % + TNDN thu nhập — Điều 6)
        S2b_DNSN = 14,      // Sổ chi tiết doanh thu, chi phí (Điều 6 + Điều 8)
        S2c_DNSN = 15,      // Sổ chi tiết vật liệu, dụng cụ, sản phẩm, hàng hóa (Điều 6 + Điều 8)
        S2d_DNSN = 16,      // Sổ chi tiết tiền (Điều 6 + Điều 8)
        S3a_DNSN = 17,      // Sổ doanh thu (GTGT khấu trừ + TNDN % — Điều 7)
        S3b_DNSN = 18,      // Sổ theo dõi nghĩa vụ thuế GTGT (Điều 7 + Điều 8)
        S4a_DNSN = 19       // Sổ chi tiết thanh toán (công nợ — tùy chọn Điều 9)
    }

    /// <summary>
    /// Accounting Engine Phase A (SRS v1.2 §18.3): PostingPurpose vocabulary — định danh
    /// mục đích ghi sổ của entry/JE (discriminator cho idempotency key + sổ chi tiết).
    /// </summary>
    public static class AccountingPostingPurposes
    {
        public const string Revenue = "revenue";
        public const string Vat = "vat";
        public const string Cogs = "cogs";
        public const string DepositOffset = "deposit-offset";
        public const string Receivable = "receivable";
        public const string ReceivablePayment = "receivable-payment";
        public const string Payable = "payable";
        public const string PayablePayment = "payable-payment";
        public const string ManualReceipt = "manual-receipt";
        public const string ManualExpense = "manual-expense";
        public const string Purchase = "purchase";
        public const string PurchaseCash = "purchase-cash";
        public const string PurchaseReturn = "purchase-return";
        public const string OpeningBalance = "opening-balance";
        public const string Reversal = "reversal";
        public const string Closing = "closing";
        public const string Other = "other";
        public const string Original = "original"; // JE-level default
    }

    /// <summary>
    /// Phương pháp nộp thuế của Doanh nghiệp siêu nhỏ theo TT 58/2026/TT-BTC Điều 4-8.
    /// Quyết định danh mục sổ kế toán bắt buộc. Đổi chế độ chỉ từ đầu kỳ kế toán năm (Điều 4.3).
    /// </summary>
    public enum DnsnTaxMethod
    {
        /// <summary>Điều 5: GTGT % trên doanh thu + TNDN % trên doanh thu → chỉ S1-DNSN.</summary>
        VatPercent_TndnPercent = 1,
        /// <summary>Điều 6: GTGT % trên doanh thu + TNDN trên thu nhập → S2a+S2b+S2c+S2d-DNSN.</summary>
        VatPercent_TndnIncome = 2,
        /// <summary>Điều 7: GTGT khấu trừ + TNDN % trên doanh thu → S3a+S3b-DNSN.</summary>
        VatDeduct_TndnPercent = 3,
        /// <summary>Điều 8: GTGT khấu trừ + TNDN trên thu nhập → S2b+S2c+S2d+S3b-DNSN.</summary>
        VatDeduct_TndnIncome = 4
    }

    public enum VatRate
    {
        Exempt = -1,        // Miễn thuế
        Zero = 0,           // 0%
        Five = 5,           // 5%
        Ten = 10            // 10%
    }

    /// <summary>
    /// 4 industry sector groups per Luật Thuế GTGT/TNCN sửa đổi 2025 + ND 117/2025.
    /// Determines VAT + PIT rate for HKD Group 2 businesses (TT 152/2025/TT-BTC S2a/S2b layout).
    /// TT 152 allows up to 5 industry groups; the 5th group maps to <see cref="OtherBusiness"/>.
    /// </summary>
    public enum IndustrySector
    {
        /// <summary>Phân phối, cung cấp hàng hóa — GTGT 1%, TNCN 0.5%.</summary>
        Distribution = 1,
        /// <summary>Sản xuất, vận tải, dịch vụ gắn hàng hóa, xây dựng bao thầu NVL — GTGT 3%, TNCN 1.5%.</summary>
        ProductionTransport = 2,
        /// <summary>Dịch vụ, xây dựng không bao thầu NVL — GTGT 5%, TNCN 2%.</summary>
        Service = 3,
        /// <summary>Hoạt động kinh doanh khác — GTGT 2%, TNCN 1%. Also the fallback bucket for entries with NULL IndustrySector (ensures TotalRevenue = SUM(all sector revenues) always holds).</summary>
        OtherBusiness = 4
    }

    /// <summary>
    /// VS1 (venue-slots, approved 2026-12-15): loại hình quán — tenant tự chọn trong
    /// ShopFeatureSettings (KHÔNG suy ra từ IndustrySector/TenantType/BusinessType — 3 enum
    /// đó là chiều pháp lý/thuế). Drives display terminology qua <see cref="VenueTerminology"/>:
    /// SlotNoun (Bàn/Phòng/Ghế) + PrepAreaLabel (Bếp/Phòng pha chế). Default Generic = Bàn/Bếp
    /// (backward compatible với label hiện tại).
    /// </summary>
    public enum VenueType
    {
        /// <summary>Mặc định — Bàn / Bếp.</summary>
        Generic = 0,
        /// <summary>Nhà hàng, quán ăn — Bàn / Bếp.</summary>
        Restaurant = 1,
        /// <summary>Quán cafe — Bàn / Phòng pha chế.</summary>
        Cafe = 2,
        /// <summary>Quán bar — Bàn / Phòng pha chế.</summary>
        Bar = 3,
        /// <summary>Quán karaoke — Phòng / Phòng pha chế.</summary>
        Karaoke = 4,
        /// <summary>Tiệm nail — Ghế / Quầy làm việc.</summary>
        NailSalon = 5,
        /// <summary>Tiệm barber — Ghế / Quầy làm việc.</summary>
        BarberShop = 6
    }

    /// <summary>
    /// VS1: terminology theo <see cref="VenueType"/> — static mapper, KHÔNG i18n framework.
    /// Trả label hiển thị cho "chỗ ngồi" (bàn/phòng/ghế) + "khu pha chế" (bếp/bar).
    /// </summary>
    public static class VenueTerminology
    {
        /// <summary>Label set cho một VenueType.</summary>
        public record Labels(string SlotNoun, string PrepAreaLabel);

        private static readonly Labels DefaultLabels = new("Bàn", "Bếp");

        public static Labels Get(VenueType venueType) => venueType switch
        {
            VenueType.Cafe => new("Bàn", "Phòng pha chế"),
            VenueType.Bar => new("Bàn", "Phòng pha chế"),
            VenueType.Karaoke => new("Phòng", "Phòng pha chế"),
            VenueType.NailSalon => new("Ghế", "Quầy làm việc"),
            VenueType.BarberShop => new("Ghế", "Quầy làm việc"),
            // Generic + Restaurant + unknown → default (Bàn/Bếp)
            _ => DefaultLabels
        };
    }

    /// <summary>
    /// Accounting Period for Household Business reporting
    /// </summary>
    public record AccountingPeriod(int Year, int Month)
    {
        public override string ToString()
        {
            return $"{Year:0000}-{Month:00}";
        }

        public static AccountingPeriod FromDateTime(DateTime date)
        {
            return new(date.Year, date.Month);
        }

        public DateTime ToDateTime()
        {
            return new(Year, Month, 1);
        }

        public DateTime StartDate => new(Year, Month, 1);
        public DateTime EndDate => StartDate.AddMonths(1).AddTicks(-1);

        // Static Create method for test files compatibility
        public static AccountingPeriod Create(int year, int month)
        {
            return new(year, month);
        }
    }

    /// <summary>
    /// Tenant ID Value Object with Business Context
    /// </summary>
    public record TenantId(Guid Value)
    {
        public static TenantId Empty { get; } = new TenantId(Guid.Empty);

        public static implicit operator Guid(TenantId tenantId)
        {
            return tenantId.Value;
        }

        public static implicit operator TenantId(Guid value)
        {
            return new(value);
        }

        public static TenantId FromGuid(Guid value)
        {
            return new(value);
        }

        public Guid ToGuid()
        {
            return Value;
        }

        public bool IsEmpty()
        {
            return Value == Guid.Empty;
        }

        public bool IsNotEmpty()
        {
            return Value != Guid.Empty;
        }
    }

    /// <summary>
    /// Tenant with Business Type and HKD Classification
    /// </summary>
    /// <remarks>
    /// [Wave 5] OBSOLETE — use <see cref="VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant"/> (Rich Domain class).
    /// This record is kept to avoid breaking existing EF mappings until TenantConfiguration.cs is migrated.
    /// </remarks>
    [Obsolete("Use VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant instead. Will be removed in Wave 6.")]
    public record Tenant
    {
        public TenantId Id { get; init; } = null!;
        public string Name { get; init; } = string.Empty;
        public BusinessType BusinessType { get; init; }
        public HKDGroup? HKDGroup { get; init; } // Only for Household Business
        public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
        public bool IsActive { get; init; } = true;

        // Wave 5 (approved 2026-07-03): Default industry sector for HKD Group 2 tenants.
        // Nullable — existing tenants get NULL, must be set before generating S2a/S2b.
        // Used as fallback when Order.IndustrySector is not set.
        public IndustrySector? DefaultIndustrySector { get; init; }

        public static Tenant CreateCompany(TenantId id, string name)
        {
            return new Tenant
            {
                Id = id,
                Name = name,
                BusinessType = BusinessType.Company
            };
        }

        public static Tenant CreateHouseholdBusiness(TenantId id, string name, HKDGroup hkdGroup)
        {
            return new Tenant
            {
                Id = id,
                Name = name,
                BusinessType = BusinessType.HouseholdBusiness,
                HKDGroup = hkdGroup
            };
        }

        public bool IsHouseholdBusiness()
        {
            return BusinessType == BusinessType.HouseholdBusiness;
        }

        public bool IsCompany()
        {
            return BusinessType == BusinessType.Company;
        }
    }

    /// <summary>
    /// Accounting Entry ID Value Object
    /// </summary>
    public record AccountingEntryId(Guid Value)
    {
        public static implicit operator Guid(AccountingEntryId entryId)
        {
            return entryId.Value;
        }

        public static implicit operator AccountingEntryId(Guid value)
        {
            return new(value);
        }

        public static AccountingEntryId FromGuid(Guid value)
        {
            return new(value);
        }

        public Guid ToGuid()
        {
            return Value;
        }
    }

    /// <summary>
    /// Money Value Object
    /// </summary>
    public record Money(decimal Value)
    {
        public static implicit operator decimal(Money money)
        {
            return money.Value;
        }

        public static implicit operator Money(decimal value)
        {
            return new(value);
        }

        public static Money FromDecimal(decimal value)
        {
            return new(value);
        }

        public decimal ToDecimal()
        {
            return Value;
        }

        // Backward compatibility constructor for test files
        public Money(decimal value, string currency) : this(value)
        {
            // Currency parameter ignored for backward compatibility
        }
    }

    /// <summary>
    /// Accounting Entry - 100% IMMUTABLE APPEND-ONLY
    /// Once created, never changed. Only reversal allowed.
    /// VAT 2026 Compliance
    /// </summary>
    public sealed class AccountingEntry : BaseEntity
    {
        public decimal Amount { get; }
        public AccountingEntryType EntryType { get; }
        public VatRate VatRate { get; }
        public DateTime TransactionDate { get; }
        public AccountingBookType AccountingBookType { get; }
        public int PeriodYear { get; }
        public int PeriodMonth { get; }
        public Guid? ReversalEntryId { get; }
        public string Description { get; } = string.Empty;
        public Guid? ReferenceId { get; }
        public string? ReferenceType { get; }

        // DMD-1 fix (approved 2026-06-20): Accounting classification fields
        // AccountCode: mã tài khoản kế toán (511, 621, 642...) — bắt buộc TT 152/2025/TT-BTC
        // Vendor: nhà cung cấp (dùng cho bút toán chi phí)
        // Category: danh mục chi phí/doanh thu (materials, utilities, services...)
        // Reference: số hóa đơn/chứng từ tham chiếu
        public string? AccountCode { get; }
        public string? Vendor { get; }
        public string? Category { get; }
        public string? Reference { get; }

        // Wave 5 (approved 2026-07-03): Industry sector for TT 152 S2a/S2b industry-group split.
        // Nullable for backward compatibility (existing entries get NULL → counted in OtherBusiness group).
        // Immutable after creation (no setter) — preserves AccountingEntry immutability.
        public IndustrySector? IndustrySector { get; }

        // VALCN v2.0 Phase 1 — CorrelationId for traceability (additive, nullable)
        // Set = Order.Id for trace Order → AccountingEntry.
        // Null = legacy entry (pre-Phase 1). Preserved by CreateReversal (fix M3).
        public Guid? CorrelationId { get; }

        // SRS v1.2 §18.3 — structured source-event identity (additive, nullable).
        // SourceEventType: loại nguồn ("Order","ManualEntry","CongNo","OpeningBalance"...).
        // SourceEventId: id ổn định của sự kiện nguồn (orderRef/entryId...).
        // PostingPurpose: mục đích ghi sổ — xem AccountingPostingPurposes.
        public string? SourceEventType { get; }
        public string? SourceEventId { get; }
        public string? PostingPurpose { get; }

        // SRS v1.2 W2/C1 (approved 2026-10-31 — Gate 5, additive nullable):
        // VoucherNumber: số chứng từ tuần tự (PT/PC/PT-CN/PC-CN-YYYY-NNNNN) — null cho
        // order-driven entries (order là chứng từ gốc) và entries cũ trước W2.
        // AllocatedToEntryId: payment entry link tới khoản nợ gốc khi user chọn khoản
        // cụ thể (null → FIFO động như hiện tại).
        // PaymentMethod: cash/bank/qr/other trên phiếu tay (nullable).
        // CashAccountCode: TK tiền khi ghi sổ (default "111"; Phase D mở 112x).
        public string? VoucherNumber { get; }
        public Guid? AllocatedToEntryId { get; }
        public string? PaymentMethod { get; }
        public string? CashAccountCode { get; }

        public AccountingPeriod Period => new(PeriodYear, PeriodMonth);

        // Navigation (read-only)
        public AccountingEntry? OriginalEntry { get; }
        public IReadOnlyCollection<AccountingEntry> ReversalEntries { get; } = new List<AccountingEntry>();

        // Private constructor - EF Core & Factory only
        private AccountingEntry() { }

        // Main constructor used by factories
        private AccountingEntry(
            TenantId tenantId,
            decimal amount,
            AccountingEntryType entryType,
            VatRate vatRate,
            AccountingBookType bookType,
            int periodYear,
            int periodMonth,
            string description,
            Guid? reversalEntryId = null,
            string? accountCode = null,
            string? vendor = null,
            string? category = null,
            string? reference = null,
            IndustrySector? industrySector = null,
            Guid? correlationId = null,
            DateTime? transactionDate = null,
            string? postingPurpose = null,
            string? sourceEventType = null,
            string? sourceEventId = null,
            string? voucherNumber = null,
            Guid? allocatedToEntryId = null,
            string? paymentMethod = null,
            string? cashAccountCode = null)
        {
            TenantId = tenantId;
            Amount = amount;
            EntryType = entryType;
            VatRate = vatRate;
            AccountingBookType = bookType;
            PeriodYear = periodYear;
            PeriodMonth = periodMonth;
            Description = description;
            ReversalEntryId = reversalEntryId;
            TransactionDate = transactionDate ?? DateTime.UtcNow;
            AccountCode = accountCode;
            Vendor = vendor;
            Category = category;
            Reference = reference;
            IndustrySector = industrySector;
            CorrelationId = correlationId;
            PostingPurpose = postingPurpose;
            SourceEventType = sourceEventType;
            SourceEventId = sourceEventId;
            VoucherNumber = voucherNumber;
            AllocatedToEntryId = allocatedToEntryId;
            PaymentMethod = paymentMethod;
            CashAccountCode = cashAccountCode;
        }

        // ====================== FACTORY METHODS ======================
        public static AccountingEntry CreateRevenue(TenantId tenantId, AccountingPeriod period, Money amount, string description,
            string? accountCode = null, string? reference = null, IndustrySector? industrySector = null,
            Guid? correlationId = null, DateTime? transactionDate = null,
            string? postingPurpose = null, string? sourceEventType = null, string? sourceEventId = null,
            string? voucherNumber = null, string? paymentMethod = null, string? cashAccountCode = null)
        {
            return new(tenantId, amount.Value, AccountingEntryType.Revenue, VatRate.Zero,
                AccountingBookType.RevenueBook, period.Year, period.Month, description,
                reversalEntryId: null, accountCode: accountCode, reference: reference, industrySector: industrySector,
                correlationId: correlationId, transactionDate: transactionDate,
                postingPurpose: postingPurpose, sourceEventType: sourceEventType, sourceEventId: sourceEventId,
                voucherNumber: voucherNumber, paymentMethod: paymentMethod, cashAccountCode: cashAccountCode);
        }

        public static AccountingEntry CreateExpense(TenantId tenantId, AccountingPeriod period, Money amount, string description,
            string? accountCode = null, string? vendor = null, string? category = null, string? reference = null,
            IndustrySector? industrySector = null,
            Guid? correlationId = null, DateTime? transactionDate = null,
            string? postingPurpose = null, string? sourceEventType = null, string? sourceEventId = null,
            string? voucherNumber = null, string? paymentMethod = null, string? cashAccountCode = null)
        {
            return new(tenantId, amount.Value, AccountingEntryType.Expense, VatRate.Zero,
                AccountingBookType.ExpenseBook, period.Year, period.Month, description,
                reversalEntryId: null, accountCode: accountCode, vendor: vendor, category: category, reference: reference,
                industrySector: industrySector, correlationId: correlationId, transactionDate: transactionDate,
                postingPurpose: postingPurpose, sourceEventType: sourceEventType, sourceEventId: sourceEventId,
                voucherNumber: voucherNumber, paymentMethod: paymentMethod, cashAccountCode: cashAccountCode);
        }

        // THU CHI & CÔNG NỢ MVP (approved 2026-10-06 — P1, additive factory — P1 decision #1):
        // Công nợ phiếu (TK 131/331) cần EntryType.Adjustment + BookType.CashBankBook để KHÔNG
        // lọt vào doanh thu/chi phí [G6]: GetRevenueTotalAsync/GetExpenseTotalAsync lọc theo
        // BookType (RevenueBook/ExpenseBook); GetTodayRevenueAsync lọc EntryType.Revenue.
        // CreateRevenue không nhận vendor (đối tượng công nợ bắt buộc); CreateExpense buộc
        // semantics ExpenseBook/Expense — không dùng được. Factory thuần additive, giữ nguyên
        // tính immutable (chỉ tạo entry mới) — KHÔNG thêm cột/bảng/migration.
        public static AccountingEntry CreateDebt(
            TenantId tenantId,
            AccountingPeriod period,
            Money amount,
            string description,
            string accountCode,
            string? vendor = null,
            string? reference = null,
            DateTime? transactionDate = null,
            string? postingPurpose = null,
            string? sourceEventType = null,
            string? sourceEventId = null,
            string? voucherNumber = null,
            Guid? allocatedToEntryId = null,
            string? paymentMethod = null,
            string? cashAccountCode = null)
        {
            return new(tenantId, amount.Value, AccountingEntryType.Adjustment, VatRate.Zero,
                AccountingBookType.CashBankBook, period.Year, period.Month, description,
                reversalEntryId: null, accountCode: accountCode, vendor: vendor, reference: reference,
                transactionDate: transactionDate,
                postingPurpose: postingPurpose, sourceEventType: sourceEventType, sourceEventId: sourceEventId,
                voucherNumber: voucherNumber, allocatedToEntryId: allocatedToEntryId,
                paymentMethod: paymentMethod, cashAccountCode: cashAccountCode);
        }

        // Issue #195 follow-up (2026-10-29, user approve — deposit offset 3387 làm luôn):
        // Khi order booking có cọc đã thu (DepositPaidAmount) được thanh toán cuối — cọc chuyển
        // thành doanh thu: Nợ 3387 / Có {accountCode (511/512)}. accountCode = TK DOANH THU (credit
        // side); TK 3387 (debit) do EntryType.DepositOffset ngầm định — ManualEntryJournalBridge
        // map (3387, accountCode). Additive factory — AccountingEntry vẫn 100% immutable.
        public static AccountingEntry CreateDepositOffset(
            TenantId tenantId,
            AccountingPeriod period,
            Money amount,
            string description,
            string? accountCode = null,
            string? reference = null,
            IndustrySector? industrySector = null,
            DateTime? transactionDate = null,
            string? postingPurpose = null,
            string? sourceEventType = null,
            string? sourceEventId = null)
        {
            return new(tenantId, amount.Value, AccountingEntryType.DepositOffset, VatRate.Zero,
                AccountingBookType.RevenueBook, period.Year, period.Month, description,
                reversalEntryId: null, accountCode: accountCode, reference: reference,
                industrySector: industrySector, transactionDate: transactionDate,
                postingPurpose: postingPurpose, sourceEventType: sourceEventType, sourceEventId: sourceEventId);
        }

        public static AccountingEntry CreateReversal(AccountingEntry original, string reason)
        {
            ArgumentNullException.ThrowIfNull(original);
            return string.IsNullOrWhiteSpace(reason)
                ? throw new ArgumentException("Reason required", nameof(reason))
                : new AccountingEntry(
                original.TenantId,
                -original.Amount,
                original.EntryType,
                original.VatRate,
                original.AccountingBookType,
                original.PeriodYear,
                original.PeriodMonth,
                $"Reversal of: {original.Description} - {reason}",
                original.Id,
                accountCode: original.AccountCode,
                industrySector: original.IndustrySector,
                correlationId: original.CorrelationId,  // VALCN v2.0: preserve for traceability (fix M3)
                postingPurpose: AccountingPostingPurposes.Reversal,
                sourceEventType: original.SourceEventType,
                sourceEventId: original.SourceEventId,
                allocatedToEntryId: original.AllocatedToEntryId,
                paymentMethod: original.PaymentMethod,
                cashAccountCode: original.CashAccountCode);
        }

        public static AccountingEntry CreateReversalWithId(AccountingEntry original, string reason, Guid originalEntryId)
        {
            ArgumentNullException.ThrowIfNull(original);
            return string.IsNullOrWhiteSpace(reason)
                ? throw new ArgumentException("Reason required", nameof(reason))
                : new AccountingEntry(
                original.TenantId,
                -original.Amount,
                original.EntryType,
                original.VatRate,
                original.AccountingBookType,
                original.PeriodYear,
                original.PeriodMonth,
                $"Reversal of: {original.Description} - {reason}",
                originalEntryId,
                accountCode: original.AccountCode,
                industrySector: original.IndustrySector,
                correlationId: original.CorrelationId);  // VALCN v2.0: preserve for traceability (fix M3)
        }
    }

    public record ProductId(Guid Value);
    public record IngredientId(Guid Value);
    public record RecipeId(Guid Value);
    public record InventoryId(Guid Value);
    public record OrderId(Guid Value);
    // VA-IIE (Sprint B): Shift Report + Variance + Alert Engine business keys.
    // Single-Identity Pattern: constructor syncs Id = BusinessKey.Value; EF config Ignore()s the VO.
    public record ShiftId(Guid Value);
    public record InventoryCountId(Guid Value);
    public record ShiftAlertId(Guid Value);
    public record TheoreticalConsumptionId(Guid Value);
    public record RecipeLineId(Guid Value);
    // VA-IIE Phase 3-4 (2026-10-05): per-tenant config cho Forecast + bot alert.
    public record VaIIeTenantConfigId(Guid Value);
    // VA-FI-MVP2 (2026-08-21): Business Profile VO — Single-Identity (ignored in EF config).
    public record BusinessProfileId(Guid Value);
    public record OrderStatusId(string Value)
    {
        // ✅ FIXED: Add static properties for UI compatibility
        public static readonly OrderStatusId Pending = new("pending");
        public static readonly OrderStatusId Confirmed = new("confirmed");
        public static readonly OrderStatusId Preparing = new("preparing");
        public static readonly OrderStatusId Ready = new("ready");
        public static readonly OrderStatusId Delivering = new("delivering");
        public static readonly OrderStatusId Completed = new("completed");
        public static readonly OrderStatusId Cancelled = new("cancelled");
        public static readonly OrderStatusId Processing = new("preparing"); // Alias for compatibility
    };

    // Identity Schema - RBAC for ShopERP
    [Obsolete("Use VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole instead.")]
    public enum UserRole
    {
        None = 0,
        Owner = 1,        // Chủ quán - Full access
        StoreKeeper = 2,  // Thủ kho - Quản lý inventory
        Guard = 3,        // Bảo vệ - Check-in/out
        Staff = 4,        // Phục vụ - Order management
        Masterchef = 5    // 🆕 GOLDEN FLOW: Bếp trưởng - Kitchen operations
    }

    public record OrderStatusDefinition
    {
        public required OrderStatusId Id { get; init; }
        public required string DisplayName { get; init; }
        public int Sequence { get; init; }
        public bool IsActive { get; init; }
        public bool RequiresInventoryDeduction { get; init; }
    }

    public static class OrderStatuses
    {
        public static readonly OrderStatusDefinition[] Default =
        [
            new OrderStatusDefinition
            {
                Id = new OrderStatusId("pending"),
                DisplayName = "Chờ xác nhận",
                Sequence = 1,
                IsActive = true,
                RequiresInventoryDeduction = false
            },
            new OrderStatusDefinition
            {
                Id = new OrderStatusId("confirmed"),
                DisplayName = "Đã xác nhận",
                Sequence = 2,
                IsActive = true,
                RequiresInventoryDeduction = true
            },
            new OrderStatusDefinition
            {
                Id = new OrderStatusId("preparing"),
                DisplayName = "Đang pha chế",
                Sequence = 3,
                IsActive = true,
                RequiresInventoryDeduction = false
            },
            new OrderStatusDefinition
            {
                Id = new OrderStatusId("ready"),
                DisplayName = "Sẵn sàng",
                Sequence = 4,
                IsActive = true,
                RequiresInventoryDeduction = false
            },
            // CC-S1-T0 (v1.3): "delivering" status for shipper accept flow.
            // OrderStatusId.Delivering constant already exists (line 429) — this adds it to Default[] array.
            new OrderStatusDefinition
            {
                Id = new OrderStatusId("delivering"),
                DisplayName = "Đang giao",
                Sequence = 5,
                IsActive = true,
                RequiresInventoryDeduction = false
            },
            new OrderStatusDefinition
            {
                Id = new OrderStatusId("completed"),
                DisplayName = "Hoàn thành",
                Sequence = 6,
                IsActive = true,
                RequiresInventoryDeduction = false
            },
            new OrderStatusDefinition
            {
                Id = new OrderStatusId("cancelled"),
                DisplayName = "Đã hủy",
                Sequence = 7,
                IsActive = true,
                RequiresInventoryDeduction = false
            }
        ];
    }

    // Core Entities với Multi-tenancy
    // NOTE: Shop entity removed 2026-07-21 — Tenant is the single identity (shop/company/HKD).
    // Store Finder coordinates moved to TenantSettings.Latitude/Longitude.

    /// <summary>
    /// Product Pending-Review (2026-11-25, plan product-pending-review-master-plan D1):
    /// vòng đời duyệt của sản phẩm — tách khỏi IsActive ("có đang bán không").
    /// Ready = được phép hiển thị public (storefront/cart/booking); Pending = chờ owner duyệt,
    /// ẩn khỏi mọi public API nhưng vẫn thấy trong management/POS.
    /// Ready = 0 → default(int) + migration default → row cũ tự động Ready, zero backfill.
    /// </summary>
    public enum ProductStatus
    {
        Ready = 0,
        Pending = 1
    }

    public class Product : BaseEntity
    {
        public ProductId ProductId { get; protected set; } = new ProductId(Guid.NewGuid());
        public string Name { get; protected set; } = string.Empty;
        public string Description { get; protected set; } = string.Empty;
        public decimal Price { get; protected set; }
        public decimal CostPrice { get; protected set; } = 0m; // Giá vốn (cost of goods) — DMD-2 fix
        public string Category { get; protected set; } = string.Empty;
        public bool IsActive { get; protected set; } = true;
        public string? ImageUrl { get; protected set; }
        public decimal VatRate { get; protected set; } = 0.10m; // 10% default VAT for 2026 compliance
        /// <summary>#114: POS-only service product — only visible in POS screen, not in product catalog/KhachLink.
        /// Used for "Sản phẩm dịch vụ" default item: staff enters price + VAT% + name at order time.</summary>
        public bool IsPosOnly { get; protected set; } = false;
        /// <summary>Pending-Review (2026-11-25): Ready = public usable; Pending = chờ owner duyệt.
        /// Độc lập IsActive — Pending+IsActive=true vẫn hợp lệ (ẩn public vì Status, hiện management).</summary>
        public ProductStatus Status { get; protected set; } = ProductStatus.Ready;

        public Product() { } // Public constructor for UI layer

        public Product(TenantId tenantId, string name, decimal price, string category, decimal costPrice = 0m, bool isPosOnly = false, ProductStatus status = ProductStatus.Ready)
            : base(tenantId)
        {
            // DMD-FK1: Align BaseEntity.Id (PK) with ProductId (business key).
            // FK_OrderItems_Products_ProductId references Products.Id (PK), but DTOs/code use ProductId.
            // Without alignment, newly created products have Id != ProductId → FK violation on order creation.
            Id = ProductId.Value;
            Name = name;
            Price = price;
            Category = category;
            CostPrice = costPrice;
            IsPosOnly = isPosOnly;
            Status = status;
        }

        public Product(TenantId tenantId, string name, string description, decimal price, string category, bool isActive = true, string? imageUrl = null, decimal vatRate = 0.10m, decimal costPrice = 0m, bool isPosOnly = false, ProductStatus status = ProductStatus.Ready)
            : base(tenantId)
        {
            // DMD-FK1: Align BaseEntity.Id (PK) with ProductId (business key).
            Id = ProductId.Value;
            Name = name;
            Description = description;
            Price = price;
            Category = category;
            IsActive = isActive;
            ImageUrl = imageUrl;
            VatRate = vatRate;
            CostPrice = costPrice;
            IsPosOnly = isPosOnly;
            Status = status;
        }

        /// <summary>
        /// Update the cost price of the product (used by admin/procurement workflows).
        /// </summary>
        public void UpdateCostPrice(decimal costPrice)
        {
            if (costPrice < 0) throw new ArgumentException("CostPrice cannot be negative.", nameof(costPrice));
            CostPrice = costPrice;
        }

        /// <summary>
        /// Update product info (name, description, price, category, isActive, imageUrl, vatRate).
        /// G5: calls UpdateAudit() for audit trail integrity.
        /// </summary>
        public void Update(string name, string description, decimal price, string category, bool isActive, string? imageUrl, decimal vatRate, string? updatedBy = null, bool? isPosOnly = null)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Name cannot be empty.", nameof(name));
            if (price < 0) throw new ArgumentException("Price cannot be negative.", nameof(price));
            if (vatRate < 0) throw new ArgumentException("VatRate cannot be negative.", nameof(vatRate));

            Name = name;
            Description = description;
            Price = price;
            Category = category;
            IsActive = isActive;
            ImageUrl = imageUrl;
            VatRate = vatRate;
            if (isPosOnly.HasValue) IsPosOnly = isPosOnly.Value;
            UpdateAudit(updatedBy);
        }

        /// <summary>
        /// Deactivate product — hide from public catalog, still visible in management.
        /// G6: IsActive = false (NOT a true delete).
        /// </summary>
        public void Deactivate(string? updatedBy = null)
        {
            IsActive = false;
            UpdateAudit(updatedBy);
        }

        /// <summary>
        /// Activate product — show in public catalog again.
        /// </summary>
        public void Activate(string? updatedBy = null)
        {
            IsActive = true;
            UpdateAudit(updatedBy);
        }

        /// <summary>
        /// Mark product as deleted — true soft delete (IsDeleted = true), hidden from all queries.
        /// G6: separate from Deactivate(). DELETE endpoint calls this.
        /// </summary>
        public void MarkAsDeleted(string? updatedBy = null)
        {
            base.MarkAsDeleted(updatedBy);
        }

        /// <summary>Pending-Review (2026-11-25): đưa sản phẩm vào hàng chờ owner duyệt —
        /// ẩn khỏi public catalog cho tới khi MarkReady. Idempotent.</summary>
        public void MarkPending(string? updatedBy = null)
        {
            if (Status == ProductStatus.Pending) return;
            Status = ProductStatus.Pending;
            UpdateAudit(updatedBy);
        }

        /// <summary>Pending-Review (2026-11-25): owner duyệt → sản phẩm dùng được public.
        /// Idempotent. KHÔNG đụng IsActive — owner vẫn tự quyết bật/tắt bán.</summary>
        public void MarkReady(string? updatedBy = null)
        {
            if (Status == ProductStatus.Ready) return;
            Status = ProductStatus.Ready;
            UpdateAudit(updatedBy);
        }
    }

    public enum IdentityLevel
    {
        Guest = 0,
        Social = 1,
        Verified = 2,    // SMS OTP verified
        Full = 3,
        // v1.2 Community Commerce Sprint 0: device fingerprint + behavioral check passed (KHÔNG cần SMS)
        DeviceVerified = 4
    }

    /// <summary>
    /// ID-P1 (2026-11-10, user duyệt): DeviceVerified=4 > Full=3 phá ordering so sánh enum trực tiếp —
    /// rank map: Guest=0, Social=1, DeviceVerified=1, Verified=2, Full=3.
    /// </summary>
    public static class IdentityLevelRank
    {
        public static int Rank(this IdentityLevel level) => level switch
        {
            IdentityLevel.Guest => 0,
            IdentityLevel.Social or IdentityLevel.DeviceVerified => 1,
            IdentityLevel.Verified => 2,
            IdentityLevel.Full => 3,
            _ => 0
        };
    }

    public record CustomerId(Guid Value);

    /// <summary>
    /// Customer Context CC-W1 (2026-12-02, SRS_Customer_Context_Greeting_v1.0): nguồn của danh xưng.
    /// Chỉ <see cref="Customer"/> và <see cref="StaffConfirmed"/> được phép hiển thị cho nhân viên
    /// (INV-01). <see cref="Imported"/> là dữ liệu nhập hàng loạt, chưa được xác nhận.
    /// </summary>
    public enum CustomerNameSource
    {
        Customer = 0,
        StaffConfirmed = 1,
        Imported = 2
    }

    // Customer CRM Entity for Loyalty & Tier Management
    public class Customer : BaseEntity, IMustHaveTenant
    {
        public CustomerId CustomerId { get; protected set; } = new CustomerId(Guid.NewGuid());
        public string FullName { get; protected set; } = string.Empty;
        public string PhoneNumber { get; protected set; } = string.Empty;

        // PHONE-HASH (2026-12-23): HMAC-SHA256 hex của canonical tail-9 digits — deterministic
        // lookup key. BẮT BUỘC vì PhoneNumber encrypted random-IV nên mọi SQL equality trên
        // ciphertext không bao giờ match. Auto-computed bởi DbContext SaveChanges hook;
        // null khi phone không đủ 9 digits. KHÔNG phải PII (keyed hash, không reverse được
        // nếu không có key) nhưng vẫn treat như dữ liệu nội bộ — không trả về client.
        public string? PhoneNumberHash { get; set; }
        public string? Email { get; protected set; }
        public int LoyaltyPoints { get; protected set; }
        public string CustomerTier { get; protected set; } = "Bronze"; // Bronze, Silver, Gold, Platinum
        public IdentityLevel IdentityLevel { get; protected set; } = IdentityLevel.Social;
        public DateTime? LastOrderDate { get; protected set; }
        public decimal TotalSpent { get; protected set; } = 0;
        public bool IsActive { get; protected set; } = true;

        // Device tracking for anonymous customer identification
        public Guid? DeviceId { get; protected set; }

        // ATRS-3 (2026-11-15, D3): TokenVersion — customer token (IDataProtector) chứa
        // version; /me từ chối token cũ khi version đã bump (recovery/dispute security).
        public int TokenVersion { get; protected set; }

        // A1 TNCN (2026-12-08): mã số thuế của payee — có MST → HKD/pháp nhân →
        // KHÔNG khấu trừ 10% tại nguồn khi chi trả (tự kê khai). Null = cá nhân.
        public string? TaxCode { get; protected set; }

        // Navigation Properties
        public virtual ICollection<Order> Orders { get; } = new Collection<Order>();
        // Loyalty Points Integrity (Batch 2): 1:N — a customer holds ONE Silo row PER awarding tenant
        // (unique index (TenantId, CustomerId)). Was 1:1 → EF deleted the previous row whenever a
        // second tenant's row was created (cross-tenant point merging, RC2.4).
        public virtual ICollection<LoyaltyRewards> LoyaltyRewards { get; } = new Collection<LoyaltyRewards>();

        protected Customer() { }

        public Customer(TenantId tenantId, string fullName, string phoneNumber, string? email = null)
            : base(tenantId)
        {
            // SINGLE-IDENTITY: Align BaseEntity.Id (PK) with CustomerId (business key).
            // FK_Orders_Customers_CustomerId references Customers.Id (PK), but DTOs/code use CustomerId.
            Id = CustomerId.Value;
            FullName = fullName;
            PhoneNumber = phoneNumber;
            Email = email;
        }

        // Business methods for customer management
        public void UpdateCustomerDetails(string fullName, string phoneNumber, string? email, string customerTier, Guid? deviceId, bool isActive)
        {
            FullName = fullName;
            PhoneNumber = phoneNumber;
            Email = email;
            CustomerTier = customerTier;
            DeviceId = deviceId;
            IsActive = isActive;
            UpdateAudit();
        }

        public void UpgradeIdentityLevel(IdentityLevel newLevel)
        {
            // ID-P1: so sánh qua rank (DeviceVerified=4 > Full=3 phá ordering enum trực tiếp)
            if (newLevel.Rank() <= IdentityLevel.Rank()) return;
            IdentityLevel = newLevel;
            UpdateAudit();
        }

        /// <summary>
        /// Mark this record as a system-created guest stub (guest checkout / device-based loyalty).
        /// ctor default is Social, so stubs masquerade as real accounts unless explicitly marked —
        /// CustomerMergeService only merges IdentityLevel.Guest records, protecting real accounts
        /// that share a DeviceId. No-op if already above Social (never downgrades a real account).
        /// </summary>
        public void MarkAsGuestStub()
        {
            if (IdentityLevel > IdentityLevel.Social) return;
            IdentityLevel = IdentityLevel.Guest;
            UpdateAudit();
        }

        /// <summary>A1 TNCN: set/clear mã số thuế payee (null = cá nhân không MST).</summary>
        public void SetTaxCode(string? taxCode)
        {
            if (taxCode is not null && taxCode.Length > 20)
                throw new ArgumentOutOfRangeException(nameof(taxCode), "TaxCode max 20 chars");
            TaxCode = string.IsNullOrWhiteSpace(taxCode) ? null : taxCode.Trim();
            UpdateAudit();
        }

        /// <summary>
        /// ATRS-3 (D3): bump token version — mọi customer token cũ (version cũ hơn) bị từ chối tại /me.
        /// Gọi khi recovery COMPLETED hoặc security event yêu cầu revoke.
        /// </summary>
        public void BumpTokenVersion()
        {
            TokenVersion++;
            UpdateAudit();
        }

        public void SoftDelete()
        {
            MarkAsDeleted();
        }

        // Phase 5: Update order statistics when an order is completed.
        // Called by OrderWorkflowService.HandleOrderCompletedAsync after order transitions to "completed".
        public void UpdateOrderStats(DateTime orderDate, decimal amount)
        {
            if (amount < 0)
                throw new ArgumentException("Order amount cannot be negative.", nameof(amount));

            LastOrderDate = orderDate;
            TotalSpent += amount;
            UpdateAudit();
        }

        // === Loyalty-C WS-B: Mission tracking fields ===
        /// <summary>Loyalty-C WS-B: Customer birthday (date only, time = 00:00). Null if not provided.</summary>
        public DateTime? Birthday { get; protected set; }
        /// <summary>Loyalty-C WS-B: When customer installed PWA app. Null if never.</summary>
        public DateTime? PWAInstalledAt { get; protected set; }
        /// <summary>Loyalty-C WS-B: When customer upgraded to Verified via OTP. Null if Social/Full only.</summary>
        public DateTime? OtpVerifiedAt { get; protected set; }
        /// <summary>Loyalty-C WS-B: Count of Facebook share missions completed (for daily cap tracking).</summary>
        public int FacebookShareCount { get; protected set; }
        /// <summary>Loyalty-C WS-B: Count of TikTok share missions completed (for daily cap tracking).</summary>
        public int TikTokShareCount { get; protected set; }

        /// <summary>PU3: customer opted in to email (bill, điểm, thông báo shop live).</summary>
        public bool EmailOptIn { get; protected set; }
        /// <summary>PU3: khi nào customer opt-in email lần gần nhất.</summary>
        public DateTime? EmailOptInAt { get; protected set; }

        /// <summary>PU3: opt-in email — set Email + flag + timestamp. Idempotent (ghi đè email mới nhất).</summary>
        public void SetEmailOptIn(string email)
        {
            if (string.IsNullOrWhiteSpace(email))
                throw new ArgumentException("Email cannot be empty", nameof(email));
            Email = email.Trim();
            EmailOptIn = true;
            EmailOptInAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>Loyalty-C WS-B: Set birthday (date only).</summary>
        public void SetBirthday(DateTime birthday)
        {
            // Strip time portion — birthday is date-only
            Birthday = birthday.Date;
            // PR1D (D-LEGAL.3): dưới 16 tuổi → cần giám hộ — áp protection ngay.
            // KHÔNG tự clear MinorRestricted khi >=16: flag có thể do support/legal set thủ công.
            if (IsMinorAt(DateOnly.FromDateTime(birthday.Date), DateOnly.FromDateTime(DateTime.UtcNow)))
                ApplyMinorRestriction();
            else
                UpdateAudit();
        }

        /// <summary>Loyalty-C WS-B: Mark PWA install timestamp.</summary>
        public void MarkPWAInstalled()
        {
            PWAInstalledAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>Loyalty-C WS-B: Mark OTP verified timestamp (when upgrading to Verified).</summary>
        public void MarkOtpVerified()
        {
            OtpVerifiedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>Loyalty-C WS-B: Increment Facebook share count (called after completing a FacebookShare mission).</summary>
        public void IncrementFacebookShareCount()
        {
            FacebookShareCount++;
            UpdateAudit();
        }

        /// <summary>Loyalty-C WS-B: Increment TikTok share count.</summary>
        public void IncrementTikTokShareCount()
        {
            TikTokShareCount++;
            UpdateAudit();
        }

        // === Customer Context CC-W1 (2026-12-02, SRS_Customer_Context_Greeting_v1.0) ===
        // Danh xưng có nguồn gốc: tên chỉ được hiển thị khi NameSource là Customer hoặc
        // StaffConfirmed (INV-01). Salutation do người đặt — KHÔNG suy từ tên/giới tính (FR-NM-2).

        /// <summary>Cách gọi khách dùng (vd "Hùng"), không phải FullName. Null = chưa có.</summary>
        public string? PreferredName { get; protected set; }

        /// <summary>Cách xưng hô: "anh" | "chị" | "em" | "quý khách". Null = dùng trung tính.</summary>
        public string? Salutation { get; protected set; }

        /// <summary>Nguồn của danh xưng — quyết định có được hiển thị hay không.</summary>
        public CustomerNameSource? NameSource { get; protected set; }

        public DateTime? NameConfirmedAt { get; protected set; }
        public Guid? NameConfirmedBy { get; protected set; }

        /// <summary>FR-NM-5: biệt danh được phép dùng trước mặt người lạ hay không.</summary>
        public bool NicknamePublic { get; protected set; }

        private static readonly string[] AllowedSalutations = { "anh", "chị", "em", "quý khách" };

        /// <summary>
        /// Đặt danh xưng. Tên rỗng → xoá danh xưng (không giữ salutation mồ côi).
        /// </summary>
        public void SetPreferredName(string? preferredName, string? salutation, CustomerNameSource source, Guid? confirmedBy = null)
        {
            var name = string.IsNullOrWhiteSpace(preferredName) ? null : preferredName.Trim();
            if (name is { Length: > 50 })
                throw new ArgumentException("PreferredName cannot exceed 50 characters.", nameof(preferredName));

            var sal = string.IsNullOrWhiteSpace(salutation) ? null : salutation.Trim().ToLowerInvariant();
            if (sal is not null && Array.IndexOf(AllowedSalutations, sal) < 0)
                throw new ArgumentException(
                    $"Salutation must be one of: {string.Join(", ", AllowedSalutations)}.", nameof(salutation));

            if (name is null)
            {
                ClearPreferredName();
                return;
            }

            PreferredName = name;
            Salutation = sal;
            NameSource = source;
            NameConfirmedAt = DateTime.UtcNow;
            NameConfirmedBy = confirmedBy;
            UpdateAudit();
        }

        /// <summary>FR-NM-6: xoá thật danh xưng theo yêu cầu của khách (không chỉ ẩn).</summary>
        public void ClearPreferredName()
        {
            PreferredName = null;
            Salutation = null;
            NameSource = null;
            NameConfirmedAt = null;
            NameConfirmedBy = null;
            NicknamePublic = false;
            UpdateAudit();
        }

        public void SetNicknameVisibility(bool isPublic)
        {
            NicknamePublic = isPublic;
            UpdateAudit();
        }

        /// <summary>INV-01: chỉ hiển thị tên khi khách tự khai hoặc nhân viên đã xác nhận.</summary>
        public bool CanDisplayPreferredName =>
            !string.IsNullOrWhiteSpace(PreferredName)
            && NameSource is CustomerNameSource.Customer or CustomerNameSource.StaffConfirmed;

        // === Priority Network opt-in flags (PR1D — task_pr1d_priority_optin_flags) ===
        // Nullable columns: null = false for legacy rows (không backfill retroactive).

        /// <summary>Priority network opt-in. Nullable DB column; null = false for legacy rows.</summary>
        public bool? PriorityEnabled { get; protected set; }

        /// <summary>Priority mode hiện tại. Nullable DB column; null = false.</summary>
        public bool? PriorityMode { get; protected set; }

        /// <summary>Restricted mode cho khách dưới 16 tuổi / cần guardian consent. Null = false legacy.</summary>
        public bool? MinorRestricted { get; protected set; }

        /// <summary>D-LEGAL.3: strictly under 16 at evaluation date → tài khoản cần giám hộ.</summary>
        public static bool IsMinorAt(DateOnly birthday, DateOnly utcDate)
        {
            var age = utcDate.Year - birthday.Year;
            if (birthday > utcDate.AddYears(-age)) age--;
            return age < 16;
        }

        public void EnablePriority(bool modeOn = true)
        {
            if (MinorRestricted == true)
                throw new InvalidOperationException("Minor-restricted customers cannot enable Priority.");
            PriorityEnabled = true;
            PriorityMode = modeOn;
            UpdateAudit();
        }

        public void DisablePriority()
        {
            PriorityEnabled = false;
            PriorityMode = false;
            UpdateAudit();
        }

        public void SetPriorityMode(bool enabled)
        {
            if (enabled && PriorityEnabled != true)
                throw new InvalidOperationException("Priority must be enabled before Priority Mode can turn on.");
            if (enabled && MinorRestricted == true)
                throw new InvalidOperationException("Minor-restricted customers cannot turn on Priority Mode.");
            PriorityMode = enabled;
            UpdateAudit();
        }

        public void ApplyMinorRestriction()
        {
            MinorRestricted = true;
            PriorityEnabled = false;
            PriorityMode = false;
            UpdateAudit();
        }

        /// <summary>Chỉ internal/support workflow tương lai; không expose public API trong PR1D.</summary>
        public void ClearMinorRestriction()
        {
            MinorRestricted = false;
            UpdateAudit();
        }

        /// <summary>
        /// PR1C (privacy erasure — card §6.3 step 7): deterministic, non-reversible pseudonym
        /// cho direct identifiers khi yêu cầu xóa được complete và planner xác nhận KHÔNG còn
        /// legal-hold business records. Row được giữ cho FK integrity (orders/ledger); giá trị
        /// mới không chứa phone/email/tên cũ. KHÔNG đảo ngược được — chỉ gọi từ
        /// IPrivacyRightsService sau khi legal classification pass.
        /// </summary>
        public void ApplyPrivacyErasurePseudonymization()
        {
            var suffix = Id.ToString("N")[..8];
            // Digit→letter map (0-9 → a-j): deterministic, non-reversible-looking token that
            // can NEVER coincidentally embed the old phone number.
            var phoneToken = new string(Id.ToString("N")
                .Select(c => char.IsDigit(c) ? (char)('a' + (c - '0')) : c)
                .Take(12)
                .ToArray());
            FullName = $"Khách hàng ẩn danh {suffix}";
            PhoneNumber = $"anon-{phoneToken}";
            Email = null;
            PreferredName = null;
            Salutation = null;
            Birthday = null;
            PriorityEnabled = false;
            PriorityMode = false;
            UpdateAudit();
        }
    }

    // ====================================================================
    // Loyalty-C WS-B: Gamification framework — Mission + MissionCompletion
    // ====================================================================

    /// <summary>
    /// Loyalty-C WS-B: Mission entity — admin-defined task that customers complete to earn points.
    /// MissionType defines the trigger (PWAInstall, OtpVerify, BirthdayEntry, FacebookShare, TikTokShare, Custom).
    /// IsOneTime=true → customer can complete once; DailyCap=null → unlimited; DailyCap=N → max N per day.
    /// Tenant-scoped (each tenant configures their own missions).
    /// </summary>
    public class Mission : BaseEntity, IMustHaveTenant
    {
        public MissionType MissionType { get; protected set; }
        public string Title { get; protected set; } = string.Empty;
        public string? Description { get; protected set; }
        public int PointsReward { get; protected set; }
        public bool IsOneTime { get; protected set; } = true;
        public int? DailyCap { get; protected set; } // null = unlimited
        public bool IsActive { get; protected set; } = true;
        public int SortOrder { get; protected set; } = 0;
        public string? Config { get; protected set; } // JSON — mission-specific params (e.g., required URL patterns)

        protected Mission() { }

        public Mission(TenantId tenantId, MissionType missionType, string title, int pointsReward)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(title))
                throw new ArgumentException("Mission title cannot be empty.", nameof(title));
            if (pointsReward < 0)
                throw new ArgumentException("Points reward cannot be negative.", nameof(pointsReward));

            MissionType = missionType;
            Title = title;
            PointsReward = pointsReward;
            IsOneTime = true;
            IsActive = true;
            SortOrder = 0;
        }

        public void UpdateDetails(string title, string? description, int pointsReward, bool isOneTime, int? dailyCap, bool isActive, int sortOrder, string? config)
        {
            if (string.IsNullOrWhiteSpace(title))
                throw new ArgumentException("Mission title cannot be empty.", nameof(title));
            if (pointsReward < 0)
                throw new ArgumentException("Points reward cannot be negative.", nameof(pointsReward));

            Title = title;
            Description = description;
            PointsReward = pointsReward;
            IsOneTime = isOneTime;
            DailyCap = dailyCap;
            IsActive = isActive;
            SortOrder = sortOrder;
            Config = config;
            UpdateAudit();
        }

        public void Deactivate()
        {
            IsActive = false;
            UpdateAudit();
        }

        public void Activate()
        {
            IsActive = true;
            UpdateAudit();
        }

        public void SoftDelete()
        {
            MarkAsDeleted();
        }
    }

    /// <summary>
    /// Loyalty-C WS-B: MissionType enum — defines the trigger/source of a mission.
    /// PWAInstall — customer installs PWA app (one-time).
    /// OtpVerify — customer upgrades identity to Verified via OTP (one-time).
    /// BirthdayEntry — customer enters birthday (one-time).
    /// FacebookShare — customer shares campaign page on Facebook (daily cap).
    /// TikTokShare — customer shares campaign page on TikTok (daily cap).
    /// Custom — admin-defined custom mission (e.g., birthday annual bonus).
    /// </summary>
    public enum MissionType
    {
        PWAInstall = 0,
        OtpVerify = 1,
        BirthdayEntry = 2,
        FacebookShare = 3,
        TikTokShare = 4,
        // PR2E — additive; không đổi giá trị cũ (DB compat).
        PriorityCheckIn = 5,
        BookingCompleted = 6,
        Custom = 99
    }

    /// <summary>
    /// Loyalty-C WS-B: MissionCompletion entity — records when a customer completes a mission.
    /// Tracks: CustomerId, MissionId, CompletedAt, PointsAwarded, Metadata (JSON — e.g., Facebook post URL).
    /// One record per completion (one-time missions have 1 record; daily cap missions have N records).
    /// </summary>
    public class MissionCompletion : BaseEntity, IMustHaveTenant
    {
        public Guid CustomerId { get; protected set; }
        public Guid MissionId { get; protected set; }
        public DateTime CompletedAt { get; protected set; }
        public int PointsAwarded { get; protected set; }
        public string? Metadata { get; protected set; } // JSON — mission-specific data (e.g., share URL)

        // Navigation Properties
        public virtual Mission Mission { get; protected set; } = null!;

        protected MissionCompletion() { }

        public MissionCompletion(TenantId tenantId, Guid customerId, Guid missionId, int pointsAwarded, string? metadata = null)
            : base(tenantId)
        {
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            if (missionId == Guid.Empty)
                throw new ArgumentException("MissionId cannot be empty.", nameof(missionId));
            if (pointsAwarded < 0)
                throw new ArgumentException("Points awarded cannot be negative.", nameof(pointsAwarded));

            CustomerId = customerId;
            MissionId = missionId;
            CompletedAt = DateTime.UtcNow;
            PointsAwarded = pointsAwarded;
            Metadata = metadata;
        }

        public void SoftDelete()
        {
            MarkAsDeleted();
        }
    }

    // Phase 5: Campaign Push Job — bulk push notification job for a SocialCampaign.
    // Stores segmentation criteria + send statistics. PG-only (Gateway), same as SocialCampaign.
    public class CampaignPushJob : BaseEntity, IMustHaveTenant
    {
        public Guid CampaignId { get; protected set; }
        public string CriteriaJson { get; protected set; } = string.Empty;
        public string Status { get; protected set; } = "Pending"; // Pending/Sending/Completed/Failed
        public int SentCount { get; protected set; }
        public int FailedCount { get; protected set; }
        public int ClickedCount { get; protected set; }
        public DateTime? SentAt { get; protected set; }
        public string? ErrorMessage { get; protected set; }

        protected CampaignPushJob() { }

        public CampaignPushJob(TenantId tenantId, Guid campaignId, string criteriaJson)
            : base(tenantId)
        {
            if (campaignId == Guid.Empty)
                throw new ArgumentException("CampaignId cannot be empty.", nameof(campaignId));

            CampaignId = campaignId;
            CriteriaJson = criteriaJson ?? string.Empty;
            Status = "Pending";
        }

        public void MarkAsSending()
        {
            Status = "Sending";
            UpdateAudit();
        }

        public void MarkAsCompleted(int sentCount, int failedCount)
        {
            Status = "Completed";
            SentCount = sentCount;
            FailedCount = failedCount;
            SentAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void MarkAsFailed(string errorMessage)
        {
            Status = "Failed";
            ErrorMessage = errorMessage;
            SentAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void IncrementClickedCount()
        {
            ClickedCount++;
            UpdateAudit();
        }
    }

    // Phase 5: Push Notification Delivery — tracks per-notification delivery + click status.
    // Created when a push is sent. Updated when user clicks (notificationclick SW event → beacon).
    public class PushNotificationDelivery : BaseEntity, IMustHaveTenant
    {
        public Guid CustomerId { get; protected set; }
        public Guid? CampaignPushJobId { get; protected set; } // Nullable for non-campaign pushes (e.g., order status)
        public Guid NotificationId { get; protected set; } = Guid.NewGuid(); // Unique per notification, included in payload
        public string Status { get; protected set; } = "Delivered"; // Delivered/Clicked/Expired
        public DateTime? ClickedAt { get; protected set; }
        public string? ActionUrl { get; protected set; }

        protected PushNotificationDelivery() { }

        public PushNotificationDelivery(TenantId tenantId, Guid customerId, Guid? campaignPushJobId, string? actionUrl = null)
            : this(tenantId, customerId, campaignPushJobId, actionUrl, null, null, null)
        {
        }

        /// <summary>Notification Hub (2026-10-15): ctor mở rộng — nội dung inbox (category/title/body).</summary>
        public PushNotificationDelivery(
            TenantId tenantId,
            Guid customerId,
            Guid? campaignPushJobId,
            string? actionUrl,
            NotificationCategory? category,
            string? title,
            string? body,
            string? referenceType = null,
            Guid? referenceId = null)
            : base(tenantId)
        {
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));

            CustomerId = customerId;
            CampaignPushJobId = campaignPushJobId;
            ActionUrl = actionUrl;
            Status = "Delivered";
            Category = category;
            Title = title;
            Body = body;
            ReferenceType = referenceType;
            ReferenceId = referenceId;
        }

        public void MarkAsClicked()
        {
            Status = "Clicked";
            ClickedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        // ── Notification Hub (2026-10-15, user directive): bản ghi này vừa là vết web push
        //    vừa là bản ghi INBOX IN-APP của khách (KhachLink) — bổ sung nội dung + trạng thái đọc. ──
        public NotificationCategory? Category { get; protected set; }
        public string? Title { get; protected set; }
        public string? Body { get; protected set; }
        public bool IsRead { get; protected set; }
        public DateTime? ReadAt { get; protected set; }

        /// <summary>Liên kết nguồn (VD "Order", "Campaign", "Voucher"... — idempotency guard).</summary>
        public string? ReferenceType { get; protected set; }
        public Guid? ReferenceId { get; protected set; }

        /// <summary>Idempotent — đánh dấu khách đã đọc (inbox in-app).</summary>
        public void MarkAsRead()
        {
            if (IsRead) return;
            IsRead = true;
            ReadAt = DateTime.UtcNow;
            UpdateAudit();
        }
    }

    // ====================== NOTIFICATION HUB (2026-10-15) ======================
    // D approved (Gate 5 — user directive): TenantNotification cho OWNER tenant +
    // NotificationCategory (append-only — KHÔNG đổi thứ tự/giá trị) + PushNotificationDelivery
    // mở rộng thành inbox khách. Domain PURE — records/entities, không EF.

    /// <summary>
    /// Nhóm/nội dung thông báo — append-only. Giá trị lưu DB, KHÔNG đổi thứ tự.
    /// </summary>
    public enum NotificationCategory
    {
        OrderStatus = 1, // Trạng thái đơn hàng
        Loyalty = 2,     // Điểm thưởng
        Promotion = 3,   // Khuyến mãi
        Gift = 4,        // Quà tặng
        System = 5,      // Hệ thống (cảnh báo tồn kho, e-invoice, đóng kỳ...)
        Security = 6,    // Bảo mật (claim, login thiết bị mới, thay đổi quyền...)
        Chat = 7,        // Tin nhắn chat khách hàng
        Booking = 8,     // Đặt lịch hẹn
        Payment = 9,     // Thanh toán (payment gateway auto-confirm — A3)
        BizReg = 10,     // Đăng ký kinh doanh (case status, mail suggestion — BR-1)
        Priority = 11    // PR2B: khách Priority check-in (staff inbox audit trail cho owner)
    }

    /// <summary>Mức độ nghiêm trọng của thông báo owner.</summary>
    public enum TenantNotificationSeverity
    {
        Info = 0,
        Warning = 1,
        Critical = 2
    }

    /// <summary>
    /// Notification Hub (2026-10-15): thông báo cho OWNER tenant (ShopERP).
    /// PG-only (Gateway source of truth — pattern PushNotificationDelivery/FeaturedProduct);
    /// ShopERP đọc qua Gateway API (tenant JWT — pattern ShopInboxApiClient).
    /// Append-only: nội dung bất biến — chỉ đổi IsRead/ReadAt (audit qua UpdateAudit).
    /// </summary>
    public class TenantNotification : BaseEntity, IMustHaveTenant
    {
        public NotificationCategory Category { get; protected set; }
        public string Title { get; protected set; } = string.Empty;
        public string Body { get; protected set; } = string.Empty;
        public string? ActionUrl { get; protected set; }

        /// <summary>Liên kết nguồn (VD "Order", "ShiftAlert", "TenantClaim", "Booking"...).</summary>
        public string? ReferenceType { get; protected set; }
        public Guid? ReferenceId { get; protected set; }

        public TenantNotificationSeverity Severity { get; protected set; } = TenantNotificationSeverity.Info;
        public bool IsRead { get; protected set; }
        public DateTime? ReadAt { get; protected set; }

        protected TenantNotification() { }

        public TenantNotification(
            TenantId tenantId,
            NotificationCategory category,
            string title,
            string body,
            string? actionUrl = null,
            string? referenceType = null,
            Guid? referenceId = null,
            TenantNotificationSeverity severity = TenantNotificationSeverity.Info)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(title))
                throw new ArgumentException("Title cannot be empty.", nameof(title));
            if (string.IsNullOrWhiteSpace(body))
                throw new ArgumentException("Body cannot be empty.", nameof(body));

            Category = category;
            Title = title;
            Body = body;
            ActionUrl = actionUrl;
            ReferenceType = referenceType;
            ReferenceId = referenceId;
            Severity = severity;
            IsRead = false;
        }

        /// <summary>Idempotent — owner đã đọc.</summary>
        public void MarkAsRead()
        {
            if (IsRead) return;
            IsRead = true;
            ReadAt = DateTime.UtcNow;
            UpdateAudit();
        }
    }

    // Loyalty-B: Redemption Catalog Item — admin-created redeemable product/voucher.
    // Tenant-scoped (ShopERP SQLite). Admin manages via RedemptionCatalogAdmin.razor.
    public class RedemptionCatalogItem : BaseEntity, IMustHaveTenant
    {
        public string ProductName { get; protected set; } = string.Empty;
        public string? Description { get; protected set; }
        public string? ImageUrl { get; protected set; }
        public int PointsRequired { get; protected set; }
        public bool IsActive { get; protected set; } = true;
        public int? StockCount { get; protected set; } // null = unlimited
        public DateTime ValidFrom { get; protected set; } = DateTime.UtcNow;
        public DateTime? ValidTo { get; protected set; }
        // Voucher expiry: how long a voucher is valid after redemption (days). Default 30.
        public int VoucherExpiryDays { get; protected set; } = 30;
        /// <summary>#121.3: Scope — Global (all tenants, stored in PG) or Local (single tenant, stored in SQLite).
        /// Default false (Local) for backward compat. System admin sets true for global items.</summary>
        public bool IsGlobal { get; protected set; } = false;

        protected RedemptionCatalogItem() { }

        public RedemptionCatalogItem(TenantId tenantId, string productName, int pointsRequired, bool isGlobal = false)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(productName))
                throw new ArgumentException("ProductName cannot be empty.", nameof(productName));
            if (pointsRequired <= 0)
                throw new ArgumentException("PointsRequired must be positive.", nameof(pointsRequired));

            ProductName = productName;
            PointsRequired = pointsRequired;
            IsActive = true;
            ValidFrom = DateTime.UtcNow;
            VoucherExpiryDays = 30;
            IsGlobal = isGlobal;
        }

        public void UpdateDetails(string productName, string? description, string? imageUrl, int pointsRequired,
            int? stockCount, DateTime? validTo, int voucherExpiryDays, bool? isGlobal = null)
        {
            if (!string.IsNullOrWhiteSpace(productName)) ProductName = productName;
            if (pointsRequired > 0) PointsRequired = pointsRequired;
            Description = description;
            ImageUrl = imageUrl;
            StockCount = stockCount;
            ValidTo = validTo;
            if (voucherExpiryDays > 0) VoucherExpiryDays = voucherExpiryDays;
            if (isGlobal.HasValue) IsGlobal = isGlobal.Value;
            UpdateAudit();
        }

        public void Activate() { IsActive = true; UpdateAudit(); }
        public void Deactivate() { IsActive = false; UpdateAudit(); }

        public void DecrementStock()
        {
            if (StockCount.HasValue)
            {
                StockCount = Math.Max(0, StockCount.Value - 1);
                UpdateAudit();
            }
        }

        public void SoftDelete() { MarkAsDeleted(); }

        public bool IsAvailable => IsActive && (StockCount == null || StockCount > 0)
            && DateTime.UtcNow >= ValidFrom
            && (ValidTo == null || DateTime.UtcNow <= ValidTo);
    }

    // Loyalty-B: Redemption Record — tracks a customer's redemption of a catalog item.
    // Status: Pending → Fulfilled / Cancelled / Expired.
    public class RedemptionRecord : BaseEntity, IMustHaveTenant
    {
        public Guid CustomerId { get; protected set; }
        public Guid CatalogItemId { get; protected set; }
        public Guid? VoucherId { get; protected set; }
        public int PointsSpent { get; protected set; }
        public string Status { get; protected set; } = "Pending"; // Pending/Fulfilled/Cancelled/Expired
        public DateTime RedeemedAt { get; protected set; } = DateTime.UtcNow;
        public DateTime? FulfilledAt { get; protected set; }
        public DateTime? CancelledAt { get; protected set; }
        public string? Notes { get; protected set; }
        // CRM-4 (2027-01-01): "Customer" (đổi điểm) or "Campaign" (campaign voucher grant, PointsSpent=0).
        public string Source { get; protected set; } = "Customer";
        public Guid? PromoCampaignId { get; protected set; }

        protected RedemptionRecord() { }

        // CRM-4: internal ctor for the campaign-grant factory (bypasses pointsSpent>0 of the public ctor).
        private RedemptionRecord(TenantId tenantId) : base(tenantId) { }

        public RedemptionRecord(TenantId tenantId, Guid customerId, Guid catalogItemId, int pointsSpent)
            : base(tenantId)
        {
            if (customerId == Guid.Empty) throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            if (catalogItemId == Guid.Empty) throw new ArgumentException("CatalogItemId cannot be empty.", nameof(catalogItemId));
            if (pointsSpent <= 0) throw new ArgumentException("PointsSpent must be positive.", nameof(pointsSpent));

            CustomerId = customerId;
            CatalogItemId = catalogItemId;
            PointsSpent = pointsSpent;
            Status = "Pending";
            RedeemedAt = DateTime.UtcNow;
        }

        /// <summary>
        /// CRM-4: campaign-granted redemption — gift voucher issued by a promo campaign.
        /// PointsSpent=0 (no points deducted), immediately Fulfilled, Source="Campaign".
        /// This is the ONLY path allowed to create a 0-point record — the public ctor stays strict.
        /// </summary>
        public static RedemptionRecord CreateCampaignGrant(TenantId tenantId, Guid customerId, Guid catalogItemId, Guid promoCampaignId)
        {
            if (customerId == Guid.Empty) throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            if (catalogItemId == Guid.Empty) throw new ArgumentException("CatalogItemId cannot be empty.", nameof(catalogItemId));
            if (promoCampaignId == Guid.Empty) throw new ArgumentException("PromoCampaignId cannot be empty.", nameof(promoCampaignId));

            var record = new RedemptionRecord(tenantId)
            {
                CustomerId = customerId,
                CatalogItemId = catalogItemId,
                PointsSpent = 0,
                Source = "Campaign",
                PromoCampaignId = promoCampaignId,
                Status = "Fulfilled",
                FulfilledAt = DateTime.UtcNow,
                RedeemedAt = DateTime.UtcNow,
                Notes = $"Campaign grant: {promoCampaignId}"
            };
            return record;
        }

        public void AssignVoucher(Guid voucherId)
        {
            if (voucherId == Guid.Empty) throw new ArgumentException("VoucherId cannot be empty.");
            VoucherId = voucherId;
            UpdateAudit();
        }

        public void MarkAsFulfilled(string? notes = null)
        {
            Status = "Fulfilled";
            FulfilledAt = DateTime.UtcNow;
            if (!string.IsNullOrEmpty(notes)) Notes = notes;
            UpdateAudit();
        }

        public void MarkAsCancelled(string? notes = null)
        {
            Status = "Cancelled";
            CancelledAt = DateTime.UtcNow;
            if (!string.IsNullOrEmpty(notes)) Notes = notes;
            UpdateAudit();
        }

        public void MarkAsExpired()
        {
            Status = "Expired";
            UpdateAudit();
        }
    }

    // Loyalty-B: Voucher — issued upon redemption, has unique code + QR data.
    // Status: Active → Used / Expired.
    public class Voucher : BaseEntity, IMustHaveTenant
    {
        public Guid RedemptionRecordId { get; protected set; }
        public Guid CustomerId { get; protected set; }
        public string VoucherCode { get; protected set; } = string.Empty; // Unique, human-readable
        public string? QRCodeData { get; protected set; } // Base64 PNG or payload string
        public string Status { get; protected set; } = "Active"; // Active/Used/Expired
        public DateTime IssuedAt { get; protected set; } = DateTime.UtcNow;
        public DateTime? UsedAt { get; protected set; }
        public DateTime ExpiresAt { get; protected set; }

        protected Voucher() { }

        public Voucher(TenantId tenantId, Guid redemptionRecordId, Guid customerId, string voucherCode, DateTime expiresAt)
            : base(tenantId)
        {
            if (redemptionRecordId == Guid.Empty) throw new ArgumentException("RedemptionRecordId cannot be empty.");
            if (customerId == Guid.Empty) throw new ArgumentException("CustomerId cannot be empty.");
            if (string.IsNullOrWhiteSpace(voucherCode)) throw new ArgumentException("VoucherCode cannot be empty.");

            RedemptionRecordId = redemptionRecordId;
            CustomerId = customerId;
            VoucherCode = voucherCode;
            Status = "Active";
            IssuedAt = DateTime.UtcNow;
            ExpiresAt = expiresAt;
        }

        public void SetQRCodeData(string qrCodeData)
        {
            QRCodeData = qrCodeData;
            UpdateAudit();
        }

        public void MarkAsUsed()
        {
            Status = "Used";
            UsedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void MarkAsExpired()
        {
            Status = "Expired";
            UpdateAudit();
        }

        public bool IsValid => Status == "Active" && DateTime.UtcNow <= ExpiresAt;
    }

    // WS-2: Promo Campaign entity — bulk marketing push to segmented customers.
    // Created by admin (Owner/SystemAdmin) with filter criteria + message.
    // Processed async by PromoCampaignJob (HostedService) — Outbox pattern with per-recipient tracking.
    public class PromoCampaign : BaseEntity, IMustHaveTenant
    {
        public string Title { get; protected set; } = string.Empty;
        public string Message { get; protected set; } = string.Empty;
        public string? Url { get; protected set; }                     // Optional deep link (e.g., /rewards)
        public string Status { get; protected set; } = "Pending";      // Pending/Processing/Completed/Failed/Cancelled
        public int TotalRecipients { get; protected set; }
        public int SentCount { get; protected set; }
        public int FailedCount { get; protected set; }
        public DateTime? StartedAt { get; protected set; }
        public DateTime? CompletedAt { get; protected set; }
        public string? SegmentSnapshotJson { get; protected set; }     // Criteria used (audit trail)
        public string? ErrorMessage { get; protected set; }

        // CRM-4 (2027-01-01): campaign reward — granted to each recipient on successful send.
        // RewardType: null/"Points"/"Voucher". Points → LoyaltyRewards.AddPointsAsync.
        // Voucher → campaign-grant RedemptionRecord (Source="Campaign", 0 points) + Voucher
        // issued from RewardCatalogItemId (expiry = item.VoucherExpiryDays).
        public string? RewardType { get; protected set; }
        public int? RewardPoints { get; protected set; }
        public Guid? RewardCatalogItemId { get; protected set; }

        // Internal constructor for EF Core
        protected PromoCampaign() { }

        /// <summary>CRM-4: attach a reward to this campaign. Type "Points" requires points>0;
        /// type "Voucher" requires a RedemptionCatalogItem id. null/empty type clears reward.</summary>
        public void ConfigureReward(string? rewardType, int? rewardPoints, Guid? rewardCatalogItemId)
        {
            if (Status is not "Pending") throw new InvalidOperationException("Reward can only be configured before campaign processing starts.");
            if (string.IsNullOrWhiteSpace(rewardType))
            {
                RewardType = null; RewardPoints = null; RewardCatalogItemId = null;
            }
            else if (rewardType == "Points")
            {
                if (!rewardPoints.HasValue || rewardPoints.Value <= 0) throw new ArgumentOutOfRangeException(nameof(rewardPoints));
                RewardType = "Points"; RewardPoints = rewardPoints.Value; RewardCatalogItemId = null;
            }
            else if (rewardType == "Voucher")
            {
                if (!rewardCatalogItemId.HasValue) throw new ArgumentNullException(nameof(rewardCatalogItemId));
                RewardType = "Voucher"; RewardPoints = null; RewardCatalogItemId = rewardCatalogItemId.Value;
            }
            else
            {
                throw new ArgumentException($"Unknown reward type '{rewardType}'.", nameof(rewardType));
            }
            UpdateAudit();
        }

        public PromoCampaign(TenantId tenantId, string title, string message, string? url,
            int totalRecipients, string? segmentSnapshotJson) : base(tenantId)
        {
            Title = title;
            Message = message;
            Url = url;
            TotalRecipients = totalRecipients;
            SegmentSnapshotJson = segmentSnapshotJson;
            Status = "Pending";
        }

        public void MarkProcessing()
        {
            Status = "Processing";
            StartedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void IncrementSent() { SentCount++; UpdateAudit(); }
        public void IncrementFailed() { FailedCount++; UpdateAudit(); }

        public void MarkCompleted()
        {
            Status = "Completed";
            CompletedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void MarkFailed(string error)
        {
            Status = "Failed";
            ErrorMessage = error;
            CompletedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void MarkCancelled()
        {
            Status = "Cancelled";
            CompletedAt = DateTime.UtcNow;
            UpdateAudit();
        }
    }

    // WS-2: Per-recipient delivery tracking for PromoCampaign.
    // One row per customer targeted by a campaign — tracks Sent/Failed status + error.
    public class PromoCampaignRecipient : BaseEntity, IMustHaveTenant
    {
        public Guid PromoCampaignId { get; protected set; }
        public Guid CustomerId { get; protected set; }
        public string Status { get; protected set; } = "Pending";  // Pending/Sent/Failed
        public DateTime? SentAt { get; protected set; }
        public string? ErrorMessage { get; protected set; }
        // CRM-4: voucher issued to this recipient when the campaign has a Voucher reward.
        public Guid? VoucherId { get; protected set; }

        protected PromoCampaignRecipient() { }

        public PromoCampaignRecipient(TenantId tenantId, Guid promoCampaignId, Guid customerId) : base(tenantId)
        {
            PromoCampaignId = promoCampaignId;
            CustomerId = customerId;
        }

        public void MarkSent()
        {
            Status = "Sent";
            SentAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void MarkFailed(string error)
        {
            Status = "Failed";
            ErrorMessage = error;
            UpdateAudit();
        }

        /// <summary>CRM-4: link the voucher issued as this campaign's reward.</summary>
        public void AttachVoucher(Guid voucherId)
        {
            if (voucherId == Guid.Empty) throw new ArgumentException("VoucherId cannot be empty.", nameof(voucherId));
            VoucherId = voucherId;
            UpdateAudit();
        }
    }

    // Wave 9: Push Subscription Entity for Web Push Notifications
    // Separate table (per user decision) to avoid Domain layer changes
    public class PushSubscription : BaseEntity, IMustHaveTenant
    {
        public Guid PushSubscriptionId { get; protected set; } = Guid.NewGuid();
        public Guid CustomerId { get; protected set; }
        public string SubscriptionJson { get; protected set; } = string.Empty;
        public string? UserAgent { get; protected set; } // Browser/device info
        public bool IsActive { get; protected set; } = true;
        public DateTime? LastUsedAt { get; protected set; }
        public DateTime? ExpiresAt { get; protected set; } // Subscription expiration

        protected PushSubscription() { }

        public PushSubscription(TenantId tenantId, Guid customerId, string subscriptionJson, string? userAgent = null)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(subscriptionJson))
                throw new ArgumentException("Subscription JSON cannot be empty", nameof(subscriptionJson));

            CustomerId = customerId;
            SubscriptionJson = subscriptionJson;
            UserAgent = userAgent;
            LastUsedAt = DateTime.UtcNow;
            // Push subscriptions typically expire after subscription renewal period (e.g., 24 hours)
            ExpiresAt = DateTime.UtcNow.AddDays(1);
        }

        public void UpdateSubscription(string subscriptionJson, string? userAgent = null)
        {
            if (string.IsNullOrWhiteSpace(subscriptionJson))
                throw new ArgumentException("Subscription JSON cannot be empty", nameof(subscriptionJson));

            SubscriptionJson = subscriptionJson;
            UserAgent = userAgent;
            LastUsedAt = DateTime.UtcNow;
            ExpiresAt = DateTime.UtcNow.AddDays(1);
            UpdateAudit();
        }

        public void MarkAsInactive()
        {
            IsActive = false;
            UpdateAudit();
        }

        public void Renew()
        {
            ExpiresAt = DateTime.UtcNow.AddDays(1);
            LastUsedAt = DateTime.UtcNow;
            UpdateAudit();
        }
    }

    public record OrderItemId(Guid Value);

    // OrderItem for Multi-item Order Support
    public class OrderItem : BaseEntity
    {
        public OrderItemId OrderItemId { get; protected set; } = new OrderItemId(Guid.NewGuid());
        public Guid OrderId { get; protected set; }
        public Guid ProductId { get; protected set; }
        public int Quantity { get; protected set; }
        public decimal UnitPrice { get; protected set; }
        public decimal VatRate { get; protected set; } = 0.10m;
        public string? Notes { get; protected set; } // Customizations (size, sugar level, etc.)

        // ✅ FIXED: Add missing properties for UI compatibility
        public string ProductName { get; protected set; } = string.Empty;
        public decimal TotalPrice => TotalAmount; // Alias for UI compatibility

        //  GOLDEN FLOW: Kitchen Status (Operational Only)
        public KitchenStatus KitchenStatus { get; protected set; } = KitchenStatus.Pending;

        //  GOLDEN FLOW: Voice Note Properties (Operational Only)
        public string? ItemNoteText { get; protected set; }
        [Obsolete("Audio storage removed per requirements v1.2 — STT only. TTS reads text at kitchen.")]
        public string? ItemNoteAudioBlob { get; protected set; }

        protected OrderItem() { }

        public OrderItem(TenantId tenantId, Guid orderId, Guid productId, int quantity, decimal unitPrice, string productName = "", decimal vatRate = 0.10m)
            : base(tenantId)
        {
            OrderId = orderId;
            ProductId = productId;
            Quantity = quantity;
            UnitPrice = unitPrice;
            ProductName = productName;
            VatRate = vatRate;
        }

        /// <summary>
        /// DDD Compliant Static Factory Method - Domain-Driven Design
        /// Phase 2.5.4: Unified API Integration - Single Backend Service
        /// Creates a new OrderItem entity with proper domain encapsulation.
        /// RC-7 fix: vatRate parameter snapshots the actual Product.VatRate (TT 152/2025/TT-BTC compliance).
        /// </summary>
        public static OrderItem Create(Guid id, TenantId tenantId, Guid orderId, Guid productId, int quantity, decimal unitPrice, string productName = "", decimal vatRate = 0.10m)
        {
            OrderItem orderItem = new(tenantId, orderId, productId, quantity, unitPrice, productName, vatRate);

            // SINGLE-IDENTITY: Sync both Id (PK) and OrderItemId (business key) to same value.
            Type orderItemType = typeof(OrderItem);
            orderItemType.GetProperty("Id")?.SetValue(orderItem, id);
            orderItemType.GetProperty("OrderItemId")?.SetValue(orderItem, new OrderItemId(id));

            return orderItem;
        }

        // Business methods for order item management
        public void UpdateKitchenStatus(KitchenStatus status)
        {
            KitchenStatus = status;
            UpdateAudit();
        }

        public void UpdateItemNotes(string? noteText, string? noteAudioBlob)
        {
            ItemNoteText = noteText;
            ItemNoteAudioBlob = noteAudioBlob;
            UpdateAudit();
        }

        // Calculated Fields (🛡️ FINANCIAL PROTECTION - DO NOT MUTATE)
        public decimal SubTotal => Quantity * UnitPrice;
        public decimal VatAmount => SubTotal * VatRate;
        public decimal TotalAmount => SubTotal + VatAmount;

        // Navigation Properties
        public Order Order { get; protected set; } = null!;
        public Product Product { get; protected set; } = null!;
    }

    public class Ingredient : BaseEntity
    {
        public IngredientId IngredientId { get; set; } = new IngredientId(Guid.NewGuid());
        public string Name { get; set; } = string.Empty;
        public string Unit { get; set; } = string.Empty;
        public decimal CurrentStock { get; set; }
        public decimal MinStockThreshold { get; set; }
        public decimal PricePerUnit { get; set; }

        // VA-IIE (Sprint B, additive): phân loại nguyên liệu + override ngưỡng variance per-item.
        // ReorderPoint = MinStockThreshold (có sẵn) — KHÔNG thêm field trùng (SRS review #2, approved 2026-10-03).
        public IngredientCategory Category { get; set; } = IngredientCategory.RawMaterial;
        public decimal? VarianceThresholdPercent { get; set; }

        // EF Core constructor for materialization
        protected Ingredient() { }

        // SINGLE-IDENTITY: Align BaseEntity.Id (PK) with IngredientId (business key).
        public Ingredient(TenantId tenantId, string name, string unit, decimal currentStock, decimal minStockThreshold, decimal pricePerUnit,
            IngredientCategory category = IngredientCategory.RawMaterial, decimal? varianceThresholdPercent = null)
            : base(tenantId)
        {
            Id = IngredientId.Value;
            Name = name;
            Unit = unit;
            CurrentStock = currentStock;
            MinStockThreshold = minStockThreshold;
            PricePerUnit = pricePerUnit;
            Category = category;
            VarianceThresholdPercent = varianceThresholdPercent;
        }
    }

    /// <summary>
    /// Recipe header (VA-IIE Sprint B refactor — breaking, approved 2026-10-03):
    /// 1 recipe = 1 sản phẩm, nhiều RecipeLine (ingredient định mức) + versioning.
    /// Migration + backfill TOÀN BỘ (Q1-A): mỗi row flat cũ → Recipe v1 + RecipeLine; kg→g (Q3-C).
    /// </summary>
    public class Recipe : BaseEntity
    {
        public RecipeId RecipeId { get; set; } = new RecipeId(Guid.NewGuid());
        public Guid ProductId { get; set; } // 🛡️ PHASE 3 FIX: Use Guid instead of ProductId

        // VA-IIE: versioning + yield/waste (SRS §7.3)
        public int Version { get; protected set; } = 1;
        public decimal Yield { get; protected set; } = 1m;
        public decimal WasteFactor { get; protected set; }
        public bool IsActive { get; protected set; } = true;
        public DateTime EffectiveFrom { get; protected set; } = DateTime.UtcNow;

        // Navigation properties
        // REMOVED: DataAnnotations violate Domain purity (FAIL-FAST MVP)
        public Product Product { get; set; } = null!;
        public List<RecipeLine> Lines { get; protected set; } = [];

        // EF Core constructor for materialization
        protected Recipe() { }

        // SINGLE-IDENTITY: Align BaseEntity.Id (PK) with RecipeId (business key).
        public Recipe(TenantId tenantId, Guid productId, decimal yield = 1m, decimal wasteFactor = 0m, bool isActive = true, DateTime? effectiveFrom = null)
            : base(tenantId)
        {
            Id = RecipeId.Value;
            ProductId = productId;
            Version = 1;
            Yield = yield;
            WasteFactor = wasteFactor;
            IsActive = isActive;
            EffectiveFrom = effectiveFrom ?? DateTime.UtcNow;
        }

        /// <summary>
        /// VA-IIE: thêm 1 định mức (RecipeLine) vào recipe. Unit = đơn vị cơ sở của ingredient
        /// (NHẤT QUÁN giữa recipe & kiểm kê — Q3-C, approved 2026-10-03).
        /// </summary>
        public RecipeLine AddLine(Guid ingredientId, decimal quantity, string unit)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(unit, nameof(unit));
            var line = new RecipeLine(TenantId, Id, ingredientId, quantity, unit);
            Lines.Add(line);
            UpdateAudit();
            return line;
        }

        /// <summary>
        /// VA-IIE: bật/tắt active cho 1 version recipe (SRS §3.2.3 — chỉ 1 active per product).
        /// </summary>
        public void SetActive(bool isActive)
        {
            IsActive = isActive;
            UpdateAudit();
        }

        /// <summary>
        /// VA-IIE: publish version mới — deactivate version hiện tại, tạo v+1.
        /// Nếu <paramref name="replacementLines"/> null → copy toàn bộ lines hiện tại;
        /// ngược lại dùng lines mới (sửa định lượng — SRS §3.2.3).
        /// </summary>
        public Recipe PublishNewVersion(decimal yield = 1m, decimal wasteFactor = 0m, bool isActive = true,
            IReadOnlyList<(Guid IngredientId, decimal Quantity, string Unit)>? replacementLines = null)
        {
            IsActive = false;
            UpdateAudit();
            var next = new Recipe(TenantId, ProductId, yield, wasteFactor, isActive, DateTime.UtcNow);
            next.Version = Version + 1;
            if (replacementLines is null)
            {
                foreach (RecipeLine line in Lines)
                {
                    next.AddLine(line.IngredientId, line.Quantity, line.Unit);
                }
            }
            else
            {
                foreach ((Guid ingredientId, decimal quantity, string unit) in replacementLines)
                {
                    next.AddLine(ingredientId, quantity, unit);
                }
            }
            return next;
        }
    }

    /// <summary>
    /// RecipeLine (VA-IIE Sprint B): 1 dòng định mức của Recipe — IngredientId + Quantity + Unit.
    /// Single-Identity Pattern: RecipeLineId synced to Id; EF config Ignore()s the VO.
    /// </summary>
    public class RecipeLine : BaseEntity
    {
        public RecipeLineId RecipeLineId { get; set; } = new RecipeLineId(Guid.NewGuid());
        public Guid RecipeId { get; set; } // FK → Recipe.Id (PK)
        public Guid IngredientId { get; set; } // FK → Ingredient.Id (PK)
        public decimal Quantity { get; set; }
        public string Unit { get; set; } = string.Empty;

        // Navigation properties
        public Recipe Recipe { get; set; } = null!;
        public Ingredient Ingredient { get; set; } = null!;

        // EF Core constructor for materialization
        protected RecipeLine() { }

        // SINGLE-IDENTITY: Align BaseEntity.Id (PK) with RecipeLineId (business key).
        public RecipeLine(TenantId tenantId, Guid recipeId, Guid ingredientId, decimal quantity, string unit)
            : base(tenantId)
        {
            Id = RecipeLineId.Value;
            RecipeId = recipeId;
            IngredientId = ingredientId;
            Quantity = quantity;
            Unit = unit;
        }
    }

    public class Inventory : BaseEntity
    {
        public InventoryId InventoryId { get; protected set; } = new InventoryId(Guid.NewGuid());
        public Guid IngredientId { get; protected set; } // PHASE 3 FIX: Use Guid instead of IngredientId
        public decimal Quantity { get; protected set; }
        public DateTime LastUpdated { get; protected set; } = DateTime.UtcNow;

        // Navigation properties
        public Ingredient Ingredient { get; protected set; } = null!;

        protected Inventory() { }

        public Inventory(TenantId tenantId, Guid ingredientId, decimal quantity)
            : base(tenantId)
        {
            IngredientId = ingredientId;
            Quantity = quantity;
            LastUpdated = DateTime.UtcNow;
        }

        // Business methods for inventory management
        public void UpdateQuantity(decimal newQuantity)
        {
            Quantity = newQuantity;
            LastUpdated = DateTime.UtcNow;
            UpdateAudit();
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // VA-IIE (Sprint B) — SHIFT REPORT + VARIANCE + ALERT ENGINE (SRS §6.2)
    // 4 entity mới + 5 enum mới (approved 2026-10-03). Per-tenant SQLite (ShopERP).
    // Single-Identity Pattern 100%: constructor sync Id = BusinessKey.Value; EF Ignore()s the VO.
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>Ca làm việc (Sáng/Trưa/Chiều/Tối/Full) — nguồn chấm công cho HR-Payroll B2.</summary>
    public enum ShiftType
    {
        Morning = 1,   // Sáng
        Midday = 2,    // Trưa
        Afternoon = 3, // Chiều
        Evening = 4,   // Tối
        Full = 5       // Full ngày
    }

    /// <summary>Lifecycle bàn giao ca: Draft → Submitted → Acknowledged → Closed.</summary>
    public enum ShiftStatus
    {
        Draft = 0,
        Submitted = 1,
        Acknowledged = 2,
        Closed = 3
    }

    /// <summary>Loại kiểm kê: đầu ca / cuối ca.</summary>
    public enum CountType
    {
        Opening = 1,
        Closing = 2
    }

    /// <summary>Phân loại nguyên liệu (SRS §4.2).</summary>
    public enum IngredientCategory
    {
        RawMaterial = 1, // Nguyên liệu chính (bột, sữa, đường...)
        Consumable = 2,  // Vật tư tiêu hao (cốc, ống hút, bánh thành phẩm mua ngoài...)
        Supply = 3       // Hàng hóa / vật dụng (không trực tiếp vào sản phẩm)
    }

    /// <summary>Mức độ nghiêm trọng cảnh báo.</summary>
    public enum AlertSeverity
    {
        Warning = 1,
        Critical = 2
    }

    /// <summary>
    /// Ca làm việc + báo cáo cuối ca (mẫu giấy "ĐẦM COFFEE").
    /// StaffUserId (FK → User.Id) thay StaffName string — chuẩn bị HR-Payroll B2 (approved 2026-10-03).
    /// </summary>
    public class Shift : BaseEntity
    {
        public ShiftId ShiftId { get; protected set; } = new ShiftId(Guid.NewGuid());
        public ShiftType ShiftType { get; protected set; }
        public DateTime StartTime { get; protected set; }
        public DateTime? EndTime { get; protected set; }
        public Guid StaffUserId { get; protected set; } // FK → Users (DemoUser).Id
        public Guid? AcknowledgedBy { get; protected set; } // FK → Users (DemoUser).Id
        public DateTime? AcknowledgedAt { get; protected set; }
        public ShiftStatus Status { get; protected set; } = ShiftStatus.Draft;
        public string? HandoverNotes { get; protected set; }
        public decimal? CashCount { get; protected set; }   // tiền mặt thực đếm cuối ca
        public decimal? PosCashTotal { get; protected set; } // tổng tiền POS trong ca

        // Navigation properties
        public VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser StaffUser { get; protected set; } = null!;

        // EF Core constructor for materialization
        protected Shift() { }

        // SINGLE-IDENTITY: Align BaseEntity.Id (PK) with ShiftId (business key).
        public Shift(TenantId tenantId, ShiftType shiftType, Guid staffUserId, DateTime? startTime = null)
            : base(tenantId)
        {
            Id = ShiftId.Value;
            ShiftType = shiftType;
            StaffUserId = staffUserId;
            StartTime = startTime ?? DateTime.UtcNow;
            Status = ShiftStatus.Draft;
        }

        /// <summary>Đóng ca + nộp bàn giao: bắt buộc có EndTime + CashCount + PosCashTotal.</summary>
        public void Submit(string? handoverNotes, decimal cashCount, decimal posCashTotal, DateTime? endTime = null)
        {
            if (Status != ShiftStatus.Draft)
            {
                throw new InvalidOperationException($"Cannot submit shift in status {Status}");
            }
            if (cashCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cashCount), "Cash count cannot be negative");
            }
            EndTime = endTime ?? DateTime.UtcNow;
            if (EndTime < StartTime)
            {
                throw new ArgumentOutOfRangeException(nameof(endTime), "EndTime cannot be before StartTime");
            }
            CashCount = cashCount;
            PosCashTotal = posCashTotal;
            HandoverNotes = handoverNotes;
            Status = ShiftStatus.Submitted;
            UpdateAudit();
        }

        /// <summary>Chủ/Quản lý xác nhận bàn giao ca.</summary>
        public void Acknowledge(Guid acknowledgedBy)
        {
            if (Status != ShiftStatus.Submitted)
            {
                throw new InvalidOperationException($"Cannot acknowledge shift in status {Status}");
            }
            AcknowledgedBy = acknowledgedBy;
            AcknowledgedAt = DateTime.UtcNow;
            Status = ShiftStatus.Acknowledged;
            UpdateAudit();
        }

        /// <summary>Chốt ca sau khi xác nhận.</summary>
        public void Close()
        {
            if (Status != ShiftStatus.Acknowledged)
            {
                throw new InvalidOperationException($"Cannot close shift in status {Status}");
            }
            Status = ShiftStatus.Closed;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Kiểm kê 1 nguyên liệu đầu/cuối ca. Bất biến sau khi Shift Closed (NFR-7 — sửa qua adjustment, Phase 2).
    /// </summary>
    public class InventoryCount : BaseEntity
    {
        public InventoryCountId InventoryCountId { get; protected set; } = new InventoryCountId(Guid.NewGuid());
        public Guid ShiftId { get; protected set; } // FK → Shift.Id (PK)
        public Guid IngredientId { get; protected set; } // FK → Ingredient.Id (PK)
        public CountType CountType { get; protected set; }
        public decimal Quantity { get; protected set; }
        public string Unit { get; protected set; } = string.Empty; // đơn vị cơ sở (g/lon/gói/trái — Q3-C)
        public decimal? MidShiftStockIn { get; protected set; } // nhập thêm trong ca

        // Navigation properties
        public Shift Shift { get; protected set; } = null!;
        public Ingredient Ingredient { get; protected set; } = null!;

        // EF Core constructor for materialization
        protected InventoryCount() { }

        // SINGLE-IDENTITY: Align BaseEntity.Id (PK) with InventoryCountId (business key).
        public InventoryCount(TenantId tenantId, Guid shiftId, Guid ingredientId, CountType countType, decimal quantity, string unit, decimal? midShiftStockIn = null)
            : base(tenantId)
        {
            Id = InventoryCountId.Value;
            ShiftId = shiftId;
            IngredientId = ingredientId;
            CountType = countType;
            Quantity = quantity;
            Unit = unit;
            MidShiftStockIn = midShiftStockIn;
        }

        /// <summary>VA-IIE (P2.1): cập nhật kiểm kê trong ca (Draft/Submitted — chặn sau Closed ở service, NFR-7).</summary>
        public void Update(decimal quantity, string unit, decimal? midShiftStockIn = null)
        {
            Quantity = quantity;
            Unit = unit;
            MidShiftStockIn = midShiftStockIn;
            UpdateAudit();
        }

        /// <summary>VA-IIE (P2.1): nhập thêm trong ca — cộng dồn MidShiftStockIn (SRS §3.1.2).</summary>
        public void AddRestock(decimal quantity)
        {
            MidShiftStockIn = (MidShiftStockIn ?? 0m) + quantity;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Cảnh báo sinh khi đóng ca (10 rules — Phase 2 IAlertEngine). In-app only (SRS §4.3).
    /// </summary>
    public class ShiftAlert : BaseEntity
    {
        public ShiftAlertId ShiftAlertId { get; protected set; } = new ShiftAlertId(Guid.NewGuid());
        public Guid ShiftId { get; protected set; } // FK → Shift.Id (PK)
        public string AlertCode { get; protected set; } = string.Empty; // ING_VARIANCE_HIGH, STOCK_LOW, ...
        public AlertSeverity Severity { get; protected set; }
        public string Message { get; protected set; } = string.Empty;
        public Guid? IngredientId { get; protected set; } // FK → Ingredient.Id (nullable)
        public decimal? VarianceValue { get; protected set; }
        public decimal? VariancePercent { get; protected set; }
        public bool IsResolved { get; protected set; }
        public Guid? ResolvedBy { get; protected set; }
        public DateTime? ResolvedAt { get; protected set; }
        public string? ResolutionNote { get; protected set; }

        // Navigation properties
        public Shift Shift { get; protected set; } = null!;
        public Ingredient? Ingredient { get; protected set; }

        // EF Core constructor for materialization
        protected ShiftAlert() { }

        // SINGLE-IDENTITY: Align BaseEntity.Id (PK) with ShiftAlertId (business key).
        public ShiftAlert(TenantId tenantId, Guid shiftId, string alertCode, AlertSeverity severity, string message,
            Guid? ingredientId = null, decimal? varianceValue = null, decimal? variancePercent = null)
            : base(tenantId)
        {
            Id = ShiftAlertId.Value;
            ShiftId = shiftId;
            AlertCode = alertCode;
            Severity = severity;
            Message = message;
            IngredientId = ingredientId;
            VarianceValue = varianceValue;
            VariancePercent = variancePercent;
        }

        public void Resolve(Guid resolvedBy, string note)
        {
            if (IsResolved)
            {
                throw new InvalidOperationException("Alert is already resolved");
            }
            IsResolved = true;
            ResolvedBy = resolvedBy;
            ResolvedAt = DateTime.UtcNow;
            ResolutionNote = note;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Tiêu hao 1 nguyên liệu trong ca: Theoretical (POS × Recipe) vs Actual (Opening + MidShift − Closing).
    /// Variance = Actual − Theoretical; VariancePercent = Variance / Theoretical × 100 (SRS §3.4).
    /// </summary>
    public class TheoreticalConsumption : BaseEntity
    {
        public TheoreticalConsumptionId TheoreticalConsumptionId { get; protected set; } = new TheoreticalConsumptionId(Guid.NewGuid());
        public Guid ShiftId { get; protected set; } // FK → Shift.Id (PK)
        public Guid IngredientId { get; protected set; } // FK → Ingredient.Id (PK)
        public decimal TheoreticalQuantity { get; protected set; }
        public decimal ActualQuantity { get; protected set; }
        public decimal Variance { get; protected set; }
        public decimal VariancePercent { get; protected set; }

        // Navigation properties
        public Shift Shift { get; protected set; } = null!;
        public Ingredient Ingredient { get; protected set; } = null!;

        // EF Core constructor for materialization
        protected TheoreticalConsumption() { }

        // SINGLE-IDENTITY: Align BaseEntity.Id (PK) with TheoreticalConsumptionId (business key).
        public TheoreticalConsumption(TenantId tenantId, Guid shiftId, Guid ingredientId, decimal theoreticalQuantity, decimal actualQuantity)
            : base(tenantId)
        {
            Id = TheoreticalConsumptionId.Value;
            ShiftId = shiftId;
            IngredientId = ingredientId;
            TheoreticalQuantity = theoreticalQuantity;
            ActualQuantity = actualQuantity;
            Variance = actualQuantity - theoreticalQuantity;
            VariancePercent = theoreticalQuantity == 0m ? 0m : (Variance / theoreticalQuantity) * 100m;
        }
    }

    /// <summary>
    /// VA-IIE Phase 3-4 (2026-10-05): cấu hình per-tenant cho Forecast (SRS §7.5) + bot alert (config-only).
    /// 1 row / tenant (precedent LoyaltyTenantConfig). Per-tenant CHUNG — KHÔNG field per-ingredient
    /// (quyết định user 2026-10-05). Lưu ShopERP SQLite (dữ liệu vận hành per-tenant — SRS §6.4);
    /// PG table tồn tại nhưng empty (pattern Sprint B).
    /// </summary>
    public class VaIIeTenantConfig : BaseEntity
    {
        public VaIIeTenantConfigId VaIIeTenantConfigId { get; protected set; } = new VaIIeTenantConfigId(Guid.NewGuid());

        // Forecast (SRS §7.5): AvgDailyConsumption rolling window + LeadTimeDays + SafetyDays.
        public int AvgDailyConsumptionWindowDays { get; protected set; } = 14;
        public int LeadTimeDays { get; protected set; } = 2;
        public int SafetyDays { get; protected set; } = 1;

        // Bot alert (Phase 4 — config-only, quyết định user 2026-10-05): KHÔNG gọi API thật khi chưa cấu hình.
        // Token/secret hiển thị masked trong UI — không echo vào log/conversation (secrets governance).
        public bool TelegramEnabled { get; protected set; }
        public string? TelegramBotToken { get; protected set; }
        public string? TelegramChatId { get; protected set; }
        public bool ZaloEnabled { get; protected set; }
        public string? ZaloAccessToken { get; protected set; }
        public string? ZaloRecipientId { get; protected set; }

        // EF Core constructor for materialization
        protected VaIIeTenantConfig() { }

        // SINGLE-IDENTITY: Align BaseEntity.Id (PK) with VaIIeTenantConfigId (business key).
        public VaIIeTenantConfig(TenantId tenantId)
            : base(tenantId)
        {
            Id = VaIIeTenantConfigId.Value;
        }

        public void UpdateForecastConfig(int windowDays, int leadTimeDays, int safetyDays)
        {
            if (windowDays < 1)
                throw new ArgumentException("WindowDays phải ≥ 1.", nameof(windowDays));
            if (leadTimeDays < 0)
                throw new ArgumentException("LeadTimeDays không được âm.", nameof(leadTimeDays));
            if (safetyDays < 0)
                throw new ArgumentException("SafetyDays không được âm.", nameof(safetyDays));
            AvgDailyConsumptionWindowDays = windowDays;
            LeadTimeDays = leadTimeDays;
            SafetyDays = safetyDays;
            UpdateAudit();
        }

        public void UpdateNotificationConfig(
            bool telegramEnabled, string? telegramBotToken, string? telegramChatId,
            bool zaloEnabled, string? zaloAccessToken, string? zaloRecipientId)
        {
            TelegramEnabled = telegramEnabled;
            TelegramBotToken = telegramBotToken;
            TelegramChatId = telegramChatId;
            ZaloEnabled = zaloEnabled;
            ZaloAccessToken = zaloAccessToken;
            ZaloRecipientId = zaloRecipientId;
            UpdateAudit();
        }
    }

    public class Order : BaseEntity
    {
        public OrderId OrderId { get; protected set; } = new OrderId(Guid.NewGuid());
        // Customer Information (CRM Integration)
        public Guid? CustomerId { get; protected set; }
        public string? CustomerDeviceId { get; protected set; } // Zero-friction identity fallback

        // ✅ FIXED: Add CustomerInfo property for UI compatibility
        public CustomerInfo? CustomerInfo { get; protected set; }

        // Order Details
        public string OrderType { get; protected set; } = "DINEIN"; // DINEIN, TAKEAWAY, DELIVERY
        public OrderStatusId Status { get; protected set; } = new OrderStatusId("Draft");

        // Voice & Text Commands for KDS
        public string? TextCommand { get; protected set; }
        public string? VoiceCommandUrl { get; protected set; }

        //  GOLDEN FLOW: Voice Note Properties (Operational Only)
        public string? VoiceNoteText { get; protected set; }
        [Obsolete("Audio storage removed per requirements v1.2 — STT only. TTS reads text at kitchen.")]
        public string? VoiceNoteAudioBlob { get; protected set; }

        // GOLDEN FLOW: Kitchen Status (Operational Only)
        public KitchenStatus KitchenStatus { get; protected set; } = KitchenStatus.Pending;

        // Financial Calculations ( 2026 Tax Compliance - DO NOT MUTATE)
        public decimal SubTotal { get; protected set; } = 0;
        public decimal TotalVatAmount { get; protected set; } = 0;
        public decimal ShippingFee { get; protected set; } = 0;
        public decimal DiscountAmount { get; protected set; } = 0;
        public decimal TotalAmount { get; protected set; } = 0;

        // Sprint 7 — Commerce Mode Toggle (additive, nullable except CommerceMode)
        // Snapshot tại creation time — toggle affect future orders only
        public CommerceMode CommerceMode { get; protected set; } = CommerceMode.Marketplace;
        public decimal? CostPrice { get; protected set; }       // Reseller: giá Vạn An mua từ tenant
        public decimal? SellPrice { get; protected set; }       // Reseller: giá Vạn An bán cho customer
        public decimal? PlatformMargin { get; protected set; }  // Reseller: SellPrice - CostPrice
        public decimal? DeliveryFee { get; protected set; }     // Reseller: phí giao hàng Vạn An trả shipper (distinct from ShippingFee)
        public Guid? OwnerTenantId { get; protected set; }      // R2.2: Reseller tenant (issues VAT to customer) — distinct from TenantId (supplier)
        public decimal? PlatformFeeRate { get; protected set; } // Reseller: % margin Vạn An giữ (snapshot từ config)
        public decimal? CommunityFundRate { get; protected set; } // Reseller: % margin vào quỹ cộng đồng (snapshot)

        // VALCN v2.0 Phase 1 — Platform fee amount for Marketplace mode (additive)
        // Set by Phase 2 when ValcnV2_PlatformFee feature flag is ON.
        // Null = legacy/not calculated. Formula: TotalAmount × PlatformFeeRate.
        public decimal? PlatformFeeAmount { get; protected set; }

        // Payment Information
        public string? PaymentMethod { get; protected set; } // CASH, VIETQR, CREDIT_CARD
        public string? PaymentStatus { get; protected set; } = "Pending"; // Pending, Paid, Failed, Refunded
        public string? VietQR_TransactionId { get; protected set; }
        public string? VietQR_Payload { get; protected set; }

        // Timestamps
        public DateTime OrderDate { get; protected set; } = DateTime.UtcNow;
        public DateTime? CompletedAt { get; protected set; }

        // Notes & Metadata
        public string? CustomerNotes { get; protected set; }
        public string? StaffNotes { get; protected set; }
        public string? TrackingCode { get; protected set; } // Social campaign tracking
        public bool IsSyncedToCoreHub { get; protected set; }

        // Wave 5 (approved 2026-07-03): Industry sector override for this order.
        // Nullable — existing orders get NULL, falls back to Tenant.DefaultIndustrySector.
        // Per-order override: if set, takes precedence over Tenant default.
        public IndustrySector? IndustrySector { get; protected set; }

        // TT 71/2024 (2026-10-02, user directive): giao dịch nội bộ HTX — buyer (Customer.OwnerCustomerId)
        // là member tenant active của HTX bán. Set tại CreateOrderAsync (Gateway order creator).
        // Dùng cho định khoản: doanh thu 512/giá vốn 612 (nội bộ) vs 511/611 (bên ngoài) — B02-HTX.
        // Null = tenant bán không phải HTX (không áp dụng).
        public bool? IsInternalToHtx { get; protected set; }

        // TRACK A T2 (2026-12-02, spec §16.10): điểm bán/chi nhánh nơi phát sinh đơn — snapshot tại creation.
        // Nullable pass-through: null ≡ single-outlet tenant (backward compatible — KHÔNG backfill).
        // Prerequisite cho báo cáo thuế đa-tỉnh (join Outlet.ProvinceCode). Multi-outlet inventory/POS/quyền: deferred.
        public Guid? OutletId { get; protected set; }

        /// <summary>TRACK A T2: snapshot OutletId tại order creation (nullable pass-through — null hợp lệ).</summary>
        public void SetOutletId(Guid? outletId)
        {
            OutletId = outletId;
            UpdateAudit();
        }

        // VS1 (venue-slots, approved 2026-12-15): mã chỗ ngồi phát sinh đơn — bàn/phòng/ghế
        // free-form ("B1", "P2", "5"). Nullable pass-through — null hợp lệ (đơn takeaway/online).
        // Free-form vì QR `?table=` cũ + slot chưa đăng ký vẫn phải chấp nhận (D1 task card).
        // Registry VenueSlot (VS2) KHÔNG FK vào đây — match theo Code khi derive status board.
        public const int SlotCodeMaxLength = 32;
        public string? SlotCode { get; protected set; }

        /// <summary>VS1: gán mã chỗ ngồi — trim + uppercase, null/empty → null, max 32.</summary>
        public void SetSlotCode(string? slotCode)
        {
            if (string.IsNullOrWhiteSpace(slotCode))
            {
                SlotCode = null;
                UpdateAudit();
                return;
            }
            var normalized = slotCode.Trim().ToUpperInvariant();
            if (normalized.Length > SlotCodeMaxLength)
                throw new ArgumentException($"SlotCode too long (max {SlotCodeMaxLength}).", nameof(slotCode));
            SlotCode = normalized;
            UpdateAudit();
        }

        /// <summary>TT 71 (2026-10-02): đánh dấu giao dịch nội bộ HTX (service — Gateway order creator).</summary>
        public void SetHtxInternalFlag(bool isInternal)
        {
            IsInternalToHtx = isInternal;
            UpdateAudit();
        }

        // PA-10 (2026-12-08): số biên lai local của cell "RC-<cellcode>-<seq>" — cấp tại
        // payment-confirmation trong CÙNG transaction với order update (gap-free). Nullable —
        // orders trên central (không chạy cell) giữ null. Central ingest mirror số này lên PG
        // để reconcile map receipt↔voucher sau heal.
        public string? LocalReceiptNumber { get; protected set; }

        /// <summary>PA-10: gán số biên lai local (1 lần — đã có số thì bỏ qua, idempotent).</summary>
        public void AssignLocalReceiptNumber(string receiptNumber)
        {
            if (string.IsNullOrWhiteSpace(receiptNumber))
                throw new ArgumentException("Receipt number is required.", nameof(receiptNumber));
            if (LocalReceiptNumber == receiptNumber)
                return;
            if (LocalReceiptNumber != null)
                throw new InvalidOperationException($"Order already has receipt number {LocalReceiptNumber} — cannot reassign to {receiptNumber}.");
            LocalReceiptNumber = receiptNumber;
            UpdateAudit();
        }

        // PR2D (VanAn Priority service fee): snapshot phụ thu tại checkout — additive,
        // nullable. Null = đơn không có phí ưu tiên (flag OFF / khách không opt-in /
        // tenant chưa config) → totals giữ byte-identical với legacy path.
        // PriorityServiceFee là surcharge VAT-inclusive (đã nằm trong TotalAmount):
        // accounting tách -FEE (net = fee/1.1) + -FEE-VAT (3331) khi generate entries.
        public decimal? PriorityServiceFee { get; protected set; }
        public int? PriorityServiceFeeConfigVersion { get; protected set; }

        /// <summary>PR2D: session priority gắn với đơn (nullable — khách opt-in qua session QR).</summary>
        public Guid? PrioritySessionId { get; protected set; }

        /// <summary>
        /// PR-C (VIP ops flow): gắn order vào priority session ĐỘC LẬP với fee — trước PR-C
        /// link chỉ persist khi fee áp (trong ApplyPriorityServiceFee), khiến order của khách
        /// VIP không link được nếu fee không áp (config thiếu/flag off) → inbox không tracking
        /// được. Idempotent: cùng session → no-op; session khác → error (không bao giờ ghi đè).
        /// </summary>
        public void LinkPrioritySession(Guid sessionId)
        {
            if (sessionId == Guid.Empty)
                throw new ArgumentException("SessionId cannot be empty.", nameof(sessionId));
            if (PrioritySessionId == sessionId)
                return;
            if (PrioritySessionId is not null)
                throw new InvalidOperationException("Order already linked to another priority session.");
            PrioritySessionId = sessionId;
            UpdateAudit();
        }

        /// <summary>
        /// PR2D: áp phụ thu priority — snapshot-only, KHÔNG recalc item lines.
        /// Idempotent-guard: gọi 2 lần → InvalidOperationException (fee đã snapshot).
        /// feeAmount là VAT-inclusive và được cộng thẳng vào TotalAmount.
        /// </summary>
        public void ApplyPriorityServiceFee(decimal feeAmount, int configVersion, Guid? sessionId)
        {
            if (feeAmount < 0m)
                throw new ArgumentException("Fee amount cannot be negative.", nameof(feeAmount));
            if (configVersion < 1)
                throw new ArgumentException("ConfigVersion must be ≥ 1.", nameof(configVersion));
            if (PriorityServiceFee.HasValue)
                throw new InvalidOperationException(
                    $"Priority service fee already applied ({PriorityServiceFee}) — cannot re-apply.");
            PriorityServiceFee = feeAmount;
            PriorityServiceFeeConfigVersion = configVersion;
            PrioritySessionId = sessionId;
            TotalAmount += feeAmount;
            UpdateAudit();
        }

        // Navigation Properties
        public Customer? Customer { get; protected set; }
        public virtual ICollection<OrderItem> Items { get; protected set; } = new List<OrderItem>();

        // Calculated Methods (🛡️ FINANCIAL PROTECTION - DO NOT MUTATE)
        public void CalculateTotals()
        {
            // Calculate SubTotal from all items
            SubTotal = Items.Sum(item => item.SubTotal);

            // If there's a discount, distribute it proportionally across items
            if (DiscountAmount > 0 && SubTotal > 0)
            {
                // Calculate TotalVatAmount on discounted amounts
                TotalVatAmount = Items.Sum(item =>
                {
                    // Proportionally distribute discount to this item
                    decimal itemDiscountProportion = item.SubTotal / SubTotal * DiscountAmount;
                    decimal discountedItemAmount = item.SubTotal - itemDiscountProportion;
                    return discountedItemAmount * item.VatRate;
                });
            }
            else
            {
                // No discount, calculate VAT on full amounts
                TotalVatAmount = Items.Sum(item => item.VatAmount);
            }

            // Calculate final TotalAmount
            TotalAmount = SubTotal + TotalVatAmount + ShippingFee - DiscountAmount;
        }

        // Additional properties needed by services
        public decimal TotalPrice => TotalAmount; // Alias for compatibility
        public string? DeliveryAddress { get; protected set; }
        public string? Notes { get; protected set; }
        public DateTime? LastSyncedAt { get; protected set; }

        protected Order() { }

        public Order(TenantId tenantId, Guid? customerId, decimal totalAmount)
            : base(tenantId)
        {
            CustomerId = customerId;
            TotalAmount = totalAmount;
            OrderDate = DateTime.UtcNow;
        }

        /// <summary>
        /// DDD Compliant Static Factory Method - Domain-Driven Design
        /// Phase 2.5.4: Unified API Integration - Single Backend Service
        /// Creates a new Order entity with proper domain encapsulation
        /// </summary>
        public static Order Create(Guid id, TenantId tenantId, Guid? customerId, List<OrderItem> items)
        {
            Order order = new(tenantId, customerId, 0);

            // Use internal access to set protected properties
            Type orderType = typeof(Order);

            // Set Id
            System.Reflection.PropertyInfo? idProperty = orderType.GetProperty("Id");
            idProperty?.SetValue(order, id);

            // Sync OrderId domain value object to PK Id (single identity — UUIDv7 refactor)
            System.Reflection.PropertyInfo? orderIdProperty = orderType.GetProperty("OrderId");
            orderIdProperty?.SetValue(order, new OrderId(id));

            // Set Status to Pending
            System.Reflection.PropertyInfo? statusProperty = orderType.GetProperty("Status");
            statusProperty?.SetValue(order, OrderStatusId.Pending);

            // Set Items collection
            System.Reflection.PropertyInfo? itemsProperty = orderType.GetProperty("Items");
            itemsProperty?.SetValue(order, items);

            // Calculate totals using domain method
            order.CalculateTotals();

            return order;
        }

        // Business methods for order management
        public void UpdateOrderStatus(OrderStatusId status)
        {
            Status = status;
            UpdateAudit();
        }

        /// <summary>
        /// Sprint 7 — Set Reseller pricing snapshot at order creation time.
        /// Called by OrderService when CommerceMode resolves to Reseller.
        /// All fields snapshot — không thay đổi khi toggle/cost price update sau.
        /// R2.2: ownerTenantId — Reseller tenant who issues VAT to customer (distinct from TenantId=supplier).
        /// </summary>
        public void SetResellerPricing(
            decimal costPrice,
            decimal sellPrice,
            decimal platformMargin,
            decimal deliveryFee,
            decimal platformFeeRate,
            decimal communityFundRate,
            Guid? ownerTenantId = null)
        {
            if (costPrice < 0) throw new ArgumentOutOfRangeException(nameof(costPrice), "CostPrice cannot be negative");
            if (sellPrice < 0) throw new ArgumentOutOfRangeException(nameof(sellPrice), "SellPrice cannot be negative");
            if (deliveryFee < 0) throw new ArgumentOutOfRangeException(nameof(deliveryFee), "DeliveryFee cannot be negative");
            if (platformFeeRate < 0 || platformFeeRate > 1) throw new ArgumentOutOfRangeException(nameof(platformFeeRate), "PlatformFeeRate must be 0-1");
            if (communityFundRate < 0 || communityFundRate > 1) throw new ArgumentOutOfRangeException(nameof(communityFundRate), "CommunityFundRate must be 0-1");
            if (ownerTenantId.HasValue && ownerTenantId.Value == Guid.Empty)
                throw new ArgumentException("OwnerTenantId cannot be Guid.Empty.", nameof(ownerTenantId));

            CommerceMode = CommerceMode.Reseller;
            CostPrice = costPrice;
            SellPrice = sellPrice;
            PlatformMargin = platformMargin;
            DeliveryFee = deliveryFee;
            PlatformFeeRate = platformFeeRate;
            CommunityFundRate = communityFundRate;
            OwnerTenantId = ownerTenantId;
        }

        /// <summary>
        /// VALCN v2.0 Phase 2 — Set PlatformFee snapshot for Marketplace orders (feature-flagged).
        /// Unlike SetResellerPricing, does NOT change CommerceMode (stays Marketplace) and only sets
        /// PlatformFeeRate + PlatformFeeAmount. Called by OrderService.SnapshotCommerceModeAsync when
        /// ValcnV2_PlatformFee feature flag is ON.
        /// </summary>
        public void SetMarketplacePlatformFee(decimal platformFeeRate)
        {
            if (platformFeeRate < 0 || platformFeeRate > 1)
                throw new ArgumentOutOfRangeException(nameof(platformFeeRate), "PlatformFeeRate must be 0-1");

            // CommerceMode stays Marketplace — only set fee fields
            PlatformFeeRate = platformFeeRate;
            PlatformFeeAmount = TotalAmount * platformFeeRate;
            UpdateAudit();
        }

        public void UpdateOrderDetails(OrderStatusId status, DateTime orderDate, string? deliveryAddress, string? notes)
        {
            Status = status;
            OrderDate = orderDate;
            DeliveryAddress = deliveryAddress;
            Notes = notes;
            UpdateAudit();
        }

        public void UpdateKitchenStatus(KitchenStatus status)
        {
            KitchenStatus = status;
            UpdateAudit();
        }

        public void MarkAsCompleted()
        {
            CompletedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        // CC-S1-T2 (v1.3): F2 fix — Sprint 0 created ShipperId/DeliveryLat/DeliveryLng fields
        // but no domain methods to set them. These methods are called by CommunityOrderService.AcceptOrderAsync.
        public void AssignShipper(Guid shipperId)
        {
            if (shipperId == Guid.Empty)
                throw new ArgumentException("ShipperId cannot be empty.", nameof(shipperId));
            ShipperId = shipperId;
            UpdateAudit();
        }

        public void SetDeliveryLocation(double lat, double lng)
        {
            DeliveryLat = lat;
            DeliveryLng = lng;
            UpdateAudit();
        }

        // CC-S4 fix: Sprint 0 created SalesmanId/ReferralCode/ReferralProductId fields but no domain
        // method to set them (same gap as ShipperId/DeliveryLat/DeliveryLng above). Called by
        // OrderService.CreateOrderFromCommandAsync when checkout carries a composite referral code
        // "{salesmanCode}|{productShortCode}" — resolved to (salesmanId, productId) by the Gateway.
        // SalesReferral commission is created from these fields when the order completes.
        public void SetSalesmanReferral(Guid salesmanId, Guid referralProductId, string referralCode)
        {
            if (salesmanId == Guid.Empty)
                throw new ArgumentException("SalesmanId cannot be empty.", nameof(salesmanId));
            if (referralProductId == Guid.Empty)
                throw new ArgumentException("ReferralProductId cannot be empty.", nameof(referralProductId));
            SalesmanId = salesmanId;
            ReferralProductId = referralProductId;
            ReferralCode = referralCode;
            UpdateAudit();
        }

        /// <summary>
        /// CC-S5 (Sprint 5): F2 fix — Sprint 0 created CodAmount/CodCollectedAt fields but no domain method.
        /// Called by WalletService.ConfirmCodAsync when shipper confirms COD collection.
        /// Idempotency guard: throws if CodCollectedAt already set.
        /// Settlement Batch-2 (TC-06, Q3 approved 2026-09-22): collecting the money IS the payment
        /// event (TT 152 cash-basis — doanh thu ghi nhận theo thực thu), so this also marks the
        /// order Paid ("COD" or "EXTERNAL") and triggers accounting downstream.
        /// </summary>
        public void MarkCodCollected(decimal codAmount, string paymentMethod = "COD", string? transactionId = null)
        {
            if (codAmount < 0)
                throw new ArgumentOutOfRangeException(nameof(codAmount), "CodAmount cannot be negative.");
            if (CodCollectedAt != null)
                throw new InvalidOperationException($"Order {Id} COD already collected. Idempotency guard.");
            if (PaymentStatus == "Paid")
                throw new InvalidOperationException($"Order {Id} payment already confirmed via {PaymentMethod}. Idempotency guard.");
            CodAmount = codAmount;
            CodCollectedAt = DateTime.UtcNow;
            PaymentStatus = "Paid";
            PaymentMethod = paymentMethod;
            if (!string.IsNullOrWhiteSpace(transactionId))
                VietQR_TransactionId = transactionId;
            UpdateAudit();
        }

        public void MarkAsSynced()
        {
            LastSyncedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void SetCustomerDeviceId(string deviceFingerprint)
        {
            CustomerDeviceId = deviceFingerprint;
            UpdateAudit();
        }

        /// <summary>
        /// Bucket A: Attach guest customer info to order (approved 2026-07-07).
        /// CustomerInfo value object is persisted via EF Core OwnsOne.
        /// </summary>
        public void SetCustomerInfo(CustomerInfo info)
        {
            CustomerInfo = info;
            UpdateAudit();
        }

        /// <summary>
        /// Issue 4: Set customer notes for this order (e.g. "ít đá", "giao trước 12h").
        /// Saved to Order.CustomerNotes column. Called during checkout from KhachLink cart note input.
        /// </summary>
        public void SetCustomerNotes(string? notes)
        {
            CustomerNotes = notes;
            UpdateAudit();
        }

        /// <summary>
        /// CC-S1: Set order type (DINEIN, TAKEAWAY, DELIVERY). Called during checkout
        /// when customer selects delivery vs dine-in vs takeaway. Validates against
        /// allowed values — throws on invalid to prevent bad data entering the system.
        /// Also sets delivery address/lat/lng/shipping fee when OrderType=DELIVERY.
        /// </summary>
        public void SetOrderType(string? orderType, string? deliveryAddress = null, double? deliveryLat = null, double? deliveryLng = null, decimal shippingFee = 0)
        {
            if (string.IsNullOrWhiteSpace(orderType))
                return; // null/empty = keep default DINEIN

            var normalized = orderType.Trim().ToUpperInvariant();
            var allowed = new[] { "DINEIN", "TAKEAWAY", "DELIVERY" };
            if (!allowed.Contains(normalized))
                throw new ArgumentException($"Invalid OrderType '{orderType}'. Allowed: {string.Join(", ", allowed)}", nameof(orderType));

            OrderType = normalized;

            if (normalized == "DELIVERY")
            {
                if (!string.IsNullOrWhiteSpace(deliveryAddress))
                    DeliveryAddress = deliveryAddress;
                if (deliveryLat.HasValue && deliveryLng.HasValue)
                    SetDeliveryLocation(deliveryLat.Value, deliveryLng.Value);
                if (shippingFee > 0)
                    ShippingFee = shippingFee;
            }

            UpdateAudit();
        }

        /// <summary>
        /// Set social campaign tracking code for conversion attribution.
        /// Called during checkout when customer came from /c/{trackingCode} campaign link.
        /// </summary>
        public void SetTrackingCode(string? trackingCode)
        {
            TrackingCode = trackingCode;
            UpdateAudit();
        }

        /// <summary>
        /// Wave 5: Set per-order industry sector override (TT 152 S2a/S2b).
        /// If set, takes precedence over Tenant.DefaultIndustrySector when generating accounting entries.
        /// </summary>
        public void SetIndustrySector(IndustrySector? sector)
        {
            IndustrySector = sector;
            UpdateAudit();
        }

        public void UpdateVoiceNotes(string? voiceNoteText, string? voiceNoteAudioBlob)
        {
            VoiceNoteText = voiceNoteText;
            VoiceNoteAudioBlob = voiceNoteAudioBlob;
            UpdateAudit();
        }

        /// <summary>
        /// Sprint B: Confirm payment — marks order as Paid and records transaction.
        /// Accounting entries MUST only be generated AFTER this is called.
        /// TT 152/2025/TT-BTC: doanh thu ghi nhận theo thực thu (cash-basis).
        /// </summary>
        public void ConfirmPayment(string transactionId, string paymentMethod = "VIETQR")
        {
            if (PaymentStatus == "Paid")
                throw new InvalidOperationException($"Order {Id} payment already confirmed. Idempotency guard.");

            PaymentStatus = "Paid";
            PaymentMethod = paymentMethod;
            VietQR_TransactionId = transactionId;
            UpdateAudit();
        }

        // ============================================================
        // Community Commerce Sprint 0 — 8 new nullable fields (v1.1: +ReferralProductId)
        // Backward compatible: existing orders get NULL. Used by Sprint 1-6.
        // ============================================================
        public Guid? ShipperId { get; protected set; }
        public Guid? SalesmanId { get; protected set; }
        public string? ReferralCode { get; protected set; } // composite "{salesmanCode}|{productShortCode}" (v1.1)
        public Guid? ReferralProductId { get; protected set; } // v1.1 NEW — product salesman chọn giới thiệu
        public double? DeliveryLat { get; protected set; }
        public double? DeliveryLng { get; protected set; }
        public decimal? CodAmount { get; protected set; }
        public DateTime? CodCollectedAt { get; protected set; }

        /// <summary>
        /// Issue #195 (approved Q3, 2026-10-19): nguồn tạo đơn — "pos" | "checkout" | "booking".
        /// Nullable additive — đơn legacy = NULL. Dùng để resolve OrderFlowProfile theo nguồn
        /// (VD: đơn từ booking chỉ cần Thanh toán + Hoàn thành).
        /// </summary>
        public string? SourceType { get; protected set; }

        /// <summary>Issue #195: set nguồn tạo đơn tại creation time. Whitelist chặt — giá trị lạ → throw.</summary>
        public void SetSourceType(string? sourceType)
        {
            if (string.IsNullOrWhiteSpace(sourceType)) return;
            var normalized = sourceType.Trim().ToLowerInvariant();
            var allowed = new[] { "pos", "checkout", "booking" };
            if (!allowed.Contains(normalized))
                throw new ArgumentException($"Invalid SourceType '{sourceType}'. Allowed: {string.Join(", ", allowed)}", nameof(sourceType));
            SourceType = normalized;
            UpdateAudit();
        }

        /// <summary>
        /// Issue #195 follow-up (2026-10-29, user directive): cọc booking đã thu (snapshot tại order
        /// tạo) — khi "Thanh toán" cuối, số tiền còn lại = Total − DepositPaidAmount; UI hiển thị đúng.
        /// Additive, mặc định 0 (đơn thường/booking không cọc) — backward compatible 100%.
        /// </summary>
        public decimal DepositPaidAmount { get; protected set; }

        public void SetDepositPaidAmount(decimal amount)
        {
            if (amount < 0)
                throw new ArgumentException("DepositPaidAmount cannot be negative.", nameof(amount));
            DepositPaidAmount = amount;
            UpdateAudit();
        }

        /// <summary>
        /// BREAKFAST COMBO MVP (SRS_Breakfast_Combo_MVP_v1.0 — BC1, Gate 5 approved):
        /// đơn được thanh toán bằng lượt combo trả trước — trỏ về CustomerCombo đã trừ suất.
        /// Nullable additive — đơn thường = NULL. SQLite-only cột (PG Ignore trong
        /// VanAnDbContext cho tới khi cần reporting cross-shop).
        /// </summary>
        public Guid? PaidByComboId { get; protected set; }

        public void SetPaidByCombo(Guid customerComboId)
        {
            if (customerComboId == Guid.Empty)
                throw new ArgumentException("PaidByComboId cannot be empty.", nameof(customerComboId));
            PaidByComboId = customerComboId;
            UpdateAudit();
        }
    }

    // ====================== ORDER FLOW CONFIG + STATUS HISTORY (Issue #195, 2026-10-19) ======================
    // Approved (Gate 5 — Q1/Q2/Q3 chốt): trạng thái/hành động đơn cấu hình được theo scope
    // system → tenant → category. PG-only (Gateway source of truth — pattern FeaturedProduct);
    // ShopERP đọc qua Gateway tenant API (OrderFlowService + cache), KHÔNG query trực tiếp.
    // OrderStatusHistory tồn tại CẢ PG và ShopERP SQLite — ghi ở scope thực thi transition.

    /// <summary>Scope áp dụng của flow profile — append-only, giá trị lưu DB.</summary>
    public enum OrderFlowScope
    {
        System = 1,   // default toàn hệ thống (TenantId = Guid.Empty)
        Tenant = 2,   // riêng từng tenant
        Category = 3  // theo nhóm sản phẩm — định nghĩa trước, resolution deferred
    }

    /// <summary>
    /// Profile luồng trạng thái đơn — tập step + transitions thay cho map hardcode
    /// trong OrderWorkflowService. SourceType: null = mọi nguồn đơn; "booking" =
    /// chỉ đơn từ booking (SRS 0.2 — chỉ cần Thanh toán + Hoàn thành).
    /// Resolution: (tenant + sourceType) → (tenant, null) → (system + sourceType) → (system, null) → hardcode fallback.
    /// </summary>
    public class OrderFlowProfile : BaseEntity
    {
        public OrderFlowProfileId OrderFlowProfileId { get; protected set; } = new OrderFlowProfileId(Guid.NewGuid());
        public OrderFlowScope Scope { get; protected set; }
        public string? SourceType { get; protected set; }
        public string? CategoryKey { get; protected set; }
        public string Name { get; protected set; } = string.Empty;
        public bool IsActive { get; protected set; }
        public virtual ICollection<OrderFlowStep> Steps { get; protected set; } = new List<OrderFlowStep>();

        protected OrderFlowProfile() { }

        public OrderFlowProfile(TenantId tenantId, OrderFlowScope scope, string name, string? sourceType = null, string? categoryKey = null)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Name cannot be empty.", nameof(name));
            if (scope == OrderFlowScope.Tenant && tenantId.Value == Guid.Empty)
                throw new ArgumentException("Tenant scope requires a real TenantId.", nameof(tenantId));
            // SINGLE-IDENTITY: align PK với business key.
            Id = OrderFlowProfileId.Value;
            Scope = scope;
            Name = name.Trim();
            SourceType = string.IsNullOrWhiteSpace(sourceType) ? null : sourceType.Trim().ToLowerInvariant();
            CategoryKey = categoryKey;
            IsActive = true;
        }

        public void UpdateDetails(string name, string? sourceType, string? categoryKey)
        {
            if (!string.IsNullOrWhiteSpace(name)) Name = name.Trim();
            SourceType = string.IsNullOrWhiteSpace(sourceType) ? null : sourceType.Trim().ToLowerInvariant();
            CategoryKey = categoryKey;
            UpdateAudit();
        }

        public void Activate() { IsActive = true; UpdateAudit(); }
        public void Deactivate() { IsActive = false; UpdateAudit(); }
    }

    /// <summary>
    /// Một bước (trạng thái) trong OrderFlowProfile. AllowedNextCodes = danh sách
    /// code step tiếp theo hợp lệ (= "hành động" khả dụng trên UI).
    /// </summary>
    public class OrderFlowStep : BaseEntity
    {
        public OrderFlowStepId OrderFlowStepId { get; protected set; } = new OrderFlowStepId(Guid.NewGuid());
        public Guid ProfileId { get; protected set; }
        public string Code { get; protected set; } = string.Empty;
        public string DisplayName { get; protected set; } = string.Empty;
        public int SortOrder { get; protected set; }
        public bool IsTerminal { get; protected set; }
        public List<string> AllowedNextCodes { get; protected set; } = new();

        protected OrderFlowStep() { }

        public OrderFlowStep(TenantId tenantId, Guid profileId, string code, string displayName, int sortOrder, bool isTerminal = false, IEnumerable<string>? allowedNextCodes = null)
            : base(tenantId)
        {
            if (profileId == Guid.Empty) throw new ArgumentException("ProfileId cannot be empty.", nameof(profileId));
            if (string.IsNullOrWhiteSpace(code)) throw new ArgumentException("Code cannot be empty.", nameof(code));
            if (string.IsNullOrWhiteSpace(displayName)) throw new ArgumentException("DisplayName cannot be empty.", nameof(displayName));
            // SINGLE-IDENTITY: align PK với business key.
            Id = OrderFlowStepId.Value;
            ProfileId = profileId;
            Code = code.Trim().ToLowerInvariant();
            DisplayName = displayName.Trim();
            SortOrder = sortOrder;
            IsTerminal = isTerminal;
            AllowedNextCodes = allowedNextCodes?.Select(c => c.Trim().ToLowerInvariant()).Where(c => c.Length > 0).ToList() ?? new();
        }

        public void Update(string displayName, int sortOrder, bool isTerminal, IEnumerable<string>? allowedNextCodes)
        {
            if (!string.IsNullOrWhiteSpace(displayName)) DisplayName = displayName.Trim();
            SortOrder = sortOrder;
            IsTerminal = isTerminal;
            if (allowedNextCodes != null)
                AllowedNextCodes = allowedNextCodes.Select(c => c.Trim().ToLowerInvariant()).Where(c => c.Length > 0).ToList();
            UpdateAudit();
        }
    }

    /// <summary>
    /// Lịch sử chuyển trạng thái đơn (append-only — audit, không update/xóa).
    /// Ghi tại scope thực thi transition: ShopERP (SQLite) khi transition ở POS/kitchen/UI;
    /// Gateway (PG) khi sync status từ NATS. Timeline UI đọc bảng này (Q2 approved).
    /// FromStatus = "" nghĩa là bản ghi tạo đơn. ChangedAt = CreatedAt (BaseEntity).
    /// </summary>
    public class OrderStatusHistory : BaseEntity
    {
        public OrderStatusHistoryId OrderStatusHistoryId { get; protected set; } = new OrderStatusHistoryId(Guid.NewGuid());
        public Guid OrderId { get; protected set; }
        public string FromStatus { get; protected set; } = string.Empty;
        public string ToStatus { get; protected set; } = string.Empty;
        public string? ChangedBy { get; protected set; }
        public string? Reason { get; protected set; }

        protected OrderStatusHistory() { }

        public OrderStatusHistory(TenantId tenantId, Guid orderId, string fromStatus, string toStatus, string? changedBy = null, string? reason = null)
            : base(tenantId)
        {
            if (orderId == Guid.Empty) throw new ArgumentException("OrderId cannot be empty.", nameof(orderId));
            if (string.IsNullOrWhiteSpace(toStatus)) throw new ArgumentException("ToStatus cannot be empty.", nameof(toStatus));
            // SINGLE-IDENTITY: align PK với business key.
            Id = OrderStatusHistoryId.Value;
            OrderId = orderId;
            FromStatus = fromStatus ?? string.Empty;
            ToStatus = toStatus;
            ChangedBy = changedBy;
            Reason = reason;
        }
    }

    // Demo User cho ShopERP với Multi-tenancy
    [Obsolete("Use VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser instead.")]
    public class DemoUser : BaseEntity
    {
        public string Username { get; set; } = string.Empty;
        public string PasswordHash { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string? Email { get; set; }
        public UserRole Role { get; set; } = UserRole.Staff;
        public bool IsActive { get; set; } = true;

        // EF Core constructor for materialization
        protected DemoUser() { }
    }

    /// <summary>
    /// User-Tenant mapping entity — Cross-tenant entity (không kế thừa BaseEntity để tránh query filter)
    /// Domain Purity: NO EF Core, NO DataAnnotations
    /// </summary>
    [Obsolete("Use VanAn.Shared.Domain.Aggregates.UserAggregate.UserTenant instead.")]
    public class UserTenant
    {
        public Guid Id { get; protected set; } = Guid.NewGuid();

        // Reference to User (DemoUser)
        public Guid UserId { get; protected set; }

        // Reference to Tenant — cross-tenant entity nên dùng Guid thay vì TenantId strongly-typed
        public Guid TenantId { get; protected set; }

        // Role within this tenant (có thể khác với global role)
        public string Role { get; protected set; } = string.Empty;

        // Assignment timestamp
        public DateTime AssignedAt { get; protected set; } = DateTime.UtcNow;

        // Soft delete flag
        public bool IsActive { get; protected set; } = true;

        // EF Core constructor
        protected UserTenant() { }

        public UserTenant(Guid userId, Guid tenantId, string role)
        {
            if (userId == Guid.Empty) throw new ArgumentException("UserId cannot be empty", nameof(userId));
            if (tenantId == Guid.Empty) throw new ArgumentException("TenantId cannot be empty", nameof(tenantId));
            if (string.IsNullOrWhiteSpace(role)) throw new ArgumentException("Role cannot be empty", nameof(role));

            UserId = userId;
            TenantId = tenantId;
            Role = role;
            AssignedAt = DateTime.UtcNow;
            IsActive = true;
        }

        public void Deactivate()
        {
            IsActive = false;
        }

        public void Reactivate()
        {
            IsActive = true;
        }

        public void ChangeRole(string newRole)
        {
            if (string.IsNullOrWhiteSpace(newRole)) throw new ArgumentException("Role cannot be empty", nameof(newRole));
            Role = newRole;
        }
    }

    // Legacy record types cho compatibility - sẽ được migrate
    public record ProductLegacy
    {
        public required ProductId Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public string NameEn { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string DescriptionEn { get; init; } = string.Empty;
        public decimal Price { get; init; }
        public string Category { get; init; } = string.Empty;
        public bool IsAvailable { get; init; } = true;
        public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    }

    public record IngredientLegacy
    {
        public required IngredientId Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public string Unit { get; init; } = string.Empty; // g, ml, cái, v.v.
        public decimal CostPerUnit { get; init; }
        public bool IsActive { get; init; } = true;
        public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    }

    public record RecipeItem
    {
        public required IngredientId IngredientId { get; init; }
        public decimal Quantity { get; init; } // Số lượng định mức
    }

    public record RecipeLegacy
    {
        public required RecipeId Id { get; init; }
        public required ProductId ProductId { get; init; }
        public string Name { get; init; } = string.Empty;
        public IReadOnlyList<RecipeItem> Items { get; init; } = Array.Empty<RecipeItem>();
        public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; init; } = DateTime.UtcNow;
    }

    public record OrderLegacy
    {
        public required OrderId Id { get; init; }
        public required ProductId ProductId { get; init; }
        public int Quantity { get; init; }
        public decimal TotalPrice { get; init; }
        public DateTime OrderDate { get; init; } = DateTime.UtcNow;
        public string Status { get; init; } = "Pending"; // Pending, Completed, Cancelled
        public string? CustomerDeviceId { get; init; } // Zero-friction identity
        public string? CustomerShadowAccountId { get; init; } // Anonymous identity protection
        public bool ShouldPromptUpgrade { get; init; } // UI signal for loyalty upgrade

        // Workflow properties
        public OrderStatusId CurrentStatusId { get; set; } = new OrderStatusId("pending");
        public int EstimatedMinutes { get; init; } = 15; // Default 15 minutes
        public DateTime? StatusStartedAt { get; set; }

        // Add parameterless constructor for EF Core
        public OrderLegacy() { }
    }

    // Service Models
    public record AudioFile
    {
        public string Id { get; init; } = Guid.NewGuid().ToString();
        public string FileName { get; init; } = string.Empty;
        public string FilePath { get; init; } = string.Empty;
        public string OrderId { get; init; } = string.Empty;
        public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
        public DateTime ExpiresAt { get; init; } = DateTime.UtcNow.AddHours(24);
    }

    public record VietQrRequest
    {
        public decimal Amount { get; init; }
        public string OrderDescription { get; init; } = string.Empty;
        public BankConfig BankConfig { get; init; } = new();
    }

    public record BankConfig
    {
        public string BankId { get; init; } = string.Empty;
        public string AccountNo { get; init; } = string.Empty;
        public string AccountName { get; init; } = string.Empty;
    }

    public record VietQrResponse
    {
        public Uri QrImageUrl { get; init; } = new Uri("https://example.com");
        public Uri PaymentUrl { get; init; } = new Uri("https://example.com");
        public decimal Amount { get; init; }
        public string OrderId { get; init; } = string.Empty;
        public DateTime GeneratedAt { get; init; } = DateTime.UtcNow;
    }

    // Multi-Tenant UI Models
    // Renamed from ShopConfig → TenantConfig (2026-07-21, Shop entity removed)
    public record ShopConfig
    {
        public Guid TenantId { get; init; } = Guid.TryParse("00000000-0000-0000-0000-000000000001", out Guid defaultTenantId) ? defaultTenantId : Guid.NewGuid();
        public string ShopName { get; init; } = "Vạn An"; // Default name (kept for UI compat)
        public string PrimaryColor { get; init; } = "#8B4513"; // Default brown
        public string SecondaryColor { get; init; } = "#D2691E"; // Default chocolate
        public Uri LogoUrl { get; init; } = new Uri("/images/vanan-default-logo.png", UriKind.Relative);
        public string Address { get; init; } = string.Empty;
        public string Phone { get; init; } = string.Empty;
        public string Email { get; init; } = string.Empty;
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }

        // Social Media Links
        public string? SocialLinksFb { get; init; }
        public string? SocialLinksTiktok { get; init; }

        // UI Preferences
        public bool EnableDarkMode { get; init; }
        public ThemeType Theme { get; init; } = ThemeType.Classic;
        public ThemeType ActiveTheme { get; set; } = ThemeType.Classic;
        public Collection<string> Features { get; init; } = [];

        // #93 — KhachLink style customization (override hardcoded nav/header/footer colors)
        public string? NavColor { get; init; }
        public string? HeaderColor { get; init; }
        public string? FooterColor { get; init; }

        // Loyalty & Identity Configuration
        public LoyaltyUpgradeConfig LoyaltyConfig { get; init; } = new();
    }

    // Loyalty Upgrade Configuration for Identity System
    public class LoyaltyUpgradeConfig
    {
        public bool IsEnabled { get; set; } = true;
        public int MinOrdersForUpgrade { get; set; } = 3;
        public decimal MinTotalAmountForUpgrade { get; set; } = 500000m; // 500K VND
        public IReadOnlyCollection<string> RequiredFeatures { get; set; } = new List<string> { "loyalty", "identity" };
        public string UpgradeMessage { get; set; } = "Bảo vệ điểm của bạn và nhận thêm quà tặng!";
        public int BonusPointsOnUpgrade { get; set; } = 100;
    }

    // Loyalty-A: Configurable points formula (replaces hardcoded 10% + Math.Max(10, ...) in OrderWorkflowService).
    // Bound from appsettings.json "LoyaltyPoints" section via IOptions<LoyaltyPointsConfig>.
    // Config DTO — NOT an entity, no migration needed.
    public class LoyaltyPointsConfig
    {
        public decimal PointsRate { get; set; } = 0.1m;        // 10% default
        public int MinPointsPerOrder { get; set; } = 10;       // min 10 points
        public int? MaxPointsPerOrder { get; set; } = null;    // null = no cap
        public bool AwardOnAllOrders { get; set; } = true;     // true = bỏ TrackingCode guard, tất cả order tích điểm
    }

    // Theme Types for Dynamic Vibe Engine
    public enum ThemeType
    {
        Classic,      // Classic coffee shop theme
        Modern,       // Modern minimalist
        Teen,
        Lady,
        Premium
    }

    // 🛡️ PHASE 2: SOCIAL FLYWHEEL DOMAIN MODELS

    // Social Campaign for O2O Flywheel
    public class SocialCampaign : BaseEntity, IMustHaveTenant
    {
        public string UtmSource { get; protected set; } = string.Empty;
        public string CampaignName { get; protected set; } = string.Empty;
        public string TrackingCode { get; protected set; } = string.Empty;
        public string? ImageUrl { get; protected set; }
        public string? VideoUrl { get; protected set; }
        public int TotalClicks { get; protected set; }
        public int ConvertedOrders { get; protected set; }
        public bool IsActive { get; protected set; } = true;

        protected SocialCampaign() { }

        public SocialCampaign(TenantId tenantId, string utmSource, string campaignName, string trackingCode)
            : base(tenantId)
        {
            UtmSource = utmSource;
            CampaignName = campaignName;
            TrackingCode = trackingCode;
        }

        // Business methods for campaign management
        public void IncrementClicks()
        {
            TotalClicks++;
            UpdateAudit();
        }

        public void IncrementConvertedOrders()
        {
            ConvertedOrders++;
            UpdateAudit();
        }

        public void UpdateCampaignDetails(string campaignName, string utmSource, bool isActive)
        {
            CampaignName = campaignName;
            UtmSource = utmSource;
            IsActive = isActive;
            UpdateAudit();
        }

        public void SetMedia(string? imageUrl, string? videoUrl)
        {
            ImageUrl = imageUrl;
            VideoUrl = videoUrl;
            UpdateAudit();
        }
    }

    // Loyalty Rewards System
    public class LoyaltyRewards : BaseEntity, IMustHaveTenant
    {
        public Guid CustomerId { get; protected set; }
        public int PointBalance { get; protected set; }
        public string History { get; protected set; } = string.Empty; // JSON serialized history
        public bool IsActive { get; protected set; } = true;

        // Navigation Properties
        public virtual Customer Customer { get; protected set; } = null!;

        protected LoyaltyRewards() { }

        public LoyaltyRewards(TenantId tenantId, Guid customerId)
            : base(tenantId)
        {
            CustomerId = customerId;
            PointBalance = 0;
            History = string.Empty;
            IsActive = true;
        }

        // Business methods for loyalty rewards management
        public void AddPoints(int points, string? reason = null)
        {
            PointBalance += points;
            UpdateAudit();
        }

        public void DeductPoints(int points, string? reason = null)
        {
            PointBalance = Math.Max(0, PointBalance - points);
            UpdateAudit();
        }

        public void UpdateHistory(string historyJson)
        {
            History = historyJson;
            UpdateAudit();
        }
    }

    // === VALCN v2.0 Phase 1 — Loyalty Issuance Record (per-order tracking for reversal) ===
    // Tracks loyalty points issued per order. Needed because LoyaltyRewards (Silo mode) only
    // has CustomerId + aggregate PointBalance + History JSON (no structured OrderId).
    // Alliance mode has AllianceTransaction.SourceOrderId — this entity is the Silo equivalent.
    // Used by Phase 4 RefundOrchestrationService to query "points issued for this order" → reverse.
    public class LoyaltyIssuanceRecord : BaseEntity, IMustHaveTenant
    {
        public LoyaltyIssuanceRecordId LoyaltyIssuanceRecordId { get; private set; }  // business key VO (ignored in EF)
        public Guid OrderId { get; protected set; }
        public Guid CustomerId { get; protected set; }
        public int PointsIssued { get; protected set; }
        public DateTime IssuedAt { get; protected set; }
        public bool IsReversed { get; protected set; }

        protected LoyaltyIssuanceRecord() { }

        public LoyaltyIssuanceRecord(TenantId tenantId, Guid orderId, Guid customerId, int pointsIssued)
            : base(tenantId)
        {
            LoyaltyIssuanceRecordId = new LoyaltyIssuanceRecordId(Guid.NewGuid());
            Id = LoyaltyIssuanceRecordId.Value;  // Single-Identity Pattern sync
            OrderId = orderId;
            CustomerId = customerId;
            PointsIssued = pointsIssued;
            IssuedAt = DateTime.UtcNow;
            IsReversed = false;
        }

        public void MarkReversed()
        {
            IsReversed = true;
            UpdateAudit();
        }
    }

    public record LoyaltyIssuanceRecordId(Guid Value);

    // === Loyalty Alliance System ===
    // Cross-tenant loyalty points: customers earn at tenant A, redeem at tenant B within alliance.
    // PG-only entities (Gateway DbContext). Mode routing: Silo (SQLite LoyaltyRewards) | Alliance (PG AllianceWallet).
    // Spec: docs/specs/loyalty-alliance-spec.md v1.0
    // Plan: docs/plans/loyalty-alliance-master-plan.md

    /// <summary>
    /// Loyalty operating mode. Silo = per-tenant SQLite wallets (existing LoyaltyRewards).
    /// Alliance = cross-tenant PG wallet (AllianceWallet) with shared point pool.
    /// </summary>
    public enum LoyaltyMode { Silo = 0, Alliance = 1 }

    /// <summary>
    /// Alliance wallet transaction type. EARN = points awarded, REDEEM = points spent,
    /// ADJUST = manual correction by SystemAdmin.
    /// </summary>
    public enum AllianceTransactionType { EARN = 0, REDEEM = 1, ADJUST = 2 }

    /// <summary>
    /// Global loyalty config — single row, NOT tenant-scoped. Controls alliance-wide settings.
    /// Stored in PG (Gateway VanAnDbContext). SystemAdmin manages via /api/platform/loyalty/config.
    /// </summary>
    public class LoyaltyGlobalConfig : BaseEntity
    {
        public LoyaltyMode Mode { get; protected set; } = LoyaltyMode.Silo;
        public int PointsRate { get; protected set; } = 1;
        public int MinPointsPerOrder { get; protected set; } = 10;
        public int MaxPointsPerOrder { get; protected set; } = 30;
        public int MaxWalletPoints { get; protected set; } = 100000;
        public DateTime? LastChangedAt { get; protected set; }
        public string? LastChangedBy { get; protected set; }

        public LoyaltyGlobalConfig()
            : base(TenantId.Empty)
        {
            Mode = LoyaltyMode.Silo;
            LastChangedAt = DateTime.UtcNow;
        }

        public void UpdateMode(LoyaltyMode mode, string changedBy)
        {
            Mode = mode;
            LastChangedAt = DateTime.UtcNow;
            LastChangedBy = changedBy;
            UpdateAudit();
        }

        public void UpdateLimits(int maxPointsPerOrder, int maxWalletPoints, string changedBy)
        {
            MaxPointsPerOrder = maxPointsPerOrder;
            MaxWalletPoints = maxWalletPoints;
            LastChangedAt = DateTime.UtcNow;
            LastChangedBy = changedBy;
            UpdateAudit();
        }

        /// <summary>
        /// Issue #118: Update points formula (PointsRate + MinPointsPerOrder).
        /// PointsRate is int percent (1 = 1% of order total). 0 = use appsettings default.
        /// MinPointsPerOrder is minimum points awarded per order (floor).
        /// </summary>
        public void UpdatePointsFormula(int pointsRate, int minPointsPerOrder, string changedBy)
        {
            if (pointsRate < 0 || pointsRate > 100)
                throw new ArgumentException("PointsRate phải từ 0 đến 100.", nameof(pointsRate));
            if (minPointsPerOrder < 0)
                throw new ArgumentException("MinPointsPerOrder không được âm.", nameof(minPointsPerOrder));
            PointsRate = pointsRate;
            MinPointsPerOrder = minPointsPerOrder;
            LastChangedAt = DateTime.UtcNow;
            LastChangedBy = changedBy;
            UpdateAudit();
        }
    }

    /// <summary>
    /// #100: KhachLink home page section toggles — GLOBAL (not tenant-scoped).
    /// Single row, stored in PG (Gateway VanAnDbContext). SystemAdmin manages via
    /// /api/platform/khachlink-home-settings. KhachLink Home.razor reads this globally
    /// (no tenant context needed). Tenant profile page (/store/{slug}) has its own
    /// separate toggles in ShopFeatureSettings (per-tenant) — unrelated to this.
    /// </summary>
    public class KhachLinkHomeSettings : BaseEntity
    {
        public bool Home_CampaignSection_Enabled { get; protected set; } = true;
        public bool Home_StoreSection_Enabled { get; protected set; } = true;
        public bool Home_FeaturedSection_Enabled { get; protected set; } = true;
        public bool Home_SocialHub_Enabled { get; protected set; } = true;
        /// <summary>#121.1.1: Show/hide the vertical sidebar nav menu on KhachLink desktop.
        /// Default true (backward compat). When false, sidebar hidden — mobile bottom-nav still visible.</summary>
        public bool ShowNavMenu { get; protected set; } = true;
        public DateTime? LastChangedAt { get; protected set; }
        public string? LastChangedBy { get; protected set; }

        public KhachLinkHomeSettings()
            : base(TenantId.Empty)
        {
            LastChangedAt = DateTime.UtcNow;
        }

        public void UpdateToggles(
            bool campaign, bool store, bool featured, bool socialHub,
            string changedBy, bool showNavMenu = true)
        {
            Home_CampaignSection_Enabled = campaign;
            Home_StoreSection_Enabled = store;
            Home_FeaturedSection_Enabled = featured;
            Home_SocialHub_Enabled = socialHub;
            ShowNavMenu = showNavMenu;
            LastChangedAt = DateTime.UtcNow;
            LastChangedBy = changedBy;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Per-tenant loyalty override — tenant-scoped. Null fields inherit from LoyaltyGlobalConfig.
    /// IsAllianceMember=false forces Silo mode for this tenant regardless of global Mode.
    /// Stored in PG (Gateway VanAnDbContext).
    /// </summary>
    public class LoyaltyTenantConfig : BaseEntity, IMustHaveTenant
    {
        public LoyaltyMode? Mode { get; protected set; }  // null = inherit global
        public bool IsAllianceMember { get; protected set; } = false;
        public int? MaxWalletPoints { get; protected set; }  // null = inherit global
        public DateTime? LastChangedAt { get; protected set; }
        public string? LastChangedBy { get; protected set; }

        // VALCN v2.0 Phase 1 — Budget caps (additive, nullable = unlimited)
        public int? MonthlyPointsBudget { get; protected set; }      // null = unlimited
        public int? DailyPointsBudget { get; protected set; }        // null = unlimited
        public int? PerCustomerDailyLimit { get; protected set; }    // null = unlimited
        public decimal? PerOrderRateCap { get; protected set; }      // null = no cap, e.g. 0.03m = 3%
        public int PointsIssuedThisMonth { get; protected set; }     // runtime counter, default 0
        public int PointsIssuedToday { get; protected set; }         // runtime counter, default 0

        // PR2E (D-VIP1): per-tenant VIP rank thresholds — additive nullable.
        // Null = tenant chưa opt-in rank (loyalty flow hiện tại không đổi — T18 regression).
        public int? RankSilverThreshold { get; protected set; }
        public int? RankGoldThreshold { get; protected set; }
        public int? RankPlatinumThreshold { get; protected set; }
        /// <summary>Version thresholds — tăng mỗi SetRankThresholds; snapshot vào TenantVIPProfile.RankConfigVersion.</summary>
        public int RankConfigVersion { get; protected set; } = 0;

        /// <summary>True khi tenant đã cấu hình đủ 3 ngưỡng.</summary>
        public bool HasRankThresholds
            => RankSilverThreshold.HasValue && RankGoldThreshold.HasValue && RankPlatinumThreshold.HasValue;

        /// <summary>
        /// PR2E: set rank thresholds — strict ascending Silver &lt; Gold &lt; Platinum, không âm.
        /// Null cả 3 = tắt rank (reset); null lẻ → reject (tránh ladder khuyết).
        /// </summary>
        public void SetRankThresholds(int? silver, int? gold, int? platinum, string changedBy)
        {
            if (silver is null && gold is null && platinum is null)
            {
                RankSilverThreshold = RankGoldThreshold = RankPlatinumThreshold = null;
                RankConfigVersion++;
                LastChangedAt = DateTime.UtcNow;
                LastChangedBy = changedBy;
                UpdateAudit();
                return;
            }
            if (silver is null || gold is null || platinum is null)
                throw new ArgumentException("Rank thresholds phải đủ cả 3 (Silver, Gold, Platinum) hoặc null cả 3 để tắt.");
            if (silver < 0 || gold < 0 || platinum < 0)
                throw new ArgumentException("Rank thresholds không được âm.");
            if (!(silver < gold && gold < platinum))
                throw new ArgumentException("Rank thresholds phải tăng dần nghiêm ngặt: Silver < Gold < Platinum.");

            RankSilverThreshold = silver;
            RankGoldThreshold = gold;
            RankPlatinumThreshold = platinum;
            RankConfigVersion++;
            LastChangedAt = DateTime.UtcNow;
            LastChangedBy = changedBy;
            UpdateAudit();
        }

        protected LoyaltyTenantConfig() { }

        public LoyaltyTenantConfig(TenantId tenantId)
            : base(tenantId)
        {
            IsAllianceMember = false;
        }

        public void SetMode(LoyaltyMode? mode, string changedBy)
        {
            Mode = mode;
            LastChangedAt = DateTime.UtcNow;
            LastChangedBy = changedBy;
            UpdateAudit();
        }

        public void SetAllianceMembership(bool isMember, string changedBy)
        {
            IsAllianceMember = isMember;
            LastChangedAt = DateTime.UtcNow;
            LastChangedBy = changedBy;
            UpdateAudit();
        }

        public void SetMaxWalletPoints(int? max, string changedBy)
        {
            MaxWalletPoints = max;
            LastChangedAt = DateTime.UtcNow;
            LastChangedBy = changedBy;
            UpdateAudit();
        }

        // VALCN v2.0 Phase 1 — Budget setters
        public void SetBudgetCaps(int? monthly, int? daily, int? perCustomerDaily, decimal? perOrderRate, string changedBy)
        {
            MonthlyPointsBudget = monthly;
            DailyPointsBudget = daily;
            PerCustomerDailyLimit = perCustomerDaily;
            PerOrderRateCap = perOrderRate;
            LastChangedAt = DateTime.UtcNow;
            LastChangedBy = changedBy;
            UpdateAudit();
        }

        public void IncrementIssuedCounters(int monthlyAdd, int dailyAdd)
        {
            PointsIssuedThisMonth += monthlyAdd;
            PointsIssuedToday += dailyAdd;
            UpdateAudit();
        }

        public void ResetDailyCounter() { PointsIssuedToday = 0; UpdateAudit(); }
        public void ResetMonthlyCounter() { PointsIssuedThisMonth = 0; UpdateAudit(); }
    }

    /// <summary>
    /// VOICE SERVICE C3 (2026-11-11): cấu hình voice per-tenant (SRS v1.1 §14.4) — kill-switch
    /// VoiceFeatureEnabled + VoiceOpenCalling. 1 row / tenant. Lưu Gateway PG (quyết định user
    /// 2026-11-11 — SRS-compliant: không vi phạm guardrail 2 bảng voice DB, voice service đọc
    /// read-only). Missing row → default (feature ENABLED — metering gate still governs cost,
    /// open-calling OFF).
    /// </summary>
    public class VoiceTenantConfig : BaseEntity
    {
        public bool VoiceFeatureEnabled { get; protected set; } = true;
        public bool VoiceOpenCalling { get; protected set; }
        /// <summary>Zero-barrier guest calling (Device identity): mặc định ON — khách chưa
        /// đăng nhập gọi được shop. Sysadmin tắt per-tenant khi shop bị phiền.</summary>
        public bool VoiceGuestCalling { get; protected set; } = true;
        public DateTime? LastChangedAt { get; protected set; }
        public string? LastChangedBy { get; protected set; }

        protected VoiceTenantConfig() { }

        /// <summary>Single-Identity: Id (PK) = tenantId — 1 config row per tenant.</summary>
        public VoiceTenantConfig(Guid tenantId, bool voiceFeatureEnabled, bool voiceOpenCalling, string? changedBy, bool voiceGuestCalling = true)
            : base(new TenantId(tenantId))
        {
            Id = tenantId;
            VoiceFeatureEnabled = voiceFeatureEnabled;
            VoiceOpenCalling = voiceOpenCalling;
            VoiceGuestCalling = voiceGuestCalling;
            LastChangedAt = DateTime.UtcNow;
            LastChangedBy = changedBy;
        }

        public void Update(bool voiceFeatureEnabled, bool voiceOpenCalling, bool voiceGuestCalling, string? changedBy)
        {
            VoiceFeatureEnabled = voiceFeatureEnabled;
            VoiceOpenCalling = voiceOpenCalling;
            VoiceGuestCalling = voiceGuestCalling;
            LastChangedAt = DateTime.UtcNow;
            LastChangedBy = changedBy;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Cross-tenant wallet — 1 per customer device identity. NOT tenant-scoped (TenantId = Empty).
    /// TotalPointBalance is the shared pool across all alliance tenants.
    /// Stored in PG (Gateway VanAnDbContext). CustomerDeviceId is unique index (1 wallet per device).
    /// </summary>
    public class AllianceWallet : BaseEntity
    {
        public Guid CustomerDeviceId { get; protected set; }
        public string? PhoneNumber { get; protected set; }
        public int TotalPointBalance { get; protected set; }
        public bool IsActive { get; protected set; } = true;
        public DateTime LastEarnAt { get; protected set; }
        public DateTime LastRedeemAt { get; protected set; }

        protected AllianceWallet() { }

        public AllianceWallet(Guid customerDeviceId, string? phoneNumber)
            : base(TenantId.Empty)
        {
            CustomerDeviceId = customerDeviceId;
            PhoneNumber = phoneNumber;
            TotalPointBalance = 0;
            IsActive = true;
        }

        public void AddPoints(int points)
        {
            TotalPointBalance += points;
            LastEarnAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void DeductPoints(int points)
        {
            TotalPointBalance = Math.Max(0, TotalPointBalance - points);
            LastRedeemAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void Freeze()
        {
            IsActive = false;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Transaction log — every EARN/REDEEM/ADJUST across tenants. NOT tenant-scoped (BaseEntity.TenantId = Empty).
    /// TransactionTenantId records which tenant the transaction occurred at (since wallet is cross-tenant).
    /// Stored in PG (Gateway VanAnDbContext). Append-only (no mutation methods — immutable log).
    /// </summary>
    public class AllianceTransaction : BaseEntity
    {
        public Guid WalletId { get; protected set; }
        public Guid TransactionTenantId { get; protected set; }
        public AllianceTransactionType Type { get; protected set; }
        public int Points { get; protected set; }
        public int BalanceAfter { get; protected set; }
        public string Reason { get; protected set; } = string.Empty;
        public Guid? SourceOrderId { get; protected set; }
        public string? VoucherCode { get; protected set; }
        public Guid? RefundTenantId { get; protected set; }
        public DateTime TransactionAt { get; protected set; }
        /// <summary>
        /// Loyalty Points Integrity (Batch 2): tenant that OWNS the points consumed by this
        /// transaction (Alliance REDEEM attribution). Null for EARN/ADJUST and for legacy rows.
        /// Batch 4 (Phase 5) fills this via FIFO attribution when a customer redeems points earned
        /// at a different tenant than the redeeming one.
        /// </summary>
        public Guid? SourceTenantId { get; protected set; }
        /// <summary>
        /// Loyalty Consistency Fix Phase 0: stable key for retry-safe HTTP proxy calls.
        /// ShopERP HTTP proxy forwards this in X-Idempotency-Key header; Gateway stores it
        /// and returns cached result on retry with same key. Null for non-proxied calls (e.g. direct Gateway admin).
        /// </summary>
        public string? IdempotencyKey { get; protected set; }

        protected AllianceTransaction() { }

        public AllianceTransaction(
            Guid walletId, Guid transactionTenantId, AllianceTransactionType type,
            int points, int balanceAfter, string reason,
            Guid? sourceOrderId = null, string? voucherCode = null, Guid? refundTenantId = null,
            string? idempotencyKey = null)
            : base(TenantId.Empty)
        {
            WalletId = walletId;
            TransactionTenantId = transactionTenantId;
            Type = type;
            Points = points;
            BalanceAfter = balanceAfter;
            Reason = reason;
            SourceOrderId = sourceOrderId;
            VoucherCode = voucherCode;
            RefundTenantId = refundTenantId;
            IdempotencyKey = idempotencyKey;
            TransactionAt = DateTime.UtcNow;
        }

        /// <summary>
        /// Loyalty Points Integrity (Batch 2): sets the tenant that OWNS the points consumed
        /// (Alliance REDEEM attribution). Set-once — a second call throws, keeping the log
        /// append-only and preventing silent re-attribution.
        /// </summary>
        public void SetSourceTenant(Guid tenantId)
        {
            if (SourceTenantId.HasValue)
            {
                throw new InvalidOperationException(
                    $"AllianceTransaction {Id} already has SourceTenantId {SourceTenantId.Value} — attribution is set-once (append-only log).");
            }

            SourceTenantId = tenantId;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Loyalty Alliance Phase 5 (P0.2): status of a persisted reconcile case — the
    /// double-failure path where redemption deducted Alliance points, voucher creation
    /// failed, AND the compensating refund also failed. SystemAdmin resolves manually.
    /// </summary>
    public enum LoyaltyReconcileStatus
    {
        Open = 0,
        Resolved = 1
    }

    /// <summary>
    /// Loyalty Alliance Phase 5 (P0.2): audit row for unreconciled Alliance deductions.
    /// Created ONLY when both the voucher persist and the compensating wallet refund
    /// fail — the customer is then down points with no voucher and no refund, so this
    /// must surface for manual resolution (admin view /admin/loyalty-reconcile).
    /// Tenant-scoped by the redeeming tenant so the case appears in that tenant's
    /// operational context (and PG admin views via IgnoreQueryFilters).
    /// Stored in PG (Gateway VanAnDbContext).
    /// </summary>
    public class LoyaltyReconcileCase : BaseEntity
    {
        public string VoucherCode { get; protected set; } = string.Empty;
        public Guid CustomerDeviceId { get; protected set; }
        public Guid? CustomerId { get; protected set; }
        public int Points { get; protected set; }
        public string Reason { get; protected set; } = string.Empty;
        public LoyaltyReconcileStatus Status { get; protected set; }
        public DateTime FailedAt { get; protected set; }
        public DateTime? ResolvedAt { get; protected set; }
        public string? ResolvedBy { get; protected set; }
        public string? ResolutionNote { get; protected set; }

        protected LoyaltyReconcileCase() { }

        public LoyaltyReconcileCase(
            TenantId tenantId, string voucherCode, Guid customerDeviceId,
            Guid? customerId, int points, string reason)
            : base(tenantId)
        {
            VoucherCode = voucherCode;
            CustomerDeviceId = customerDeviceId;
            CustomerId = customerId;
            Points = points;
            Reason = reason;
            Status = LoyaltyReconcileStatus.Open;
            FailedAt = DateTime.UtcNow;
        }

        /// <summary>Manual resolution by SystemAdmin — set-once (Open → Resolved).</summary>
        public void Resolve(string resolvedBy, string note)
        {
            if (Status == LoyaltyReconcileStatus.Resolved)
            {
                throw new InvalidOperationException(
                    $"LoyaltyReconcileCase {Id} is already resolved — resolution is set-once.");
            }

            Status = LoyaltyReconcileStatus.Resolved;
            ResolvedAt = DateTime.UtcNow;
            ResolvedBy = resolvedBy;
            ResolutionNote = note;
            UpdateAudit();
        }
    }

    // Financial Safety Infrastructure - Domain Entities
    public sealed class IdempotentOperation : BaseEntity
    {
        public string OperationId { get; } = string.Empty;
        public string OperationType { get; } = string.Empty;
        public string Result { get; } = string.Empty;
        public DateTime ProcessedAt { get; }

        protected IdempotentOperation() { }

        public IdempotentOperation(string operationId, string operationType, string result, DateTime processedAt)
            : base(TenantId.Empty) // System-level operations don't need tenant
        {
            OperationId = operationId;
            OperationType = operationType;
            Result = result;
            ProcessedAt = processedAt;
        }
    }

    public sealed class EntityVersion : BaseEntity
    {
        public string EntityType { get; } = string.Empty;
        public string EntityId { get; } = string.Empty;
        public int Version { get; }
        public string Changes { get; } = string.Empty;
        public string ChangedBy { get; } = string.Empty;
        public DateTime ChangedAt { get; }

        protected EntityVersion() { }

        public EntityVersion(string entityType, string entityId, int version, string changes, string changedBy, DateTime changedAt)
            : base(TenantId.Empty) // System-level operations don't need tenant
        {
            EntityType = entityType;
            EntityId = entityId;
            Version = version;
            Changes = changes;
            ChangedBy = changedBy;
            ChangedAt = changedAt;
        }
    }

    public sealed class QueuedEvent : BaseEntity
    {
        public string EventId { get; } = string.Empty;
        public string EventType { get; } = string.Empty;
        public string EventData { get; } = string.Empty;
        public string EntityId { get; } = string.Empty;
        public int Priority { get; }
        public EventStatus Status { get; private set; } = EventStatus.Pending;
        public DateTime QueuedAt { get; }
        public DateTime? ProcessedAt { get; private set; }
        public string? ErrorMessage { get; private set; }

        protected QueuedEvent() { }

        public QueuedEvent(string eventId, string eventType, string eventData, string entityId, int priority, DateTime queuedAt)
            : base(TenantId.Empty) // System-level operations don't need tenant
        {
            EventId = eventId;
            EventType = eventType;
            EventData = eventData;
            EntityId = entityId;
            Priority = priority;
            QueuedAt = queuedAt;
        }

        public void MarkAsProcessed(DateTime processedAt)
        {
            Status = EventStatus.Processed;
            ProcessedAt = processedAt;
            UpdateAudit();
        }

        public void MarkAsFailed(string error, DateTime processedAt)
        {
            Status = EventStatus.Failed;
            ErrorMessage = error;
            ProcessedAt = processedAt;
            UpdateAudit();
        }
    }

    // Voice Command Models
    public class VoiceCommand
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string CommandText { get; set; } = string.Empty;
        public string CommandType { get; set; } = string.Empty;
        public string OrderId { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public bool IsProcessed { get; set; }
    }

    public class TextCommandRequest
    {
        public string CommandText { get; set; } = string.Empty;
        public string? OrderId { get; set; }
        public string? Parameters { get; set; }
    }

    public class TtsRequest
    {
        public string Text { get; set; } = string.Empty;
        public string Language { get; set; } = "vi-VN";
    }

    public class CleanupResult
    {
        public bool CleanedFiles { get; set; }
        public int TotalExpired { get; set; }
        public DateTime Timestamp { get; set; }
        public string? Error { get; set; }
    }

    // ====================== ACCOUNTING ENTRY FACTORY - DDD PATTERN ======================

    /// <summary>
    /// Factory for creating Accounting Entries - DDD Pattern
    /// Updated to use decimal Amount (not Money Value Object) to match current domain model
    /// Ensures business rules and immutability compliance
    /// </summary>
    public static class AccountingEntryFactory
    {
        // Legacy factory methods removed - Using clean constructor-based approach above
    }

    // ====================== HKD BOOKS DOMAIN ENTITIES ======================

    /// <summary>
    /// General Ledger entry with running balance - Sổ Cái
    /// </summary>
    public record GeneralLedgerEntry(
        string AccountNumber,
        string AccountName,
        DateTime TransactionDate,
        string Description,
        decimal DebitAmount,
        decimal CreditAmount,
        decimal RunningBalance,
        string ReferenceType,
        Guid ReferenceId
    );

    /// <summary>
    /// Detailed Ledger entry for specific account - Sổ Chi tiết
    /// </summary>
    public record DetailedLedgerEntry(
        DateTime TransactionDate,
        string Description,
        decimal DebitAmount,
        decimal CreditAmount,
        decimal Balance,
        string ReferenceType,
        Guid ReferenceId
    );

    /// <summary>
    /// Trial Balance summary for period - Sổ Tổng hợp
    /// </summary>
    public record TrialBalance(
        AccountingPeriod Period,
        DateTime GeneratedAt,
        IEnumerable<TrialBalanceAccount> Accounts,
        decimal TotalDebit,
        decimal TotalCredit,
        bool IsBalanced
    );

    /// <summary>
    /// Trial Balance account summary
    /// </summary>
    public record TrialBalanceAccount(
        string AccountNumber,
        string AccountName,
        decimal DebitTotal,
        decimal CreditTotal,
        decimal Balance
    );

    /// <summary>
    /// Complete HKD Books package
    /// </summary>
    public record HKDBooksPackage(
        TenantId TenantId,
        AccountingPeriod Period,
        IEnumerable<JournalEntry> GeneralJournal,
        IEnumerable<GeneralLedgerEntry> GeneralLedger,
        Dictionary<string, IEnumerable<DetailedLedgerEntry>> DetailedLedgers,
        TrialBalance TrialBalance,
        DateTime GeneratedAt
    );

    // ====================== SPRINT 2: PERIOD CLOSING ======================

    /// <summary>
    /// Status of an accounting period closing workflow
    /// </summary>
    public enum PeriodClosingStatus
    {
        Open,
        Validating,
        Closing,
        Closed,
        Reopening
    }

    /// <summary>
    /// Result of pre-closing validation checks
    /// </summary>
    public record PeriodClosingCheckResult(bool IsValid, List<string> Errors, List<string> Warnings);

    /// <summary>
    /// Immutable record of a period closing action — Reversal Entry pattern for reopening
    /// </summary>
    public record ClosingEntry(Guid PeriodId, AccountingPeriod Period, DateTime ClosingDate, Guid CreatedBy);

    /// <summary>
    /// W4 (P1.2 — TT 152/2025): preview không-thay-đổi-dữ-liệu trước khi mở lại kỳ kế toán.
    /// Hiển thị trong cảnh báo UI: toàn bộ bút toán trong kỳ sẽ bị đảo ngược (reversal entries).
    /// </summary>
    public record ReopenPreview(int EntryCount, decimal TotalAmount);

    // ====================== VALUE OBJECTS & EF CORE CONFIGURATIONS ======================

    // Value Objects (LeadId thêm vào, CustomerId ã tón tai ó dòng 180)
    public record LeadId(Guid Value);

    // REMOVED: Value Objects must NOT use IEntityTypeConfiguration
    // public class LeadIdConfiguration : IEntityTypeConfiguration<LeadId> - VIOLATION
    // public class CustomerIdConfiguration : IEntityTypeConfiguration<CustomerId> - VIOLATION

    // ====================== SPRINT 3: E-INVOICE MULTI-PROVIDER INTEGRATION ======================

    /// <summary>
    /// Invoice Status - State Machine for E-Invoice lifecycle
    /// Enforced transitions: Draft → PendingSend → SentToProvider → TaxApproved/Failed
    /// </summary>
    public enum InvoiceStatus
    {
        Draft = 1,           // Initial state
        PendingSend = 2,     // Ready to submit to provider
        SentToProvider = 3,   // Submitted, waiting for callback
        TaxApproved = 4,      // Approved by tax authority
        Failed = 5,          // Submission failed
        Rejected = 6,        // Rejected by tax authority
        Adjusted = 7,        // W3 (P0.3): hóa đơn gốc đã bị điều chỉnh bởi hóa đơn mới (Điều 10 TT 91/2026)
        Replaced = 8         // W3 (P0.3): hóa đơn gốc đã bị thay thế bởi hóa đơn mới (Điều 19 NĐ 254/2026)
    }

    /// <summary>
    /// Invoice Adjustment Type - Loại xử lý hóa đơn sai sót (W3 — P0.3).
    /// Adjust = điều chỉnh (sai tiền/thuế suất/diễn giải), Replace = thay thế (sai MST/tên/địa chỉ).
    /// </summary>
    public enum InvoiceAdjustmentType
    {
        Adjust = 1,
        Replace = 2
    }

    /// <summary>
    /// Invoice Type - Goods, Services, Mixed, or HKD (per Nghị định 123/2020/NĐ-CP)
    /// </summary>
    public enum InvoiceType
    {
        Goods = 1,
        Services = 2,
        Mixed = 3,
        HKD = 4  // Hộ kinh doanh (Nghị định 123/2020/NĐ-CP)
    }

    /// <summary>
    /// HKD Revenue Group - 4-level classification per Luật Thuế GTGT/TNCN sửa đổi 2025 +
    /// ND 117/2025/NĐ-CP + Nghị quyết 198/2025/QH15 (áp dụng từ 01/01/2026).
    /// Wave 5c (2026-07-03): thresholds updated 500M/1B/3B → 1B/3B/50B per 2026 regulatory compliance.
    /// </summary>
    public enum HKDRevenueGroup
    {
        Group1 = 1,  // ≤1B (không chịu thuế GTGT + TNCN)
        Group2 = 2,  // >1B - ≤3B (GTGT theo ngành nghề, TNCN theo doanh thu hoặc lợi nhuận)
        Group3 = 3,  // >3B - ≤50B (TNCN bắt buộc theo lợi nhuận 17%)
        Group4 = 4   // >50B (TNCN bắt buộc theo lợi nhuận 20%)
    }

    /// <summary>
    /// Provider Status - Health status of E-Invoice providers
    /// </summary>
    public enum ProviderStatus
    {
        Active = 1,        // Healthy and operational
        Inactive = 2,      // Disabled by configuration
        Error = 3,         // Temporary error
        Maintenance = 4    // Under maintenance
    }

    /// <summary>
    /// Electronic Invoice ID Value Object
    /// </summary>
    public record ElectronicInvoiceId(Guid Value)
    {
        public static implicit operator Guid(ElectronicInvoiceId id) => id.Value;
        public static implicit operator ElectronicInvoiceId(Guid value) => new(value);
        public static ElectronicInvoiceId FromGuid(Guid value) => new(value);
        public Guid ToGuid() => Value;
    }

    /// <summary>
    /// Provider ID Value Object
    /// </summary>
    public record ProviderId(string Value)
    {
        public static implicit operator string(ProviderId id) => id.Value;
        public static implicit operator ProviderId(string value) => new(value);
        public static ProviderId FromString(string value) => new(value);
    }

    /// <summary>
    /// Invoice Idempotency Key - Prevents duplicate submissions (legal compliance)
    /// </summary>
    public record InvoiceIdempotencyKey(string Value)
    {
        public static implicit operator string(InvoiceIdempotencyKey key) => key.Value;
        public static implicit operator InvoiceIdempotencyKey(string value) => new(value);
        public static InvoiceIdempotencyKey FromString(string value) => new(value);
    }

    /// <summary>
    /// Electronic Invoice - Base invoice entity for E-Invoice system
    /// Domain Purity: NO EF Core, NO DbContext, NO DataAnnotations
    /// </summary>
    public class ElectronicInvoice : BaseEntity
    {
        public ElectronicInvoiceId InvoiceId { get; protected set; } = new ElectronicInvoiceId(Guid.NewGuid());
        public OrderId OrderId { get; protected set; } = null!;
        public InvoiceIdempotencyKey IdempotencyKey { get; protected set; } = null!;
        public InvoiceType InvoiceType { get; protected set; }
        public decimal Amount { get; protected set; }
        public decimal VatAmount { get; protected set; }
        public decimal TotalAmount { get; protected set; }
        public string CustomerName { get; protected set; } = string.Empty;
        public string CustomerTaxCode { get; protected set; } = string.Empty;
        public string CustomerAddress { get; protected set; } = string.Empty;
        public InvoiceStatus Status { get; protected set; } = InvoiceStatus.Draft;
        public ProviderId? CurrentProvider { get; protected set; }
        public DateTime? SubmittedAt { get; protected set; }
        public DateTime? ApprovedAt { get; protected set; }
        public string? ProviderInvoiceNumber { get; protected set; }
        public string? FailureReason { get; protected set; }

        // ── W3 (P0.3) — HĐĐT điều chỉnh/thay thế (Điều 10 TT 91/2026, Điều 19 NĐ 254/2026) ──
        // Trên hóa đơn ĐIỀU CHỈNH/THAY THẾ (mới): 4 trường linkage + reason.
        // Trên hóa đơn GỐC: Status chuyển Adjusted/Replaced qua MarkAsAdjusted/MarkAsReplaced.
        /// <summary>Ký hiệu hóa đơn (series) tại provider — snapshot khi submit thành công (MISA OrgInvSeries).</summary>
        public string? InvoiceSeries { get; protected set; }
        /// <summary>InvoiceId của hóa đơn gốc mà hóa đơn này điều chỉnh/thay thế (null = hóa đơn gốc).</summary>
        public Guid? OriginalInvoiceId { get; protected set; }
        /// <summary>Loại xử lý: Adjust (điều chỉnh) / Replace (thay thế). Null = hóa đơn gốc.</summary>
        public InvoiceAdjustmentType? AdjustmentType { get; protected set; }
        /// <summary>Lý do điều chỉnh/thay thế (bắt buộc theo TT 91/2026).</summary>
        public string? AdjustmentReason { get; protected set; }
        /// <summary>Số hóa đơn của hóa đơn gốc tại provider (Viettel originalInvoiceId / MISA OrgInvNo).</summary>
        public string? OriginalProviderInvoiceNumber { get; protected set; }
        /// <summary>Ngày phát hành hóa đơn gốc (Viettel originalInvoiceIssueDate / MISA OrgInvDate).</summary>
        public DateTime? OriginalInvoiceIssueDate { get; protected set; }

        // Navigation (read-only)
        public virtual ICollection<SubmitAttempt> SubmitAttempts { get; protected set; } = new List<SubmitAttempt>();
        public virtual OutboxEvent? OutboxEvent { get; protected set; }
        public virtual ICollection<InvoiceItem> Items { get; protected set; } = new List<InvoiceItem>();

        protected ElectronicInvoice() { }

        public ElectronicInvoice(
            TenantId tenantId,
            OrderId orderId,
            InvoiceIdempotencyKey idempotencyKey,
            InvoiceType invoiceType,
            decimal amount,
            decimal vatAmount,
            decimal totalAmount,
            string customerName,
            string customerTaxCode,
            string customerAddress)
            : base(tenantId)
        {
            OrderId = orderId;
            IdempotencyKey = idempotencyKey;
            InvoiceType = invoiceType;
            Amount = amount;
            VatAmount = vatAmount;
            TotalAmount = totalAmount;
            CustomerName = customerName;
            CustomerTaxCode = customerTaxCode;
            CustomerAddress = customerAddress;
            Status = InvoiceStatus.Draft;
        }

        /// <summary>
        /// Submit invoice for processing - State transition: Draft → PendingSend
        /// </summary>
        public void Submit()
        {
            if (Status != InvoiceStatus.Draft)
                throw new InvalidOperationException($"Cannot submit invoice in status {Status}. Expected: Draft");

            Status = InvoiceStatus.PendingSend;
            UpdateAudit();
        }

        /// <summary>
        /// Mark as sent to provider - State transition: PendingSend → SentToProvider
        /// </summary>
        public void MarkAsSentToProvider(ProviderId providerId)
        {
            if (Status != InvoiceStatus.PendingSend)
                throw new InvalidOperationException($"Cannot mark as sent in status {Status}. Expected: PendingSend");

            Status = InvoiceStatus.SentToProvider;
            CurrentProvider = providerId;
            SubmittedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>
        /// Mark as tax approved - State transition: SentToProvider → TaxApproved
        /// </summary>
        public void MarkAsTaxApproved(string providerInvoiceNumber)
        {
            if (Status != InvoiceStatus.SentToProvider)
                throw new InvalidOperationException($"Cannot mark as approved in status {Status}. Expected: SentToProvider");

            Status = InvoiceStatus.TaxApproved;
            ProviderInvoiceNumber = providerInvoiceNumber;
            ApprovedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>
        /// Mark as failed - State transition: SentToProvider → Failed
        /// </summary>
        public void MarkAsFailed(string failureReason)
        {
            if (Status != InvoiceStatus.SentToProvider)
                throw new InvalidOperationException($"Cannot mark as failed in status {Status}. Expected: SentToProvider");

            Status = InvoiceStatus.Failed;
            FailureReason = failureReason;
            UpdateAudit();
        }

        /// <summary>
        /// Mark as rejected - State transition: SentToProvider → Rejected
        /// </summary>
        public void MarkAsRejected(string rejectionReason)
        {
            if (Status != InvoiceStatus.SentToProvider)
                throw new InvalidOperationException($"Cannot mark as rejected in status {Status}. Expected: SentToProvider");

            Status = InvoiceStatus.Rejected;
            FailureReason = rejectionReason;
            UpdateAudit();
        }

        /// <summary>
        /// W3 (P0.3): Snapshot ký hiệu hóa đơn (series) tại provider khi submit thành công.
        /// Gọi từ submit pipeline sau khi provider trả kết quả — phục vụ MISA OrgInvSeries khi điều chỉnh.
        /// </summary>
        public void SetInvoiceSeries(string? invoiceSeries)
        {
            if (!string.IsNullOrWhiteSpace(invoiceSeries))
            {
                InvoiceSeries = invoiceSeries;
                UpdateAudit();
            }
        }

        /// <summary>
        /// W3 (P0.3): Đánh dấu hóa đơn này là hóa đơn điều chỉnh/thay thế của hóa đơn gốc.
        /// Gọi ngay sau khi tạo (Status còn Draft/PendingSend).
        /// </summary>
        public void MarkAsAdjustmentOf(ElectronicInvoice original, InvoiceAdjustmentType adjustmentType, string reason)
        {
            ArgumentNullException.ThrowIfNull(original);
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException("Adjustment reason is required (Điều 10 TT 91/2026).", nameof(reason));
            if (original.ProviderInvoiceNumber is null)
                throw new InvalidOperationException("Original invoice has no ProviderInvoiceNumber — cannot adjust an unissued invoice.");

            OriginalInvoiceId = original.InvoiceId.Value;
            AdjustmentType = adjustmentType;
            AdjustmentReason = reason;
            OriginalProviderInvoiceNumber = original.ProviderInvoiceNumber;
            OriginalInvoiceIssueDate = original.ApprovedAt ?? original.CreatedAt;
            InvoiceSeries = original.InvoiceSeries;
            UpdateAudit();
        }

        /// <summary>
        /// W3 (P0.3): Mark original as adjusted - State transition: TaxApproved → Adjusted
        /// </summary>
        public void MarkAsAdjusted()
        {
            if (Status != InvoiceStatus.TaxApproved)
                throw new InvalidOperationException($"Cannot mark as adjusted in status {Status}. Expected: TaxApproved");

            Status = InvoiceStatus.Adjusted;
            UpdateAudit();
        }

        /// <summary>
        /// W3 (P0.3): Mark original as replaced - State transition: TaxApproved → Replaced
        /// </summary>
        public void MarkAsReplaced()
        {
            if (Status != InvoiceStatus.TaxApproved)
                throw new InvalidOperationException($"Cannot mark as replaced in status {Status}. Expected: TaxApproved");

            Status = InvoiceStatus.Replaced;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Invoice Item ID - Strongly-typed ID for InvoiceItem
    /// </summary>
    public record InvoiceItemId(Guid Value)
    {
        public static implicit operator Guid(InvoiceItemId id) => id.Value;
        public static implicit operator InvoiceItemId(Guid value) => new(value);
        public static InvoiceItemId FromGuid(Guid value) => new(value);
    }

    /// <summary>
    /// Invoice Item - Line item for electronic invoice (HKD mandatory per Nghị định 123/2020/NĐ-CP)
    /// Domain Purity: NO EF Core, NO DbContext, NO DataAnnotations
    /// </summary>
    public class InvoiceItem : BaseEntity
    {
        public new InvoiceItemId Id { get; protected set; } = new InvoiceItemId(Guid.NewGuid());
        public ElectronicInvoiceId InvoiceId { get; protected set; } = null!;

        /// <summary>
        /// Mã hàng hóa/dịch vụ
        /// </summary>
        public string ItemCode { get; protected set; } = string.Empty;

        /// <summary>
        /// Tên hàng hóa/dịch vụ
        /// </summary>
        public string ItemName { get; protected set; } = string.Empty;

        /// <summary>
        /// Đơn vị tính
        /// </summary>
        public string Unit { get; protected set; } = string.Empty;

        /// <summary>
        /// Số lượng
        /// </summary>
        public decimal Quantity { get; protected set; }

        /// <summary>
        /// Đơn giá
        /// </summary>
        public decimal UnitPrice { get; protected set; }

        /// <summary>
        /// Thuế suất (%)
        /// </summary>
        public decimal VatRate { get; protected set; }

        /// <summary>
        /// Thành tiền (Quantity * UnitPrice)
        /// </summary>
        public decimal Amount { get; protected set; }

        /// <summary>
        /// Tiền thuế (Amount * VatRate / 100)
        /// </summary>
        public decimal VatAmount { get; protected set; }

        // Navigation
        public virtual ElectronicInvoice Invoice { get; protected set; } = null!;

        protected InvoiceItem() { }

        public InvoiceItem(
            TenantId tenantId,
            ElectronicInvoiceId invoiceId,
            string itemCode,
            string itemName,
            string unit,
            decimal quantity,
            decimal unitPrice,
            decimal vatRate)
            : base(tenantId)
        {
            InvoiceId = invoiceId;
            ItemCode = itemCode;
            ItemName = itemName;
            Unit = unit;
            Quantity = quantity;
            UnitPrice = unitPrice;
            VatRate = vatRate;
            Amount = quantity * unitPrice;
            VatAmount = Amount * vatRate / 100;
        }
    }

    /// <summary>
    /// Invoice Aggregate - Root entity with enforced state machine
    /// Ensures business rules are enforced at domain level
    /// </summary>
    public class InvoiceAggregate : BaseEntity
    {
        public ElectronicInvoiceId InvoiceId { get; protected set; } = null!;
        public InvoiceStatus Status { get; protected set; }
        public ElectronicInvoice Invoice { get; protected set; } = null!;

        protected InvoiceAggregate() { }

        public InvoiceAggregate(ElectronicInvoice invoice)
        {
            Invoice = invoice;
            InvoiceId = invoice.InvoiceId;
            Status = invoice.Status;
        }

        /// <summary>
        /// Submit invoice - Enforced state transition
        /// </summary>
        public void Submit()
        {
            if (Status != InvoiceStatus.Draft)
                throw new InvalidOperationException($"Cannot submit invoice in status {Status}. Expected: Draft");

            Invoice.Submit();
            Status = Invoice.Status;
            UpdateAudit();
        }

        /// <summary>
        /// Mark as sent to provider - Enforced state transition
        /// </summary>
        public void MarkAsSentToProvider(ProviderId providerId)
        {
            if (Status != InvoiceStatus.PendingSend)
                throw new InvalidOperationException($"Cannot mark as sent in status {Status}. Expected: PendingSend");

            Invoice.MarkAsSentToProvider(providerId);
            Status = Invoice.Status;
            UpdateAudit();
        }

        /// <summary>
        /// Mark as tax approved - Enforced state transition
        /// </summary>
        public void MarkAsTaxApproved(string providerInvoiceNumber)
        {
            if (Status != InvoiceStatus.SentToProvider)
                throw new InvalidOperationException($"Cannot mark as approved in status {Status}. Expected: SentToProvider");

            Invoice.MarkAsTaxApproved(providerInvoiceNumber);
            Status = Invoice.Status;
            UpdateAudit();
        }

        /// <summary>
        /// Mark as failed - Enforced state transition
        /// </summary>
        public void MarkAsFailed(string failureReason)
        {
            if (Status != InvoiceStatus.SentToProvider)
                throw new InvalidOperationException($"Cannot mark as failed in status {Status}. Expected: SentToProvider");

            Invoice.MarkAsFailed(failureReason);
            Status = Invoice.Status;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Outbox Event - Atomic link to Invoice for reliable async processing
    /// Domain Purity: NO EF Core, NO DbContext
    /// </summary>
    public class OutboxEvent : BaseEntity
    {
        public Guid OutboxEventId { get; protected set; } = Guid.NewGuid();
        public ElectronicInvoiceId InvoiceId { get; protected set; } = null!;
        public string EventType { get; protected set; } = string.Empty;
        public string EventData { get; protected set; } = string.Empty;
        public EventStatus Status { get; protected set; } = EventStatus.Pending;
        public DateTime? ProcessedAt { get; protected set; }
        public int RetryCount { get; protected set; }
        public string? ErrorDetails { get; protected set; }

        // Phase 3 (Multi-VPS Checkout): Routing key for NATS subject.
        // When set, NatsSyncWorker.BuildSubject appends ".{routingKey}" to the subject.
        // Used for ShopInstanceId routing — only the correct ShopERP receives the event.
        public string? RoutingKey { get; protected set; }

        // VALCN v2.0 Phase 1 — CorrelationId for event traceability (additive, nullable)
        // Set = Order.Id for trace Order → OutboxEvent → AccountingEntry.
        // Null = legacy event (pre-Phase 1).
        public Guid? CorrelationId { get; protected set; }

        protected OutboxEvent() { }

        public OutboxEvent(
            TenantId tenantId,
            ElectronicInvoiceId invoiceId,
            string eventType,
            string eventData,
            string? routingKey = null,
            Guid? correlationId = null)
            : base(tenantId)
        {
            InvoiceId = invoiceId;
            EventType = eventType;
            EventData = eventData;
            Status = EventStatus.Pending;
            RetryCount = 0;
            RoutingKey = routingKey;
            CorrelationId = correlationId;
        }

        /// <summary>
        /// Mark as processed
        /// </summary>
        public void MarkAsProcessed()
        {
            Status = EventStatus.Processed;
            ProcessedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>
        /// Mark as failed with retry increment
        /// </summary>
        public void MarkAsFailed(string errorDetails)
        {
            Status = EventStatus.Failed;
            ErrorDetails = errorDetails;
            RetryCount++;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Submit Attempt - Track provider submission attempts for safe failover
    /// Domain Purity: NO EF Core, NO DbContext
    /// </summary>
    public class SubmitAttempt : BaseEntity
    {
        public Guid SubmitAttemptId { get; protected set; } = Guid.NewGuid();
        public ElectronicInvoiceId InvoiceId { get; protected set; } = null!;
        public ProviderId ProviderId { get; protected set; } = null!;
        public DateTime AttemptedAt { get; protected set; }
        public bool Success { get; protected set; }
        public string? ErrorMessage { get; protected set; }
        public int AttemptNumber { get; protected set; }

        protected SubmitAttempt() { }

        public SubmitAttempt(
            TenantId tenantId,
            ElectronicInvoiceId invoiceId,
            ProviderId providerId,
            int attemptNumber)
            : base(tenantId)
        {
            InvoiceId = invoiceId;
            ProviderId = providerId;
            AttemptedAt = DateTime.UtcNow;
            Success = false;
            AttemptNumber = attemptNumber;
        }

        /// <summary>
        /// Mark attempt as successful
        /// </summary>
        public void MarkAsSuccessful()
        {
            Success = true;
            UpdateAudit();
        }

        /// <summary>
        /// Mark attempt as failed
        /// </summary>
        public void MarkAsFailed(string errorMessage)
        {
            Success = false;
            ErrorMessage = errorMessage;
            UpdateAudit();
        }
    }

    /// <summary>
    /// HKD Revenue Classification - Revenue group classification per TT152-2025/TT-BTC
    /// Domain Purity: NO EF Core, NO DbContext
    /// </summary>
    public class HKDRevenueClassification : BaseEntity
    {
        public Guid ClassificationId { get; protected set; } = Guid.NewGuid();
        public TenantId TenantId { get; protected set; } = null!;
        public AccountingPeriod Period { get; protected set; } = null!;
        public decimal TotalRevenue { get; protected set; }
        public HKDRevenueGroup RevenueGroup { get; protected set; }
        public DateTime CalculatedAt { get; protected set; }

        protected HKDRevenueClassification() { }

        public HKDRevenueClassification(
            TenantId tenantId,
            AccountingPeriod period,
            decimal totalRevenue,
            HKDRevenueGroup revenueGroup)
            : base(tenantId)
        {
            TenantId = tenantId;
            Period = period;
            TotalRevenue = totalRevenue;
            RevenueGroup = revenueGroup;
            CalculatedAt = DateTime.UtcNow;
        }

        /// <summary>
        /// Calculate revenue group based on 2026 regulatory thresholds
        /// (Luật Thuế GTGT/TNCN sửa đổi 2025 + ND 117/2025 + NQ 198/2025/QH15).
        /// Wave 5c (2026-07-03): thresholds updated 500M/1B/3B → 1B/3B/50B.
        ///   Group1: ≤ 1B (không chịu thuế)
        ///   Group2: > 1B - ≤ 3B (GTGT + TNCN theo tỷ lệ ngành nghề)
        ///   Group3: > 3B - ≤ 50B (TNCN bắt buộc theo lợi nhuận 17%)
        ///   Group4: > 50B (TNCN bắt buộc theo lợi nhuận 20%)
        /// </summary>
        public static HKDRevenueGroup CalculateGroup(decimal totalRevenue)
        {
            if (totalRevenue <= 1_000_000_000) return HKDRevenueGroup.Group1;
            if (totalRevenue <= 3_000_000_000) return HKDRevenueGroup.Group2;
            if (totalRevenue <= 50_000_000_000) return HKDRevenueGroup.Group3;
            return HKDRevenueGroup.Group4;
        }

        /// <summary>
        /// Calculate TNCN (Thuế Thu nhập cá nhân) per 2026 regulatory formulas
        /// (Luật Thuế TNCN sửa đổi 2025 + ND 117/2025 + NQ 198/2025/QH15).
        /// Wave 5c (2026-07-03): replaces hardcoded 5%/10% + flat Revenue×rate formulas.
        ///   Group1: 0 (không chịu thuế TNCN — doanh thu ≤ 1B)
        ///   Group2: (totalRevenue - 1B) × industryRate  (trừ ngưỡng 1B trước khi áp suất thuế)
        ///   Group3: (totalRevenue - totalExpense) × 17%  (bắt buộc theo lợi nhuận)
        ///   Group4: (totalRevenue - totalExpense) × 20%  (bắt buộc theo lợi nhuận)
        /// </summary>
        /// <param name="group">Revenue group (determined by CalculateGroup)</param>
        /// <param name="totalRevenue">Total annual revenue (doanh thu)</param>
        /// <param name="totalExpense">Total annual deductible expense (chi phí) — used for Group3/4 profit-based formula</param>
        /// <param name="industryRate">Industry-specific TNCN rate as fraction (e.g., 0.005m = 0.5%) — used for Group2 revenue-based formula (per ND 117/2025)</param>
        /// <returns>TNCN amount in VND</returns>
        public static decimal CalculateTNCN(HKDRevenueGroup group, decimal totalRevenue, decimal totalExpense, decimal industryRate)
        {
            return group switch
            {
                HKDRevenueGroup.Group1 => 0m,                                              // ≤1B: không chịu thuế
                HKDRevenueGroup.Group2 => Math.Max(0m, totalRevenue - 1_000_000_000m) * industryRate,  // (Doanh thu - 1B) × rate
                HKDRevenueGroup.Group3 => (totalRevenue - totalExpense) * 0.17m,          // (Doanh thu - chi phí) × 17%
                HKDRevenueGroup.Group4 => (totalRevenue - totalExpense) * 0.20m,          // (Doanh thu - chi phí) × 20%
                _ => 0m
            };
        }

        /// <summary>
        /// Calculate GTGT (Thuế Giá trị gia tăng) per 2026 regulatory formulas.
        /// Wave 5c (2026-07-03): Group1 exemption (revenue ≤ 1B → GTGT = 0).
        ///   Group1: 0 (exemption — không chịu thuế GTGT)
        ///   Group2/3/4: totalRevenue × industryRate (theo suất thuế ngành nghề per ND 117/2025)
        /// </summary>
        /// <param name="group">Revenue group (determined by CalculateGroup)</param>
        /// <param name="totalRevenue">Total annual revenue (doanh thu)</param>
        /// <param name="industryRate">Industry-specific GTGT rate as fraction (e.g., 0.01m = 1%) — per ND 117/2025</param>
        /// <returns>GTGT amount in VND</returns>
        public static decimal CalculateGTGT(HKDRevenueGroup group, decimal totalRevenue, decimal industryRate)
        {
            return group == HKDRevenueGroup.Group1 ? 0m : totalRevenue * industryRate;
        }
    }

    /// <summary>
    /// Provider Configuration - Multi-tenant provider configuration
    /// Domain Purity: NO EF Core, NO DbContext
    /// </summary>
    public class ProviderConfiguration : BaseEntity
    {
        public Guid ConfigurationId { get; protected set; } = Guid.NewGuid();
        public new TenantId TenantId { get; protected set; } = null!;
        public ProviderId ProviderId { get; protected set; } = null!;
        public string ProviderName { get; protected set; } = string.Empty;
        public bool IsActive { get; protected set; }
        public int Priority { get; protected set; } // 1 = Primary, 2 = Fallback 1, etc.
        public string ConfigurationData { get; protected set; } = string.Empty; // JSON string
        public ProviderStatus Status { get; protected set; } = ProviderStatus.Active;

        protected ProviderConfiguration() { }

        public ProviderConfiguration(
            TenantId tenantId,
            ProviderId providerId,
            string providerName,
            bool isActive,
            int priority,
            string configurationData)
            : base(tenantId)
        {
            TenantId = tenantId;
            ProviderId = providerId;
            ProviderName = providerName;
            IsActive = isActive;
            Priority = priority;
            ConfigurationData = configurationData;
            Status = ProviderStatus.Active;
        }

        /// <summary>
        /// Update provider status
        /// </summary>
        public void UpdateStatus(ProviderStatus status)
        {
            Status = status;
            UpdateAudit();
        }

        /// <summary>
        /// Update configuration data
        /// </summary>
        public void UpdateConfiguration(string configurationData)
        {
            ConfigurationData = configurationData;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Domain Event: Invoice Submitted
    /// </summary>
    public record InvoiceSubmitted(ElectronicInvoiceId InvoiceId, TenantId TenantId, DateTime OccurredAt);

    /// <summary>
    /// Domain Event: Invoice Confirmed (Tax Approved)
    /// </summary>
    public record InvoiceConfirmed(ElectronicInvoiceId InvoiceId, TenantId TenantId, string ProviderInvoiceNumber, DateTime OccurredAt);

    /// <summary>
    /// Domain Event: Invoice Rejected
    /// </summary>
    public record InvoiceRejected(ElectronicInvoiceId InvoiceId, TenantId TenantId, string RejectionReason, DateTime OccurredAt);

    /// <summary>
    /// Pending Invoice Queue - Batch processing for anonymous retail invoices
    /// UC1 Feature: Queue orders for batch invoice processing at 23:00 or threshold 500
    /// </summary>
    public class PendingInvoiceQueue : BaseEntity
    {
        public Guid QueueId { get; protected set; } = Guid.NewGuid();
        public OrderId OrderId { get; protected set; } = null!;
        public new TenantId TenantId { get; protected set; } = null!;
        public decimal TotalAmount { get; protected set; }
        public decimal VatAmount { get; protected set; }
        public PendingInvoiceStatus Status { get; protected set; } = PendingInvoiceStatus.PendingInvoice;
        public int RetryCount { get; protected set; } = 0;
        public string? ErrorMessage { get; protected set; }
        public DateTime? ProcessedAt { get; protected set; }
        public new DateTime CreatedAt { get; protected set; } = DateTime.UtcNow;

        // Edge-Cell S1/T4: obligation-time vs submission-time split. Vietnamese e-invoice law
        // obliges invoice issuance at the time of sale — when the cell is offline the obligation
        // still arises at sale time, so IssuedAt must be preserved immutably while SubmittedAt
        // is only set when the provider posting actually happens on reconnect.
        public DateTime IssuedAt { get; protected set; } = DateTime.UtcNow;
        public DateTime? SubmittedAt { get; protected set; }
        /// <summary>Linked ElectronicInvoice once created on the submission path — retry-safe resume point.</summary>
        public Guid? InvoiceId { get; protected set; }

        protected PendingInvoiceQueue() { }

        public PendingInvoiceQueue(TenantId tenantId, OrderId orderId, decimal totalAmount, decimal vatAmount, DateTime? issuedAt = null)
            : base(tenantId)
        {
            TenantId = tenantId;
            OrderId = orderId;
            TotalAmount = totalAmount;
            VatAmount = vatAmount;
            IssuedAt = issuedAt ?? DateTime.UtcNow;
        }

        /// <summary>Link the created invoice so a crash between create and submit resumes instead of duplicating.</summary>
        public void LinkInvoice(Guid invoiceId)
        {
            if (InvoiceId is not null && InvoiceId != invoiceId)
            {
                throw new InvalidOperationException("PendingInvoiceQueue invoice link is immutable once set");
            }
            InvoiceId = invoiceId;
            UpdateAudit();
        }

        /// <summary>T4: submission complete — SubmittedAt is set ONLY here, never at queue time.</summary>
        public void MarkAsSubmitted()
        {
            Status = PendingInvoiceStatus.Invoiced;
            SubmittedAt = DateTime.UtcNow;
            ProcessedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>
        /// Mark invoice as being processed
        /// </summary>
        public void MarkAsProcessing()
        {
            Status = PendingInvoiceStatus.Processing;
            UpdateAudit();
        }

        /// <summary>
        /// Mark invoice as successfully processed
        /// </summary>
        public void MarkAsProcessed()
        {
            Status = PendingInvoiceStatus.Invoiced;
            ProcessedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>
        /// Mark invoice as failed with error message
        /// </summary>
        public void MarkAsFailed(string error)
        {
            RetryCount++;
            ErrorMessage = error;
            Status = PendingInvoiceStatus.Failed;
            UpdateAudit();
        }

        /// <summary>
        /// Reset invoice for retry attempt
        /// </summary>
        public void ResetForRetry()
        {
            Status = PendingInvoiceStatus.PendingInvoice;
            ErrorMessage = null;
            UpdateAudit();
        }
    }

    // ====================== WAVE 14: API KEY ENTITY ======================

    /// <summary>
    /// Wave 14: API Key entity for HMAC request signing.
    /// Supports per-tenant API keys with HMAC-SHA256 shared secret.
    /// Secret is stored as BCrypt hash; raw secret returned only at creation time.
    /// </summary>
    public class ApiKey
    {
        public Guid Id { get; private set; }
        public Guid TenantId { get; private set; }
        public string Name { get; private set; }
        /// <summary>BCrypt hash of the shared secret (HMAC key).</summary>
        public string SecretHash { get; private set; }
        public bool IsActive { get; private set; }
        public DateTime CreatedAt { get; private set; }
        public DateTime ExpiresAt { get; private set; }
        public DateTime? LastUsedAt { get; private set; }
        public DateTime? RevokedAt { get; private set; }

        // EF Core constructor
        private ApiKey() { Name = string.Empty; SecretHash = string.Empty; }

        public ApiKey(Guid tenantId, string name, string secretHash, int expirationDays = 90)
        {
            Id = Guid.NewGuid();
            TenantId = tenantId;
            Name = name;
            SecretHash = secretHash;
            IsActive = true;
            CreatedAt = DateTime.UtcNow;
            ExpiresAt = DateTime.UtcNow.AddDays(expirationDays);
        }

        public void Revoke()
        {
            IsActive = false;
            RevokedAt = DateTime.UtcNow;
        }

        public void RecordUsage()
        {
            LastUsedAt = DateTime.UtcNow;
        }

        public bool IsExpired() => DateTime.UtcNow > ExpiresAt;
        public bool IsValid() => IsActive && !IsExpired();
    }

    // ====================== VAS ENTERPRISE REPORTS — Domain Records (Wave 2) ======================
    // D5 approved: Domain modification for VAS Enterprise Financial Reports (TT 99/2025 + TT 133/2016 + TT 58/2026)
    // D9 approved: HKD↔DN conversion = Option B (New Tenant + Link)
    // Review 2026-07-04: BCTC records use ReportItemCode (Mã chỉ tiêu) + 2-column comparative (Ending/Opening)
    //   per Vietnamese accounting law (Mẫu B01-DN/B02-DN/B03-DN). NOT AccountCode-based (that's Trial Balance).
    // Domain Purity: NO EF Core, NO DbContext, NO DataAnnotations — records only

    /// <summary>
    /// Tenant business type — determines which accounting standard applies.
    /// Wave 2 (D9): drives feature flag routing in W8.
    /// </summary>
    public enum TenantType
    {
        HKD = 1,                    // Hộ kinh doanh (TT 152/2025/TT-BTC)
        Enterprise_SuperSmall = 2,  // DN siêu nhỏ (TT 58/2026)
        Enterprise_SME = 3,         // DN vừa và nhỏ (TT 133/2016)
        Enterprise_Large = 4,       // DN lớn (TT 99/2025)
        HTX = 5                     // Hợp tác xã (TT 71/2024/TT-BTC) — 2026-10-01 (append-only, KHÔNG đổi thứ tự)
    }

    /// <summary>
    /// Account classification for chart-of-accounts mapping (W3).
    /// Contra accounts (e.g., TK 214) are typed as their parent group (Asset) with IsNormalCredit=true on AccountChartEntry.
    /// </summary>
    public enum AccountType { Asset, Liability, Equity, Revenue, Expense }

    /// <summary>Vietnamese accounting standards supported by VAS module (D1 approved scope).</summary>
    public enum AccountingStandard { TT99_2025, TT133_2016, TT58_2026, TT71_2024 } // TT71_2024: Chế độ kế toán HTX (append-only, 2026-10-01)

    /// <summary>
    /// B 03-DN method: TT 99 requires both direct + indirect methods.
    /// Direct: trình bày từng luồng tiền thu/chi.
    /// Indirect: điều chỉnh lợi nhuận ròng → luồng tiền HĐKD.
    /// </summary>
    public enum CashFlowMethod { Direct, Indirect }

    /// <summary>
    /// Chuẩn cấu trúc một dòng Chỉ tiêu Báo cáo Tài chính theo pháp luật Việt Nam.
    /// Sử dụng Mã chỉ tiêu (ReportItemCode), KHÔNG dùng AccountCode.
    /// Bắt buộc có 2 cột số liệu để đối chiếu thời kỳ (Số cuối kỳ / Số đầu năm).
    /// </summary>
    public record FinancialStatementLine(
        string ReportItemCode,      // Mã chỉ tiêu (VD: "100", "110", "01", "20")
        string ReportItemName,      // Tên chỉ tiêu (VD: "Tài sản ngắn hạn", "Doanh thu bán hàng")
        decimal EndingAmount,       // Số cuối kỳ / Năm nay
        decimal OpeningAmount,      // Số đầu năm / Năm trước (So sánh)
        int Level,                  // Cấp bậc phân cấp cha-con trình bày UI
        bool IsNormalNegative       // Hiển thị số âm trong ngoặc đơn VD: (20,000,000)
    );

    // ── 1. BÁO CÁO TÌNH HÌNH TÀI CHÍNH (Mẫu B01-DN / B01-DNN) ───────────────────────────
    // Invariant: TotalAssetsEnding == TotalLiabilitiesAndEquityEnding (enforced at factory/service in W4).
    // No IsBalanced flag — unbalanced data throws, never stored.
    public record BalanceSheet(
        TenantId TenantId, AccountingPeriod Period, DateTime GeneratedAt,
        IEnumerable<FinancialStatementLine> Assets,
        IEnumerable<FinancialStatementLine> Liabilities,
        IEnumerable<FinancialStatementLine> Equity,
        decimal TotalAssetsEnding, decimal TotalAssetsOpening,
        decimal TotalLiabilitiesAndEquityEnding, decimal TotalLiabilitiesAndEquityOpening
    );

    // ── 2. BÁO CÁO KẾT QUẢ HOẠT ĐỘNG KINH DOANH (Mẫu B02-DN / B02-DNN) ────────────────
    // VA-FI-MVP2 (approved 2026-08-21): Added 4 additive fields (default = 0m) exposing
    // COGS + OpEx that IncomeStatementService already computes internally but did not expose.
    // Backward compatible: 3 existing `new IncomeStatement(...)` call sites use named args
    // with default values → compile OK, existing tests not broken (they read Lines directly).
    // Precedent: VALCN v2.0 Phase 1 (AccountingEntry.CorrelationId + Order.PlatformFeeAmount).
    public record IncomeStatement(
        TenantId TenantId, AccountingPeriod Period, DateTime GeneratedAt,
        decimal TotalRevenueEnding, decimal TotalRevenueOpening,
        decimal NetProfitEnding, decimal NetProfitOpening,
        IEnumerable<FinancialStatementLine> Lines,
        // === VA-FI-MVP2 additive fields (default = 0m, backward compat) ===
        decimal TotalCogsEnding = 0m, decimal TotalCogsOpening = 0m,
        decimal TotalOpExEnding = 0m, decimal TotalOpExOpening = 0m
    );

    // ── 3. BÁO CÁO LƯU CHUYỂN TIỀN TỆ (Mẫu B03-DN / B03-DNN) ──────────────────────────
    public record CashFlowStatement(
        TenantId TenantId, AccountingPeriod Period, DateTime GeneratedAt,
        CashFlowMethod Method,
        decimal OpeningCash, decimal ClosingCash, decimal NetChange,
        IEnumerable<FinancialStatementLine> OperatingActivities,
        IEnumerable<FinancialStatementLine> InvestingActivities,
        IEnumerable<FinancialStatementLine> FinancingActivities
    );

    // ── 4. BẢN THUYẾT MINH BCTC (Mẫu B 09-DN — TT 99/2025/TT-BTC Phụ lục IV) ──────────
    /// <summary>
    /// B 09-DN: Bản thuyết minh BCTC — báo cáo dạng văn bản thuyết minh (không phải bảng số liệu).
    /// Gồm 5 phần: I (Đặc điểm HĐ), II (Kỳ KT + tiền tệ), III (Chuẩn mực KT), IV (Chính sách KT — 29 mục), X (Sửa đổi).
    /// Source: REFERENCE_B09DN_official.md — verified from vplsdms.vn Phụ lục IV TT 99.
    /// </summary>
    public record NoteSection(
        string SectionCode,         // "I", "II", "III", "IV", "X" (phần) hoặc "I.1", "IV.7" (mục con)
        string SectionTitle,        // "ĐẶC ĐIỂM HOẠT ĐỘNG"
        int Level,                  // 1 = phần, 2 = mục con
        string Content,             // Nội dung thuyết minh (text)
        IEnumerable<NoteSection>? SubSections  // Mục con (VD: I.1, I.2...); null cho phần không có con
    );

    public record FinancialStatementNotes(
        TenantId TenantId,
        AccountingPeriod Period,
        DateTime GeneratedAt,
        AccountingStandard Standard,
        IEnumerable<NoteSection> Sections
    );

    // TrialBalance already exists above (Domain.cs ~line 1518) — keep as-is, W4 service wraps with TenantId.

    // ── TT 99 REPORT TEMPLATES (Phase 4 — verified from Phụ lục IV TT 99/2025/TT-BTC) ──
    /// <summary>
    /// One line in a TT 99 report template: maps Mã số chỉ tiêu → list of account codes.
    /// Level 1 = section header (TÀI SẢN NGẮN HẠN), Level 2 = group (Tiền), Level 3 = account detail.
    /// IsCalculated = true means this line is a sum of child lines (section/group headers).
    /// IsCalculated = false means this line maps directly to specific account codes.
    /// </summary>
    public record Tt99TemplateLine(
        string ReportItemCode,       // "100", "110", "111"
        string ReportItemName,       // "Tài sản ngắn hạn", "Tiền và tương đương tiền"
        int Level,                   // 1 = section, 2 = group, 3 = account detail
        string[] AccountCodes,       // TK codes that roll up into this line (empty for calculated)
        bool IsCalculated,           // true = sum of children, false = direct from accounts
        bool IsNormalNegative        // display convention (parentheses for negative)
    );

    /// <summary>
    /// TT 99 report template: a complete set of template lines for one report form (B 01-DN, B 02-DN, B 03-DN).
    /// </summary>
    public record Tt99ReportTemplate(
        AccountingStandard Standard,
        string ReportForm,           // "B01-DN", "B02-DN", "B03-DN"
        IReadOnlyList<Tt99TemplateLine> Lines
    );

    // ── 4. SỐ DƯ ĐẦU KỲ (Mở sổ / Khởi tạo dữ liệu) ─────────────────────────────────────
    public record OpeningBalance(
        TenantId TenantId, AccountingPeriod Period,
        IEnumerable<OpeningBalanceLine> Lines
    );
    public record OpeningBalanceLine(string AccountCode, decimal DebitOpening, decimal CreditOpening);

    /// <summary>
    /// In-memory chart-of-accounts entry. Storage decision (DB vs dictionary) deferred to W3.
    /// IsNormalCredit: true for contra accounts (e.g., TK 214 Hao mòn TSCĐ) — normal credit balance.
    /// </summary>
    public record AccountChartEntry(
        string AccountCode, string AccountName, AccountType Type,
        AccountingStandard Standard, bool IsNormalCredit
    );

    // ============================================================
    // COMMUNITY COMMERCE SPRINT 0 — v1.2 (11 entities + 9 enums)
    // Single-Identity Pattern: all entities use BaseEntity.Id directly (no business key VO).
    // Cross-tenant on Gateway PG; tenant-scoped on ShopERP SQLite via IMustHaveTenant.
    // ============================================================

    // --- 9 Enums (v1.2) ---

    public enum CommunityRoleType
    {
        Shipper = 1,
        Salesman = 2
    }

    public enum DeliveryTaskStatus
    {
        Assigned = 1,
        PickedUp = 2,
        OutForDelivery = 3,
        Delivered = 4,
        Failed = 5,
        Cancelled = 6
    }

    public enum WalletTransactionType
    {
        CODCollection = 1,
        AdvancePayment = 2,
        Commission = 3,
        Withdrawal = 4,
        Settlement = 5,
        Reversal = 6, // v1.1 NEW — negating entry for wrong COD amount
        // Sprint 7 — Reseller mode (additive)
        PlatformFee = 7,         // Reseller: Vạn An giữ margin
        CommunityFund = 8,       // Reseller: quỹ phát triển cộng đồng
        DeliveryFee = 9,         // Reseller: phí giao shipper (tách khỏi COD)
        ExternalPayment = 10,    // Q5 — non-COD Reseller: customer trả Vạn An qua VietQR/card
        CommunityFundSpend = 11, // Q3 — community fund disbursement (SysAdmin rút tiền tái đầu tư)
        // CC-S6-T5 — Collaborator SMS OTP + Deposit Wallet
        Deposit = 12,            // Collaborator nạp tiền vào ví (deposit for SMS OTP fees)
        SmsOtpFee = 13,          // SMS OTP verification fee deducted from deposit wallet
        // Settlement Batch-3 (TC-08, Q1) — shipper nộp tiền COD thu hộ về chủ sở hữu
        Remittance = 14,         // Shipper remits collected COD (Marketplace→shop / Reseller→PlatformWallet)
        TncnWithholding = 15,    // A1: khấu trừ TNCN tại nguồn (liability, không phải ví owner — chỉ metadata link)
        // COD risk control (G3) — shipper bond (ký quỹ COD)
        ShipperBond = 16,        // Admin-confirmed bond deposit — held, không rút được khi đang active
        BondForfeit = 17         // Bond trừ khi shipper quá SLA nộp COD (bù cho PlatformWallet)
    }

    public enum CommissionStatus
    {
        Pending = 1,
        Paid = 2,
        // v1.2 NEW — risk scoring outcomes
        Rejected = 3, // RiskScore>=80 auto-reject hoặc admin
        Held = 4      // RiskScore 60-79 hold 48h
    }

    public enum BonusStatus // v1.1 NEW
    {
        None = 0,
        Pending = 1,
        Paid = 2
    }

    public enum AttributionStatus // v1.1 NEW, v1.2: + Rejected, Held
    {
        Pending = 1,
        Paid = 2,
        Rejected = 3, // v1.2 NEW — RiskScore>=80 auto-reject hoặc admin
        Held = 4      // v1.2 NEW — RiskScore 60-79 hold 48h
    }

    public enum FraudEntityType // v1.2 NEW
    {
        Customer = 1,
        Order = 2,
        SalesReferral = 3,
        AppInstallAttribution = 4,
        DeviceRegistration = 5
    }

    public enum FraudFlagType // v1.2 NEW
    {
        SelfDeal = 1,              // salesman + customer cùng fingerprint
        AccountFarming = 2,        // 1 device nhiều accounts
        BotBehavior = 3,           // app-install <30s, >3 accounts/device/day
        WashTrading = 4,           // order → cancel → re-order
        SuspiciousFingerprint = 5, // fingerprint match blacklisted
        DeviceLimitExceeded = 6,   // >3 devices per customer
        HighRiskScore = 7,         // RiskScore>=60 catch-all
        // COD risk control (G2, Option A approved): shipper thu COD quá
        // Community_RemitSlaHours chưa nộp — raised by RemittanceSlaJob.
        RemittanceOverdue = 8
    }

    public enum FraudFlagStatus // v1.2 NEW
    {
        Pending = 1,
        Reviewed = 2,
        Confirmed = 3,
        Dismissed = 4
    }

    // --- 11 Entities (v1.2) ---

    /// <summary>
    /// CommunityRole — assigns Shipper or Salesman role to a Customer.
    /// Salesman gets a 6-char SalesmanCode (uniqueness enforced by DB index + Sprint 4 retry).
    /// </summary>
    public class CommunityRole : BaseEntity
    {
        public Guid CustomerId { get; protected set; }
        public CommunityRoleType RoleType { get; protected set; }
        public DateTime ActivatedAt { get; protected set; }
        public Guid ActivatedBy { get; protected set; }
        public DateTime? DeactivatedAt { get; protected set; }
        public bool IsActive { get; protected set; } = true;
        public string? SalesmanCode { get; protected set; }
        // CC-S6-T5: SMS OTP phone verification (toggle-gated)
        public bool IsPhoneVerified { get; protected set; }
        public DateTime? PhoneVerifiedAt { get; protected set; }

        protected CommunityRole() { }

        public CommunityRole(TenantId tenantId, Guid customerId, CommunityRoleType roleType, Guid activatedBy)
            : base(tenantId)
        {
            CustomerId = customerId;
            RoleType = roleType;
            ActivatedBy = activatedBy;
            ActivatedAt = DateTime.UtcNow;
            IsActive = true;
            if (roleType == CommunityRoleType.Salesman)
                SalesmanCode = GenerateSalesmanCode();
        }

        public void Deactivate()
        {
            IsActive = false;
            DeactivatedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>
        /// CC-S6-T5: Mark phone as verified via SMS OTP.
        /// Called after successful OTP verification when toggle is ON.
        /// </summary>
        public void MarkPhoneVerified()
        {
            IsPhoneVerified = true;
            PhoneVerifiedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        /// <summary>
        /// Issue #175: Ensure the SalesmanCode invariant for legacy rows.
        /// Roles created before the constructor assigned SalesmanCode (or inserted via raw SQL
        /// without a code) have a NULL SalesmanCode. GetCompositeSalesmanQrAsync would return null
        /// → "Không thể tạo mã QR" even though the role + referral config exist.
        /// Returns true when a new code was generated (caller persists + retries on unique collision).
        /// </summary>
        public bool EnsureSalesmanCode()
        {
            if (RoleType != CommunityRoleType.Salesman || !string.IsNullOrEmpty(SalesmanCode))
                return false;
            SalesmanCode = GenerateSalesmanCode();
            UpdateAudit();
            return true;
        }

        /// <summary>
        /// Issue #175: Force-regenerate SalesmanCode after a unique-index collision on save.
        /// </summary>
        public void RegenerateSalesmanCode()
        {
            if (RoleType != CommunityRoleType.Salesman) return;
            SalesmanCode = GenerateSalesmanCode();
            UpdateAudit();
        }

        private static string GenerateSalesmanCode()
        {
            // 6 chars, uppercase alphanumeric, exclude ambiguous chars (0, O, I, 1)
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var random = new Random();
            return new string(Enumerable.Repeat(chars, 6).Select(s => s[random.Next(s.Length)]).ToArray());
        }
    }

    /// <summary>
    /// DeliveryTask — shipper's delivery assignment for an order. State machine:
    /// Assigned → PickedUp → OutForDelivery → Delivered | Failed | Cancelled.
    /// </summary>
    public class DeliveryTask : BaseEntity
    {
        public Guid OrderId { get; protected set; }
        public Guid ShipperId { get; protected set; }
        public DeliveryTaskStatus Status { get; protected set; } = DeliveryTaskStatus.Assigned;
        public DateTime AssignedAt { get; protected set; }
        public DateTime? PickedUpAt { get; protected set; }
        public DateTime? OutForDeliveryAt { get; protected set; }
        public DateTime? DeliveredAt { get; protected set; }
        public DateTime? FailedAt { get; protected set; }
        public string? FailureReason { get; protected set; }
        public double ShopLat { get; protected set; }
        public double ShopLng { get; protected set; }
        public double? CustomerLat { get; protected set; }
        public double? CustomerLng { get; protected set; }

        protected DeliveryTask() { }

        public DeliveryTask(TenantId tenantId, Guid orderId, Guid shipperId, double shopLat, double shopLng, double? customerLat = null, double? customerLng = null)
            : base(tenantId)
        {
            OrderId = orderId;
            ShipperId = shipperId;
            Status = DeliveryTaskStatus.Assigned;
            AssignedAt = DateTime.UtcNow;
            ShopLat = shopLat;
            ShopLng = shopLng;
            CustomerLat = customerLat;
            CustomerLng = customerLng;
        }

        public void MarkPickedUp()
        {
            if (Status != DeliveryTaskStatus.Assigned)
                throw new InvalidOperationException($"Cannot transition from {Status} to PickedUp");
            Status = DeliveryTaskStatus.PickedUp;
            PickedUpAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void MarkOutForDelivery()
        {
            if (Status != DeliveryTaskStatus.PickedUp)
                throw new InvalidOperationException($"Cannot transition from {Status} to OutForDelivery");
            Status = DeliveryTaskStatus.OutForDelivery;
            OutForDeliveryAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void MarkDelivered()
        {
            if (Status != DeliveryTaskStatus.OutForDelivery)
                throw new InvalidOperationException($"Cannot transition from {Status} to Delivered");
            Status = DeliveryTaskStatus.Delivered;
            DeliveredAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void MarkFailed(string reason)
        {
            if (Status is DeliveryTaskStatus.Delivered or DeliveryTaskStatus.Cancelled)
                throw new InvalidOperationException($"Cannot transition from {Status} to Failed");
            Status = DeliveryTaskStatus.Failed;
            FailedAt = DateTime.UtcNow;
            FailureReason = reason ?? "Unknown";
            UpdateAudit();
        }

        public void Cancel()
        {
            if (Status is DeliveryTaskStatus.Delivered or DeliveryTaskStatus.Failed)
                throw new InvalidOperationException($"Cannot transition from {Status} to Cancelled");
            Status = DeliveryTaskStatus.Cancelled;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Realtime Platform P2 (2026-09-17): discriminator for generic chat + live-location subjects.
    /// A "subject" is any business object that two parties need to talk about and/or track
    /// (an order, a shop profile, a shipment, a job application, a support ticket...).
    /// Stored as a string on Conversation/DeliveryTracking so a module can introduce a subject
    /// without a schema change; the enum is the type-safe handle for the built-in subjects.
    /// </summary>
    public enum RealtimeSubjectType
    {
        /// <summary>Order-scoped chat/tracking (community commerce: customer ↔ shipper).</summary>
        Order = 0,

        /// <summary>Legacy delivery GPS pings — SubjectId is the DeliveryTask id.</summary>
        Delivery = 1,

        /// <summary>Shop profile chat (customer/guest ↔ shop) — SubjectId is the tenant id.</summary>
        Shop = 2,

        /// <summary>Reserved for R3 Logistics (shipment tracking) — no entity exists yet.</summary>
        Shipment = 3,

        /// <summary>Reserved for R3 JobMarket (employer ↔ candidate) — no entity exists yet.</summary>
        JobApplication = 4,

        /// <summary>Support ticket.</summary>
        Ticket = 5,

        /// <summary>Module-defined subject — the module owns the meaning of SubjectId.</summary>
        Custom = 6,

        /// <summary>Salesman ↔ referred customer — SubjectId is the SalesReferral id.</summary>
        Salesman = 7
    }

    /// <summary>
    /// Realtime Platform P2 (2026-09-17): well-known ConversationParticipant role codes.
    /// </summary>
    public static class RealtimeParticipantRole
    {
        public const string Customer = "Customer";
        public const string Guest = "Guest";
        public const string Shop = "Shop";
        public const string Shipper = "Shipper";
    }

    /// <summary>
    /// DeliveryTracking — append-only GPS ping per subject. No update methods by design.
    /// Realtime Platform P2 (2026-09-17): SubjectType/SubjectId/TrackerId are additive.
    /// The legacy DeliveryTaskId column is kept — for delivery pings SubjectId == DeliveryTaskId;
    /// for a generic subject (e.g. Shop) DeliveryTaskId stays Guid.Empty.
    /// </summary>
    public class DeliveryTracking : BaseEntity
    {
        public Guid DeliveryTaskId { get; protected set; }

        /// <summary>Realtime Platform P2: subject discriminator ("Delivery" for legacy delivery pings).</summary>
        public string SubjectType { get; protected set; } = RealtimeSubjectType.Delivery.ToString();

        /// <summary>Realtime Platform P2: tracked subject id (== DeliveryTaskId for delivery pings).</summary>
        public Guid SubjectId { get; protected set; }

        /// <summary>Realtime Platform P2: who emitted the ping (shipper / staff / customer device id).</summary>
        public Guid? TrackerId { get; protected set; }

        public double Latitude { get; protected set; }
        public double Longitude { get; protected set; }
        public DateTime RecordedAt { get; protected set; }

        protected DeliveryTracking() { }

        /// <summary>Legacy ctor — delivery GPS ping keyed by DeliveryTask (backward compatible).</summary>
        public DeliveryTracking(TenantId tenantId, Guid deliveryTaskId, double lat, double lng)
            : this(tenantId, RealtimeSubjectType.Delivery, deliveryTaskId, deliveryTaskId, null, lat, lng)
        {
        }

        /// <summary>Realtime Platform P2: generic ping for any subject type (Shop, Ticket, Shipment...).</summary>
        public DeliveryTracking(TenantId tenantId, RealtimeSubjectType subjectType, Guid subjectId, Guid? trackerId, double lat, double lng)
            : this(tenantId, subjectType, subjectId, Guid.Empty, trackerId, lat, lng)
        {
        }

        private DeliveryTracking(TenantId tenantId, RealtimeSubjectType subjectType, Guid subjectId, Guid deliveryTaskId, Guid? trackerId, double lat, double lng)
            : base(tenantId)
        {
            SubjectType = subjectType.ToString();
            SubjectId = subjectId;
            DeliveryTaskId = deliveryTaskId;
            TrackerId = trackerId;
            Latitude = lat;
            Longitude = lng;
            RecordedAt = DateTime.UtcNow;
        }
        // No update methods — append-only by design
    }

    /// <summary>
    /// Conversation — 1 per subject. Originally 1 per Order (shipper ↔ customer chat);
    /// Realtime Platform P2 (2026-09-17) generalises it with SubjectType/SubjectId so the same
    /// entity serves any subject (Shop profile chat, ticket, shipment...).
    /// </summary>
    public class Conversation : BaseEntity
    {
        public Guid OrderId { get; protected set; }
        public Guid ShipperId { get; protected set; }
        public Guid CustomerId { get; protected set; }

        /// <summary>Realtime Platform P2: subject discriminator ("Order" for community commerce).</summary>
        public string SubjectType { get; protected set; } = RealtimeSubjectType.Order.ToString();

        /// <summary>Realtime Platform P2: subject id (== OrderId for order conversations).</summary>
        public Guid SubjectId { get; protected set; }

        /// <summary>
        /// Interaction Ecosystem I3 (2026-11-29): link to an upstream session — e.g.
        /// "ai-session:{sid}" for the AI→human handoff bridge (link-not-copy, T-I6).
        /// Written once when the conversation is created by a handoff; null otherwise.
        /// </summary>
        public string? ExternalRef { get; protected set; }

        protected Conversation() { }

        public Conversation(TenantId tenantId, Guid orderId, Guid shipperId, Guid customerId)
            : base(tenantId)
        {
            OrderId = orderId;
            SubjectType = RealtimeSubjectType.Order.ToString();
            SubjectId = orderId;
            ShipperId = shipperId;
            CustomerId = customerId;
        }

        /// <summary>
        /// Realtime Platform P2: generic conversation for any subject (Shop, Ticket, Shipment...).
        /// OrderId stays empty for non-order subjects — module-specific columns are unused there.
        /// CustomerId/ShipperId keep the initiator/counterpart pair so existing reads keep working.
        /// </summary>
        public Conversation(TenantId tenantId, RealtimeSubjectType subjectType, Guid subjectId, Guid initiatorId, Guid counterpartId)
            : base(tenantId)
        {
            SubjectType = subjectType.ToString();
            SubjectId = subjectId;
            OrderId = subjectType == RealtimeSubjectType.Order ? subjectId : Guid.Empty;
            CustomerId = initiatorId;
            ShipperId = counterpartId;
        }

        /// <summary>
        /// Realtime Platform P2: generic counterpart assignment (shipper for an order, shop for a
        /// shop chat). For Order subjects this preserves the legacy <see cref="AssignShipper"/>
        /// semantics + exception messages.
        /// </summary>
        public void AssignCounterpart(Guid counterpartId)
        {
            if (SubjectType == RealtimeSubjectType.Order.ToString())
            {
                AssignShipper(counterpartId);
                return;
            }

            if (counterpartId == Guid.Empty)
                throw new ArgumentException("CounterpartId cannot be empty.", nameof(counterpartId));

            if (ShipperId == counterpartId)
                return; // idempotent

            if (ShipperId != Guid.Empty)
                throw new InvalidOperationException("Conversation already assigned to a different counterpart.");

            ShipperId = counterpartId;
            UpdateAudit();
        }

        /// <summary>
        /// CC-S3 fix: Update ShipperId when shipper accepts the order.
        /// Conversation may be created with placeholder ShipperId=Guid.Empty
        /// before a shipper accepts (customer can chat immediately after placing DELIVERY order).
        /// Called by CommunityOrderService.AcceptOrderAsync.
        /// Idempotent: if ShipperId already set to same value, no-op.
        /// Throws if already assigned to a different shipper.
        /// </summary>
        public void AssignShipper(Guid shipperId)
        {
            if (shipperId == Guid.Empty)
                throw new ArgumentException("ShipperId cannot be empty.", nameof(shipperId));

            if (ShipperId == shipperId)
                return; // idempotent

            if (ShipperId != Guid.Empty)
                throw new InvalidOperationException("Conversation already assigned to a different shipper.");

            ShipperId = shipperId;
            UpdateAudit();
        }

        /// <summary>
        /// I3 handoff bridge: stamp the external session link once (first-handoff wins).
        /// Idempotent for the same value; throws when a different ref is already set —
        /// upgrading to N links belongs to a dedicated link entity, not this column.
        /// </summary>
        public void SetExternalRef(string externalRef)
        {
            if (string.IsNullOrWhiteSpace(externalRef))
                throw new ArgumentException("ExternalRef cannot be empty.", nameof(externalRef));
            if (externalRef.Length > 128)
                throw new ArgumentException("ExternalRef cannot exceed 128 characters.", nameof(externalRef));

            if (ExternalRef == externalRef)
                return; // idempotent

            if (ExternalRef != null)
                throw new InvalidOperationException("Conversation already has a different external reference.");

            ExternalRef = externalRef;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Interaction Ecosystem I4 (2026-11-29): well-known conversation action type codes —
    /// allowlist for <see cref="ConversationActionLink.ActionType"/>. Values are stable API
    /// contract; add new types here, never invent ad-hoc strings.
    /// </summary>
    public static class ConversationActionType
    {
        public const string Booking = "booking";
        public const string Order = "order";
        public const string Ticket = "ticket";
        public const string JobApplication = "job_application";
        public const string Custom = "custom";
    }

    /// <summary>
    /// Interaction Ecosystem I4 (2026-11-29): attribution link conversation → economic action
    /// (booking/order/ticket...) created FROM that thread. Drives Conversation-to-Transaction
    /// Rate + Resolution Rate KPIs. Lives next to <see cref="Conversation.ExternalRef"/>
    /// (which is consumed by ai-session handoff and first-handoff-wins) as a dedicated
    /// N-per-conversation link table. Unique per (ConversationId, ActionType, ActionRef) —
    /// creation is idempotent, retries return the existing row.
    /// Single-Identity: PK is BaseEntity.Id, no business-key value object.
    /// </summary>
    public class ConversationActionLink : BaseEntity
    {
        public Guid ConversationId { get; protected set; }
        public string ActionType { get; protected set; } = string.Empty;

        /// <summary>Opaque action identifier — e.g. Booking.PublicBookingCode. Server-validated.</summary>
        public string ActionRef { get; protected set; } = string.Empty;

        /// <summary>Optional display label (offering name, order code…) — ≤200 chars.</summary>
        public string? ActionLabel { get; protected set; }

        /// <summary>Identity that created the link (deviceId or customerId or staff userId).</summary>
        public Guid CreatedByParticipantId { get; protected set; }

        public DateTime CreatedAtUtc { get; protected set; }

        protected ConversationActionLink() { }

        public ConversationActionLink(TenantId tenantId, Guid conversationId, string actionType,
            string actionRef, Guid createdByParticipantId, string? actionLabel = null)
            : base(tenantId)
        {
            if (conversationId == Guid.Empty)
                throw new ArgumentException("ConversationId cannot be empty.", nameof(conversationId));
            if (string.IsNullOrWhiteSpace(actionType))
                throw new ArgumentException("ActionType cannot be empty.", nameof(actionType));
            if (actionType.Length > 32)
                throw new ArgumentException("ActionType cannot exceed 32 characters.", nameof(actionType));
            if (string.IsNullOrWhiteSpace(actionRef))
                throw new ArgumentException("ActionRef cannot be empty.", nameof(actionRef));
            if (actionRef.Length > 128)
                throw new ArgumentException("ActionRef cannot exceed 128 characters.", nameof(actionRef));
            if (actionLabel is { Length: > 200 })
                throw new ArgumentException("ActionLabel cannot exceed 200 characters.", nameof(actionLabel));
            if (createdByParticipantId == Guid.Empty)
                throw new ArgumentException("CreatedByParticipantId cannot be empty.", nameof(createdByParticipantId));

            ConversationId = conversationId;
            ActionType = actionType.Trim().ToLowerInvariant();
            ActionRef = actionRef.Trim();
            ActionLabel = string.IsNullOrWhiteSpace(actionLabel) ? null : actionLabel.Trim();
            CreatedByParticipantId = createdByParticipantId;
            CreatedAtUtc = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Realtime Platform P2 (2026-09-17): generic participant of a Conversation.
    /// Conversation.ShipperId/CustomerId only cover two fixed parties (order chat); a generic
    /// subject (shop, ticket, shipment) can have N participants with distinct roles, and the
    /// "shop" side of a shop chat is a tenant rather than a user.
    /// Single-Identity: PK is BaseEntity.Id, no business-key value object.
    /// </summary>
    public class ConversationParticipant : BaseEntity
    {
        public Guid ConversationId { get; protected set; }
        public Guid ParticipantId { get; protected set; }

        /// <summary>Role within the conversation — see <see cref="RealtimeParticipantRole"/>.</summary>
        public string RoleCode { get; protected set; } = string.Empty;

        public DateTime JoinedAt { get; protected set; }
        public bool IsActive { get; protected set; } = true;

        protected ConversationParticipant() { }

        public ConversationParticipant(TenantId tenantId, Guid conversationId, Guid participantId, string roleCode)
            : base(tenantId)
        {
            if (conversationId == Guid.Empty)
                throw new ArgumentException("ConversationId cannot be empty.", nameof(conversationId));
            if (participantId == Guid.Empty)
                throw new ArgumentException("ParticipantId cannot be empty.", nameof(participantId));
            if (string.IsNullOrWhiteSpace(roleCode))
                throw new ArgumentException("RoleCode cannot be empty.", nameof(roleCode));

            ConversationId = conversationId;
            ParticipantId = participantId;
            RoleCode = roleCode;
            JoinedAt = DateTime.UtcNow;
            IsActive = true;
        }

        public void Deactivate()
        {
            IsActive = false;
            UpdateAudit();
        }

        public void Reactivate()
        {
            IsActive = true;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Message — chat message in a Conversation. IsRead toggled via MarkAsRead.
    /// </summary>
    public class Message : BaseEntity
    {
        public Guid ConversationId { get; protected set; }
        public Guid SenderId { get; protected set; }
        public string Content { get; protected set; } = string.Empty;
        public DateTime SentAt { get; protected set; }
        public bool IsRead { get; protected set; }

        protected Message() { }

        public Message(TenantId tenantId, Guid conversationId, Guid senderId, string content)
            : base(tenantId)
        {
            ConversationId = conversationId;
            SenderId = senderId;
            Content = content;
            SentAt = DateTime.UtcNow;
            IsRead = false;
        }

        public void MarkAsRead()
        {
            IsRead = true;
            UpdateAudit();
        }
    }

    /// <summary>
    /// SalesReferral — composite referral: salesman + product. Per-product commission snapshot.
    /// v1.2: +RiskScore/RiskFactors/HoldUntil + SetRiskScore/MarkHeld/MarkRejected/ApproveAfterHold.
    /// </summary>
    public class SalesReferral : BaseEntity, IMustHaveTenant
    {
        public Guid SalesmanId { get; protected set; }
        public string SalesmanCode { get; protected set; } = string.Empty;
        public Guid ProductId { get; protected set; } // v1.1 NEW — product salesman chọn giới thiệu
        public string? ProductShortCode { get; protected set; } // v1.1 NEW — phần product của composite code
        public Guid? ReferredCustomerId { get; protected set; }
        public Guid? OrderId { get; protected set; }
        public decimal CommissionAmount { get; protected set; }
        public decimal CommissionRate { get; protected set; } // v1.1 NEW — snapshot rate tại thời điểm chốt đơn (audit)
        // CC-S4 fix: snapshot of the amount the rate was applied to (audit). Per-product: the referred
        // line items' SubTotal (pre-VAT, shipping excluded); Reseller OnMargin: pro-rated margin.
        public decimal CommissionBaseAmount { get; protected set; }
        public CommissionStatus CommissionStatus { get; protected set; } = CommissionStatus.Pending;
        public decimal AppInstallBonusAmount { get; protected set; } = 0m; // v1.1 NEW
        public BonusStatus AppInstallBonusStatus { get; protected set; } = BonusStatus.None; // v1.1 NEW
        public Guid? AppInstallAttributionId { get; protected set; } // v1.1 NEW — link tới attribution nếu có

        // v1.2 NEW — risk scoring fields
        public int RiskScore { get; protected set; } = 0;
        public string? RiskFactors { get; protected set; } // JSON
        public DateTime? HoldUntil { get; protected set; }

        protected SalesReferral() { }

        public SalesReferral(TenantId tenantId, Guid salesmanId, string salesmanCode, Guid productId, string? productShortCode = null)
            : base(tenantId)
        {
            SalesmanId = salesmanId;
            SalesmanCode = salesmanCode;
            ProductId = productId;
            ProductShortCode = productShortCode;
        }

        public void AttachToOrder(Guid orderId, Guid customerId, decimal orderTotal, decimal commissionRate)
        {
            OrderId = orderId;
            ReferredCustomerId = customerId;
            CommissionRate = commissionRate; // snapshot từ ProductReferralConfig
            CommissionBaseAmount = orderTotal;
            CommissionAmount = orderTotal * commissionRate;
            CommissionStatus = CommissionStatus.Pending;
            UpdateAudit();
        }

        /// <summary>
        /// CC-S4 fix: attach with an explicit commission base (audited). Used for per-product commission:
        /// base = referred line items' SubTotal (pre-VAT, shipping excluded). Reseller OnMargin passes the
        /// pro-rated margin instead.
        /// </summary>
        public void AttachToOrder(Guid orderId, Guid customerId, decimal commissionBaseAmount, decimal commissionRate, CommissionBase commissionBase)
        {
            OrderId = orderId;
            ReferredCustomerId = customerId;
            CommissionRate = commissionRate; // snapshot từ ProductReferralConfig
            CommissionBaseAmount = commissionBaseAmount;
            CommissionAmount = commissionBaseAmount * commissionRate;
            CommissionStatus = CommissionStatus.Pending;
            UpdateAudit();
        }

        /// <summary>
        /// Sprint 7 — Attach to order with explicit commission base (OnOrderTotal vs OnMargin).
        /// OnOrderTotal: commission = orderTotal × rate (Marketplace — existing behavior).
        /// OnMargin: commission = margin × rate (Reseller — margin = SellPrice - CostPrice).
        /// </summary>
        public void AttachToOrder(Guid orderId, Guid customerId, decimal orderTotal, decimal margin, CommissionBase commissionBase, decimal commissionRate)
        {
            OrderId = orderId;
            ReferredCustomerId = customerId;
            CommissionRate = commissionRate; // snapshot từ ProductReferralConfig
            CommissionBaseAmount = commissionBase == CommissionBase.OnMargin ? margin : orderTotal;
            CommissionAmount = commissionBase == CommissionBase.OnMargin
                ? margin * commissionRate
                : orderTotal * commissionRate;
            CommissionStatus = CommissionStatus.Pending;
            UpdateAudit();
        }

        public void MarkCommissionPaid()
        {
            CommissionStatus = CommissionStatus.Paid;
            UpdateAudit();
        }

        // v1.1 NEW — attach app-install bonus từ AppInstallAttribution
        public void AttachAppInstallBonus(Guid attributionId, decimal bonusAmount)
        {
            AppInstallAttributionId = attributionId;
            AppInstallBonusAmount = bonusAmount; // snapshot từ ProductReferralConfig.AppInstallBonus
            AppInstallBonusStatus = BonusStatus.Pending;
            UpdateAudit();
        }

        public void MarkAppInstallBonusPaid()
        {
            AppInstallBonusStatus = BonusStatus.Paid;
            UpdateAudit();
        }

        // v1.2 NEW — risk scoring + hold/reject
        public void SetRiskScore(int riskScore, string riskFactors)
        {
            RiskScore = riskScore;
            RiskFactors = riskFactors;
            if (riskScore >= 80)
            {
                CommissionStatus = CommissionStatus.Rejected;
            }
            else if (riskScore >= 60)
            {
                CommissionStatus = CommissionStatus.Held;
                HoldUntil = DateTime.UtcNow.AddHours(48);
            }
            UpdateAudit();
        }

        public void MarkRejected(string reason)
        {
            CommissionStatus = CommissionStatus.Rejected;
            UpdateAudit();
        }

        public void MarkHeld(DateTime holdUntil)
        {
            CommissionStatus = CommissionStatus.Held;
            HoldUntil = holdUntil;
            UpdateAudit();
        }

        public void ApproveAfterHold()
        {
            // Called sau cooling period (24h) hoặc admin review dismiss
            CommissionStatus = CommissionStatus.Pending; // ready for payout
            HoldUntil = null;
            UpdateAudit();
        }
    }

    /// <summary>
    /// WalletTransaction — immutable append-only ledger entry (like AccountingEntry).
    /// Reversal pattern: create new entry Type=Reversal, Amount=-original, RelatedTransactionId=original.Id.
    /// v1.4: Base atomic CreateTransactionAsync in WalletService (HR-SCALE-3 SELECT FOR UPDATE).
    /// </summary>
    public class WalletTransaction : BaseEntity, IMustHaveTenant
    {
        public Guid OwnerId { get; protected set; }
        public WalletTransactionType Type { get; protected set; }
        public decimal Amount { get; protected set; } // Reversal entry có Amount = -original (v1.1)
        public string Description { get; protected set; } = string.Empty;
        public Guid? RelatedOrderId { get; protected set; }
        public Guid? RelatedTransactionId { get; protected set; } // v1.1 NEW — Reversal entry reference original
        public decimal BalanceAfter { get; protected set; }

        protected WalletTransaction() { }

        public WalletTransaction(TenantId tenantId, Guid ownerId, WalletTransactionType type, decimal amount, decimal balanceBefore, string description, Guid? relatedOrderId = null, Guid? relatedTransactionId = null)
            : base(tenantId)
        {
            OwnerId = ownerId;
            Type = type;
            Amount = amount;
            BalanceAfter = balanceBefore + amount; // Reversal: amount âm → BalanceAfter giảm
            Description = description;
            RelatedOrderId = relatedOrderId;
            RelatedTransactionId = relatedTransactionId; // v1.1 — set cho Reversal entry
        }
        // No update methods — immutable by design (like AccountingEntry)
        // Reversal: tạo entry mới Type=Reversal, Amount=-original.Amount, RelatedTransactionId=original.Id
    }

    /// <summary>
    /// ProductReferralConfig — per-product commission rate (0-50%) + app-install bonus.
    /// Sysadmin sets; fallback to ProductId if ProductShortCode not set.
    /// Issue #178: range widened from 0.02-0.05 to 0-0.5 so Free/Charity products (rate=0) can be configured.
    /// </summary>
    public class ProductReferralConfig : BaseEntity, IMustHaveTenant
    {
        public Guid ProductId { get; protected set; } // unique (1 config per product)
        public string? ProductShortCode { get; protected set; } // 20 chars, unique within tenant
        public decimal CommissionRate { get; protected set; } // 0-50% (0m - 0.5m), do sysadmin set
        public decimal AppInstallBonus { get; protected set; } // bonus cố định khi customer cài app qua referral
        public bool IsActive { get; protected set; } = true;
        public CommissionBase CommissionBase { get; protected set; } = CommissionBase.OnOrderTotal; // Sprint 7 — OnOrderTotal (Marketplace) vs OnMargin (Reseller)

        protected ProductReferralConfig() { }

        public ProductReferralConfig(TenantId tenantId, Guid productId, decimal commissionRate, decimal appInstallBonus, string? productShortCode = null, CommissionBase commissionBase = CommissionBase.OnOrderTotal)
            : base(tenantId)
        {
            if (commissionRate < 0m || commissionRate > 0.5m)
                throw new ArgumentOutOfRangeException(nameof(commissionRate), "CommissionRate must be between 0 and 0.5 (0-50%)");
            if (appInstallBonus < 0m)
                throw new ArgumentOutOfRangeException(nameof(appInstallBonus), "AppInstallBonus cannot be negative");
            ProductId = productId;
            CommissionRate = commissionRate;
            AppInstallBonus = appInstallBonus;
            ProductShortCode = productShortCode;
            CommissionBase = commissionBase;
            IsActive = true;
        }

        public void Update(decimal commissionRate, decimal appInstallBonus, string? productShortCode, bool isActive, CommissionBase? commissionBase = null)
        {
            if (commissionRate < 0m || commissionRate > 0.5m)
                throw new ArgumentOutOfRangeException(nameof(commissionRate), "CommissionRate must be between 0 and 0.5 (0-50%)");
            if (appInstallBonus < 0m)
                throw new ArgumentOutOfRangeException(nameof(appInstallBonus), "AppInstallBonus cannot be negative");
            CommissionRate = commissionRate;
            AppInstallBonus = appInstallBonus;
            ProductShortCode = productShortCode;
            if (commissionBase.HasValue)
                CommissionBase = commissionBase.Value;
            IsActive = isActive;
            UpdateAudit();
        }

        public void Deactivate()
        {
            IsActive = false;
            UpdateAudit();
        }
    }

    /// <summary>
    /// AppInstallAttribution — track app install cho salesman bonus. 1 customer = 1 attribution.
    /// v1.2: +RiskScore/RiskFactors/HoldUntil/DeviceRegistrationId + SetRiskScore/MarkHeld/MarkRejected/ApproveAfterHold.
    /// </summary>
    public class AppInstallAttribution : BaseEntity, IMustHaveTenant
    {
        public Guid CustomerId { get; protected set; } // unique (1 customer 1 attribution)
        public Guid SalesmanId { get; protected set; }
        public Guid ProductId { get; protected set; } // product referral
        public Guid? SalesReferralId { get; protected set; } // link tới SalesReferral nếu có order sau đó
        public decimal BonusAmount { get; protected set; } // snapshot từ ProductReferralConfig.AppInstallBonus
        public AttributionStatus AttributionStatus { get; protected set; } = AttributionStatus.Pending;
        public DateTime InstalledAt { get; protected set; }
        public Guid? WalletTransactionId { get; protected set; } // WalletTransaction tạo cho salesman

        // v1.2 NEW — risk scoring
        public int RiskScore { get; protected set; } = 0;
        public string? RiskFactors { get; protected set; } // JSON
        public DateTime? HoldUntil { get; protected set; }
        public Guid? DeviceRegistrationId { get; protected set; } // v1.2 NEW — link tới device đã cài app

        protected AppInstallAttribution() { }

        public AppInstallAttribution(TenantId tenantId, Guid customerId, Guid salesmanId, Guid productId, decimal bonusAmount, Guid? deviceRegistrationId = null)
            : base(tenantId)
        {
            CustomerId = customerId;
            SalesmanId = salesmanId;
            ProductId = productId;
            BonusAmount = bonusAmount; // snapshot từ ProductReferralConfig.AppInstallBonus
            AttributionStatus = AttributionStatus.Pending;
            InstalledAt = DateTime.UtcNow;
            DeviceRegistrationId = deviceRegistrationId; // v1.2
        }

        public void MarkPaid(Guid walletTransactionId)
        {
            AttributionStatus = AttributionStatus.Paid;
            WalletTransactionId = walletTransactionId;
            UpdateAudit();
        }

        // v1.2 NEW — risk scoring + hold/reject
        public void SetRiskScore(int riskScore, string riskFactors)
        {
            RiskScore = riskScore;
            RiskFactors = riskFactors;
            if (riskScore >= 80)
            {
                AttributionStatus = AttributionStatus.Rejected;
            }
            else if (riskScore >= 60)
            {
                AttributionStatus = AttributionStatus.Held;
                HoldUntil = DateTime.UtcNow.AddHours(48);
            }
            UpdateAudit();
        }

        public void MarkRejected(string reason)
        {
            AttributionStatus = AttributionStatus.Rejected;
            UpdateAudit();
        }

        public void MarkHeld(DateTime holdUntil)
        {
            AttributionStatus = AttributionStatus.Held;
            HoldUntil = holdUntil;
            UpdateAudit();
        }

        public void ApproveAfterHold()
        {
            AttributionStatus = AttributionStatus.Pending; // ready for payout
            HoldUntil = null;
            UpdateAudit();
        }
    }

    /// <summary>
    /// DeviceRegistration — self-hosted device fingerprint + token. Max 3 active per Customer
    /// (application-layer enforce). Device 4+ → create IsActive=false + FraudFlag.
    /// </summary>
    public class DeviceRegistration : BaseEntity, IMustHaveTenant
    {
        public Guid CustomerId { get; protected set; }
        public string DeviceToken { get; protected set; } = string.Empty; // 64 chars, server-signed UUIDv7+HMAC
        public string FingerprintHash { get; protected set; } = string.Empty; // 64 chars SHA256
        public string FingerprintSignals { get; protected set; } = string.Empty; // JSON raw signals
        public DateTime FirstSeenAt { get; protected set; }
        public DateTime LastSeenAt { get; protected set; }
        public bool IsActive { get; protected set; } = true;
        public bool IsVerified { get; protected set; } = false; // admin review passed
        public string UserAgent { get; protected set; } = string.Empty; // 500 chars
        public string Platform { get; protected set; } = string.Empty; // 50 chars
        public string IpAddress { get; protected set; } = string.Empty; // 50 chars
        public int RiskScore { get; protected set; } = 0; // device-level risk

        protected DeviceRegistration() { }

        public DeviceRegistration(TenantId tenantId, Guid customerId, string deviceToken, string fingerprintHash, string fingerprintSignals, string userAgent, string platform, string ipAddress)
            : base(tenantId)
        {
            CustomerId = customerId;
            DeviceToken = deviceToken;
            FingerprintHash = fingerprintHash;
            FingerprintSignals = fingerprintSignals;
            UserAgent = userAgent;
            Platform = platform;
            IpAddress = ipAddress;
            FirstSeenAt = DateTime.UtcNow;
            LastSeenAt = DateTime.UtcNow;
            IsActive = true;
            IsVerified = false;
        }

        public void Touch(DateTime lastSeenAt, string ipAddress)
        {
            LastSeenAt = lastSeenAt;
            IpAddress = ipAddress;
            UpdateAudit();
        }

        public void Deactivate()
        {
            IsActive = false;
            UpdateAudit();
        }

        public void Verify()
        {
            IsVerified = true;
            UpdateAudit();
        }

        public void UpdateRiskScore(int score)
        {
            RiskScore = score;
            UpdateAudit();
        }
    }

    /// <summary>
    /// FraudFlag — admin review queue entry. 3-strike ban logic in Sprint 6.
    /// </summary>
    public class FraudFlag : BaseEntity, IMustHaveTenant
    {
        public FraudEntityType EntityType { get; protected set; }
        public Guid EntityId { get; protected set; }
        public Guid? CustomerId { get; protected set; } // customer liên quan (nullable — có thể flag device)
        public FraudFlagType FlagType { get; protected set; }
        public int RiskScore { get; protected set; } // snapshot tại thời điểm flag
        public string RiskFactors { get; protected set; } = string.Empty; // JSON chi tiết factors
        public string Description { get; protected set; } = string.Empty; // 500 chars human-readable
        public FraudFlagStatus Status { get; protected set; } = FraudFlagStatus.Pending;
        public Guid? ReviewedBy { get; protected set; } // admin user Id
        public DateTime? ReviewedAt { get; protected set; }
        public string? ReviewNote { get; protected set; } // 500 chars

        protected FraudFlag() { }

        public FraudFlag(TenantId tenantId, FraudEntityType entityType, Guid entityId, Guid? customerId, FraudFlagType flagType, int riskScore, string riskFactors, string description)
            : base(tenantId)
        {
            EntityType = entityType;
            EntityId = entityId;
            CustomerId = customerId;
            FlagType = flagType;
            RiskScore = riskScore;
            RiskFactors = riskFactors;
            Description = description;
            Status = FraudFlagStatus.Pending;
        }

        public void Confirm(Guid reviewedBy, string note)
        {
            Status = FraudFlagStatus.Confirmed;
            ReviewedBy = reviewedBy;
            ReviewedAt = DateTime.UtcNow;
            ReviewNote = note;
            UpdateAudit();
        }

        public void Dismiss(Guid reviewedBy, string note)
        {
            Status = FraudFlagStatus.Dismissed;
            ReviewedBy = reviewedBy;
            ReviewedAt = DateTime.UtcNow;
            ReviewNote = note;
            UpdateAudit();
        }

        public void MarkReviewed(Guid reviewedBy, string note)
        {
            Status = FraudFlagStatus.Reviewed;
            ReviewedBy = reviewedBy;
            ReviewedAt = DateTime.UtcNow;
            ReviewNote = note;
            UpdateAudit();
        }
    }

    // === Guard QR Verification System (Issue #126) ===
    // Vehicle session tracking with QR code issuance + verification.
    // Guard creates QR (with plate + customer photos), customer claims QR via KhachLink,
    // guard verifies at checkout by scanning QR + matching photos.
    // 3 delivery channels: A (KhachLink camera), B (6-digit code), C (paper ticket).
    // Channel C→A migration: customer can claim paper ticket QR later via KhachLink.
    // PG-only entities (Gateway DbContext). Photos stored in Cloudflare R2 (presigned URLs).

    /// <summary>
    /// Vehicle session status lifecycle.
    /// Issued → Claimed → CheckedOut (digital flow)
    /// Issued → CheckedOut (paper ticket, no claim)
    /// Issued → Voided (cancelled/expired)
    /// Issued/Claimed → Flagged (suspicious)
    /// </summary>
    public enum VehicleSessionStatus
    {
        Issued = 0,
        Claimed = 1,
        CheckedOut = 2,
        Voided = 3,
        Flagged = 4
    }

    /// <summary>
    /// Guard scan verification result.
    /// </summary>
    public enum GuardScanResult
    {
        Match = 0,
        Mismatch = 1,
        ManualOverride = 2,
        Flagged = 3
    }

    /// <summary>
    /// Aggregate root: vehicle session with QR token for guard verification.
    /// Single-Identity Pattern: Id (PK) = VehicleSessionId.Value.
    /// </summary>
    public class VehicleSession : BaseEntity
    {
        public VehicleSessionId VehicleSessionId { get; protected set; } = null!;
        // PHASE-1: PlateNumber nullable — photo + QR token are primary verifiers, plate is optional metadata for stats
        public string? PlateNumber { get; protected set; }
        public Guid? CustomerId { get; protected set; }
        public string? CustomerPhone { get; protected set; }
        public string PlatePhotoKey { get; protected set; } = string.Empty;
        public string CustomerPhotoKey { get; protected set; } = string.Empty;
        public string QrTokenHash { get; protected set; } = string.Empty;
        public string ShortCode { get; protected set; } = string.Empty;
        public VehicleSessionStatus Status { get; protected set; }
        public Guid IssuedBy { get; protected set; }
        public DateTime IssuedAt { get; protected set; }
        public Guid? ClaimedBy { get; protected set; }
        public DateTime? ClaimedAt { get; protected set; }
        public Guid? CheckedOutBy { get; protected set; }
        public DateTime? CheckedOutAt { get; protected set; }
        public string? FlagReason { get; protected set; }
        public DateTime? VoidedAt { get; protected set; }

        protected VehicleSession() { }

        public VehicleSession(
            TenantId tenantId,
            string? plateNumber,
            string platePhotoKey,
            string? customerPhotoKey,
            Guid issuedBy,
            string qrTokenHash,
            string shortCode,
            string? customerPhone = null)
            : base(tenantId)
        {
            // PHASE-1: plateNumber optional — photo + QR token are primary verifiers
            // A4/G5-3: platePhotoKey optional — INV-CAM-05: camera lỗi không được chặn cấp vé.
            // null/empty lưu empty string (DB column NOT NULL, no migration).
            // CC-W4-V6-3: đối soát check-in/out = QR token; ảnh chỉ là bằng chứng phụ → TÙY CHỌN
            // (khách đi bộ/taxi không xe, guard có thể bỏ qua chụp). Null → empty string (no migration).
            // #130: Ảnh khách là TÙY CHỌN — không còn required (business rule change approved in #130).
            // Constructor accepts null/empty customerPhotoKey — stored as empty string in DB (no migration needed).
            if (string.IsNullOrWhiteSpace(qrTokenHash))
                throw new ArgumentException("QR token hash is required.", nameof(qrTokenHash));
            if (string.IsNullOrWhiteSpace(shortCode))
                throw new ArgumentException("Short code is required.", nameof(shortCode));

            VehicleSessionId = new VehicleSessionId(Guid.NewGuid());
            Id = VehicleSessionId.Value;  // Single-Identity Pattern sync
            PlateNumber = string.IsNullOrWhiteSpace(plateNumber) ? null : plateNumber;
            // A4/G5-3 + CC-W4-V6-3: null → empty (NOT NULL column, no migration)
            PlatePhotoKey = platePhotoKey ?? string.Empty;
            CustomerPhotoKey = customerPhotoKey ?? string.Empty;  // #130: null → empty string (DB column NOT NULL, no migration)
            IssuedBy = issuedBy;
            QrTokenHash = qrTokenHash;
            ShortCode = shortCode;
            CustomerPhone = customerPhone;
            Status = VehicleSessionStatus.Issued;
            IssuedAt = DateTime.UtcNow;
        }

        /// <summary>
        /// Claim session by customer (Channel A/B or C→A migration).
        /// INV-G05: Allows claim from Issued status (CustomerId null→set).
        /// INV-G06: Idempotent reject — already claimed throws.
        /// </summary>
        public void Claim(Guid customerId)
        {
            if (Status != VehicleSessionStatus.Issued)
                throw new InvalidOperationException($"Cannot claim session in status {Status}. Expected Issued.");
            if (ClaimedBy != null)
                throw new InvalidOperationException("Session already claimed by another customer.");

            CustomerId = customerId;
            ClaimedBy = customerId;
            ClaimedAt = DateTime.UtcNow;
            Status = VehicleSessionStatus.Claimed;
            UpdateAudit();
        }

        /// <summary>
        /// Check-out session (guard confirms match).
        /// Allowed from Issued (paper, no claim) or Claimed (digital).
        /// </summary>
        public void Checkout(Guid guardId)
        {
            if (Status is VehicleSessionStatus.Voided or VehicleSessionStatus.CheckedOut)
                throw new InvalidOperationException($"Cannot checkout session in status {Status}.");

            CheckedOutBy = guardId;
            CheckedOutAt = DateTime.UtcNow;
            Status = VehicleSessionStatus.CheckedOut;
            UpdateAudit();
        }

        /// <summary>
        /// Flag session as suspicious (guard detects mismatch).
        /// Allowed from Issued or Claimed.
        /// </summary>
        public void Flag(string reason, Guid guardId)
        {
            if (Status is VehicleSessionStatus.Voided or VehicleSessionStatus.CheckedOut)
                throw new InvalidOperationException($"Cannot flag session in status {Status}.");
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException("Flag reason is required.", nameof(reason));

            FlagReason = reason;
            CheckedOutBy = guardId;
            Status = VehicleSessionStatus.Flagged;
            UpdateAudit();
        }

        /// <summary>
        /// Void session (cancelled/expired).
        /// Allowed only from Issued or Claimed.
        /// </summary>
        public void Void()
        {
            if (Status is VehicleSessionStatus.CheckedOut)
                throw new InvalidOperationException("Cannot void a checked-out session.");

            VoidedAt = DateTime.UtcNow;
            Status = VehicleSessionStatus.Voided;
            UpdateAudit();
        }
    }

    public record VehicleSessionId(Guid Value);

    /// <summary>
    /// Guard Offline-First (SRS_Guard_Offline_First_v1.0 §7.1): thiết bị guard đã pairing.
    /// Server chỉ lưu hash của pairing key — plaintext trả 1 lần khi tạo.
    /// Single-Identity Pattern: Id (PK) = GuardDeviceId.Value.
    /// </summary>
    public class GuardDevice : BaseEntity, IMustHaveTenant
    {
        public GuardDeviceId GuardDeviceId { get; protected set; } = null!;
        public string Name { get; protected set; } = string.Empty;
        public string KeyHash { get; protected set; } = string.Empty;
        public bool IsEnabled { get; protected set; }
        public DateTime PairedAt { get; protected set; }
        public DateTime? LastSeenAt { get; protected set; }
        public DateTime? LastSyncAt { get; protected set; }

        protected GuardDevice() { }

        public GuardDevice(TenantId tenantId, string name, string keyHash) : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Device name is required.", nameof(name));
            if (string.IsNullOrWhiteSpace(keyHash))
                throw new ArgumentException("Pairing key hash is required.", nameof(keyHash));

            GuardDeviceId = new GuardDeviceId(Guid.NewGuid());
            Id = GuardDeviceId.Value;
            Name = name.Trim();
            KeyHash = keyHash;
            IsEnabled = true;
            PairedAt = DateTime.UtcNow;
        }

        public void Touch(DateTime at) => LastSeenAt = at;

        public void MarkSynced(DateTime at) => LastSyncAt = at;

        public void Disable() => IsEnabled = false;

        public void Enable() => IsEnabled = true;
    }

    public record GuardDeviceId(Guid Value);

    /// <summary>
    /// Parking Camera (SRS_Parking_Camera_Provider_v1.0 §9.1, Gate 5 approved):
    /// cấu hình camera IP theo tenant cho capture-on-issue.
    /// Single-Identity Pattern: Id (PK) = ParkingCameraId.Value.
    /// INV-CAM-07: ProviderId không đổi được sau tạo.
    /// INV-CAM-03: không có method trả credential plaintext.
    /// </summary>
    public class ParkingCamera : BaseEntity, IMustHaveTenant
    {
        public ParkingCameraId ParkingCameraId { get; protected set; } = null!;
        /// <summary>"IN-1" | "OUT-1" — unique per tenant.</summary>
        public string GateCode { get; protected set; } = string.Empty;
        public string DisplayName { get; protected set; } = string.Empty;
        public string ProviderId { get; protected set; } = string.Empty;
        public CameraTransport Transport { get; protected set; }
        public string Endpoint { get; protected set; } = string.Empty;
        public string? SnapshotUrlTemplate { get; protected set; }
        public int? ChannelId { get; protected set; }
        /// <summary>DataProtection ciphertext — không plaintext ở bất kỳ cột nào.</summary>
        public string? UsernameCipher { get; protected set; }
        public string? PasswordCipher { get; protected set; }
        public bool IsEnabled { get; protected set; }
        public DateTime? LastHealthAt { get; protected set; }
        public bool? LastHealthOk { get; protected set; }
        public string? LastErrorCode { get; protected set; }
        public string? CapabilitiesJson { get; protected set; }
        /// <summary>D1: Parking (default — camera hiện có không đổi) | Packing (bàn đóng gói).</summary>
        public CameraPurpose Purpose { get; protected set; }

        protected ParkingCamera() { }

        public ParkingCamera(
            TenantId tenantId,
            string gateCode,
            string displayName,
            string providerId,
            CameraTransport transport,
            string endpoint,
            string? snapshotUrlTemplate = null,
            int? channelId = null,
            string? usernameCipher = null,
            string? passwordCipher = null,
            CameraPurpose purpose = CameraPurpose.Parking)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(gateCode))
                throw new ArgumentException("Gate code is required.", nameof(gateCode));
            if (string.IsNullOrWhiteSpace(providerId))
                throw new ArgumentException("Provider id is required.", nameof(providerId));
            if (string.IsNullOrWhiteSpace(endpoint))
                throw new ArgumentException("Endpoint is required.", nameof(endpoint));

            ParkingCameraId = new ParkingCameraId(Guid.NewGuid());
            Id = ParkingCameraId.Value;
            GateCode = gateCode.Trim();
            DisplayName = displayName?.Trim() ?? string.Empty;
            ProviderId = providerId.Trim();
            Transport = transport;
            Purpose = purpose;
            Endpoint = endpoint.Trim();
            SnapshotUrlTemplate = snapshotUrlTemplate;
            ChannelId = channelId;
            UsernameCipher = usernameCipher;
            PasswordCipher = passwordCipher;
            IsEnabled = true;
        }

        /// <summary>Đổi thông tin kết nối — ProviderId KHÔNG đổi (INV-CAM-07).</summary>
        public void UpdateConnection(
            string displayName,
            string endpoint,
            string? snapshotUrlTemplate,
            int? channelId,
            string? usernameCipher,
            string? passwordCipher)
        {
            if (string.IsNullOrWhiteSpace(endpoint))
                throw new ArgumentException("Endpoint is required.", nameof(endpoint));
            DisplayName = displayName?.Trim() ?? string.Empty;
            Endpoint = endpoint.Trim();
            SnapshotUrlTemplate = snapshotUrlTemplate;
            ChannelId = channelId;
            UsernameCipher = usernameCipher;
            PasswordCipher = passwordCipher;
            UpdateAudit();
        }

        /// <summary>INV-CAM-11: disable giữ record, không xoá.</summary>
        public void Disable()
        {
            IsEnabled = false;
            UpdateAudit();
        }

        public void Enable()
        {
            IsEnabled = true;
            UpdateAudit();
        }

        /// <summary>FR-CAM-17: cập nhật health sau test/capture — không throw.</summary>
        public void MarkHealth(bool ok, string? errorCode, DateTime at)
        {
            LastHealthAt = at;
            LastHealthOk = ok;
            LastErrorCode = errorCode;
            UpdateAudit();
        }
    }

    public record ParkingCameraId(Guid Value);

    /// <summary>
    /// Parking Camera (SRS_Parking_Camera_Provider_v1.0 §9.2, Gate 5 duyệt cùng A4):
    /// đường đi của capture request đến camera.
    /// </summary>
    public enum CameraTransport
    {
        /// <summary>Agent trong LAN shop (Sprint B) — outbound-only, phủ mọi camera ONVIF/HTTP.</summary>
        EdgeAgent = 0,

        /// <summary>Vendor cloud (Imou/Ezviz/Tuya) — Sprint C.</summary>
        VendorCloud = 1,

        /// <summary>Gateway gọi trực tiếp — chỉ lab/RV (SSRF guard bắt buộc).</summary>
        GatewayDirect = 2
    }

    /// <summary>
    /// B1 (Sprint B, Gate 5): edge agent trong LAN shop — thiết bị nhỏ chạy capture
    /// camera outbound-only. KeyHash = SHA256(agent key); credential camera KHÔNG lưu
    /// ở cloud — chỉ trong config local của agent. v1: 1 agent/tenant.
    /// </summary>
    public class ParkingEdgeAgent : BaseEntity, IMustHaveTenant
    {
        public ParkingEdgeAgentId ParkingEdgeAgentId { get; protected set; } = null!;
        public string Name { get; protected set; } = "";
        public string KeyHash { get; protected set; } = "";
        public DateTime? LastSeenAt { get; protected set; }
        public bool IsEnabled { get; protected set; }

        private ParkingEdgeAgent() : base() { }

        public ParkingEdgeAgent(TenantId tenantId, string name, string keyHash)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Name required", nameof(name));
            if (string.IsNullOrWhiteSpace(keyHash)) throw new ArgumentException("KeyHash required", nameof(keyHash));
            ParkingEdgeAgentId = new ParkingEdgeAgentId(Guid.NewGuid());
            Id = ParkingEdgeAgentId.Value;
            Name = name;
            KeyHash = keyHash;
            IsEnabled = true;
        }

        /// <summary>Cập nhật LastSeenAt khi agent connect/heartbeat — không throw.</summary>
        public void Touch(DateTime at)
        {
            LastSeenAt = at;
            UpdateAudit();
        }

        /// <summary>Rotate key — agent cũ mất quyền ngay.</summary>
        public void RotateKey(string newKeyHash)
        {
            if (string.IsNullOrWhiteSpace(newKeyHash)) throw new ArgumentException("KeyHash required", nameof(newKeyHash));
            KeyHash = newKeyHash;
            UpdateAudit();
        }

        public void Disable()
        {
            IsEnabled = false;
            UpdateAudit();
        }
    }

    public record ParkingEdgeAgentId(Guid Value);

    /// <summary>
    /// D1 (Gate 5 đã duyệt): mục đích của fixed camera — bãi xe (Parking, default
    /// để không đổi hành vi camera hiện có) hay bàn đóng gói (Packing).
    /// </summary>
    public enum CameraPurpose
    {
        Parking = 0,
        Packing = 1
    }

    /// <summary>
    /// D1 (Gate 5 đã duyệt): bằng chứng bàn giao — ảnh (v1) / video (D2+) gắn
    /// theo chặng của đơn giao hàng. MediaKey là R2 object key; không lưu URL.
    /// Evidence lỗi/missing KHÔNG được block transition (D1-D6, pattern G5-3).
    /// </summary>
    public class DeliveryEvidence : BaseEntity, IMustHaveTenant
    {
        public DeliveryEvidenceId DeliveryEvidenceId { get; protected set; } = null!;
        public Guid OrderId { get; protected set; }
        public Guid? DeliveryTaskId { get; protected set; }
        public DeliveryEvidenceStage Stage { get; protected set; }
        public DeliveryEvidenceSource Source { get; protected set; }
        public string MediaKey { get; protected set; } = "";
        public string MediaType { get; protected set; } = "image/jpeg";
        public Guid CapturedBy { get; protected set; }
        public DateTime CapturedAt { get; protected set; }

        private DeliveryEvidence() : base() { }

        public DeliveryEvidence(
            TenantId tenantId,
            Guid orderId,
            Guid? deliveryTaskId,
            DeliveryEvidenceStage stage,
            DeliveryEvidenceSource source,
            string mediaKey,
            string mediaType,
            Guid capturedBy)
            : base(tenantId)
        {
            if (orderId == Guid.Empty) throw new ArgumentException("OrderId required", nameof(orderId));
            if (string.IsNullOrWhiteSpace(mediaKey)) throw new ArgumentException("MediaKey required", nameof(mediaKey));
            if (string.IsNullOrWhiteSpace(mediaType)) throw new ArgumentException("MediaType required", nameof(mediaType));
            DeliveryEvidenceId = new DeliveryEvidenceId(Guid.NewGuid());
            Id = DeliveryEvidenceId.Value;
            OrderId = orderId;
            DeliveryTaskId = deliveryTaskId;
            Stage = stage;
            Source = source;
            MediaKey = mediaKey;
            MediaType = mediaType;
            CapturedBy = capturedBy;
            CapturedAt = DateTime.UtcNow;
        }
    }

    public record DeliveryEvidenceId(Guid Value);

    public enum DeliveryEvidenceStage
    {
        /// <summary>Shop chụp/quay tại bàn đóng gói khi "Đóng gói xong".</summary>
        Packing = 0,

        /// <summary>Shipper chụp khi nhận hàng (MarkPickedUp).</summary>
        ShopHandover = 1,

        /// <summary>Shipper chụp khi giao xong (MarkDelivered).</summary>
        Delivered = 2
    }

    public enum DeliveryEvidenceSource
    {
        ShopCamera = 0,
        ShipperPhone = 1,

        /// <summary>Reserved — bodycam sync, ngoài scope v1.</summary>
        Bodycam = 2
    }

    /// <summary>
    /// Guard Offline-First (SRS §7.2): token QR phát trước (reserved) cho thiết bị.
    /// Batch = nhóm token cùng BatchId. Reserved → Consumed | Expired | Revoked.
    /// Single-Identity Pattern: Id (PK) = GuardTokenId.Value.
    /// </summary>
    public enum GuardTokenStatus
    {
        Reserved = 0,
        Consumed = 1,
        Expired = 2,
        Revoked = 3
    }

    public class GuardToken : BaseEntity, IMustHaveTenant
    {
        public GuardTokenId GuardTokenId { get; protected set; } = null!;
        public Guid BatchId { get; protected set; }
        public Guid DeviceId { get; protected set; }
        public string TokenHash { get; protected set; } = string.Empty;
        public string ShortCode { get; protected set; } = string.Empty;
        public DateTime ForDate { get; protected set; }
        public GuardTokenStatus Status { get; protected set; }
        public Guid? SessionId { get; protected set; }
        public DateTime? ConsumedAt { get; protected set; }
        public DateTime ExpiresAt { get; protected set; }

        protected GuardToken() { }

        public GuardToken(
            TenantId tenantId,
            Guid batchId,
            Guid deviceId,
            string tokenHash,
            string shortCode,
            DateTime forDate,
            DateTime expiresAt) : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(tokenHash))
                throw new ArgumentException("Token hash is required.", nameof(tokenHash));
            if (string.IsNullOrWhiteSpace(shortCode))
                throw new ArgumentException("Short code is required.", nameof(shortCode));
            if (expiresAt <= forDate)
                throw new ArgumentException("ExpiresAt must be after ForDate.", nameof(expiresAt));

            GuardTokenId = new GuardTokenId(Guid.NewGuid());
            Id = GuardTokenId.Value;
            BatchId = batchId;
            DeviceId = deviceId;
            TokenHash = tokenHash;
            ShortCode = shortCode.Trim();
            ForDate = forDate.Date;
            ExpiresAt = expiresAt;
            Status = GuardTokenStatus.Reserved;
        }

        /// <summary>Consume một lần khi cấp vé offline/sync.</summary>
        public void Consume(Guid sessionId, DateTime at)
        {
            if (Status != GuardTokenStatus.Reserved)
                throw new InvalidOperationException($"Cannot consume token in status {Status}. Expected Reserved.");
            if (at > ExpiresAt)
                throw new InvalidOperationException("Token has expired.");

            Status = GuardTokenStatus.Consumed;
            SessionId = sessionId;
            ConsumedAt = at;
            UpdateAudit();
        }

        public void Expire()
        {
            if (Status != GuardTokenStatus.Reserved)
                throw new InvalidOperationException($"Cannot expire token in status {Status}.");
            Status = GuardTokenStatus.Expired;
            UpdateAudit();
        }

        public void Revoke()
        {
            if (Status == GuardTokenStatus.Consumed)
                throw new InvalidOperationException("Cannot revoke a consumed token.");
            Status = GuardTokenStatus.Revoked;
            UpdateAudit();
        }
    }

    public record GuardTokenId(Guid Value);

    /// <summary>
    /// Customer Context CC-W2 (2026-12-02, SRS_Customer_Context_Greeting_v1.0 §7.3): nguồn ghi nhận
    /// một lần khách đến shop. Append-only — không có update/delete nghiệp vụ.
    /// </summary>
    public enum VisitSource
    {
        Qr = 0,
        Plate = 1,
        Pickup = 2,
        Pos = 3,
        Geofence = 4,
        Manual = 5,
        /// <summary>PR2A: check-in vía booking — origen separado (additive).</summary>
        Booking = 6
    }

    /// <summary>
    /// CC-W2 (SRS §4.2): mức tin cậy của một lần đến.
    /// Confirmed = khách/đơn xác nhận · Pseudonymous = biển số/thiết bị · Inferred = geofence.
    /// </summary>
    public enum VisitConfidence
    {
        Confirmed = 0,
        Pseudonymous = 1,
        Inferred = 2
    }

    /// <summary>
    /// CC-W2: log lần đến (append-only, ShopERP SQLite — D9). "Lần thứ N" chỉ đếm
    /// Confirmed + Pseudonymous (FR-VS-4); Inferred bị loại.
    /// Dedupe 4 giờ theo identity (INV-05) — DedupeKey unique.
    /// </summary>
    public class StoreVisitEvent : BaseEntity, IMustHaveTenant
    {
        public VisitSource Source { get; protected set; }
        public VisitConfidence Confidence { get; protected set; }
        public DateTime OccurredAt { get; protected set; }

        /// <summary>Khách đã xác định (null = guest/bí danh).</summary>
        public Guid? CustomerId { get; protected set; }

        /// <summary>Thiết bị KhachLink (guest fallback).</summary>
        public string? DeviceId { get; protected set; }

        /// <summary>Phiên giữ xe nguồn (khi Source=Plate).</summary>
        public Guid? VehicleSessionId { get; protected set; }

        /// <summary>Biển số đã chuẩn hoá (bỏ dấu/space/dot/dash, upper) — FR-VS-5.</summary>
        public string? PlateNormalized { get; protected set; }

        /// <summary>Khoá dedupe 4 giờ theo identity (INV-05) — unique.</summary>
        public string DedupeKey { get; protected set; } = string.Empty;

        /// <summary>PR2A (A7): link lógico nullable a PriorityVisitSession (SQLite-only,
        /// sin FK cross-database). Enrichment como <see cref="AssignCustomer"/> — no es
        /// corrección de historia, es metadata del visit.</summary>
        public Guid? PrioritySessionId { get; protected set; }

 

        /// <summary>CC-W4-V6: ghi chú nhanh của bảo vệ (JSON: vehicleType, partySize, appearance, note).
        /// Optional — nhập qua chips/voice trên trang quét. TTL 24h, chỉ phục vụ nhận diện.</summary>
        public string? ArrivalNote { get; protected set; }

        protected StoreVisitEvent() { }

        public StoreVisitEvent(
            TenantId tenantId,
            VisitSource source,
            VisitConfidence confidence,
            string dedupeKey,
            DateTime occurredAtUtc,
            Guid? customerId = null,
            string? deviceId = null,
            Guid? vehicleSessionId = null,
            string? plateNormalized = null,
            Guid? prioritySessionId = null)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(dedupeKey))
                throw new ArgumentException("DedupeKey is required.", nameof(dedupeKey));
            // CC-W4-V6-2b: session QR là identity hợp lệ — khách đi bộ/taxi cấp QR vẫn ghi visit được.
            if (customerId is null && string.IsNullOrWhiteSpace(deviceId) && string.IsNullOrWhiteSpace(plateNormalized)
                && (vehicleSessionId is null || vehicleSessionId == Guid.Empty))
                throw new ArgumentException("A visit needs at least one identity (customer, device, plate or session).");

            Id = Guid.NewGuid();
            Source = source;
            Confidence = confidence;
            OccurredAt = occurredAtUtc;
            CustomerId = customerId;
            DeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId.Trim();
            VehicleSessionId = vehicleSessionId;
            PlateNormalized = string.IsNullOrWhiteSpace(plateNormalized) ? null : plateNormalized.Trim();
            DedupeKey = dedupeKey.Trim();
            PrioritySessionId = prioritySessionId;
        }

        /// <summary>
        /// PR2A (A8): enlaza el visit a una sesión Priority. Enrichment idempotente:
        /// mismo session → no-op; session distinta → error (nunca se sobreescribe).
        /// </summary>
        public void LinkPrioritySession(Guid sessionId)
        {
            if (sessionId == Guid.Empty)
                throw new ArgumentException("SessionId cannot be empty.", nameof(sessionId));
            if (PrioritySessionId == sessionId)
                return;
            if (PrioritySessionId is not null)
                throw new InvalidOperationException("Visit already linked to another priority session.");

            PrioritySessionId = sessionId;
            UpdateAudit();
        }

        /// <summary>CC-W4-V6: ghi chú arrival — JSON string tối đa 500 ký tự, null = xoá.</summary>
        public void SetArrivalNote(string? arrivalNote)
        {
            if (arrivalNote is not null && arrivalNote.Length > 500)
                throw new ArgumentException("ArrivalNote too long (max 500).", nameof(arrivalNote));
            ArrivalNote = string.IsNullOrWhiteSpace(arrivalNote) ? null : arrivalNote;
            UpdateAudit();
        }

 
        public void AssignCustomer(Guid customerId)
        {
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            if (CustomerId is not null && CustomerId != customerId)
                throw new InvalidOperationException("Visit already assigned to another customer.");

            CustomerId = customerId;
            Confidence = VisitConfidence.Confirmed;
            UpdateAudit();
        }
    }

    // ────────────────────────────────────────────────────────────────────────
    // VS2 (venue-slots): registry chỗ ngồi (bàn/phòng/ghế) — ShopERP SQLite-only.
    // Order.SlotCode là free-form (VS1 D1) nên KHÔNG có FK tới đây; status board
    // derive trạng thái bằng match Code ↔ SlotCode trên các đơn đang mở.
    // ────────────────────────────────────────────────────────────────────────

    /// <summary>VS2: business-key VO — Ignored in EF config (single-identity).</summary>
    public record VenueSlotId(Guid Value);

    /// <summary>VS2: hạng chỗ ngồi — chỉ là attribute/display (phụ thu VIP deferred).</summary>
    public enum VenueSlotTier
    {
        Normal = 0,
        VIP = 1
    }

    /// <summary>
    /// VS2: một chỗ ngồi/phòng/ghế được đăng ký bởi tenant. Code ngắn gọn, unique
    /// per tenant trong các row chưa xoá; Label là tên hiển thị tuỳ chọn.
    /// IsActive=false giữ code nhưng ẩn khỏi picker.
    /// </summary>
    /// <summary>
    /// PR-D (VIP ops flow): đánh dấu nhân viên phục vụ VIP — phân luồng CỨNG (option a,
    /// user chốt 2026-12-24): nhân viên không có assignment KHÔNG được gán/nhận khách VIP.
    /// SQLite-only per-tenant (precedent VenueSlot — edge-owned, không sync PG): owner
    /// quản trực tiếp trên thiết bị quán. Unique (TenantId, StaffUserId) — idempotent add.
    /// </summary>
    public class VipStaffAssignment : BaseEntity, IMustHaveTenant
    {
        public Guid StaffUserId { get; protected set; }

        /// <summary>Owner/manager đã gán — audit trail ai quyết định nâng nhân viên lên VIP.</summary>
        public Guid AssignedByUserId { get; protected set; }

        protected VipStaffAssignment() { }

        private VipStaffAssignment(TenantId tenantId) : base(tenantId) { }

        public static VipStaffAssignment Create(TenantId tenantId, Guid staffUserId, Guid assignedByUserId)
        {
            if (staffUserId == Guid.Empty)
                throw new ArgumentException("StaffUserId cannot be empty.", nameof(staffUserId));
            if (assignedByUserId == Guid.Empty)
                throw new ArgumentException("AssignedByUserId cannot be empty.", nameof(assignedByUserId));
            return new VipStaffAssignment(tenantId)
            {
                Id = Guid.NewGuid(),
                StaffUserId = staffUserId,
                AssignedByUserId = assignedByUserId
            };
        }

        /// <summary>Gỡ khỏi đội VIP — soft delete giữ audit row.</summary>
        public void SoftDelete() => MarkAsDeleted();

        /// <summary>Gán lại sau khi gỡ — revive row cũ (unique index IsDeleted=0 không cho insert trùng).</summary>
        public void Restore()
        {
            IsDeleted = false;
            UpdateAudit();
        }
    }


    /// <summary>
    /// PR-B (magic QR onboarding): bootstrap token one-time cho khách lần đầu tại quầy.
    /// Staff tạo QR → khách quét → consume token → auto-login không OTP. Server state
    /// bắt buộc vì single-use enforcement — khác presentation pass (stateless, multi-use
    /// trong TTL ngắn). Raw token KHÔNG bao giờ persist — chỉ SHA256 hash.
    /// SQLite-only per-tenant (theo precedent VipStaffAssignment/VenueSlot).
    /// </summary>
    public class PriorityBootstrapToken : BaseEntity, IMustHaveTenant
    {
        public const int TokenHashLength = 64;
        public const int PlanCodeMaxLength = 50;

        /// <summary>Canonical customer reference — logical only, no FK (theo precedent session).</summary>
        public Guid CustomerId { get; protected set; }

        public Guid? CreatedByStaffUserId { get; protected set; }

        /// <summary>Gói VIP khách sẽ subscribe sau khi consume — lowercase invariant.</summary>
        public string PlanCode { get; protected set; } = string.Empty;

        /// <summary>SHA256 hex (64 chars) của raw token — raw token chỉ trả về 1 lần lúc mint.</summary>
        public string TokenHash { get; protected set; } = string.Empty;

        public DateTime ExpiresAtUtc { get; protected set; }
        public DateTime? ConsumedAtUtc { get; protected set; }

        protected PriorityBootstrapToken() { }

        private PriorityBootstrapToken(TenantId tenantId) : base(tenantId) { }

        public static PriorityBootstrapToken Create(
            TenantId tenantId,
            Guid customerId,
            string planCode,
            string tokenHash,
            DateTime expiresAtUtc,
            Guid? createdByStaffUserId = null)
        {
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            if (string.IsNullOrWhiteSpace(planCode))
                throw new ArgumentException("PlanCode is required.", nameof(planCode));
            if (string.IsNullOrWhiteSpace(tokenHash) || tokenHash.Length != TokenHashLength)
                throw new ArgumentException("TokenHash must be a 64-char SHA256 hex.", nameof(tokenHash));
            return new PriorityBootstrapToken(tenantId)
            {
                Id = Guid.NewGuid(),
                CustomerId = customerId,
                PlanCode = planCode.Trim().ToLowerInvariant(),
                TokenHash = tokenHash,
                ExpiresAtUtc = expiresAtUtc,
                CreatedByStaffUserId = createdByStaffUserId
            };
        }

        public bool IsExpired(DateTime utcNow) => utcNow >= ExpiresAtUtc;
        public bool IsConsumed => ConsumedAtUtc.HasValue;

        /// <summary>Single-use enforcement — mark consumed atomically với validate ở service layer.</summary>
        public void Consume(DateTime utcNow)
        {
            if (IsConsumed)
                throw new InvalidOperationException("Bootstrap token đã được sử dụng.");
            ConsumedAtUtc = utcNow;
            UpdateAudit();
        }
    }

    public class VenueSlot : BaseEntity, IMustHaveTenant
    {
        public const int CodeMaxLength = 16;
        public const int LabelMaxLength = 64;

        /// <summary>Business key VO — EF Ignore; ctor syncs <see cref="BaseEntity.Id"/>.</summary>
        public VenueSlotId VenueSlotId { get; protected set; } = new VenueSlotId(Guid.NewGuid());

        /// <summary>Mã ngắn ("B1", "P2", "G3") — normalized trim + uppercase.</summary>
        public string Code { get; protected set; } = string.Empty;

        /// <summary>Tên hiển thị tuỳ chọn ("Bàn sân thượng 1"); fallback display = Code.</summary>
        public string? Label { get; protected set; }

        public VenueSlotTier Tier { get; protected set; } = VenueSlotTier.Normal;
        public int SortOrder { get; protected set; }
        public bool IsActive { get; protected set; } = true;

        protected VenueSlot() { }

        private VenueSlot(TenantId tenantId) : base(tenantId) { }

        public static VenueSlot Create(
            TenantId tenantId,
            string code,
            string? label = null,
            VenueSlotTier tier = VenueSlotTier.Normal,
            int sortOrder = 0)
        {
            var slot = new VenueSlot(tenantId);
            slot.SetCode(code);
            slot.Update(label, tier, sortOrder);
            slot.VenueSlotId = new VenueSlotId(Guid.NewGuid());
            slot.Id = slot.VenueSlotId.Value; // Single-Identity
            return slot;
        }

        private void SetCode(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
                throw new ArgumentException("Slot code is required.", nameof(code));
            var normalized = code.Trim().ToUpperInvariant();
            if (normalized.Length > CodeMaxLength)
                throw new ArgumentException($"Slot code too long (max {CodeMaxLength}).", nameof(code));
            Code = normalized;
        }

        /// <summary>Code là identity nghiệp vụ ổn định — chỉ cập nhật label/tier/order.</summary>
        public void Update(string? label, VenueSlotTier tier, int sortOrder)
        {
            if (label is not null && label.Length > LabelMaxLength)
                throw new ArgumentException($"Slot label too long (max {LabelMaxLength}).", nameof(label));
            Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
            Tier = tier;
            SortOrder = sortOrder;
            UpdateAudit();
        }

        public void SetActive(bool isActive)
        {
            IsActive = isActive;
            UpdateAudit();
        }
    }

    // ────────────────────────────────────────────────────────────────────────
    // PR2A — VanAn Priority: visit session + check-in/out + timeout (additive).
    // Canonical store = ShopERP SQLite (A1/D-ARCH1) — VanAnDbContext PG ignores
    // the whole entity. CustomerId is a logical canonical reference (A13): no
    // local Customer row required, no FK, no Customer.TenantId match.
    // ────────────────────────────────────────────────────────────────────────

    /// <summary>PR2A: business-key VO — Ignored in EF config (single-identity).</summary>
    public record PriorityVisitSessionId(Guid Value);

    /// <summary>PR2A: nguồn check-in ưu tiên (SRS §4.2). BLE cấm tuyệt đối (D-PRES).</summary>
    public enum PriorityCheckInMethod
    {
        Qr = 1,
        Geofence = 2,
        Booking = 3,
        Manual = 4
    }

    /// <summary>PR6A (SRS v2.1 D-TGL1): priority mechanisms — mỗi mechanism gate sau
    /// toggle 2 cấp global (SystemAdmin, SystemSetting PG) AND tenant (owner, ShopFeatureSettings).
    /// Platform-level = chỉ global gate (Subscription/VipTicket — bán bởi Vạn An, không phải tenant).
    /// Tenant-scoped = cả 2 cấp.</summary>
    public enum PriorityMechanism
    {
        /// <summary>ONB-1: membership subscription monthly/annual (PR3B). Platform-level.</summary>
        Subscription = 1,
        /// <summary>ONB-2: vé VIP ngắn hạn (day/week pass). Platform-level.</summary>
        VipTicket = 2,
        /// <summary>ONB-3: staff-assisted onboarding tại quầy (sale payment link / owner grant). Tenant-scoped.</summary>
        StaffAssistedOnboarding = 3,
        /// <summary>CI-A: booking auto check-in (zero-touch). Tenant-scoped.</summary>
        CheckinBooking = 4,
        /// <summary>CI-B: NFC tap entry point. Tenant-scoped.</summary>
        CheckinNfc = 5,
        /// <summary>CI-C: geofence 1-tap prompt. Tenant-scoped.</summary>
        CheckinGeofencePrompt = 6,
        /// <summary>CI-D: staff-initiated check-in tại quầy. Tenant-scoped.</summary>
        CheckinStaffInitiated = 7
    }

    /// <summary>PR7A (SRS v2.3 §4.1): chế độ bán gói VIP — mirror LoyaltyMode { Silo, Alliance }.
    /// Resolve qua IPrioritySalesModeResolver: tenant TenantPriorityConfig.VipSiloEnabled=true → Silo,
    /// còn lại → Platform (default an toàn — không cần global config row).</summary>
    public enum PrioritySalesMode
    {
        /// <summary>Platform bán hết — gói TenantId.Empty, credit dùng mọi tenant (mô hình hiện tại).</summary>
        Platform = 0,
        /// <summary>Tenant có gói riêng — catalog rows TenantId=shop, credit khóa AttributedTenantId
        /// ngay lúc purchase, chỉ burn tại tenant phát hành. Tiền vẫn platform thu (D1-A).</summary>
        Silo = 1
    }

    /// <summary>PR6A (SRS v2.1 §5.1): catalog gói/vé VIP — PG global (platform-owned, Vạn An là bên thu).
    /// SystemAdmin CRUD qua /admin/priority-mechanisms. TenantId.Empty theo precedent LoyaltyGlobalConfig.
    /// Versioned nhẹ: mọi thay đổi giá ghi audit fields; IsActive=false thay vì xóa (giữ audit + history
    /// cho subscription đã bán).</summary>
    public record PriorityPlanCatalogId(Guid Value);

    public class PriorityPlanCatalog : BaseEntity
    {
        /// <summary>Business key VO — EF Ignore; ctor syncs <see cref="BaseEntity.Id"/> (single-identity).</summary>
        public PriorityPlanCatalogId PriorityPlanCatalogId { get; protected set; } = new PriorityPlanCatalogId(Guid.NewGuid());

        /// <summary>Mã plan unique — vd "vip-day", "vip-week", "vip-monthly", "vip-annual". Max 50 chars.</summary>
        public string Code { get; protected set; } = string.Empty;
        /// <summary>Tên hiển thị tiếng Việt. Max 100 chars.</summary>
        public string NameVi { get; protected set; } = string.Empty;
        /// <summary>Thời hạn hiệu lực membership sau khi kích hoạt — ngày (1/7/30/365…).</summary>
        public int DurationDays { get; protected set; }
        /// <summary>Giá bán VND — doanh thu platform Vạn An, hóa đơn VAT qua pipeline e-invoice hiện có.</summary>
        public decimal PriceVnd { get; protected set; }
        /// <summary>true = subscription tự gia hạn (monthly/annual); false = vé ngắn hạn một lần (không grace, không renewal).</summary>
        public bool AutoRenew { get; protected set; }
        /// <summary>false = ẩn khỏi catalog bán nhưng giữ row cho audit/subscription đã phát hành.</summary>
        public bool IsActive { get; protected set; } = true;

        /// <summary>PR6C (SRS v2.2): credit vé hết hạn theo duration; membership không hết hạn (NeverExpires).</summary>
        public CreditExpiryPolicy ExpiryPolicy { get; protected set; } = CreditExpiryPolicy.ExpiresWithDuration;

        /// <summary>PR6C: true = passholder được giảm phí check-in theo % tenant thiết lập (annual).</summary>
        public bool GrantsAnnualDiscount { get; protected set; }

        /// <summary>PR6C: thứ tự hiển thị trong plan picker — nhỏ trước.</summary>
        public int SortOrder { get; protected set; }

        /// <summary>PR6C: mechanism gate khi mua plan này — null = Subscription mặc định. Vé pilot = VipTicket.</summary>
        public PriorityMechanism? Mechanism { get; protected set; }

        // PR7A (SRS v2.3 §4.4): caps cho silo plans do tenant owner tự đặt — chặt hơn platform
        // (platform plans vẫn dùng range đầy đủ của ctor). Giá trị chốt tại design review,
        // đổi ở đây đồng bộ cho cả validation + UI label.
        public const decimal SiloMaxPriceVnd = 500_000m;
        public const int SiloMaxDurationDays = 90;

        protected PriorityPlanCatalog() { }

        public PriorityPlanCatalog(string code, string nameVi, int durationDays, decimal priceVnd, bool autoRenew, Guid? createdBy = null,
            CreditExpiryPolicy expiryPolicy = CreditExpiryPolicy.ExpiresWithDuration, bool grantsAnnualDiscount = false, int sortOrder = 0,
            PriorityMechanism? mechanism = null)
            : this(TenantId.Empty, code, nameVi, durationDays, priceVnd, autoRenew,
                   expiryPolicy, grantsAnnualDiscount, sortOrder, mechanism)
        {
        }

        /// <summary>PR7A: ctor nội bộ nhận tenant — platform plans truyền TenantId.Empty.</summary>
        private PriorityPlanCatalog(TenantId tenantId, string code, string nameVi, int durationDays, decimal priceVnd, bool autoRenew,
            CreditExpiryPolicy expiryPolicy, bool grantsAnnualDiscount, int sortOrder, PriorityMechanism? mechanism)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(code) || code.Length > 50)
                throw new ArgumentException("Code required, max 50 chars", nameof(code));
            if (string.IsNullOrWhiteSpace(nameVi) || nameVi.Length > 100)
                throw new ArgumentException("NameVi required, max 100 chars", nameof(nameVi));
            if (durationDays < 1 || durationDays > 3660)
                throw new ArgumentOutOfRangeException(nameof(durationDays), "Duration 1–3660 days");
            if (priceVnd < 0 || priceVnd > 1_000_000_000m)
                throw new ArgumentOutOfRangeException(nameof(priceVnd), "Price 0–1 tỷ VND");

            Code = code.Trim().ToLowerInvariant();
            NameVi = nameVi.Trim();
            DurationDays = durationDays;
            PriceVnd = priceVnd;
            AutoRenew = autoRenew;
            IsActive = true;
            ExpiryPolicy = expiryPolicy;
            GrantsAnnualDiscount = grantsAnnualDiscount;
            SortOrder = sortOrder;
            Mechanism = mechanism;
            Id = PriorityPlanCatalogId.Value; // single-identity sync
        }

        /// <summary>
        /// PR7A (SRS v2.3 §4.4): tạo silo plan cho tenant — tenant owner CRUD qua ShopERP (PR7B),
        /// tiền vẫn platform thu qua Tingee (D1-A). Caps chặt hơn platform: giá ≤ <see cref="SiloMaxPriceVnd"/>,
        /// duration ≤ <see cref="SiloMaxDurationDays"/>. Code phải unique global (index unique trên Code).
        /// </summary>
        public static PriorityPlanCatalog CreateSiloPlan(
            TenantId tenantId, string code, string nameVi, int durationDays, decimal priceVnd,
            bool autoRenew = false, CreditExpiryPolicy expiryPolicy = CreditExpiryPolicy.ExpiresWithDuration,
            bool grantsAnnualDiscount = false, int sortOrder = 0, PriorityMechanism? mechanism = null)
        {
            if (tenantId.Value == Guid.Empty)
                throw new ArgumentException("Silo plan requires a real tenant — use ctor for platform plans.", nameof(tenantId));
            if (priceVnd > SiloMaxPriceVnd)
                throw new ArgumentOutOfRangeException(nameof(priceVnd),
                    $"Silo plan price ≤ {SiloMaxPriceVnd:N0}đ (SRS v2.3 cap).");
            if (durationDays > SiloMaxDurationDays)
                throw new ArgumentOutOfRangeException(nameof(durationDays),
                    $"Silo plan duration ≤ {SiloMaxDurationDays} days (SRS v2.3 cap).");
            return new PriorityPlanCatalog(tenantId, code, nameVi, durationDays, priceVnd, autoRenew,
                expiryPolicy, grantsAnnualDiscount, sortOrder, mechanism);
        }

        /// <summary>Admin chỉnh giá/tên/thời hạn — audit qua UpdateAudit. KHÔNG đổi Code (identity nghiệp vụ).</summary>
        public void Update(string nameVi, int durationDays, decimal priceVnd, bool autoRenew,
            CreditExpiryPolicy? expiryPolicy = null, bool? grantsAnnualDiscount = null, int? sortOrder = null,
            PriorityMechanism? mechanism = null)
        {
            if (string.IsNullOrWhiteSpace(nameVi) || nameVi.Length > 100)
                throw new ArgumentException("NameVi required, max 100 chars", nameof(nameVi));
            if (durationDays < 1 || durationDays > 3660)
                throw new ArgumentOutOfRangeException(nameof(durationDays), "Duration 1–3660 days");
            if (priceVnd < 0 || priceVnd > 1_000_000_000m)
                throw new ArgumentOutOfRangeException(nameof(priceVnd), "Price 0–1 tỷ VND");

            NameVi = nameVi.Trim();
            DurationDays = durationDays;
            PriceVnd = priceVnd;
            AutoRenew = autoRenew;
            if (expiryPolicy.HasValue) ExpiryPolicy = expiryPolicy.Value;
            if (grantsAnnualDiscount.HasValue) GrantsAnnualDiscount = grantsAnnualDiscount.Value;
            if (sortOrder.HasValue) SortOrder = sortOrder.Value;
            if (mechanism.HasValue) Mechanism = mechanism.Value;
            UpdateAudit();
        }

        public void SetActive(bool active)
        {
            IsActive = active;
            UpdateAudit();
        }
    }

    /// <summary>PR2A: session lifecycle — Active/Acknowledged/Assigned là "open" (A6).</summary>
    public enum PriorityVisitSessionStatus
    {
        Active = 1,
        Acknowledged = 2,
        Assigned = 3,
        Completed = 4,
        Expired = 5,
        Cancelled = 6
    }

    /// <summary>PR2A: lý do đóng session — outbox fact cho PR2B/ops.</summary>
    public enum PrioritySessionEndReason
    {
        Checkout = 1,
        Timeout = 2,
        PriorityModeOff = 3,
        ConsentRevoked = 4,
        StaffCompleted = 5,
        Cancelled = 6
    }

    /// <summary>
    /// PR2A (SRS §4.2, A5/A6): một open session / (tenant, customer) — enforce bằng
    /// unique nullable <see cref="OpenSessionKey"/> (`priority-open:{tenant}:{customer}`),
    /// clear khi đóng. Session là operational state machine (cho phép update);
    /// outbox events là append-only fact. Columns staff lifecycle (Acknowledge/Assign/
    /// StaffCompleted) tạo sẵn cho PR2B — PR2A chưa expose action endpoints.
    /// </summary>
    public class PriorityVisitSession : BaseEntity
    {
        /// <summary>Business key VO — EF Ignore; ctor syncs <see cref="BaseEntity.Id"/>.</summary>
        public PriorityVisitSessionId PriorityVisitSessionId { get; protected set; } = new PriorityVisitSessionId(Guid.NewGuid());

        /// <summary>Canonical customer reference (A13) — logical only, no FK/local row required.</summary>
        public Guid CustomerId { get; protected set; }

        public PriorityCheckInMethod CheckInMethod { get; protected set; }
        public PriorityVisitSessionStatus Status { get; protected set; } = PriorityVisitSessionStatus.Active;

        /// <summary>UTC — server-set, never client-trusted.</summary>
        public DateTime CheckedInAt { get; protected set; }
        /// <summary>UTC — CheckedInAt + tenant timeout (default 240m, clamp 30–720 via SystemSetting).</summary>
        public DateTime ExpiresAt { get; protected set; }
        public DateTime? EndedAt { get; protected set; }
        public PrioritySessionEndReason? EndReason { get; protected set; }

        /// <summary>Logical booking reference khi CheckInMethod = Booking.</summary>
        public Guid? BookingId { get; protected set; }

        /// <summary>PR6B CI-B (SRS v2.1 §4): nguồn vào của check-in — qr/nfc/door/booking-auto/staff.
        /// Nullable additive; max 20 ký tự; null = legacy qr. Propagate vào staff inbox
        /// để tenant đo kênh entry (NFC ROI).</summary>
        public string? CheckInSource { get; protected set; }

        /// <summary>A5: unique-when-set (`priority-open:{tenant}:{customer}`); cleared on close.</summary>
        public string? OpenSessionKey { get; protected set; }

        /// <summary>Client/booking idempotency anchor — unique-when-set, max 100.</summary>
        public string? IdempotencyKey { get; protected set; }

        // ── PR2B staff lifecycle columns (schema đặt sẵn — chưa có public actions) ──
        public DateTime? AcknowledgedAt { get; protected set; }
        public Guid? AcknowledgedByStaffUserId { get; protected set; }
        public Guid? AssignedToStaffUserId { get; protected set; }
        public DateTime? AssignedAt { get; protected set; }
        public DateTime? CompletedAt { get; protected set; }
        public Guid? CompletedByStaffUserId { get; protected set; }

        protected PriorityVisitSession() { }

        /// <summary>Build the A5 open-session key (unique per tenant+customer while open).</summary>
        public static string BuildOpenSessionKey(Guid tenantId, Guid customerId)
            => $"priority-open:{tenantId:N}:{customerId:N}";

        public static PriorityVisitSession Create(
            TenantId tenantId,
            Guid customerId,
            PriorityCheckInMethod method,
            DateTime checkedInAtUtc,
            TimeSpan timeout,
            string? openSessionKey,
            Guid? bookingId = null,
            string? idempotencyKey = null,
            string? checkInSource = null)
        {
            if (tenantId.Value == Guid.Empty)
                throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            if (!Enum.IsDefined(method))
                throw new ArgumentException("Invalid check-in method.", nameof(method));
            if (timeout <= TimeSpan.Zero)
                throw new ArgumentException("Expiry must be after check-in.", nameof(timeout));
            if (openSessionKey is not null && openSessionKey.Length > 100)
                throw new ArgumentException("OpenSessionKey too long (max 100).", nameof(openSessionKey));
            if (idempotencyKey is not null && idempotencyKey.Length > 100)
                throw new ArgumentException("IdempotencyKey too long (max 100).", nameof(idempotencyKey));
            if (checkInSource is not null && checkInSource.Length > 20)
                throw new ArgumentException("CheckInSource too long (max 20).", nameof(checkInSource));

            var session = new PriorityVisitSession
            {
                TenantId = tenantId,
                CustomerId = customerId,
                CheckInMethod = method,
                Status = PriorityVisitSessionStatus.Active,
                CheckedInAt = checkedInAtUtc.ToUniversalTime(),
                ExpiresAt = checkedInAtUtc.ToUniversalTime() + timeout,
                BookingId = bookingId,
                OpenSessionKey = string.IsNullOrWhiteSpace(openSessionKey) ? null : openSessionKey.Trim(),
                IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim(),
                CheckInSource = string.IsNullOrWhiteSpace(checkInSource) ? null : checkInSource.Trim().ToLowerInvariant()
            };
            session.Id = session.PriorityVisitSessionId.Value; // single-identity sync
            return session;
        }

        /// <summary>Open = Active/Acknowledged/Assigned và chưa đóng (A6).</summary>
        public bool IsOpen()
            => EndedAt is null
               && Status is PriorityVisitSessionStatus.Active
                          or PriorityVisitSessionStatus.Acknowledged
                          or PriorityVisitSessionStatus.Assigned;

        public bool IsExpiredAt(DateTime utcNow) => IsOpen() && ExpiresAt <= utcNow;

        /// <summary>Customer checkout → Completed + EndReason.Checkout (idempotent guard ở service).</summary>
        public void Checkout(DateTime utcNow)
        {
            EnsureOpen();
            Close(utcNow, PriorityVisitSessionStatus.Completed, PrioritySessionEndReason.Checkout);
            CompletedAt = utcNow.ToUniversalTime();
        }

        /// <summary>Timeout worker / lazy-expire — phải quá hạn mới được gọi.</summary>
        public void Expire(DateTime utcNow)
        {
            EnsureOpen();
            if (!IsExpiredAt(utcNow))
                throw new InvalidOperationException("Session is not yet expired.");
            Close(utcNow, PriorityVisitSessionStatus.Expired, PrioritySessionEndReason.Timeout);
        }

        /// <summary>Operational cancel (priority mode off / consent revoked / ops).</summary>
        public void Cancel(DateTime utcNow, PrioritySessionEndReason reason)
        {
            EnsureOpen();
            if (reason is PrioritySessionEndReason.Checkout or PrioritySessionEndReason.StaffCompleted)
                throw new ArgumentException("Use Checkout/MarkStaffCompleted for that end reason.", nameof(reason));
            Close(utcNow, PriorityVisitSessionStatus.Cancelled, reason);
        }

        /// <summary>PR2B: staff đã nhìn thấy session (Acknowledged vẫn "open").</summary>
        public void Acknowledge(Guid staffUserId, DateTime utcNow)
        {
            EnsureOpen();
            if (staffUserId == Guid.Empty)
                throw new ArgumentException("StaffUserId cannot be empty.", nameof(staffUserId));
            Status = PriorityVisitSessionStatus.Acknowledged;
            AcknowledgedAt = utcNow.ToUniversalTime();
            AcknowledgedByStaffUserId = staffUserId;
            UpdateAudit();
        }

        /// <summary>PR2B: gán staff phụ trách (Assigned vẫn "open").</summary>
        public void AssignTo(Guid staffUserId, DateTime utcNow)
        {
            EnsureOpen();
            if (staffUserId == Guid.Empty)
                throw new ArgumentException("StaffUserId cannot be empty.", nameof(staffUserId));
            Status = PriorityVisitSessionStatus.Assigned;
            AssignedToStaffUserId = staffUserId;
            AssignedAt = utcNow.ToUniversalTime();
            UpdateAudit();
        }

        /// <summary>PR2B: staff đóng session sau khi phục vụ xong.</summary>
        public void MarkStaffCompleted(Guid staffUserId, DateTime utcNow)
        {
            EnsureOpen();
            if (staffUserId == Guid.Empty)
                throw new ArgumentException("StaffUserId cannot be empty.", nameof(staffUserId));
            Close(utcNow, PriorityVisitSessionStatus.Completed, PrioritySessionEndReason.StaffCompleted);
            CompletedAt = utcNow.ToUniversalTime();
            CompletedByStaffUserId = staffUserId;
        }

        private void EnsureOpen()
        {
            if (!IsOpen())
                throw new InvalidOperationException($"Session is closed (status={Status}).");
        }

        private void Close(DateTime utcNow, PriorityVisitSessionStatus status, PrioritySessionEndReason reason)
        {
            Status = status;
            EndReason = reason;
            EndedAt = utcNow.ToUniversalTime();
            OpenSessionKey = null; // A5: release the unique key so a new session can open.
            UpdateAudit();
        }
    }

    // ────────────────────────────────────────────────────────────────────────
    // PR4A — VanAn Priority: server-issued concierge call grant (Gateway PG).
    // Grant là authorization artifact ngắn hạn — voice verify grantId → caller/
    // target/conversation/tenant/expiry; client KHÔNG tự chọn target. Không PII.
    // ────────────────────────────────────────────────────────────────────────

    public enum PriorityConciergeCallDirection { CustomerToStaff = 1, StaffToCustomer = 2 }
    public enum PriorityConciergeCallMedia { Audio = 1, Video = 2 }
    public enum PriorityConciergeCallGrantStatus { Active = 1, Expired = 2, Revoked = 3 }

    /// <summary>
    /// PR4A (AC-08): call grant — server cấp caller+target cố định, TTL ngắn.
    /// vanan-voice verify grant trước khi ring (context type "priority", ref=grant Id).
    /// TenantId = tenant của session/conversation (IMustHaveTenant qua BaseEntity).
    /// </summary>
    public class PriorityConciergeCallGrant : BaseEntity
    {
        public const int MinTtlMinutes = 2;
        public const int MaxTtlMinutes = 30;

        public Guid PrioritySessionId { get; private set; }
        public Guid ConversationId { get; private set; }
        public Guid CustomerId { get; private set; }
        public Guid CallerUserId { get; private set; }
        public Guid TargetUserId { get; private set; }
        public PriorityConciergeCallDirection Direction { get; private set; }
        public PriorityConciergeCallMedia Media { get; private set; }
        public int EscalationLevel { get; private set; }
        public string RouteReason { get; private set; } = "";
        public PriorityConciergeCallGrantStatus Status { get; private set; }
        public DateTime ExpiresAt { get; private set; }
        public DateTime? RevokedAt { get; private set; }
        public string? RevokeReason { get; private set; }

        protected PriorityConciergeCallGrant() { }

        public static PriorityConciergeCallGrant Create(
            TenantId tenantId,
            Guid prioritySessionId,
            Guid conversationId,
            Guid customerId,
            Guid callerUserId,
            Guid targetUserId,
            PriorityConciergeCallDirection direction,
            PriorityConciergeCallMedia media,
            int escalationLevel,
            string? routeReason,
            int ttlMinutes,
            DateTime utcNow)
        {
            if (prioritySessionId == Guid.Empty) throw new ArgumentException("PrioritySessionId cannot be empty.", nameof(prioritySessionId));
            if (conversationId == Guid.Empty) throw new ArgumentException("ConversationId cannot be empty.", nameof(conversationId));
            if (customerId == Guid.Empty) throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            if (callerUserId == Guid.Empty) throw new ArgumentException("CallerUserId cannot be empty.", nameof(callerUserId));
            if (targetUserId == Guid.Empty) throw new ArgumentException("TargetUserId cannot be empty.", nameof(targetUserId));
            if (ttlMinutes < MinTtlMinutes || ttlMinutes > MaxTtlMinutes)
                throw new ArgumentOutOfRangeException(nameof(ttlMinutes), $"TTL must be {MinTtlMinutes}..{MaxTtlMinutes} minutes.");
            if (escalationLevel < 0) throw new ArgumentOutOfRangeException(nameof(escalationLevel));

            var reason = (routeReason ?? string.Empty).Trim();
            if (reason.Length > 64) reason = reason[..64];

            return new PriorityConciergeCallGrant
            {
                TenantId = tenantId,
                PrioritySessionId = prioritySessionId,
                ConversationId = conversationId,
                CustomerId = customerId,
                CallerUserId = callerUserId,
                TargetUserId = targetUserId,
                Direction = direction,
                Media = media,
                EscalationLevel = escalationLevel,
                RouteReason = reason,
                Status = PriorityConciergeCallGrantStatus.Active,
                ExpiresAt = utcNow.ToUniversalTime().AddMinutes(ttlMinutes)
            };
        }

        /// <summary>Grant usable = Active + chưa hết hạn tại utcNow.</summary>
        public bool IsUsable(DateTime utcNow)
            => Status == PriorityConciergeCallGrantStatus.Active && ExpiresAt > utcNow;

        /// <summary>Revoke idempotent — revoke lần 2 giữ nguyên reason/at đầu.</summary>
        public void Revoke(string? reason, DateTime utcNow)
        {
            if (Status != PriorityConciergeCallGrantStatus.Active) return;
            Status = PriorityConciergeCallGrantStatus.Revoked;
            RevokedAt = utcNow.ToUniversalTime();
            RevokeReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()[..Math.Min(64, reason.Trim().Length)];
            UpdateAudit();
        }

        /// <summary>Lazy expire — chỉ chuyển từ Active.</summary>
        public void MarkExpired(DateTime utcNow)
        {
            if (Status != PriorityConciergeCallGrantStatus.Active) return;
            Status = PriorityConciergeCallGrantStatus.Expired;
            UpdateAudit();
        }
    }

    // ────────────────────────────────────────────────────────────────────────
    // PR2D — VanAn Priority: per-tenant service fee config (append-only versions).
    // Canonical store = ShopERP SQLite (tenant-scoped, SRS §5.4); PG replica on
    // Gateway via "vanan.shoperp.priority.config.changed" up-sync (precedent:
    // ShopFeatureSettingsChanged #185-3) — checkout resolves fee from PG replica.
    // ────────────────────────────────────────────────────────────────────────

    /// <summary>PR2D: business-key VO — Ignored in EF config (single-identity).</summary>
    public record TenantPriorityConfigId(Guid Value);

    /// <summary>
    /// PR2D (SRS §5.4): cách tính phí dịch vụ ưu tiên trên đơn của khách opt-in.
    /// FixedPerVisit: thu 1 lần / visit session (session-checkout level, không per-order).
    /// </summary>
    public enum ServiceFeeMode
    {
        None = 0,
        PercentOfOrder = 1,
        FixedPerVisit = 2,
        FixedPerOrder = 3
    }

    /// <summary>
    /// PR2D: config phí dịch vụ priority theo tenant — APPEND-ONLY versioned rows.
    /// Mỗi lần owner đổi config → row mới (Version = max+1); row cũ chỉ được đóng
    /// bằng <see cref="EffectiveTo"/>, giá trị gốc không sửa (audit + no-retroactive).
    /// Resolve tại thời điểm t: row mới nhất có EffectiveFrom ≤ t &amp;&amp; (EffectiveTo null
    /// hoặc &gt; t). FEE-CEILING-GUARD constants chặn cấu hình vượt trần pháp lý.
    /// </summary>
    public class TenantPriorityConfig : BaseEntity
    {
        /// <summary>Business key VO — EF Ignore; ctor syncs <see cref="BaseEntity.Id"/>.</summary>
        public TenantPriorityConfigId TenantPriorityConfigId { get; protected set; } = new TenantPriorityConfigId(Guid.NewGuid());

        // FEE-CEILING-GUARD — trần cấu hình (đừng đổi nếu chưa chốt pháp lý):
        public const decimal MaxServiceFeePercent = 10m;       // ≤ 10% order value
        public const decimal MaxServiceFeeFixedVnd = 1_000_000m; // ≤ 1.000.000đ

        public ServiceFeeMode ServiceFeeMode { get; protected set; } = ServiceFeeMode.None;

        /// <summary>% phí trên (subTotal − discount) khi Mode=PercentOfOrder. Range [0, MaxServiceFeePercent].</summary>
        public decimal? ServiceFeePercent { get; protected set; }

        /// <summary>Số tiền cố định (đ) khi Mode=FixedPerVisit/FixedPerOrder. Range [0, MaxServiceFeeFixedVnd].</summary>
        public decimal? ServiceFeeFixedVnd { get; protected set; }

        /// <summary>UTC — version có hiệu lực từ thời điểm này (inclusive).</summary>
        public DateTime EffectiveFrom { get; protected set; }

        /// <summary>UTC — version hết hiệu lực (exclusive). Null = đang hiệu lực.</summary>
        public DateTime? EffectiveTo { get; protected set; }

        /// <summary>Version chain per tenant — monotonic 1..N (UpsertConfig assigns max+1).</summary>
        public int Version { get; protected set; }

        /// <summary>Lý do thay đổi — audit trail hiển thị trên UI settings.</summary>
        public string? Reason { get; protected set; }

        /// <summary>Owner/staff user tạo version này — audit.</summary>
        public Guid? ChangedByUserId { get; protected set; }

        // ── PR3A (D-FEE.2 note): kế-toán-trưởng checklist — BLOCKING GATE.
        // Fee chỉ thu khi AccountantConfirmedAt != null (owner đã xác nhận cách
        // trình bày phụ thu trên hóa đơn với kế toán trưởng/đại lý thuế).
        // Per-version: row mới bắt đầu unconfirmed → thu ngừng tới khi re-confirm.
        public DateTime? AccountantConfirmedAt { get; protected set; }
        public string? AccountantConfirmedByName { get; protected set; }
        public Guid? AccountantConfirmedByUserId { get; protected set; }

        /// <summary>PR4B (G-7): tenant opt-in AI guidance assist — default OFF.
        /// Per-version: version mới reset về false (privacy-safe default), owner bật lại chủ động.</summary>
        public bool EnableAiGuidance { get; protected set; } = false;
        public Guid? AiGuidanceChangedByUserId { get; protected set; }

        /// <summary>Toggle AI guidance assist trên version row hiện tại (owner opt-in, audit actor).</summary>
        public void SetAiGuidanceEnabled(bool enabled, Guid? actorUserId)
        {
            EnableAiGuidance = enabled;
            AiGuidanceChangedByUserId = actorUserId;
            UpdateAudit();
        }

        /// <summary>PR6C (SRS v2.2): phí check-in VIP trừ từ credit prepaid của khách — tenant tự định giá. 0 = miễn phí.</summary>
        public decimal? VipCheckinFeeVnd { get; protected set; }
        /// <summary>PR6C: % giảm phí check-in cho annual passholder — range 10–15, null = không giảm.</summary>
        public int? AnnualDiscountPercent { get; protected set; }

        /// <summary>PR6C: thiết lập giá check-in VIP trên version row hiện tại — in-place theo precedent AI guidance.</summary>
        public void SetVipCheckinPricing(decimal feeVnd, int? annualDiscountPercent)
        {
            if (feeVnd < 0m || feeVnd > 1_000_000m)
                throw new ArgumentOutOfRangeException(nameof(feeVnd), "Phí check-in 0–1.000.000đ.");
            if (annualDiscountPercent is not null && (annualDiscountPercent < 10 || annualDiscountPercent > 15))
                throw new ArgumentOutOfRangeException(nameof(annualDiscountPercent), "Discount annual phải trong 10–15% (SRS v2.2).");
            VipCheckinFeeVnd = feeVnd;
            AnnualDiscountPercent = annualDiscountPercent;
            UpdateAudit();
        }

        /// <summary>PR7A (SRS v2.3 §4.2): tenant opt-in bán gói VIP riêng — precedent IsAllianceMember (loyalty).
        /// Default false = Platform mode. Resolver phía PG đọc version đang hiệu lực (EffectiveTo null).</summary>
        public bool VipSiloEnabled { get; protected set; } = false;

        /// <summary>PR7A: % doanh thu gói silo quyết toán về tenant (D1-A — platform vẫn thu tiền,
        /// settle B2B theo attribution). null = global default do platform quyết. Range [0, 100].</summary>
        public decimal? VipSiloSettlementPercent { get; protected set; }

        /// <summary>PR7A: thiết lập silo mode trên version row hiện tại — in-place như SetVipCheckinPricing.</summary>
        public void SetVipSilo(bool enabled, decimal? settlementPercent)
        {
            if (settlementPercent is not null && (settlementPercent < 0m || settlementPercent > 100m))
                throw new ArgumentOutOfRangeException(nameof(settlementPercent), "Settlement % phải trong 0–100.");
            VipSiloEnabled = enabled;
            VipSiloSettlementPercent = settlementPercent;
            UpdateAudit();
        }

        protected TenantPriorityConfig() { }

        public static TenantPriorityConfig Create(
            TenantId tenantId,
            ServiceFeeMode mode,
            decimal? serviceFeePercent,
            decimal? serviceFeeFixedVnd,
            DateTime effectiveFrom,
            int version,
            string? reason,
            Guid? changedBy,
            DateTime? effectiveTo = null)
        {
            if (tenantId.Value == Guid.Empty)
                throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));
            if (!Enum.IsDefined(mode))
                throw new ArgumentException("Invalid service fee mode.", nameof(mode));
            if (version < 1)
                throw new ArgumentException("Version must be ≥ 1.", nameof(version));
            if (effectiveTo.HasValue && effectiveTo.Value <= effectiveFrom)
                throw new ArgumentException("EffectiveTo must be after EffectiveFrom.", nameof(effectiveTo));
            if (reason is not null && reason.Length > 500)
                throw new ArgumentException("Reason too long (max 500).", nameof(reason));

            // FEE-CEILING-GUARD: mode-specific required/nullable params + range checks.
            switch (mode)
            {
                case ServiceFeeMode.PercentOfOrder:
                    if (serviceFeePercent is null)
                        throw new ArgumentException("ServiceFeePercent is required for PercentOfOrder.", nameof(serviceFeePercent));
                    if (serviceFeePercent < 0m || serviceFeePercent > MaxServiceFeePercent)
                        throw new ArgumentException(
                            $"ServiceFeePercent must be in [0, {MaxServiceFeePercent}] — ceiling guard.", nameof(serviceFeePercent));
                    if (serviceFeeFixedVnd is not null)
                        throw new ArgumentException("ServiceFeeFixedVnd must be null for PercentOfOrder.", nameof(serviceFeeFixedVnd));
                    break;
                case ServiceFeeMode.FixedPerVisit or ServiceFeeMode.FixedPerOrder:
                    if (serviceFeeFixedVnd is null)
                        throw new ArgumentException($"ServiceFeeFixedVnd is required for {mode}.", nameof(serviceFeeFixedVnd));
                    if (serviceFeeFixedVnd < 0m || serviceFeeFixedVnd > MaxServiceFeeFixedVnd)
                        throw new ArgumentException(
                            $"ServiceFeeFixedVnd must be in [0, {MaxServiceFeeFixedVnd}] — ceiling guard.", nameof(serviceFeeFixedVnd));
                    if (serviceFeePercent is not null)
                        throw new ArgumentException($"ServiceFeePercent must be null for {mode}.", nameof(serviceFeePercent));
                    break;
                default: // None
                    if (serviceFeePercent is not null || serviceFeeFixedVnd is not null)
                        throw new ArgumentException("Fee params must be null when Mode=None.", nameof(serviceFeePercent));
                    break;
            }

            var cfg = new TenantPriorityConfig
            {
                TenantId = tenantId,
                ServiceFeeMode = mode,
                ServiceFeePercent = serviceFeePercent,
                ServiceFeeFixedVnd = serviceFeeFixedVnd,
                EffectiveFrom = effectiveFrom.ToUniversalTime(),
                EffectiveTo = effectiveTo?.ToUniversalTime(),
                Version = version,
                Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
                ChangedByUserId = changedBy
            };
            cfg.Id = cfg.TenantPriorityConfigId.Value; // single-identity sync
            return cfg;
        }

        /// <summary>Resolve predicate: version có hiệu lực tại thời điểm atUtc.</summary>
        public bool IsEffectiveAt(DateTime atUtc)
            => EffectiveFrom <= atUtc && (EffectiveTo is null || EffectiveTo > atUtc);

        /// <summary>Đóng version khi row mới thay thế — KHÔNG sửa giá trị gốc (append-only).</summary>
        public void CloseAt(DateTime effectiveToUtc)
        {
            if (EffectiveTo is not null)
                throw new InvalidOperationException("Config version already closed.");
            EffectiveTo = effectiveToUtc.ToUniversalTime();
            UpdateAudit();
        }

        /// <summary>
        /// PG replica path (DataSyncSubscriber): idempotent close — redelivery giá trị
        /// khớp thì no-op; mismatch = drift → throw để subscriber log + reconcile.
        /// </summary>
        public void ApplySyncedClose(DateTime effectiveToUtc)
        {
            var at = effectiveToUtc.ToUniversalTime();
            if (EffectiveTo is null)
            {
                EffectiveTo = at;
                UpdateAudit();
                return;
            }
            if (EffectiveTo.Value != at)
                throw new InvalidOperationException(
                    $"Replica drift: EffectiveTo already {EffectiveTo:o}, sync asked {at:o}.");
        }

        /// <summary>
        /// PR3A: owner xác nhận checklist kế toán trưởng trên version đang hiệu lực.
        /// Chỉ được confirm row OPEN (closed = immutable history).
        /// </summary>
        public void ConfirmAccountantChecklist(string confirmedByName, Guid? confirmedByUserId, DateTime atUtc)
        {
            if (EffectiveTo is not null)
                throw new InvalidOperationException("Cannot confirm a closed config version.");
            if (string.IsNullOrWhiteSpace(confirmedByName))
                throw new ArgumentException("Tên người xác nhận là bắt buộc.", nameof(confirmedByName));
            if (confirmedByName.Length > 200)
                throw new ArgumentException("Tên người xác nhận quá dài (max 200).", nameof(confirmedByName));
            AccountantConfirmedAt = atUtc.ToUniversalTime();
            AccountantConfirmedByName = confirmedByName.Trim();
            AccountantConfirmedByUserId = confirmedByUserId;
            UpdateAudit();
        }

        /// <summary>PR3A: rút xác nhận — fee ngừng thu trên order mới ngay lập tức.</summary>
        public void UnconfirmAccountantChecklist()
        {
            if (EffectiveTo is not null)
                throw new InvalidOperationException("Cannot unconfirm a closed config version.");
            AccountantConfirmedAt = null;
            AccountantConfirmedByName = null;
            AccountantConfirmedByUserId = null;
            UpdateAudit();
        }

        /// <summary>
        /// PG replica path (DataSyncSubscriber): idempotent confirm-state apply —
        /// redelivery giá trị khớp thì no-op. Chỉ mutate metadata, không đụng fee params.
        /// </summary>
        public void ApplySyncedAccountantConfirm(DateTime? confirmedAt, string? confirmedByName, Guid? confirmedByUserId)
        {
            if (AccountantConfirmedAt == confirmedAt
                && AccountantConfirmedByName == confirmedByName
                && AccountantConfirmedByUserId == confirmedByUserId)
            {
                return; // redelivery — no-op
            }
            if (EffectiveTo is not null)
                return; // closed row = immutable — drift an toàn bỏ qua (replica mới hơn canonical là bất thường nhưng không sửa history)
            AccountantConfirmedAt = confirmedAt;
            AccountantConfirmedByName = confirmedByName;
            AccountantConfirmedByUserId = confirmedByUserId;
            UpdateAudit();
        }
    }

    // ====================================================================
    // PR2E — Tenant VIP Profile (thin rank snapshot over Loyalty, D-VIP1)
    // ====================================================================

    /// <summary>
    /// PR2E rank tiers — reuse tên tier loyalty hiện có (OQ-1 chốt: Silver/Gold/Platinum).
    /// None = chưa đạt hạng / tenant chưa cấu hình rank (KHÔNG dùng "Bronze" — rank là
    /// opt-in surface, khách không thuộc chương trình thì không có hạng).
    /// </summary>
    public enum VIPRank { None = 0, Silver = 1, Gold = 2, Platinum = 3 }

    /// <summary>Business key VO — EF Ignore (single-identity pattern).</summary>
    public record TenantVIPProfileId(Guid Value);

    /// <summary>
    /// PR2E: snapshot rank VIP per-tenant — THIN layer trên Loyalty hiện có (D-VIP1).
    /// KHÔNG chứa điểm (đọc từ LoyaltyRewards), không ledger mới, không global rank (SRS AC-07:
    /// rank hiển thị per current tenant only). Unique (TenantId, CustomerId).
    /// Snapshot có thể stale → mọi read kèm RankComputedAt + RankConfigVersion (AC-05).
    /// </summary>
    public class TenantVIPProfile : BaseEntity, IMustHaveTenant
    {
        public TenantVIPProfileId TenantVIPProfileId { get; protected set; } = new TenantVIPProfileId(Guid.NewGuid());

        /// <summary>FK mềm → Customer.Id — per-tenant scope.</summary>
        public Guid CustomerId { get; protected set; }

        /// <summary>Rank snapshot — recompute từ điểm hiện tại + thresholds config hiện tại.</summary>
        public VIPRank CurrentRank { get; protected set; } = VIPRank.None;

        /// <summary>UTC — thời điểm snapshot rank.</summary>
        public DateTime RankComputedAt { get; protected set; }

        /// <summary>Version thresholds (LoyaltyTenantConfig.RankConfigVersion) đã áp — bằng chứng rank đúng rule.</summary>
        public int? RankConfigVersion { get; protected set; }

        /// <summary>JSON benefit override per-tenant (owner shop set). Null = benefit mặc định. Max 4KB, valid JSON.</summary>
        public string? BenefitOverridesJson { get; protected set; }

        /// <summary>UTC — mission event gần nhất đã xử lý (chống replay recompute).</summary>
        public DateTime? LastMissionEventAt { get; protected set; }

        protected TenantVIPProfile() { }

        public static TenantVIPProfile Create(TenantId tenantId, Guid customerId)
        {
            if (tenantId.Value == Guid.Empty)
                throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            var p = new TenantVIPProfile
            {
                TenantId = tenantId,
                TenantVIPProfileId = new TenantVIPProfileId(Guid.NewGuid()),
                CustomerId = customerId,
                CurrentRank = VIPRank.None,
                RankComputedAt = DateTime.UtcNow
            };
            p.Id = p.TenantVIPProfileId.Value; // single-identity sync
            return p;
        }

        /// <summary>Snapshot rank mới — caller chỉ gọi khi rank THAY ĐỔI (không đổi → không bump audit/event).</summary>
        public void ApplyRank(VIPRank rank, DateTime atUtc, int? rankConfigVersion)
        {
            CurrentRank = rank;
            RankComputedAt = atUtc.ToUniversalTime();
            RankConfigVersion = rankConfigVersion;
            UpdateAudit();
        }

        /// <summary>UTC marker cho mission event gần nhất.</summary>
        public void MarkMissionEvent(DateTime atUtc)
        {
            LastMissionEventAt = atUtc.ToUniversalTime();
            UpdateAudit();
        }

        /// <summary>Owner benefit override — null/empty = xóa override; phải là JSON object hợp lệ ≤ 4KB.</summary>
        public void SetBenefitOverrides(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                BenefitOverridesJson = null;
                UpdateAudit();
                return;
            }
            var trimmed = json.Trim();
            if (trimmed.Length > 4096)
                throw new ArgumentException("BenefitOverridesJson vượt 4KB.", nameof(json));
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(trimmed);
                if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object)
                    throw new ArgumentException("BenefitOverridesJson phải là JSON object.", nameof(json));
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new ArgumentException($"BenefitOverridesJson không phải JSON hợp lệ: {ex.Message}", nameof(json));
            }
            BenefitOverridesJson = trimmed;
            UpdateAudit();
        }
    }

    /// <summary>PR3B: business key VO cho PriorityMembership — EF Ignore (single-identity).</summary>
    public record PriorityMembershipId(Guid Value);

    /// <summary>PR3B: business key VO cho PrioritySubscription — EF Ignore (single-identity).</summary>
    public record PrioritySubscriptionId(Guid Value);

    /// <summary>PR3B: cấp membership platform-level của khách (SRS §4.2 — Customer × global level).</summary>
    public enum PriorityMembershipLevel { Free = 0, Premium = 1 }

    /// <summary>PR3B: trạng thái membership — None = chưa từng có (view-side only, không lưu DB).</summary>
    public enum PriorityMembershipStatus { None = 0, Active = 1, Grace = 2, Expired = 3, Cancelled = 4 }

    /// <summary>PR3B: chu kỳ thu phí subscription.</summary>
    public enum SubscriptionPeriod { Monthly = 1, Annual = 2, Ticket = 3 }

    /// <summary>PR3B: vòng đời subscription (card §3.3 — state machine chốt).</summary>
    public enum PrioritySubscriptionStatus { PendingPayment = 0, Active = 1, Grace = 2, Expired = 3, Cancelled = 4 }

    /// <summary>
    /// PR3B (task card §3.1): membership platform-level của khách — GLOBAL identity
    /// (Customer × global membership level, SRS §4.2) nên KHÔNG IMustHaveTenant; lưu
    /// TenantId.Empty như precedent LoyaltyGlobalConfig. Source of truth ở Gateway PG.
    /// Quyền lợi chỉ gate theo Level — tính năng privacy KHÔNG BAO GIỜ gate (SRS §11.3).
    /// </summary>
    public class PriorityMembership : BaseEntity
    {
        public PriorityMembershipId PriorityMembershipId { get; protected set; } = new PriorityMembershipId(Guid.NewGuid());

        /// <summary>FK mềm → customer identity toàn cục. Unique — 1 membership/customer.</summary>
        public Guid CustomerId { get; protected set; }

        /// <summary>Gate quyền lợi — vẫn Premium trong cửa sổ cancel-pending đến hết kỳ.</summary>
        public PriorityMembershipLevel Level { get; protected set; } = PriorityMembershipLevel.Free;

        /// <summary>Lifecycle trung thực: Active → Grace/Cancelled → Expired.</summary>
        public PriorityMembershipStatus Status { get; protected set; } = PriorityMembershipStatus.Active;

        public DateTime StartedAt { get; protected set; }
        public DateTime LastLevelChangedAt { get; protected set; }

        protected PriorityMembership() { }

        public static PriorityMembership Create(Guid customerId, DateTime nowUtc)
        {
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            var m = new PriorityMembership
            {
                TenantId = TenantId.Empty,
                PriorityMembershipId = new PriorityMembershipId(Guid.NewGuid()),
                CustomerId = customerId,
                Level = PriorityMembershipLevel.Free,
                Status = PriorityMembershipStatus.Active,
                StartedAt = nowUtc.ToUniversalTime(),
                LastLevelChangedAt = nowUtc.ToUniversalTime(),
            };
            m.Id = m.PriorityMembershipId.Value; // single-identity sync
            return m;
        }

        public void SetLevel(PriorityMembershipLevel level, DateTime nowUtc)
        {
            if (Level == level) return;
            Level = level;
            LastLevelChangedAt = nowUtc.ToUniversalTime();
            UpdateAudit();
        }

        public void SetStatus(PriorityMembershipStatus status, DateTime nowUtc)
        {
            if (Status == status) return;
            Status = status;
            UpdateAudit();
        }
    }

    /// <summary>
    /// PR3B (task card §3.2): subscription recurring-billing của membership — GLOBAL
    /// (Gateway PG source of truth). Cancel = end-of-period, KHÔNG hoàn tiền phần chưa
    /// dùng; renewal = phát payment link (không auto-charge — không có stored credential);
    /// grace period chốt per-plan constant. History append-only: hết hạn tạo row mới,
    /// period cũ không bao giờ bị rewrite.
    /// </summary>
    public class PrioritySubscription : BaseEntity
    {
        public PrioritySubscriptionId PrioritySubscriptionId { get; protected set; } = new PrioritySubscriptionId(Guid.NewGuid());

        public Guid MembershipId { get; protected set; }
        /// <summary>Denormalized cho query trực tiếp + index.</summary>
        public Guid CustomerId { get; protected set; }
        public SubscriptionPeriod Period { get; protected set; }
        /// <summary>Snapshot giá tại thời điểm subscribe — đổi giá catalog không retroactive.</summary>
        public decimal PriceVnd { get; protected set; }
        public PrioritySubscriptionStatus Status { get; protected set; }
        public DateTime? CurrentPeriodStart { get; protected set; }
        public DateTime? CurrentPeriodEnd { get; protected set; }
        public DateTime? GraceUntil { get; protected set; }
        /// <summary>Default true — "renew" = phát link thanh toán trước hạn, KHÔNG auto-charge.</summary>
        public bool AutoRenew { get; protected set; } = true;
        public DateTime? CancelledAt { get; protected set; }
        public string? CancelReason { get; protected set; }
        /// <summary>GatewayPayment đang chờ (subscribe đầu hoặc renewal) — dedupe link chính.</summary>
        public Guid? PendingGatewayPaymentId { get; protected set; }
        /// <summary>Checkout URL của link đang chờ — re-subscribe/UI "tiếp tục thanh toán" trả lại URL này.</summary>
        public string? PendingCheckoutUrl { get; protected set; }
        /// <summary>UTC — reminder renewal gần nhất (dedupe milestone T-7/T-3/T-1).</summary>
        public DateTime? LastRenewalReminderAt { get; protected set; }
        /// <summary>Optimistic concurrency chống race renew/cancel.</summary>
        public int Version { get; protected set; }

        /// <summary>PR6C (SRS v2.2): plan catalog code snapshot — null = legacy period-based (config pricing).</summary>
        public string? PlanCode { get; protected set; }
        /// <summary>PR6C: thời hạn ngày snapshot từ plan — kích hoạt dùng thay AddPeriod khi có giá trị.</summary>
        public int? DurationDays { get; protected set; }
        /// <summary>PR6C: credit expiry policy snapshot từ plan — vé hết hạn theo duration, membership NeverExpires.</summary>
        public CreditExpiryPolicy? CreditExpiryPolicy { get; protected set; }

        /// <summary>PR6D (SRS v2.1 ONB-3): staff/owner đã grant — null = mua thường qua payment.</summary>
        public Guid? GrantedByUserId { get; protected set; }
        /// <summary>PR6D: lý do grant — bắt buộc ≥10 ký tự khi grant (validate tầng service).</summary>
        public string? GrantReason { get; protected set; }
        /// <summary>PR6D: tenant thực hiện grant — quota đếm theo tenant/tháng + audit cross-tenant.</summary>
        public Guid? GrantedTenantId { get; protected set; }

        /// <summary>PR7A (SRS v2.3 §4.6): null = subscription platform (hiệu lực mọi tenant);
        /// {tenant} = silo sub — chỉ mở quyền VIP tại tenant đó trong check-in resolution.</summary>
        public Guid? ScopedTenantId { get; protected set; }

        protected PrioritySubscription() { }

        /// <summary>
        /// PR6D (ONB-3): tạo subscription ACTIVE ngay không qua payment — owner grant tặng.
        /// Price 0, non-renewable, không grace (Ticket semantics). Credit grant xử lý riêng
        /// ở wallet service (idempotent theo subscription Id).
        /// </summary>
        public static PrioritySubscription CreateGrant(
            Guid membershipId, Guid customerId, int durationDays,
            Guid grantedByUserId, Guid grantedTenantId, string grantReason, DateTime nowUtc)
        {
            if (membershipId == Guid.Empty)
                throw new ArgumentException("MembershipId cannot be empty.", nameof(membershipId));
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            if (durationDays <= 0)
                throw new ArgumentOutOfRangeException(nameof(durationDays), "Grant duration must be positive.");
            if (grantedByUserId == Guid.Empty)
                throw new ArgumentException("GrantedByUserId cannot be empty.", nameof(grantedByUserId));
            if (grantedTenantId == Guid.Empty)
                throw new ArgumentException("GrantedTenantId cannot be empty.", nameof(grantedTenantId));
            if (string.IsNullOrWhiteSpace(grantReason) || grantReason.Trim().Length < 10)
                throw new ArgumentException("Grant reason phải ≥10 ký tự (audit ONB-3).", nameof(grantReason));
            nowUtc = nowUtc.ToUniversalTime();
            var s = new PrioritySubscription
            {
                TenantId = TenantId.Empty,
                PrioritySubscriptionId = new PrioritySubscriptionId(Guid.NewGuid()),
                MembershipId = membershipId,
                CustomerId = customerId,
                Period = SubscriptionPeriod.Ticket,
                PriceVnd = 0m,
                Status = PrioritySubscriptionStatus.Active,
                CurrentPeriodStart = nowUtc,
                CurrentPeriodEnd = nowUtc.AddDays(durationDays),
                AutoRenew = false,
                PlanCode = "staff-grant",
                DurationDays = durationDays,
                CreditExpiryPolicy = VanAn.Shared.Domain.CreditExpiryPolicy.ExpiresWithDuration,
                GrantedByUserId = grantedByUserId,
                GrantedTenantId = grantedTenantId,
                GrantReason = grantReason.Trim(),
            };
            s.Id = s.PrioritySubscriptionId.Value; // single-identity sync
            return s;
        }

        /// <summary>PendingPayment TTL — chốt trong card §3.3 (72h, pattern metering topup lazy expiry).</summary>
        public bool IsPendingExpired(DateTime nowUtc, int ttlHours)
            => Status == PrioritySubscriptionStatus.PendingPayment
               && CreatedAt.AddHours(ttlHours) <= nowUtc.ToUniversalTime();

        /// <summary>Hiệu lực thực tế (gating quyền lợi): Active/Grace, hoặc Cancelled trong cửa sổ period.</summary>
        public bool IsEffectiveAt(DateTime nowUtc)
            => Status is PrioritySubscriptionStatus.Active or PrioritySubscriptionStatus.Grace
               || (Status == PrioritySubscriptionStatus.Cancelled
                   && CurrentPeriodEnd.HasValue && nowUtc.ToUniversalTime() <= CurrentPeriodEnd.Value);

        public static PrioritySubscription CreatePending(
            Guid membershipId, Guid customerId, SubscriptionPeriod period,
            decimal priceVnd, string? planCode = null, int? durationDays = null,
            bool autoRenew = true, CreditExpiryPolicy? creditExpiryPolicy = null,
            Guid? scopedTenantId = null)
        {
            if (membershipId == Guid.Empty)
                throw new ArgumentException("MembershipId cannot be empty.", nameof(membershipId));
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            if (priceVnd <= 0)
                throw new ArgumentOutOfRangeException(nameof(priceVnd), "Price must be positive.");
            var s = new PrioritySubscription
            {
                TenantId = TenantId.Empty,
                PrioritySubscriptionId = new PrioritySubscriptionId(Guid.NewGuid()),
                MembershipId = membershipId,
                CustomerId = customerId,
                Period = period,
                PriceVnd = priceVnd,
                Status = PrioritySubscriptionStatus.PendingPayment,
                AutoRenew = autoRenew,
                PlanCode = planCode,
                DurationDays = durationDays,
                CreditExpiryPolicy = creditExpiryPolicy,
                ScopedTenantId = scopedTenantId,
            };
            s.Id = s.PrioritySubscriptionId.Value; // single-identity sync
            return s;
        }

        /// <summary>Gắn payment link đang chờ — idempotent: đã có link → giữ nguyên (T9).</summary>
        public bool AttachPendingPayment(Guid gatewayPaymentId, string? checkoutUrl = null)
        {
            if (PendingGatewayPaymentId.HasValue) return false;
            PendingGatewayPaymentId = gatewayPaymentId;
            PendingCheckoutUrl = checkoutUrl;
            UpdateAudit();
            return true;
        }

        /// <summary>Payment confirm cho kỳ ĐẦU: PendingPayment → Active, period = now → +period.</summary>
        public void Activate(DateTime nowUtc)
        {
            if (Status != PrioritySubscriptionStatus.PendingPayment)
                throw new InvalidOperationException($"Subscription {Id} is {Status} — only PendingPayment can activate.");
            nowUtc = nowUtc.ToUniversalTime();
            Status = PrioritySubscriptionStatus.Active;
            CurrentPeriodStart = nowUtc;
            CurrentPeriodEnd = AddPeriod(nowUtc);
            PendingGatewayPaymentId = null;
            PendingCheckoutUrl = null;
            Version++;
            UpdateAudit();
        }

        /// <summary>
        /// Payment confirm cho RENEWAL (Active/Grace/Cancelled-in-window): kỳ mới nối từ
        /// CurrentPeriodEnd cũ — trả trong grace không mất ngày (card T11).
        /// </summary>
        public void Renew(DateTime nowUtc)
        {
            if (Status is not (PrioritySubscriptionStatus.Active
                or PrioritySubscriptionStatus.Grace
                or PrioritySubscriptionStatus.Cancelled))
                throw new InvalidOperationException($"Subscription {Id} is {Status} — cannot renew.");
            nowUtc = nowUtc.ToUniversalTime();
            // Card T11: kỳ mới nối từ CurrentPeriodEnd cũ — trả trong grace không mất ngày.
            var start = CurrentPeriodEnd ?? nowUtc;
            Status = PrioritySubscriptionStatus.Active;
            CurrentPeriodStart = start;
            CurrentPeriodEnd = AddPeriod(start);
            GraceUntil = null;
            PendingGatewayPaymentId = null;
            PendingCheckoutUrl = null;
            Version++;
            UpdateAudit();
        }

        /// <summary>Active quá hạn chưa trả → Grace + GraceUntil = periodEnd + graceDays.</summary>
        public void StartGrace(int graceDays)
        {
            if (Status != PrioritySubscriptionStatus.Active)
                throw new InvalidOperationException($"Subscription {Id} is {Status} — only Active can enter grace.");
            Status = PrioritySubscriptionStatus.Grace;
            GraceUntil = CurrentPeriodEnd!.Value.AddDays(graceDays);
            Version++;
            UpdateAudit();
        }

        /// <summary>Đóng kỳ — Grace quá hạn, Cancelled quá period end, hoặc Pending quá TTL.</summary>
        public void Expire()
        {
            Status = PrioritySubscriptionStatus.Expired;
            PendingGatewayPaymentId = null;
            PendingCheckoutUrl = null;
            Version++;
            UpdateAudit();
        }

        /// <summary>Cancel = end-of-period: giữ hiệu lực đến CurrentPeriodEnd, không phát link renewal mới.</summary>
        public void Cancel(DateTime nowUtc, string? reason)
        {
            if (Status == PrioritySubscriptionStatus.Cancelled) return; // idempotent (T6)
            if (Status is PrioritySubscriptionStatus.Expired)
                throw new InvalidOperationException($"Subscription {Id} is Expired — cannot cancel.");
            Status = PrioritySubscriptionStatus.Cancelled;
            AutoRenew = false;
            CancelledAt = nowUtc.ToUniversalTime();
            CancelReason = reason;
            PendingGatewayPaymentId = null; // link renewal đang chờ → hủy theo dõi
            PendingCheckoutUrl = null;
            Version++;
            UpdateAudit();
        }

        public void MarkReminderSent(DateTime nowUtc)
        {
            LastRenewalReminderAt = nowUtc.ToUniversalTime();
            UpdateAudit();
        }

        private DateTime AddPeriod(DateTime start)
            => DurationDays.HasValue ? start.AddDays(DurationDays.Value)
               : Period == SubscriptionPeriod.Annual ? start.AddYears(1)
               : Period == SubscriptionPeriod.Ticket ? start.AddDays(7) // fallback an toàn — plan-driven luôn có DurationDays
               : start.AddMonths(1);
    }


    // ═══════════════════════════════════════════════════════════════════════════
    // PR6C (SRS v2.2): Priority prepaid credit wallet — vé VIP + membership burn-down.
    // PG-only global entities (TenantId.Empty trừ attribution). LEGAL: credit dịch vụ
    // closed-loop — KHÔNG hoàn tiền, KHÔNG quy ra tiền mặt, KHÔNG lãi. Cấm dùng thuật
    // ngữ "ký quỹ/tiền gửi" trong mọi surface.
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>Chính sách hết hạn credit của plan: vé ngắn hạn hết hạn theo duration; membership không hết hạn.</summary>
    public enum CreditExpiryPolicy { ExpiresWithDuration = 1, NeverExpires = 2 }

    /// <summary>Loại ledger entry — append-only, không update/delete.</summary>
    public enum CreditLedgerKind { Purchase = 1, Burn = 2, Expiry = 3, Adjustment = 4 }

    public enum CreditLotStatus { Open = 1, Exhausted = 2, Expired = 3 }

    public record PriorityCreditAccountId(Guid Value);
    public record PriorityCreditLedgerId(Guid Value);
    public record PriorityCreditLotId(Guid Value);

    /// <summary>
    /// Ví credit VIP của khách — 1 customer tối đa 1 account, tạo lazy khi nạp lần đầu.
    /// Balance invariant: luôn ≥ 0, chỉ thay đổi qua ledger entry (service layer enforce).
    /// </summary>
    /// <summary>
    /// PR6E (SRS v2.1 CI-D): audit trail cho staff-initiated check-in — mọi session
    /// source "staff" phải có audit row (staff user + timestamp) cho accountability.
    /// PG platform-level (TenantId.Empty theo precedent priority entities).
    /// </summary>
    public record PriorityStaffCheckinAuditId(Guid Value);

    public class PriorityStaffCheckinAudit : BaseEntity
    {
        public PriorityStaffCheckinAuditId PriorityStaffCheckinAuditId { get; protected set; } = new PriorityStaffCheckinAuditId(Guid.NewGuid());

        /// <summary>Tenant nơi xảy ra check-in (không phải tenant sở hữu row — row global).</summary>
        public Guid TenantRef { get; protected set; }
        public Guid StaffUserId { get; protected set; }
        public Guid CustomerId { get; protected set; }
        public Guid SessionId { get; protected set; }
        public DateTime CreatedAtUtc { get; protected set; }

        public static PriorityStaffCheckinAudit Create(
            Guid tenantRef, Guid staffUserId, Guid customerId, Guid sessionId, DateTime nowUtc)
        {
            var a = new PriorityStaffCheckinAudit
            {
                TenantId = TenantId.Empty,
                PriorityStaffCheckinAuditId = new PriorityStaffCheckinAuditId(Guid.NewGuid()),
                TenantRef = tenantRef,
                StaffUserId = staffUserId,
                CustomerId = customerId,
                SessionId = sessionId,
                CreatedAtUtc = nowUtc.ToUniversalTime(),
            };
            a.Id = a.PriorityStaffCheckinAuditId.Value;
            return a;
        }
    }

    // ============ PR6F (SRS v2.1 ONB-4): GIFT VIP — mua tặng qua claim code ============

    public enum PriorityGiftStatus
    {
        /// <summary>Đã tạo + chờ thanh toán.</summary>
        PendingPayment = 0,
        /// <summary>Đã thanh toán — code claim được.</summary>
        Claimable = 1,
        /// <summary>Đã có người redeem.</summary>
        Redeemed = 2,
        /// <summary>Quá hạn claim (30 ngày sau thanh toán) — không redeem được nữa.</summary>
        Expired = 3,
    }

    public record PriorityGiftCodeId(Guid Value);

    /// <summary>
    /// PR6F (ONB-4): gift VIP — người mua trả tiền, nhận claim code gửi cho người nhận;
    /// người nhận redeem → kích hoạt subscription + credit cho CHÍNH MÌNH (không phải người mua).
    /// Global entity (TenantId.Empty) — platform-level như subscription. Code entropy 50 bits
    /// (10 ký tự alphabet 32) — brute-force bất khả thi, vẫn kèm rate-limit redeem phía service.
    /// Append-mostly: chỉ transition một chiều PendingPayment → Claimable → Redeemed/Expired.
    /// </summary>
    public class PriorityGiftCode : BaseEntity
    {
        public PriorityGiftCodeId PriorityGiftCodeId { get; protected set; } = new PriorityGiftCodeId(Guid.NewGuid());

        /// <summary>Claim code public — unique, uppercase, alphabet không nhầm lẫn (bỏ 0/O/1/I).</summary>
        public string Code { get; protected set; } = string.Empty;
        public string PlanCode { get; protected set; } = string.Empty;
        public Guid PurchaserCustomerId { get; protected set; }
        public PriorityGiftStatus Status { get; protected set; }

        /// <summary>GatewayPayment id của link thanh toán — trace + idempotency.</summary>
        public Guid? GatewayPaymentId { get; protected set; }

        public Guid? RedeemedByCustomerId { get; protected set; }
        public DateTime? RedeemedAtUtc { get; protected set; }

        /// <summary>Subscription tạo ra khi redeem — trace chuỗi kích hoạt.</summary>
        public Guid? RedeemedSubscriptionId { get; protected set; }

        /// <summary>Hạn claim — 30 ngày sau khi thanh toán thành công.</summary>
        public DateTime? ClaimExpiresAtUtc { get; protected set; }

        public static PriorityGiftCode Create(
            string code, string planCode, Guid purchaserCustomerId, DateTime nowUtc)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(code);
            ArgumentException.ThrowIfNullOrWhiteSpace(planCode);
            if (purchaserCustomerId == Guid.Empty)
                throw new ArgumentException("PurchaserCustomerId cannot be empty.", nameof(purchaserCustomerId));
            var g = new PriorityGiftCode
            {
                TenantId = TenantId.Empty,
                PriorityGiftCodeId = new PriorityGiftCodeId(Guid.NewGuid()),
                Code = code,
                PlanCode = planCode,
                PurchaserCustomerId = purchaserCustomerId,
                Status = PriorityGiftStatus.PendingPayment,
            };
            g.Id = g.PriorityGiftCodeId.Value;
            return g;
        }

        /// <summary>Webhook payment confirm → claimable. Idempotent-guard ở service layer.</summary>
        public void MarkClaimable(Guid gatewayPaymentId, DateTime nowUtc, int claimWindowDays = 30)
        {
            if (Status != PriorityGiftStatus.PendingPayment)
                throw new InvalidOperationException($"Gift {Id} is {Status} — only PendingPayment can become Claimable.");
            Status = PriorityGiftStatus.Claimable;
            GatewayPaymentId = gatewayPaymentId;
            ClaimExpiresAtUtc = nowUtc.ToUniversalTime().AddDays(claimWindowDays);
            UpdateAudit();
        }

        public void Redeem(Guid customerId, Guid subscriptionId, DateTime nowUtc)
        {
            if (Status != PriorityGiftStatus.Claimable)
                throw new InvalidOperationException($"Gift {Id} is {Status} — only Claimable can be redeemed.");
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            Status = PriorityGiftStatus.Redeemed;
            RedeemedByCustomerId = customerId;
            RedeemedSubscriptionId = subscriptionId;
            RedeemedAtUtc = nowUtc.ToUniversalTime();
            UpdateAudit();
        }

        /// <summary>Quá hạn claim → Expired. Trả true nếu transition xảy ra.</summary>
        public bool ExpireIfOverdue(DateTime nowUtc)
        {
            if (Status == PriorityGiftStatus.Claimable
                && ClaimExpiresAtUtc.HasValue
                && nowUtc.ToUniversalTime() > ClaimExpiresAtUtc.Value)
            {
                Status = PriorityGiftStatus.Expired;
                UpdateAudit();
                return true;
            }
            return false;
        }
    }

    public class PriorityCreditAccount : BaseEntity
    {
        public PriorityCreditAccountId PriorityCreditAccountId { get; protected set; } = new PriorityCreditAccountId(Guid.NewGuid());
        public Guid CustomerId { get; protected set; }
        public decimal BalanceVnd { get; protected set; }
        /// <summary>Optimistic concurrency chống race burn/grant đồng thời.</summary>
        public int Version { get; protected set; }

        protected PriorityCreditAccount() { }

        public static PriorityCreditAccount CreateFor(Guid customerId)
        {
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            var a = new PriorityCreditAccount
            {
                TenantId = TenantId.Empty,
                PriorityCreditAccountId = new PriorityCreditAccountId(Guid.NewGuid()),
                CustomerId = customerId,
                BalanceVnd = 0m,
            };
            a.Id = a.PriorityCreditAccountId.Value; // single-identity sync
            return a;
        }

        /// <summary>Áp delta từ ledger entry — service layer phải clamp trước, invariant balance không âm.</summary>
        public void ApplyDelta(decimal amountVnd)
        {
            if (BalanceVnd + amountVnd < 0m)
                throw new InvalidOperationException($"Account {Id} balance {BalanceVnd} cannot go negative by {amountVnd}.");
            BalanceVnd += amountVnd;
            Version++;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Ledger append-only — HARD RULE giống AccountingEntry: không update, không delete,
    /// correction = entry ngược (Adjustment). BalanceAfterVnd snapshot tại thời điểm ghi.
    /// AttributedTenantId phục vụ settlement report tương lai (Burn ghi tenant nơi check-in).
    /// </summary>
    public class PriorityCreditLedger : BaseEntity
    {
        public PriorityCreditLedgerId PriorityCreditLedgerId { get; protected set; } = new PriorityCreditLedgerId(Guid.NewGuid());
        public Guid AccountId { get; protected set; }
        /// <summary>Tenant attribution cho Burn (nơi check-in) — Empty = entry platform-level. KHÔNG dùng BaseEntity.TenantId để tránh tenant-filter ẩn entries.</summary>
        public Guid AttributedTenantId { get; protected set; }
        public CreditLedgerKind Kind { get; protected set; }
        /// <summary>Signed: + grant, − burn/expiry. Decimal VND.</summary>
        public decimal AmountVnd { get; protected set; }
        public decimal BalanceAfterVnd { get; protected set; }
        /// <summary>payment | session | expiry-batch | adjustment — phân loại nguồn phát sinh.</summary>
        public string ReferenceType { get; protected set; } = string.Empty;
        /// <summary>Id của nguồn: GatewayPaymentId / PrioritySessionId / batch id / null.</summary>
        public Guid? ReferenceId { get; protected set; }
        /// <summary>Lot bị trừ (Burn) hoặc lot được tạo (Purchase) — FEFO trace.</summary>
        public Guid? LotId { get; protected set; }
        /// <summary>Dedupe unique — mọi mutation phải có key (paymentId/sessionId/batch+lot).</summary>
        public string IdempotencyKey { get; protected set; } = string.Empty;
        /// <summary>Audit note — Adjustment BẮT BUỘC có lý do; Burn ghi snapshot giá gốc/discount.</summary>
        public string? Note { get; protected set; }

        protected PriorityCreditLedger() { }

        public static PriorityCreditLedger Create(
            Guid accountId, Guid attributedTenantId, CreditLedgerKind kind, decimal amountVnd,
            decimal balanceAfterVnd, string referenceType, Guid? referenceId, Guid? lotId,
            string idempotencyKey, string? note)
        {
            if (accountId == Guid.Empty)
                throw new ArgumentException("AccountId cannot be empty.", nameof(accountId));
            if (string.IsNullOrWhiteSpace(referenceType) || referenceType.Length > 40)
                throw new ArgumentException("ReferenceType required, max 40 chars", nameof(referenceType));
            if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 120)
                throw new ArgumentException("IdempotencyKey required, max 120 chars", nameof(idempotencyKey));
            if (kind == CreditLedgerKind.Adjustment && string.IsNullOrWhiteSpace(note))
                throw new ArgumentException("Adjustment requires Note lý do.", nameof(note));
            if (note is not null && note.Length > 500)
                throw new ArgumentException("Note max 500 chars", nameof(note));

            var e = new PriorityCreditLedger
            {
                TenantId = TenantId.Empty,
                PriorityCreditLedgerId = new PriorityCreditLedgerId(Guid.NewGuid()),
                AccountId = accountId,
                AttributedTenantId = attributedTenantId,
                Kind = kind,
                AmountVnd = amountVnd,
                BalanceAfterVnd = balanceAfterVnd,
                ReferenceType = referenceType,
                ReferenceId = referenceId,
                LotId = lotId,
                IdempotencyKey = idempotencyKey,
                Note = note,
            };
            e.Id = e.PriorityCreditLedgerId.Value; // single-identity sync
            return e;
        }
    }

    /// <summary>
    /// Credit lot theo từng lần nạp — FEFO: burn trừ lot sắp hết hạn trước (ExpiresAt asc, null-last).
    /// Vé pilot: ExpiresAt = purchased + duration. Membership: ExpiresAt = null (không hết hạn).
    /// </summary>
    public class PriorityCreditLot : BaseEntity
    {
        public PriorityCreditLotId PriorityCreditLotId { get; protected set; } = new PriorityCreditLotId(Guid.NewGuid());
        public Guid AccountId { get; protected set; }
        /// <summary>Plan code snapshot tại thời điểm mua — vd "vip-ticket-week".</summary>
        public string PlanCode { get; protected set; } = string.Empty;
        public DateTime PurchasedAt { get; protected set; }
        public DateTime? ExpiresAt { get; protected set; }
        public decimal GrantedVnd { get; protected set; }
        public decimal RemainingVnd { get; protected set; }
        public CreditLotStatus Status { get; protected set; }

        /// <summary>PR7A (SRS v2.3 §4.5): tenant phát hành credit — NULL = platform credit (dùng mọi
        /// tenant), {shop} = silo lot chỉ burn được tại tenant đó. Immutable sau purchase.</summary>
        public Guid? AttributedTenantId { get; protected set; }

        protected PriorityCreditLot() { }

        public static PriorityCreditLot Create(
            Guid accountId, string planCode, decimal grantedVnd, DateTime purchasedAtUtc, DateTime? expiresAtUtc,
            Guid? attributedTenantId = null)
        {
            if (accountId == Guid.Empty)
                throw new ArgumentException("AccountId cannot be empty.", nameof(accountId));
            if (string.IsNullOrWhiteSpace(planCode) || planCode.Length > 50)
                throw new ArgumentException("PlanCode required, max 50 chars", nameof(planCode));
            if (grantedVnd <= 0)
                throw new ArgumentOutOfRangeException(nameof(grantedVnd), "Granted must be positive.");

            var lot = new PriorityCreditLot
            {
                TenantId = TenantId.Empty,
                PriorityCreditLotId = new PriorityCreditLotId(Guid.NewGuid()),
                AccountId = accountId,
                PlanCode = planCode,
                PurchasedAt = purchasedAtUtc.ToUniversalTime(),
                ExpiresAt = expiresAtUtc?.ToUniversalTime(),
                GrantedVnd = grantedVnd,
                RemainingVnd = grantedVnd,
                Status = CreditLotStatus.Open,
                AttributedTenantId = attributedTenantId,
            };
            lot.Id = lot.PriorityCreditLotId.Value; // single-identity sync
            return lot;
        }

        /// <summary>Trừ credit khỏi lot — trả về số thực trừ (clamped tại remaining).</summary>
        public decimal BurnUpTo(decimal amountVnd)
        {
            if (Status != CreditLotStatus.Open)
                throw new InvalidOperationException($"Lot {Id} is {Status} — cannot burn.");
            var burned = Math.Min(amountVnd, RemainingVnd);
            RemainingVnd -= burned;
            if (RemainingVnd <= 0m)
            {
                RemainingVnd = 0m;
                Status = CreditLotStatus.Exhausted;
            }
            UpdateAudit();
            return burned;
        }

        /// <summary>Expiry worker đóng lot quá hạn — trả về số credit bị mất (forfeit).</summary>
        public decimal MarkExpired()
        {
            if (Status != CreditLotStatus.Open) return 0m;
            var forfeited = RemainingVnd;
            RemainingVnd = 0m;
            Status = CreditLotStatus.Expired;
            UpdateAudit();
            return forfeited;
        }

        public bool IsExpiredAt(DateTime nowUtc)
            => ExpiresAt.HasValue && nowUtc.ToUniversalTime() >= ExpiresAt.Value;
    }

    /// <summary>PR2B: business key VO cho StaffPushSubscription — EF Ignore (single-identity).</summary>
    public record StaffPushSubscriptionId(Guid Value);

    /// <summary>
    /// PR2B (task card §3.2): Web Push subscription của STAFF (khác customer PushSubscription —
    /// chủ sở hữu là DemoUser.Id, không phải customer). SQLite tenant-scoped, additive-only.
    /// EndpointHash = SHA256(endpoint) cho lookup/idempotency — endpoint plaintext KHÔNG được
    /// query (nằm trong SubscriptionJson đã encrypt vì chứa push keys nhạy cảm).
    /// </summary>
    public class StaffPushSubscription : BaseEntity
    {
        /// <summary>Business key VO — EF Ignore; ctor syncs <see cref="BaseEntity.Id"/>.</summary>
        public StaffPushSubscriptionId StaffPushSubscriptionId { get; protected set; } = new StaffPushSubscriptionId(Guid.NewGuid());

        /// <summary>Logical FK → DemoUser.Id (không navigation cứng).</summary>
        public Guid StaffUserId { get; protected set; }

        /// <summary>SHA256(endpoint) hex(64) — idempotency key; unique (TenantId,StaffUserId,EndpointHash).</summary>
        public string EndpointHash { get; protected set; } = string.Empty;

        /// <summary>WebPush subscription JSON — encrypted at rest (endpoint+keys là secret).</summary>
        public string SubscriptionJson { get; protected set; } = string.Empty;

        /// <summary>Browser UA tối thiểu cho debug — encrypted, max 500 plaintext.</summary>
        public string? UserAgent { get; protected set; }

        public bool IsActive { get; protected set; } = true;
        public DateTime? LastUsedAt { get; protected set; }
        public DateTime? ExpiresAt { get; protected set; }

        protected StaffPushSubscription() { }

        /// <summary>SHA256 hex lowercase của endpoint — deterministic, không thời gian.</summary>
        public static string ComputeEndpointHash(string endpoint)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(
                System.Text.Encoding.UTF8.GetBytes(endpoint))).ToLowerInvariant();
        }

        public static StaffPushSubscription Create(
            TenantId tenantId, Guid staffUserId, string subscriptionJson, string? userAgent = null)
        {
            if (tenantId.Value == Guid.Empty)
                throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));
            if (staffUserId == Guid.Empty)
                throw new ArgumentException("StaffUserId cannot be empty.", nameof(staffUserId));

            var json = ValidateAndNormalize(subscriptionJson);
            var endpoint = ExtractEndpoint(json);
            if (userAgent is not null && userAgent.Length > 500)
                throw new ArgumentException("UserAgent too long (max 500).", nameof(userAgent));

            var sub = new StaffPushSubscription
            {
                TenantId = tenantId,
                StaffUserId = staffUserId,
                EndpointHash = ComputeEndpointHash(endpoint),
                SubscriptionJson = json,
                UserAgent = string.IsNullOrWhiteSpace(userAgent) ? null : userAgent.Trim(),
                IsActive = true,
                LastUsedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddDays(1)
            };
            sub.Id = sub.StaffPushSubscriptionId.Value; // single-identity sync
            return sub;
        }

        /// <summary>Renew payload for the same endpoint (browser key rotation / resubscribe).</summary>
        public void UpdateSubscription(string subscriptionJson, string? userAgent = null)
        {
            var json = ValidateAndNormalize(subscriptionJson);
            var endpoint = ExtractEndpoint(json);
            var newHash = ComputeEndpointHash(endpoint);
            if (newHash != EndpointHash)
                throw new ArgumentException("Endpoint changed — unsubscribe + subscribe instead.", nameof(subscriptionJson));

            SubscriptionJson = json;
            if (userAgent is not null)
            {
                if (userAgent.Length > 500)
                    throw new ArgumentException("UserAgent too long (max 500).", nameof(userAgent));
                UserAgent = string.IsNullOrWhiteSpace(userAgent) ? null : userAgent.Trim();
            }
            Renew();
        }

        public void Renew()
        {
            IsActive = true;
            LastUsedAt = DateTime.UtcNow;
            ExpiresAt = DateTime.UtcNow.AddDays(1);
            UpdateAudit();
        }

        /// <summary>410/404 từ push service → subscription chết — soft-deactivate, giữ row audit.</summary>
        public void MarkAsInactive()
        {
            IsActive = false;
            UpdateAudit();
        }

        private static string ValidateAndNormalize(string subscriptionJson)
        {
            if (string.IsNullOrWhiteSpace(subscriptionJson))
                throw new ArgumentException("SubscriptionJson cannot be empty.", nameof(subscriptionJson));
            var trimmed = subscriptionJson.Trim();
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(trimmed);
                if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object)
                    throw new ArgumentException("SubscriptionJson must be a JSON object.", nameof(subscriptionJson));
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new ArgumentException("SubscriptionJson is not valid JSON.", nameof(subscriptionJson), ex);
            }
            // Validate endpoint presence at write time — required for hash.
            ExtractEndpoint(trimmed);
            return trimmed;
        }

        /// <summary>Endpoint từ subscription JSON ({endpoint,keys:{p256dh,auth}}); throw nếu thiếu.</summary>
        private static string ExtractEndpoint(string subscriptionJson)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(subscriptionJson);
                var root = doc.RootElement;
                string? endpoint = root.ValueKind == System.Text.Json.JsonValueKind.Object
                    && root.TryGetProperty("endpoint", out var ep)
                    && ep.ValueKind == System.Text.Json.JsonValueKind.String
                        ? ep.GetString()
                        : null;
                if (string.IsNullOrWhiteSpace(endpoint))
                    throw new ArgumentException("SubscriptionJson must contain a non-empty \"endpoint\".", nameof(subscriptionJson));

                // Keys also required — a subscription without keys cannot receive pushes.
                bool hasKeys = root.TryGetProperty("keys", out var keys)
                    && keys.ValueKind == System.Text.Json.JsonValueKind.Object
                    && keys.TryGetProperty("p256dh", out var p)
                    && p.ValueKind == System.Text.Json.JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(p.GetString())
                    && keys.TryGetProperty("auth", out var a)
                    && a.ValueKind == System.Text.Json.JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(a.GetString());
                if (!hasKeys)
                    throw new ArgumentException("SubscriptionJson must contain keys.p256dh and keys.auth.", nameof(subscriptionJson));

                return endpoint.Trim();
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new ArgumentException("SubscriptionJson is not valid JSON.", nameof(subscriptionJson), ex);
            }
        }
    }

    /// <summary>
    /// CC-W3 (SRS §7.4): loại nhãn gu. <see cref="Constraint"/> = ràng buộc an toàn
    /// (dị ứng, kiêng đường) — luôn hiển thị đầu và không được collapse (INV-03).
    /// </summary>
    public enum PreferenceKind
    {
        Like = 0,
        Dislike = 1,
        Constraint = 2
    }

    /// <summary>CC-W3: vòng đời nhãn — AI/rule chỉ tạo Proposed; người duyệt mới Confirmed (INV-09).</summary>
    public enum PreferenceLabelStatus
    {
        Proposed = 0,
        Confirmed = 1,
        Rejected = 2,
        Expired = 3
    }

    public enum PreferenceProposedBy
    {
        Rule = 0,
        Ai = 1,
        Staff = 2
    }

    /// <summary>
    /// CC-W4-V6-3: personel tarafından girilen ek müşteri bilgisi (doğum yılı + ghi chü).
    /// ShopERP SQLite-only — PG'ye taşmaz (D9). Müşteri başına tek satır (upsert).
    /// </summary>
    public class CustomerStaffProfile : BaseEntity, IMustHaveTenant
    {
        public Guid CustomerId { get; protected set; }
        public int? BirthYear { get; protected set; }
        public string? StaffNote { get; protected set; }

        protected CustomerStaffProfile() { }

        public CustomerStaffProfile(TenantId tenantId, Guid customerId) : base(tenantId)
        {
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            Id = Guid.NewGuid();
            CustomerId = customerId;
        }

        public void UpdateProfile(int? birthYear, string? staffNote)
        {
            if (birthYear is < 1900 or > 2100)
                throw new ArgumentException("Invalid birth year.", nameof(birthYear));
            if (staffNote is not null && staffNote.Length > 500)
                throw new ArgumentException("StaffNote too long (max 500).", nameof(staffNote));
            BirthYear = birthYear;
            StaffNote = string.IsNullOrWhiteSpace(staffNote) ? null : staffNote.Trim();
            UpdateAudit();
        }
    }

    /// <summary>
    /// CC-W3: nhãn gu của khách (SQLite ShopERP). Không bao giờ là nguồn sự thật của
    /// danh tính; chỉ là suy luận có người duyệt. Hết hạn 6 tháng nếu không xác nhận lại (INV-10).
    /// </summary>
    public class CustomerPreferenceLabel : BaseEntity, IMustHaveTenant
    {
        public Guid CustomerId { get; protected set; }
        public PreferenceKind Kind { get; protected set; }
        public string Label { get; protected set; } = string.Empty;
        public string? Value { get; protected set; }
        public string Evidence { get; protected set; } = string.Empty;
        public PreferenceLabelStatus Status { get; protected set; }
        public PreferenceProposedBy ProposedBy { get; protected set; }
        public Guid? ConfirmedBy { get; protected set; }
        public DateTime? ConfirmedAt { get; protected set; }
        public DateTime? ExpiresAt { get; protected set; }

        protected CustomerPreferenceLabel() { }

        public CustomerPreferenceLabel(
            TenantId tenantId,
            Guid customerId,
            PreferenceKind kind,
            string label,
            string evidence,
            PreferenceProposedBy proposedBy)
            : base(tenantId)
        {
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            if (string.IsNullOrWhiteSpace(label))
                throw new ArgumentException("Label cannot be empty.", nameof(label));
            if (string.IsNullOrWhiteSpace(evidence))
                throw new ArgumentException("Evidence is required.", nameof(evidence));

            Id = Guid.NewGuid();
            CustomerId = customerId;
            Kind = kind;
            Label = label.Trim();
            Evidence = evidence.Trim();
            ProposedBy = proposedBy;
            Status = PreferenceLabelStatus.Proposed;
        }

        /// <summary>INV-09: chỉ người duyệt mới chuyển Confirmed. Hết hạn sau 6 tháng (INV-10).</summary>
        public void Confirm(Guid confirmedBy, DateTime? expiresAt = null)
        {
            if (Status is PreferenceLabelStatus.Rejected or PreferenceLabelStatus.Expired)
                throw new InvalidOperationException($"Cannot confirm label in status {Status}.");

            Status = PreferenceLabelStatus.Confirmed;
            ConfirmedBy = confirmedBy;
            ConfirmedAt = DateTime.UtcNow;
            ExpiresAt = expiresAt ?? DateTime.UtcNow.AddMonths(6);
            UpdateAudit();
        }

        public void Reject(Guid rejectedBy)
        {
            Status = PreferenceLabelStatus.Rejected;
            ConfirmedBy = rejectedBy;
            ConfirmedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void Expire()
        {
            if (Status != PreferenceLabelStatus.Confirmed)
                return;

            Status = PreferenceLabelStatus.Expired;
            UpdateAudit();
        }
    }

    /// <summary>
    /// CC-W3 (SRS §7.6): sự cố/phàn nàn — CHỈ NỘI BỘ (D12), không có bề mặt công khai.
    /// </summary>
    public enum IncidentCategory
    {
        WaitTime = 0,
        Quality = 1,
        WrongItem = 2,
        Billing = 3,
        Staff = 4,
        Other = 5
    }

    public enum IncidentSeverity
    {
        Low = 0,
        Medium = 1,
        High = 2
    }

    public class CustomerIncident : BaseEntity, IMustHaveTenant
    {
        public Guid? CustomerId { get; protected set; }
        public Guid? OrderId { get; protected set; }
        public IncidentCategory Category { get; protected set; }
        public IncidentSeverity Severity { get; protected set; }
        public string Description { get; protected set; } = string.Empty;
        public DateTime OpenedAt { get; protected set; }
        public DateTime? ResolvedAt { get; protected set; }
        public string? ResolutionNote { get; protected set; }
        public Guid? ResolvedBy { get; protected set; }
        public int ReopenCount { get; protected set; }

        protected CustomerIncident() { }

        public CustomerIncident(
            TenantId tenantId,
            IncidentCategory category,
            IncidentSeverity severity,
            string description,
            Guid? customerId = null,
            Guid? orderId = null)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(description))
                throw new ArgumentException("Description is required.", nameof(description));

            Id = Guid.NewGuid();
            Category = category;
            Severity = severity;
            Description = description.Trim();
            CustomerId = customerId;
            OrderId = orderId;
            OpenedAt = DateTime.UtcNow;
        }

        public void Resolve(string resolutionNote, Guid resolvedBy)
        {
            if (string.IsNullOrWhiteSpace(resolutionNote))
                throw new ArgumentException("Resolution note is required.", nameof(resolutionNote));

            ResolutionNote = resolutionNote.Trim();
            ResolvedBy = resolvedBy;
            ResolvedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void Reopen()
        {
            ReopenCount++;
            ResolvedAt = null;
            ResolutionNote = null;
            ResolvedBy = null;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Guard scan log — records each verification attempt.
    /// </summary>
    public class GuardScanLog : BaseEntity
    {
        public GuardScanLogId GuardScanLogId { get; protected set; } = null!;
        public Guid VehicleSessionId { get; protected set; }
        public string ScannedQrTokenHash { get; protected set; } = string.Empty;
        public GuardScanResult MatchResult { get; protected set; }
        public Guid ScannedBy { get; protected set; }
        public DateTime ScannedAt { get; protected set; }
        public string? Notes { get; protected set; }

        protected GuardScanLog() { }

        public GuardScanLog(
            TenantId tenantId,
            Guid vehicleSessionId,
            string scannedQrTokenHash,
            GuardScanResult matchResult,
            Guid scannedBy,
            string? notes = null)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(scannedQrTokenHash))
                throw new ArgumentException("Scanned QR token hash is required.", nameof(scannedQrTokenHash));

            GuardScanLogId = new GuardScanLogId(Guid.NewGuid());
            Id = GuardScanLogId.Value;  // Single-Identity Pattern sync
            VehicleSessionId = vehicleSessionId;
            ScannedQrTokenHash = scannedQrTokenHash;
            MatchResult = matchResult;
            ScannedBy = scannedBy;
            ScannedAt = DateTime.UtcNow;
            Notes = notes;
        }
    }

    public record GuardScanLogId(Guid Value);

    // ============================================================================
    // BOOKING & STAFF SCHEDULING (SRS v1.1 MVP — 2026-10-05, plan booking-scheduling-master-plan.md)
    // Data lives in Gateway PG ONLY (D1) — no SQLite replica. Single-Identity Pattern 100%.
    // ============================================================================

    // --- Enums ---

    /// <summary>Customer-visible booking statuses (SRS §9.1).</summary>
    public enum BookingStatus
    {
        PendingConfirmation = 1,
        Confirmed = 2,
        StaffAssigned = 3,
        CheckedIn = 4,
        InService = 5,
        Completed = 6,
        Cancelled = 7,
        Rejected = 8,
        NoShow = 9
    }

    /// <summary>Internal sub-states (SRS §9.2) — không tạo top-level status phức tạp UI.</summary>
    public enum BookingSubState
    {
        None = 0,
        DepositPending = 1,
        DepositPaid = 2,
        DepositFailed = 3,
        StaffAssignmentPending = 4,
        RescheduleRequested = 5
    }

    /// <summary>Payment states (SRS §16.3).</summary>
    public enum PaymentStatus
    {
        NotRequired = 0,
        Pending = 1,
        Paid = 2,
        Failed = 3,
        PartiallyRefunded = 4,
        Refunded = 5,
        Forfeited = 6
    }

    /// <summary>Invoice integration states (SRS §16.4). Tên đổi thành BookingInvoiceStatus để tránh xung đột enum InvoiceStatus (e-invoice engine).</summary>
    public enum BookingInvoiceStatus
    {
        NotRequired = 0,
        Pending = 1,
        Issued = 2,
        Failed = 3,
        Cancelled = 4
    }

    /// <summary>Invoice trigger — snapshot tax/integration policy (SRS §16.4). KHÔNG cho frontend tự chọn.</summary>
    public enum InvoiceTrigger
    {
        NotApplicable = 0,
        OnPayment = 1,
        OnCompletion = 2,
        ExternalRule = 3
    }

    /// <summary>Offering type (SRS §8.2). Package có duration đã cấu hình trước.</summary>
    public enum OfferingType
    {
        Service = 1,
        Package = 2
    }

    /// <summary>Schedule override type (SRS §11.3 — exact date override / leave / unavailable / break).</summary>
    public enum StaffScheduleOverrideType
    {
        Working = 1,
        Leave = 2,
        Unavailable = 3,
        Break = 4
    }

    /// <summary>Deposit policy modes (SRS §16.1).</summary>
    public enum DepositPolicy
    {
        None = 0,
        Fixed = 1,
        Percentage = 2
    }

    /// <summary>Bản chất khoản tiền (SRS §16.2) — phân biệt đặt cọc/tạm ứng/thanh toán để HĐĐT+kế toán quyết định đúng.</summary>
    public enum MoneyNatureType
    {
        SecurityDeposit = 1,        // khoản đặt cọc/bảo đảm thực hiện
        PrepaymentForService = 2,   // tiền trả trước cho dịch vụ
        FinalPayment = 3            // tiền thanh toán khi hoàn tất
    }

    /// <summary>Commission ledger source (D3 — ledger hợp nhất BOOKING | ORDER).</summary>
    public enum CommissionSourceType
    {
        Booking = 1,
        Order = 2
    }

    /// <summary>Commission ledger states (SRS §17.4). Immutable sau finalized — reversal tạo entry mới.</summary>
    public enum CommissionLedgerState
    {
        Pending = 1,
        Earned = 2,
        Voided = 3,
        Paid = 4,
        Reversed = 5
    }

    public enum CommissionType
    {
        FixedAmount = 1,
        Percentage = 2
    }

    /// <summary>Qualification — MVP single rule: COMPLETED + payment qualified + attribution valid (SRS §17.1).</summary>
    public enum CommissionQualificationStatus
    {
        Qualified = 1
    }

    /// <summary>Loại người nhận commission (SRS §17.2) — phục vụ thuế/chi trả.</summary>
    public enum TaxPayeeType
    {
        Employee = 1,
        IndividualContractor = 2,
        BusinessEntity = 3,
        Other = 4
    }

    // --- Entities ---

    /// <summary>
    /// Per-tenant booking feature config (Q5 chốt 2026-10-05): chỉ tenant enabled mới resolve QR/bookings.
    /// Pattern VaIIeTenantConfig (get-or-create, 1 row/tenant, unique TenantId index).
    /// </summary>
    public class BookingTenantConfig : BaseEntity
    {
        public BookingTenantConfigId BookingTenantConfigId { get; protected set; } = new BookingTenantConfigId(Guid.NewGuid());

        // Feature-flag (Q5): default OFF — chỉ tenant demo/dịch vụ được enable; không regress F&B.
        public bool IsEnabled { get; protected set; }

        // Deposit policy (SRS §16.1): NONE / FIXED / PERCENTAGE (nếu payment engine hỗ trợ).
        public DepositPolicy DepositPolicy { get; protected set; } = DepositPolicy.None;
        public decimal? DepositFixedAmount { get; protected set; }
        public decimal? DepositPercentage { get; protected set; }

        // Cancel/reschedule policy text hiển thị cho khách (SRS §5.2 Screen 4).
        public string? CancelReschedulePolicy { get; protected set; }

        // E-invoice applicability profile ref (SRS §16.5) — snapshot theo tax profile của Accounting module.
        public string? EinvoiceMode { get; protected set; }

        protected BookingTenantConfig() { }

        public BookingTenantConfig(TenantId tenantId)
            : base(tenantId)
        {
            Id = BookingTenantConfigId.Value;
        }

        public void Enable() { IsEnabled = true; UpdateAudit(); }
        public void Disable() { IsEnabled = false; UpdateAudit(); }

        public void UpdateDepositPolicy(DepositPolicy policy, decimal? fixedAmount, decimal? percentage)
        {
            if (policy == DepositPolicy.Fixed && (fixedAmount is null or <= 0))
                throw new ArgumentException("DepositPolicy.Fixed yêu cầu DepositFixedAmount > 0.", nameof(fixedAmount));
            if (policy == DepositPolicy.Percentage && (percentage is null or <= 0 or > 100))
                throw new ArgumentException("DepositPolicy.Percentage yêu cầu DepositPercentage trong (0, 100].", nameof(percentage));
            if (policy == DepositPolicy.None)
            {
                fixedAmount = null;
                percentage = null;
            }
            DepositPolicy = policy;
            DepositFixedAmount = fixedAmount;
            DepositPercentage = percentage;
            UpdateAudit();
        }

        public void UpdatePolicyText(string? cancelReschedulePolicy, string? einvoiceMode)
        {
            CancelReschedulePolicy = cancelReschedulePolicy;
            EinvoiceMode = einvoiceMode;
            UpdateAudit();
        }
    }

    /// <summary>Service category cho catalog booking (SRS §19).</summary>
    public class ServiceCategory : BaseEntity
    {
        public ServiceCategoryId ServiceCategoryId { get; protected set; } = new ServiceCategoryId(Guid.NewGuid());
        public string Name { get; protected set; } = string.Empty;
        public int DisplayOrder { get; protected set; }
        public bool IsActive { get; protected set; } = true;

        protected ServiceCategory() { }

        public ServiceCategory(TenantId tenantId, string name, int displayOrder = 0)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Category name required.", nameof(name));
            Id = ServiceCategoryId.Value;
            Name = name;
            DisplayOrder = displayOrder;
        }

        public void Update(string name, int displayOrder, bool isActive)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Category name required.", nameof(name));
            Name = name;
            DisplayOrder = displayOrder;
            IsActive = isActive;
            UpdateAudit();
        }
    }

    /// <summary>
    /// AppointmentOffering — đơn vị scheduling của MVP (SRS §8.2). Duration + price SNAPSHOT tại booking time.
    /// Khách KHÔNG tự ghép N service — package/combo do tenant cấu hình (SRS §5.2 MVP rule).
    /// </summary>
    public class AppointmentOffering : BaseEntity
    {
        public AppointmentOfferingId AppointmentOfferingId { get; protected set; } = new AppointmentOfferingId(Guid.NewGuid());
        public Guid? CategoryId { get; protected set; }
        public OfferingType OfferingType { get; protected set; } = OfferingType.Service;
        public string DisplayName { get; protected set; } = string.Empty;
        public int DurationMinutes { get; protected set; }          // thời lượng scheduling (snapshot)
        public decimal Price { get; protected set; }                // giá dự kiến (snapshot)
        public string? RequiredSkillCode { get; protected set; }    // optional — eligibility chính qua StaffService junction
        public string? Description { get; protected set; }
        public bool IsActive { get; protected set; } = true;
        public bool NeedsReview { get; protected set; }             // AI-import chưa duyệt — ẩn khỏi public catalog
        /// <summary>Direct-sell (2026-11-26): offering bán trực tiếp qua giỏ hàng (order ngay, không chiếm slot).
        /// Storefront hiện nút "Đặt mua" cạnh "Đặt lịch"; false = chỉ đặt lịch như cũ.</summary>
        public bool IsSellable { get; protected set; } = false;

        protected AppointmentOffering() { }

        public AppointmentOffering(
            TenantId tenantId, string displayName, OfferingType offeringType,
            int durationMinutes, decimal price, Guid? categoryId = null,
            string? requiredSkillCode = null, string? description = null, bool isSellable = false)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                throw new ArgumentException("Offering name required.", nameof(displayName));
            if (durationMinutes <= 0)
                throw new ArgumentException("DurationMinutes phải > 0.", nameof(durationMinutes));
            if (price < 0)
                throw new ArgumentException("Price không được âm.", nameof(price));
            Id = AppointmentOfferingId.Value;
            DisplayName = displayName;
            OfferingType = offeringType;
            DurationMinutes = durationMinutes;
            Price = price;
            CategoryId = categoryId;
            RequiredSkillCode = requiredSkillCode;
            Description = description;
            IsSellable = isSellable;
        }

        public void Update(
            string displayName, OfferingType offeringType, int durationMinutes, decimal price,
            Guid? categoryId, string? requiredSkillCode, string? description, bool isActive,
            bool isSellable)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                throw new ArgumentException("Offering name required.", nameof(displayName));
            if (durationMinutes <= 0)
                throw new ArgumentException("DurationMinutes phải > 0.", nameof(durationMinutes));
            if (price < 0)
                throw new ArgumentException("Price không được âm.", nameof(price));
            DisplayName = displayName;
            OfferingType = offeringType;
            DurationMinutes = durationMinutes;
            Price = price;
            CategoryId = categoryId;
            RequiredSkillCode = requiredSkillCode;
            Description = description;
            IsActive = isActive;
            IsSellable = isSellable;
            UpdateAudit();
        }

        public void Activate() { IsActive = true; UpdateAudit(); }
        public void Deactivate() { IsActive = false; UpdateAudit(); }
        public void MarkNeedsReview() { NeedsReview = true; UpdateAudit(); }
        public void MarkReviewed() { NeedsReview = false; IsActive = true; UpdateAudit(); }
    }

    /// <summary>Package item — snapshot child service (SRS §8.2: package duration đã cấu hình trước).</summary>
    public class AppointmentOfferingItem : BaseEntity
    {
        public AppointmentOfferingItemId AppointmentOfferingItemId { get; protected set; } = new AppointmentOfferingItemId(Guid.NewGuid());
        public Guid OfferingId { get; protected set; }          // parent package
        public Guid? ChildOfferingId { get; protected set; }    // nullable — service offering nếu có
        public string ChildName { get; protected set; } = string.Empty;   // snapshot
        public int Quantity { get; protected set; } = 1;
        public decimal UnitPriceSnapshot { get; protected set; }

        protected AppointmentOfferingItem() { }

        public AppointmentOfferingItem(TenantId tenantId, Guid offeringId, string childName, int quantity, decimal unitPriceSnapshot, Guid? childOfferingId = null)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(childName))
                throw new ArgumentException("Child name required.", nameof(childName));
            if (quantity <= 0)
                throw new ArgumentException("Quantity phải > 0.", nameof(quantity));
            Id = AppointmentOfferingItemId.Value;
            OfferingId = offeringId;
            ChildOfferingId = childOfferingId;
            ChildName = childName;
            Quantity = quantity;
            UnitPriceSnapshot = unitPriceSnapshot;
        }
    }

    /// <summary>AddOn — chỉ non-scheduling (SRS §8.3): nước uống/sản phẩm/phụ thu cố định.</summary>
    public class AddOn : BaseEntity
    {
        public AddOnId AddOnId { get; protected set; } = new AddOnId(Guid.NewGuid());
        public string Name { get; protected set; } = string.Empty;
        public decimal Price { get; protected set; }
        public bool IsActive { get; protected set; } = true;

        protected AddOn() { }

        public AddOn(TenantId tenantId, string name, decimal price)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Add-on name required.", nameof(name));
            if (price < 0)
                throw new ArgumentException("Price không được âm.", nameof(price));
            Id = AddOnId.Value;
            Name = name;
            Price = price;
        }

        public void Update(string name, decimal price, bool isActive)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Add-on name required.", nameof(name));
            if (price < 0)
                throw new ArgumentException("Price không được âm.", nameof(price));
            Name = name;
            Price = price;
            IsActive = isActive;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Staff — nhân viên/kỹ thuật viên/bác sĩ (SRS §11.1). StaffUserId nullable FK → Users.Id (precedent Shift.StaffUserId)
    /// — B2 HR-Payroll sẽ dùng. Eligibility qua StaffService junction (SRS §11.2).
    /// </summary>
    public class Staff : BaseEntity
    {
        public StaffId StaffId { get; protected set; } = new StaffId(Guid.NewGuid());
        public string DisplayName { get; protected set; } = string.Empty;
        public string? Role { get; protected set; }          // "Technician"/"Doctor"/"Hairdresser" — flexible
        public string? AvatarUrl { get; protected set; }
        public Guid? StaffUserId { get; protected set; }     // FK → Users.Id (nullable — MVP cho phép staff chưa có user)
        public bool IsActive { get; protected set; } = true;

        protected Staff() { }

        public Staff(TenantId tenantId, string displayName, string? role = null, Guid? staffUserId = null)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                throw new ArgumentException("Staff display name required.", nameof(displayName));
            Id = StaffId.Value;
            DisplayName = displayName;
            Role = role;
            StaffUserId = staffUserId;
        }

        public void Update(string displayName, string? role, string? avatarUrl, Guid? staffUserId, bool isActive)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                throw new ArgumentException("Staff display name required.", nameof(displayName));
            DisplayName = displayName;
            Role = role;
            AvatarUrl = avatarUrl;
            StaffUserId = staffUserId;
            IsActive = isActive;
            UpdateAudit();
        }

        public void Activate() { IsActive = true; UpdateAudit(); }
        public void Deactivate() { IsActive = false; UpdateAudit(); }
    }

    /// <summary>Staff ↔ Offering eligibility junction (SRS §11.2). Unique (StaffId, OfferingId).</summary>
    public class StaffService : BaseEntity
    {
        public StaffServiceId StaffServiceId { get; protected set; } = new StaffServiceId(Guid.NewGuid());
        public Guid StaffId { get; protected set; }
        public Guid OfferingId { get; protected set; }

        protected StaffService() { }

        public StaffService(TenantId tenantId, Guid staffId, Guid offeringId)
            : base(tenantId)
        {
            Id = StaffServiceId.Value;
            StaffId = staffId;
            OfferingId = offeringId;
        }
    }

    /// <summary>Working schedule — weekday recurring + break (SRS §11.3).</summary>
    public class StaffWorkingSchedule : BaseEntity
    {
        public StaffWorkingScheduleId StaffWorkingScheduleId { get; protected set; } = new StaffWorkingScheduleId(Guid.NewGuid());
        public Guid StaffId { get; protected set; }
        public int Weekday { get; protected set; }             // 0=Sunday .. 6=Saturday (DayOfWeek)
        public TimeSpan StartTime { get; protected set; }
        public TimeSpan EndTime { get; protected set; }
        public TimeSpan? BreakStart { get; protected set; }
        public TimeSpan? BreakEnd { get; protected set; }
        public bool IsActive { get; protected set; } = true;

        protected StaffWorkingSchedule() { }

        public StaffWorkingSchedule(TenantId tenantId, Guid staffId, int weekday, TimeSpan startTime, TimeSpan endTime, TimeSpan? breakStart = null, TimeSpan? breakEnd = null)
            : base(tenantId)
        {
            if (weekday is < 0 or > 6)
                throw new ArgumentException("Weekday phải trong [0,6] (DayOfWeek).", nameof(weekday));
            if (startTime >= endTime)
                throw new ArgumentException("StartTime phải < EndTime.", nameof(startTime));
            Id = StaffWorkingScheduleId.Value;
            StaffId = staffId;
            Weekday = weekday;
            StartTime = startTime;
            EndTime = endTime;
            BreakStart = breakStart;
            BreakEnd = breakEnd;
        }

        public void Update(TimeSpan startTime, TimeSpan endTime, TimeSpan? breakStart, TimeSpan? breakEnd, bool isActive)
        {
            if (startTime >= endTime)
                throw new ArgumentException("StartTime phải < EndTime.", nameof(startTime));
            StartTime = startTime;
            EndTime = endTime;
            BreakStart = breakStart;
            BreakEnd = breakEnd;
            IsActive = isActive;
            UpdateAudit();
        }
    }

    /// <summary>Exact date override — working/leave/unavailable/break (SRS §11.3).</summary>
    public class StaffScheduleOverride : BaseEntity
    {
        public StaffScheduleOverrideId StaffScheduleOverrideId { get; protected set; } = new StaffScheduleOverrideId(Guid.NewGuid());
        public Guid StaffId { get; protected set; }
        public DateTime Date { get; protected set; }           // date-only (normalized UTC date)
        public StaffScheduleOverrideType OverrideType { get; protected set; }
        public TimeSpan? StartTime { get; protected set; }
        public TimeSpan? EndTime { get; protected set; }
        public string? Note { get; protected set; }

        protected StaffScheduleOverride() { }

        public StaffScheduleOverride(
            TenantId tenantId, Guid staffId, DateTime date, StaffScheduleOverrideType overrideType,
            TimeSpan? startTime = null, TimeSpan? endTime = null, string? note = null)
            : base(tenantId)
        {
            Id = StaffScheduleOverrideId.Value;
            StaffId = staffId;
            Date = date.Date;
            OverrideType = overrideType;
            StartTime = startTime;
            EndTime = endTime;
            Note = note;
        }
    }

    /// <summary>
    /// QRChannel — opaque qr_token, hash lưu DB (SRS §7.2/§25). KHÔNG nhúng dữ liệu nhạy cảm/commission rule vào QR.
    /// </summary>
    public class QRChannel : BaseEntity
    {
        public QRChannelId QRChannelId { get; protected set; } = new QRChannelId(Guid.NewGuid());
        public string QrTokenHash { get; protected set; } = string.Empty;   // unguessable + hashed
        // Q1 (2026-10-08, issue #188 bug 2 — user approve): token mã hóa (DataProtection, server key ring)
        // để tenant xem lại QR/link bất kỳ lúc nào. Thư giãn §7.2: hash vẫn là lookup cho resolve;
        // EncryptedToken chỉ decrypt server-side khi tenant (StoreManagement JWT) yêu cầu.
        public string? EncryptedToken { get; protected set; }
        public Guid? SalesmanId { get; protected set; }
        public Guid? CampaignId { get; protected set; }
        public bool IsActive { get; protected set; } = true;
        public DateTime? RevokedAt { get; protected set; }

        protected QRChannel() { }

        public QRChannel(TenantId tenantId, string qrTokenHash, Guid? salesmanId = null, Guid? campaignId = null, string? encryptedToken = null)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(qrTokenHash))
                throw new ArgumentException("QR token hash required.", nameof(qrTokenHash));
            Id = QRChannelId.Value;
            QrTokenHash = qrTokenHash;
            SalesmanId = salesmanId;
            CampaignId = campaignId;
            EncryptedToken = encryptedToken;
        }

        public void Revoke()
        {
            if (IsActive)
            {
                IsActive = false;
                RevokedAt = DateTime.UtcNow;
                UpdateAudit();
            }
        }
    }

    /// <summary>
    /// AttributionSession — QR scan → attribution (SRS §7.4). First-qualified-wins (§7.5): refresh không tạo mới,
    /// không đổi salesman. Booking tạo ra gắn immutable attribution snapshot.
    /// </summary>
    public class AttributionSession : BaseEntity
    {
        public AttributionSessionId AttributionSessionId { get; protected set; } = new AttributionSessionId(Guid.NewGuid());
        public Guid QrId { get; protected set; }
        public Guid? SalesmanId { get; protected set; }
        public Guid? CampaignId { get; protected set; }
        public string AnonymousSessionId { get; protected set; } = string.Empty;
        public DateTime FirstSeenAt { get; protected set; }
        public DateTime LastSeenAt { get; protected set; }
        public DateTime? AttributionExpiryAt { get; protected set; }
        public bool IsQualified { get; protected set; }        // first qualified attribution wins

        protected AttributionSession() { }

        public AttributionSession(TenantId tenantId, Guid qrId, string anonymousSessionId, Guid? salesmanId = null, Guid? campaignId = null, DateTime? attributionExpiryAt = null)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(anonymousSessionId))
                throw new ArgumentException("Anonymous session id required.", nameof(anonymousSessionId));
            Id = AttributionSessionId.Value;
            QrId = qrId;
            SalesmanId = salesmanId;
            CampaignId = campaignId;
            AnonymousSessionId = anonymousSessionId;
            FirstSeenAt = DateTime.UtcNow;
            LastSeenAt = DateTime.UtcNow;
            AttributionExpiryAt = attributionExpiryAt;
        }

        /// <summary>Refresh — cập nhật LastSeenAt, KHÔNG tạo session mới, KHÔNG đổi salesman (§7.5).</summary>
        public void Refresh()
        {
            LastSeenAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void MarkQualified()
        {
            IsQualified = true;
            UpdateAudit();
        }

        /// <summary>Attribution period mới sau khi session hết hạn (§7.5) — reset first/last seen + salesman/campaign (1 row / key).</summary>
        public void ResetPeriod(Guid? salesmanId, Guid? campaignId, DateTime? attributionExpiryAt = null)
        {
            SalesmanId = salesmanId;
            CampaignId = campaignId;
            FirstSeenAt = DateTime.UtcNow;
            LastSeenAt = DateTime.UtcNow;
            AttributionExpiryAt = attributionExpiryAt;
            IsQualified = true;   // scan mới trong period mới → qualified
            UpdateAudit();
        }
    }

    /// <summary>
    /// Booking — aggregate trung tâm (SRS §8.1, §19.1). State machine §9.3 — backend authoritative (Risk: frontend không tự đổi status).
    /// Price/duration SNAPSHOT (§8.4). Version = optimistic concurrency (§19.1).
    /// </summary>
    public class Booking : BaseEntity
    {
        public BookingId BookingId { get; protected set; } = new BookingId(Guid.NewGuid());
        public string PublicBookingCode { get; protected set; } = string.Empty;  // opaque, non-sequential (§25)
        public Guid? CustomerId { get; protected set; }
        public string? CustomerDeviceId { get; protected set; }                  // zero-friction identity fallback

        public DateTime StartAt { get; protected set; }
        public DateTime EndAt { get; protected set; }

        public BookingStatus Status { get; protected set; } = BookingStatus.PendingConfirmation;
        public BookingSubState SubState { get; protected set; } = BookingSubState.None;

        // Offering SNAPSHOT (SRS §8.4) — đổi catalog không ảnh hưởng booking cũ.
        public Guid OfferingId { get; protected set; }
        public string OfferingNameSnapshot { get; protected set; } = string.Empty;
        public int OfferingDurationSnapshot { get; protected set; }
        public decimal OfferingPriceSnapshot { get; protected set; }

        public Guid? StaffId { get; protected set; }        // 0..1 primary staff (MVP)
        public Guid? AttributionId { get; protected set; }  // immutable attribution snapshot (§7.6)
        public Guid? OrderId { get; protected set; }        // D2 — completed booking → Order

        // Deposit (SRS §16)
        public bool DepositRequired { get; protected set; }
        public MoneyNatureType? DepositType { get; protected set; }
        public decimal? DepositAmount { get; protected set; }

        // Financial state
        public decimal EstimatedTotal { get; protected set; }
        public decimal? ActualTotal { get; protected set; }
        public PaymentStatus PaymentStatus { get; protected set; } = PaymentStatus.NotRequired;
        public BookingInvoiceStatus InvoiceStatus { get; protected set; } = BookingInvoiceStatus.NotRequired;
        public InvoiceTrigger InvoiceTrigger { get; protected set; } = InvoiceTrigger.NotApplicable;

        public string? CustomerNote { get; protected set; }
        public string? CancellationReason { get; protected set; }
        public DateTime? CheckedInAt { get; protected set; }
        public DateTime? CompletedAt { get; protected set; }

        /// <summary>Optimistic concurrency (§19.1) — tăng mỗi transition; service dùng WHERE Version = X.</summary>
        public int Version { get; protected set; }

        protected Booking() { }

        public Booking(
            TenantId tenantId, string publicBookingCode, Guid offeringId,
            string offeringNameSnapshot, int offeringDurationSnapshot, decimal offeringPriceSnapshot,
            DateTime startAt, DateTime endAt, decimal estimatedTotal,
            Guid? customerId = null, string? customerDeviceId = null, Guid? attributionId = null)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(publicBookingCode))
                throw new ArgumentException("Public booking code required.", nameof(publicBookingCode));
            if (startAt >= endAt)
                throw new ArgumentException("StartAt phải < EndAt.", nameof(startAt));
            if (estimatedTotal < 0)
                throw new ArgumentException("EstimatedTotal không được âm.", nameof(estimatedTotal));
            Id = BookingId.Value;
            PublicBookingCode = publicBookingCode;
            CustomerId = customerId;
            CustomerDeviceId = customerDeviceId;
            OfferingId = offeringId;
            OfferingNameSnapshot = offeringNameSnapshot;
            OfferingDurationSnapshot = offeringDurationSnapshot;
            OfferingPriceSnapshot = offeringPriceSnapshot;
            StartAt = startAt;
            EndAt = endAt;
            EstimatedTotal = estimatedTotal;
            AttributionId = attributionId;
            Status = BookingStatus.PendingConfirmation;
        }

        // --- Deposit helpers (SRS §16.1) ---
        public void SetDepositRequirement(bool required, MoneyNatureType? depositType, decimal? amount)
        {
            if (required && (depositType is null || amount is null or <= 0))
                throw new ArgumentException("Deposit required cần depositType + amount > 0.", nameof(amount));
            DepositRequired = required;
            DepositType = depositType;
            DepositAmount = amount;
            if (required)
            {
                if (PaymentStatus == PaymentStatus.NotRequired)
                    PaymentStatus = PaymentStatus.Pending;
                SubState = BookingSubState.DepositPending;   // §9.2 internal sub-state
            }
            UpdateAudit();
        }

        public void RecordDepositPaid()
        {
            PaymentStatus = PaymentStatus.Paid;
            if (SubState == BookingSubState.DepositPending)
                SubState = BookingSubState.DepositPaid;
            UpdateAudit();
        }

        public void RecordDepositFailed()
        {
            PaymentStatus = PaymentStatus.Failed;
            SubState = BookingSubState.DepositFailed;
            UpdateAudit();
        }

        // --- State machine (SRS §9.3 — allowed transitions; invalid → throw) ---
        private void Bump()
        {
            Version++;
            UpdateAudit();
        }

        public void Confirm()
        {
            if (Status != BookingStatus.PendingConfirmation)
                throw new InvalidOperationException($"Không thể xác nhận booking ở trạng thái {Status}.");
            Status = BookingStatus.Confirmed;
            Bump();
        }

        public void Reject(string? reason = null)
        {
            if (Status != BookingStatus.PendingConfirmation)
                throw new InvalidOperationException($"Không thể từ chối booking ở trạng thái {Status}.");
            Status = BookingStatus.Rejected;
            CancellationReason = reason;
            Bump();
        }

        public void Cancel(string? reason = null)
        {
            // §9.3 + RV P6 decision (user approve 2026-10-06): mở rộng STAFF_ASSIGNED → CANCELLED —
            // create-with-staff (khách chọn staff lúc đặt) → StaffAssigned ngay → khách/tenant phải
            // hủy được (Status page Hủy + queue Hủy). CheckedIn/InService vẫn không hủy (đã phục vụ).
            if (Status is not (BookingStatus.PendingConfirmation or BookingStatus.Confirmed or BookingStatus.StaffAssigned))
                throw new InvalidOperationException($"Không thể hủy booking ở trạng thái {Status}.");
            Status = BookingStatus.Cancelled;
            CancellationReason = reason;
            Bump();
        }

        public void AssignStaff(Guid staffId)
        {
            if (Status is not (BookingStatus.PendingConfirmation or BookingStatus.Confirmed))
                throw new InvalidOperationException($"Không thể phân công staff ở trạng thái {Status}.");
            StaffId = staffId;
            Status = BookingStatus.StaffAssigned;
            SubState = BookingSubState.None;
            Bump();
        }

        public void ChangeStaff(Guid staffId)
        {
            if (Status is not (BookingStatus.Confirmed or BookingStatus.StaffAssigned))
                throw new InvalidOperationException($"Không thể đổi staff ở trạng thái {Status}.");
            StaffId = staffId;
            Status = BookingStatus.StaffAssigned;
            Bump();
        }

        public void CheckIn()
        {
            if (Status != BookingStatus.StaffAssigned)
                throw new InvalidOperationException($"Không thể check-in booking ở trạng thái {Status}.");
            Status = BookingStatus.CheckedIn;
            CheckedInAt = DateTime.UtcNow;
            Bump();
        }

        public void StartService()
        {
            if (Status != BookingStatus.CheckedIn)
                throw new InvalidOperationException($"Không thể bắt đầu phục vụ booking ở trạng thái {Status}.");
            Status = BookingStatus.InService;
            Bump();
        }

        public void Complete(decimal actualTotal)
        {
            if (Status != BookingStatus.InService)
                throw new InvalidOperationException($"Không thể hoàn tất booking ở trạng thái {Status}.");
            if (actualTotal < 0)
                throw new ArgumentException("ActualTotal không được âm.", nameof(actualTotal));
            Status = BookingStatus.Completed;
            ActualTotal = actualTotal;
            CompletedAt = DateTime.UtcNow;
            Bump();
        }

        public void MarkNoShow(string? reason = null)
        {
            if (Status != BookingStatus.StaffAssigned)
                throw new InvalidOperationException($"Không thể đánh dấu vắng mặt booking ở trạng thái {Status}.");
            Status = BookingStatus.NoShow;
            CancellationReason = reason;
            Bump();
        }

        // --- Financial facts (SRS §16.4) ---
        public void UpdatePaymentStatus(PaymentStatus status)
        {
            PaymentStatus = status;
            UpdateAudit();
        }

        public void UpdateInvoiceFacts(BookingInvoiceStatus invoiceStatus, InvoiceTrigger invoiceTrigger)
        {
            InvoiceStatus = invoiceStatus;
            InvoiceTrigger = invoiceTrigger;
            UpdateAudit();
        }

        /// <summary>D2 — gắn Order tạo từ booking completed (idempotent — không ghi đè).</summary>
        public void AttachOrder(Guid orderId)
        {
            if (OrderId is not null)
                throw new InvalidOperationException("Booking đã có Order gắn kèm.");
            OrderId = orderId;
            UpdateAudit();
        }

        public void SetCustomerNote(string? note)
        {
            CustomerNote = note;
            UpdateAudit();
        }

        /// <summary>
        /// BS-1 (2026-10-14, user approve): điều chỉnh nội dung booking kể cả khi khách đã check-in.
        /// Cho phép ở trạng thái active (PendingConfirmation..InService) — Completed/Cancelled/Rejected/NoShow đóng.
        /// Cập nhật offering SNAPSHOT (SRS §8.4) + thời gian + EstimatedTotal; staffId/customerNote chỉ đổi khi được truyền.
        /// Service layer re-validate slot/conflict TRƯỚC khi gọi (SRS §12); guard này chỉ chặn trạng thái đã đóng.
        /// </summary>
        public void UpdateContent(
            Guid offeringId, string offeringName, int offeringDuration, decimal offeringPrice,
            DateTime startAt, DateTime endAt, decimal estimatedTotal, Guid? staffId = null, string? customerNote = null)
        {
            if (Status is not (BookingStatus.PendingConfirmation or BookingStatus.Confirmed
                              or BookingStatus.StaffAssigned or BookingStatus.CheckedIn or BookingStatus.InService))
                throw new InvalidOperationException($"Không thể chỉnh sửa booking ở trạng thái {Status}.");
            if (string.IsNullOrWhiteSpace(offeringName))
                throw new ArgumentException("Tên dịch vụ bắt buộc.", nameof(offeringName));
            if (offeringDuration <= 0)
                throw new ArgumentException("Thời lượng dịch vụ phải > 0.", nameof(offeringDuration));
            if (offeringPrice < 0)
                throw new ArgumentException("Giá dịch vụ không được âm.", nameof(offeringPrice));
            if (startAt >= endAt)
                throw new ArgumentException("StartAt phải < EndAt.", nameof(startAt));
            if (estimatedTotal < 0)
                throw new ArgumentException("EstimatedTotal không được âm.", nameof(estimatedTotal));

            OfferingId = offeringId;
            OfferingNameSnapshot = offeringName;
            OfferingDurationSnapshot = offeringDuration;
            OfferingPriceSnapshot = offeringPrice;
            StartAt = startAt;
            EndAt = endAt;
            EstimatedTotal = estimatedTotal;
            if (staffId is not null)
                StaffId = staffId;
            if (customerNote is not null)
                CustomerNote = customerNote;
            Bump();
        }
    }

    /// <summary>Booking line — offering + add-ons snapshots (SRS §8.1, §19.1).</summary>
    public class BookingItem : BaseEntity
    {
        public BookingItemId BookingItemId { get; protected set; } = new BookingItemId(Guid.NewGuid());
        public Guid BookingId { get; protected set; }
        public string ItemType { get; protected set; } = "OFFERING";   // OFFERING | ADD_ON
        public Guid? OfferingId { get; protected set; }
        public Guid? AddOnId { get; protected set; }
        public string Name { get; protected set; } = string.Empty;     // snapshot
        public int Quantity { get; protected set; } = 1;
        public decimal UnitPrice { get; protected set; }               // snapshot
        public int DurationMinutes { get; protected set; }             // add-on = 0 (non-scheduling)

        protected BookingItem() { }

        public BookingItem(TenantId tenantId, Guid bookingId, string itemType, string name, int quantity, decimal unitPrice, int durationMinutes = 0, Guid? offeringId = null, Guid? addOnId = null)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Item name required.", nameof(name));
            if (quantity <= 0)
                throw new ArgumentException("Quantity phải > 0.", nameof(quantity));
            Id = BookingItemId.Value;
            BookingId = bookingId;
            ItemType = itemType;
            OfferingId = offeringId;
            AddOnId = addOnId;
            Name = name;
            Quantity = quantity;
            UnitPrice = unitPrice;
            DurationMinutes = durationMinutes;
        }
    }

    /// <summary>Staff assignment history — immutable entries; reassign tạo entry mới (SRS §13, §19).</summary>
    public class BookingStaffAssignment : BaseEntity
    {
        public BookingStaffAssignmentId BookingStaffAssignmentId { get; protected set; } = new BookingStaffAssignmentId(Guid.NewGuid());
        public Guid BookingId { get; protected set; }
        public Guid StaffId { get; protected set; }
        public Guid? AssignedBy { get; protected set; }
        public string AssignmentType { get; protected set; } = "ASSIGN";  // ASSIGN | REASSIGN
        public DateTime AssignedAt { get; protected set; }

        protected BookingStaffAssignment() { }

        public BookingStaffAssignment(TenantId tenantId, Guid bookingId, Guid staffId, Guid? assignedBy = null, string assignmentType = "ASSIGN")
            : base(tenantId)
        {
            Id = BookingStaffAssignmentId.Value;
            BookingId = bookingId;
            StaffId = staffId;
            AssignedBy = assignedBy;
            AssignmentType = assignmentType;
            AssignedAt = DateTime.UtcNow;
        }
    }

    /// <summary>Booking audit event store (SRS §23 — mọi transition phát event, auditable).</summary>
    public class BookingEvent : BaseEntity
    {
        public BookingEventId BookingEventId { get; protected set; } = new BookingEventId(Guid.NewGuid());
        public Guid BookingId { get; protected set; }
        public string EventType { get; protected set; } = string.Empty;  // BookingCreated/Confirmed/Rejected/StaffAssigned/...
        public string ActorType { get; protected set; } = "SYSTEM";      // CUSTOMER | TENANT | SYSTEM
        public Guid? ActorId { get; protected set; }
        public string? Metadata { get; protected set; }                  // JSON — before/after values (§24)
        public DateTime OccurredAt { get; protected set; }

        protected BookingEvent() { }

        public BookingEvent(TenantId tenantId, Guid bookingId, string eventType, string actorType = "SYSTEM", Guid? actorId = null, string? metadata = null)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(eventType))
                throw new ArgumentException("Event type required.", nameof(eventType));
            Id = BookingEventId.Value;
            BookingId = bookingId;
            EventType = eventType;
            ActorType = actorType;
            ActorId = actorId;
            Metadata = metadata;
            OccurredAt = DateTime.UtcNow;
        }
    }

    /// <summary>PaymentTransaction — lưu bản chất khoản tiền (SRS §16.2/§16.3). Method CASH/VIETQR (reuse VietQrService).</summary>
    public class PaymentTransaction : BaseEntity
    {
        public PaymentTransactionId PaymentTransactionId { get; protected set; } = new PaymentTransactionId(Guid.NewGuid());
        public Guid BookingId { get; protected set; }
        public MoneyNatureType Type { get; protected set; }
        public decimal Amount { get; protected set; }
        public string Method { get; protected set; } = "CASH";   // CASH | VIETQR | ...
        public PaymentStatus Status { get; protected set; } = PaymentStatus.Pending;
        public string? ProviderRef { get; protected set; }
        public DateTime? CapturedAt { get; protected set; }
        public DateTime? RefundedAt { get; protected set; }

        protected PaymentTransaction() { }

        public PaymentTransaction(TenantId tenantId, Guid bookingId, MoneyNatureType type, decimal amount, string method = "CASH")
            : base(tenantId)
        {
            if (amount <= 0)
                throw new ArgumentException("Amount phải > 0.", nameof(amount));
            Id = PaymentTransactionId.Value;
            BookingId = bookingId;
            Type = type;
            Amount = amount;
            Method = method;
        }

        public void MarkPaid(string? providerRef = null)
        {
            Status = PaymentStatus.Paid;
            ProviderRef = providerRef;
            CapturedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void MarkFailed()
        {
            Status = PaymentStatus.Failed;
            UpdateAudit();
        }

        public void MarkRefunded()
        {
            Status = PaymentStatus.Refunded;
            RefundedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void MarkForfeited()
        {
            Status = PaymentStatus.Forfeited;
            UpdateAudit();
        }
    }

    /// <summary>InvoiceIntegrationRecord — financial facts per booking (SRS §16.4). invoice_trigger SNAPSHOT — không cho frontend chọn.</summary>
    public class InvoiceIntegrationRecord : BaseEntity
    {
        public InvoiceIntegrationRecordId InvoiceIntegrationRecordId { get; protected set; } = new InvoiceIntegrationRecordId(Guid.NewGuid());
        public Guid BookingId { get; protected set; }
        public BookingInvoiceStatus InvoiceStatus { get; protected set; } = BookingInvoiceStatus.NotRequired;
        public InvoiceTrigger InvoiceTrigger { get; protected set; } = InvoiceTrigger.NotApplicable;
        public string? Provider { get; protected set; }
        public string? Reference { get; protected set; }
        public string? ErrorCode { get; protected set; }
        public DateTime? IssuedAt { get; protected set; }

        protected InvoiceIntegrationRecord() { }

        public InvoiceIntegrationRecord(TenantId tenantId, Guid bookingId, InvoiceTrigger invoiceTrigger)
            : base(tenantId)
        {
            Id = InvoiceIntegrationRecordId.Value;
            BookingId = bookingId;
            InvoiceTrigger = invoiceTrigger;
        }

        public void UpdateStatus(BookingInvoiceStatus status, string? provider = null, string? reference = null, string? errorCode = null)
        {
            InvoiceStatus = status;
            Provider = provider;
            Reference = reference;
            ErrorCode = errorCode;
            if (status == BookingInvoiceStatus.Issued)
                IssuedAt = DateTime.UtcNow;
            UpdateAudit();
        }
    }

    /// <summary>CommissionRule (SRS §17.2). Qualification MVP single rule: COMPLETED + paid + attribution valid.</summary>
    public class CommissionRule : BaseEntity
    {
        public CommissionRuleId CommissionRuleId { get; protected set; } = new CommissionRuleId(Guid.NewGuid());
        public Guid? OfferingId { get; protected set; }       // null = áp dụng mọi offering
        public Guid? SalesmanId { get; protected set; }      // null = áp dụng mọi salesman
        public CommissionType CommissionType { get; protected set; }
        public decimal CommissionValue { get; protected set; }
        public CommissionQualificationStatus QualificationStatus { get; protected set; } = CommissionQualificationStatus.Qualified;
        public bool IsActive { get; protected set; } = true;

        protected CommissionRule() { }

        public CommissionRule(TenantId tenantId, CommissionType commissionType, decimal commissionValue, Guid? offeringId = null, Guid? salesmanId = null)
            : base(tenantId)
        {
            if (commissionValue < 0)
                throw new ArgumentException("CommissionValue không được âm.", nameof(commissionValue));
            if (commissionType == CommissionType.Percentage && commissionValue > 100)
                throw new ArgumentException("Percentage không được > 100.", nameof(commissionValue));
            Id = CommissionRuleId.Value;
            OfferingId = offeringId;
            SalesmanId = salesmanId;
            CommissionType = commissionType;
            CommissionValue = commissionValue;
        }

        public void Update(CommissionType commissionType, decimal commissionValue, Guid? offeringId, Guid? salesmanId, bool isActive)
        {
            if (commissionValue < 0)
                throw new ArgumentException("CommissionValue không được âm.", nameof(commissionValue));
            if (commissionType == CommissionType.Percentage && commissionValue > 100)
                throw new ArgumentException("Percentage không được > 100.", nameof(commissionValue));
            CommissionType = commissionType;
            CommissionValue = commissionValue;
            OfferingId = offeringId;
            SalesmanId = salesmanId;
            IsActive = isActive;
            UpdateAudit();
        }

        public void Activate() { IsActive = true; UpdateAudit(); }
        public void Deactivate() { IsActive = false; UpdateAudit(); }
    }

    /// <summary>
    /// CommissionLedgerEntry — ledger hợp nhất BOOKING|ORDER (D3, SRS §17.2). IMMUTABLE sau finalized (§17.5):
    /// rule/tax snapshot không mutate; điều chỉnh = reversal entry mới (RelatedEntryId) — pattern WalletTransaction.
    /// </summary>
    public class CommissionLedgerEntry : BaseEntity
    {
        public CommissionLedgerEntryId CommissionLedgerEntryId { get; protected set; } = new CommissionLedgerEntryId(Guid.NewGuid());
        public CommissionSourceType SourceType { get; protected set; }
        public Guid? BookingId { get; protected set; }
        public Guid? OrderId { get; protected set; }
        public Guid SalesmanId { get; protected set; }
        public Guid? QrId { get; protected set; }
        public string RuleSnapshotJson { get; protected set; } = string.Empty;     // snapshot rule tại thời điểm finalize
        public decimal BaseAmount { get; protected set; }
        public decimal GrossCommissionAmount { get; protected set; }
        public string? TaxRuleVersion { get; protected set; }
        public decimal TaxWithheldAmount { get; protected set; }
        public decimal NetCommissionAmount { get; protected set; }
        public string? WithholdingReasonCode { get; protected set; }
        public string Currency { get; protected set; } = "VND";
        public CommissionLedgerState State { get; protected set; } = CommissionLedgerState.Pending;
        public Guid? RelatedEntryId { get; protected set; }   // reversal entry reference
        public DateTime? FinalizedAt { get; protected set; }
        public DateTime? PaidAt { get; protected set; }
        // P3.2 (approved 2026-10-06): link payout → WalletTransaction (Commission + Reversal — reuse).
        public Guid? WalletTransactionId { get; protected set; }

        protected CommissionLedgerEntry() { }

        public CommissionLedgerEntry(
            TenantId tenantId, CommissionSourceType sourceType, Guid salesmanId,
            string ruleSnapshotJson, decimal baseAmount, decimal grossCommissionAmount,
            decimal taxWithheldAmount, decimal netCommissionAmount,
            Guid? bookingId = null, Guid? orderId = null, Guid? qrId = null,
            string? taxRuleVersion = null, string? withholdingReasonCode = null, string currency = "VND",
            Guid? relatedEntryId = null)
            : base(tenantId)
        {
            if (salesmanId == Guid.Empty)
                throw new ArgumentException("SalesmanId required.", nameof(salesmanId));
            if (string.IsNullOrWhiteSpace(ruleSnapshotJson))
                throw new ArgumentException("Rule snapshot required.", nameof(ruleSnapshotJson));
            if (baseAmount < 0 || grossCommissionAmount < 0 || taxWithheldAmount < 0 || netCommissionAmount < 0)
                throw new ArgumentException("Số tiền không được âm.", nameof(baseAmount));
            Id = CommissionLedgerEntryId.Value;
            SourceType = sourceType;
            BookingId = bookingId;
            OrderId = orderId;
            SalesmanId = salesmanId;
            QrId = qrId;
            RuleSnapshotJson = ruleSnapshotJson;
            BaseAmount = baseAmount;
            GrossCommissionAmount = grossCommissionAmount;
            TaxRuleVersion = taxRuleVersion;
            TaxWithheldAmount = taxWithheldAmount;
            NetCommissionAmount = netCommissionAmount;
            WithholdingReasonCode = withholdingReasonCode;
            Currency = currency;
            RelatedEntryId = relatedEntryId;
        }

        public void MarkEarned()
        {
            if (State != CommissionLedgerState.Pending)
                throw new InvalidOperationException($"Chỉ PENDING mới finalize được (hiện {State}).");
            State = CommissionLedgerState.Earned;
            FinalizedAt = DateTime.UtcNow;
            UpdateAudit();
        }

        public void MarkPaid(Guid? walletTransactionId = null)
        {
            if (State != CommissionLedgerState.Earned)
                throw new InvalidOperationException($"Chỉ EARNED mới paid được (hiện {State}).");
            State = CommissionLedgerState.Paid;
            PaidAt = DateTime.UtcNow;
            if (walletTransactionId.HasValue)
                WalletTransactionId = walletTransactionId;
            UpdateAudit();
        }

        /// <summary>Void trước khi paid (fraud/cancel).</summary>
        public void Void()
        {
            if (State is not (CommissionLedgerState.Pending or CommissionLedgerState.Earned))
                throw new InvalidOperationException($"Không thể void entry {State}.");
            State = CommissionLedgerState.Voided;
            UpdateAudit();
        }

        /// <summary>Reversal sau paid — tạo entry mới (RelatedEntryId) ở service; entry này đánh dấu Reversed.</summary>
        public void MarkReversed()
        {
            State = CommissionLedgerState.Reversed;
            UpdateAudit();
        }

        /// <summary>
        /// P3.2 — link reversal entry tới WalletTransaction hoàn lại (Reversal) khi original đã PAID (§26.6).
        /// KHÔNG đổi State (entry reversal ở trạng thái Reversed — không qua EARNED/PAID).
        /// </summary>
        public void RecordReversalWalletTransaction(Guid walletTransactionId)
        {
            WalletTransactionId = walletTransactionId;
            UpdateAudit();
        }
    }

    /// <summary>
    /// UNIVERSAL AI ASSISTANT W1 (2026-11-22): hosted AI Link per tenant — slug unguessable
    /// resolve → tenant cho public assistant page (/a/{slug}). Link là KÊNH PHÂN PHỐI,
    /// không chứa config — persona/knowledge/publish-state sống ở TenantAI TenantAiConfig
    /// + ShopFeatureSettings.AIChat_Enabled (pause = tắt flag, ảnh hưởng mọi surface).
    /// PG-only (Gateway VanAnDbContext). Revoke = IsActive=false; regenerate = revoke +
    /// tạo link mới (không đổi slug tại chỗ — audit trail rõ).
    /// </summary>
    public class AssistantLink : BaseEntity
    {
        /// <summary>Public slug — high-entropy, unique toàn hệ, không chứa PII/tenant.</summary>
        public string Slug { get; protected set; } = string.Empty;
        /// <summary>Label nội bộ cho owner (vd "Link Zalo", "QR quầy") — không public.</summary>
        public string? Label { get; protected set; }
        public bool IsActive { get; protected set; } = true;
        public DateTime? RevokedAtUtc { get; protected set; }
        public string? RevokedBy { get; protected set; }

        protected AssistantLink() { }

        public AssistantLink(TenantId tenantId, string slug, string? label)
            : base(tenantId)
        {
            Slug = slug;
            Label = label;
            IsActive = true;
        }

        public void Revoke(string? revokedBy)
        {
            if (!IsActive) return;
            IsActive = false;
            RevokedAtUtc = DateTime.UtcNow;
            RevokedBy = revokedBy;
            UpdateAudit();
        }

        public void Relabel(string? label)
        {
            Label = label;
            UpdateAudit();
        }
    }

    /// <summary>
    /// TRACK A T2 (2026-12-02 — spec docs/design/cell-based-regional-scale.md §16.10, Gate 5 approved):
    /// Outlet = điểm bán/chi nhánh của tenant (multi-province tax reporting prerequisite).
    /// Minimal spec: tenant-owned, NO business-key VO (single identity = BaseEntity.Id — pattern AssistantLink).
    /// NON-SCOPE (deferred): multi-outlet inventory/catalog/POS/quyền staff — catalog/inventory share theo tenant.
    /// PG-only (control-plane) — không replicate SQLite; Order.OutletId là snapshot tham chiếu.
    /// </summary>
    public class Outlet : BaseEntity
    {
        /// <summary>Tên điểm bán (vd "Chi nhánh Đà Nẵng").</summary>
        public string Name { get; protected set; } = string.Empty;
        /// <summary>Mã tỉnh/thành theo cơ quan thuế (2 chữ số, vd "01" Hà Nội, "48" Đà Nẵng) — validate app layer, không constraint DB.</summary>
        public string ProvinceCode { get; protected set; } = string.Empty;
        /// <summary>Địa chỉ điểm bán — optional.</summary>
        public string? Address { get; protected set; }
        public bool IsActive { get; protected set; } = true;

        protected Outlet() { }

        public Outlet(TenantId tenantId, string name, string provinceCode, string? address)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Outlet name is required.", nameof(name));
            if (string.IsNullOrWhiteSpace(provinceCode)) throw new ArgumentException("Province code is required.", nameof(provinceCode));
            Name = name;
            ProvinceCode = provinceCode;
            Address = address;
            IsActive = true;
        }

        public void Deactivate()
        {
            if (!IsActive) return;
            IsActive = false;
            UpdateAudit();
        }

        public void Activate()
        {
            if (IsActive) return;
            IsActive = true;
            UpdateAudit();
        }

        public void Rename(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Outlet name is required.", nameof(name));
            Name = name;
            UpdateAudit();
        }
    }

    // --- Value Objects (Single-Identity: constructor sync Id = XxxId.Value) ---

    public record BookingTenantConfigId(Guid Value);
    public record ServiceCategoryId(Guid Value);
    public record AppointmentOfferingId(Guid Value);
    public record AppointmentOfferingItemId(Guid Value);
    public record AddOnId(Guid Value);
    public record StaffId(Guid Value);
    public record StaffServiceId(Guid Value);
    public record StaffWorkingScheduleId(Guid Value);
    public record StaffScheduleOverrideId(Guid Value);
    public record QRChannelId(Guid Value);
    public record AttributionSessionId(Guid Value);
    public record BookingId(Guid Value);
    public record BookingItemId(Guid Value);
    public record BookingStaffAssignmentId(Guid Value);
    public record BookingEventId(Guid Value);
    public record PaymentTransactionId(Guid Value);
    public record InvoiceIntegrationRecordId(Guid Value);
    public record CommissionRuleId(Guid Value);
    public record CommissionLedgerEntryId(Guid Value);
    public record OrderFlowProfileId(Guid Value);
    public record OrderFlowStepId(Guid Value);
    public record OrderStatusHistoryId(Guid Value);

    // ================== BREAKFAST COMBO MVP (SRS_Breakfast_Combo_MVP_v1.0 — BC1, Gate 5 approved) ==================
    // Ledger gói suất ăn trả trước — SQLite-only (ShopERP), ownership ShopERP per D2.
    // PG: entities + Order.PaidByComboId Ignored trong VanAnDbContext cho tới khi cần reporting.
    // Single-Identity: ctor sync Id = XxxId.Value; business key VO Ignore trong EF config.

    /// <summary>Trạng thái gói combo của khách — append semantic, lưu DB dạng string.</summary>
    public enum CustomerComboStatus
    {
        Pending = 0,    // đã tạo khi checkout, chờ order → Paid (Tingee webhook hoặc manual POS confirm)
        Active = 1,
        Exhausted = 2,  // hết suất
        Expired = 3,    // quá ExpiresAt
        Locked = 4      // thẻ bị khoá (báo mất) — reissue để mở
    }

    /// <summary>
    /// Template gói combo do quán định nghĩa: N suất món X, giá gói (suy ra % giảm),
    /// số combo tối đa bán (null = không giới hạn), hạn dùng tính theo ngày (null = vô hạn).
    /// Sau khi đã bán (SoldCount > 0) chỉ được ngừng bán — KHÔNG sửa điều khoản (T8),
    /// vì CustomerCombo snapshot điều khoản tại thời điểm mua.
    /// </summary>
    public class ComboTemplate : BaseEntity, IMustHaveTenant
    {
        public ComboTemplateId ComboTemplateId { get; private set; } = null!; // business key VO (ignored in EF)
        public string Name { get; protected set; } = string.Empty;
        public Guid ProductId { get; protected set; }    // món gốc — Product.Id (loose FK, không nav)
        public int TotalUnits { get; protected set; }    // số suất trong gói
        public decimal Price { get; protected set; }     // giá bán gói
        public int? MaxSales { get; protected set; }     // null = không giới hạn
        public int? ExpiryDays { get; protected set; }   // null = không hết hạn
        public bool IsActive { get; protected set; }
        public int SoldCount { get; protected set; }

        protected ComboTemplate() { }

        public ComboTemplate(TenantId tenantId, string name, Guid productId, int totalUnits, decimal price,
            int? maxSales = null, int? expiryDays = null)
            : base(tenantId)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Combo name is required.", nameof(name));
            if (productId == Guid.Empty) throw new ArgumentException("ProductId is required.", nameof(productId));
            if (totalUnits <= 0) throw new ArgumentException("TotalUnits must be > 0.", nameof(totalUnits));
            if (price < 0) throw new ArgumentException("Price cannot be negative.", nameof(price));
            if (maxSales is <= 0) throw new ArgumentException("MaxSales must be > 0 when set.", nameof(maxSales));
            if (expiryDays is <= 0) throw new ArgumentException("ExpiryDays must be > 0 when set.", nameof(expiryDays));

            ComboTemplateId = new ComboTemplateId(Guid.NewGuid());
            Id = ComboTemplateId.Value; // Single-Identity Pattern sync
            Name = name.Trim();
            ProductId = productId;
            TotalUnits = totalUnits;
            Price = price;
            MaxSales = maxSales;
            ExpiryDays = expiryDays;
            IsActive = true;
            SoldCount = 0;
        }

        /// <summary>T8: đã bán rồi → không được sửa điều khoản (khách cũ giữ snapshot). Chỉ SetActive.</summary>
        public void Update(string name, Guid productId, int totalUnits, decimal price, int? maxSales, int? expiryDays)
        {
            if (SoldCount > 0)
                throw new InvalidOperationException("Combo đã bán — không sửa điều khoản. Ngừng bán (SetActive=false) thay thế.");
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Combo name is required.", nameof(name));
            if (productId == Guid.Empty) throw new ArgumentException("ProductId is required.", nameof(productId));
            if (totalUnits <= 0) throw new ArgumentException("TotalUnits must be > 0.", nameof(totalUnits));
            if (price < 0) throw new ArgumentException("Price cannot be negative.", nameof(price));

            Name = name.Trim();
            ProductId = productId;
            TotalUnits = totalUnits;
            Price = price;
            MaxSales = maxSales;
            ExpiryDays = expiryDays;
            UpdateAudit();
        }

        public void SetActive(bool isActive)
        {
            IsActive = isActive;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Gói combo khách đã mua — ledger số dư suất + credential thẻ (AccessCode opaque).
    /// Snapshot đầy đủ điều khoản lúc mua (template sửa/xoá sau không ảnh hưởng).
    /// Trừ suất atomic qua ExecuteUpdate trong ComboService — entity giữ invariant domain.
    /// </summary>
    public class CustomerCombo : BaseEntity, IMustHaveTenant
    {
        public CustomerComboId CustomerComboId { get; private set; } = null!; // business key VO (ignored in EF)
        public Guid CustomerId { get; protected set; }
        public Guid TemplateId { get; protected set; }
        /// <summary>Order mua gói — anchor idempotency activation (T9/T13: mọi trigger converge).</summary>
        public Guid PurchaseOrderId { get; protected set; }

        // --- Snapshot điều khoản lúc mua (T8) ---
        public string TemplateName { get; protected set; } = string.Empty;
        public Guid ProductId { get; protected set; }
        public string ProductName { get; protected set; } = string.Empty;
        public int TotalUnits { get; protected set; }
        public decimal PaidPrice { get; protected set; }
        public DateTime? ExpiresAt { get; protected set; }

        // --- Số dư + credential ---
        public int UnitsRemaining { get; protected set; }
        /// <summary>Mã opaque revocable — encode vào QR trên thẻ (URL /combo/{accessCode}). CSPRNG, không sequential.</summary>
        public string AccessCode { get; protected set; } = string.Empty;
        public CustomerComboStatus Status { get; protected set; }

        protected CustomerCombo() { }

        public CustomerCombo(TenantId tenantId, Guid customerId, ComboTemplate template,
            Guid purchaseOrderId, string productName, string accessCode)
            : base(tenantId)
        {
            if (customerId == Guid.Empty) throw new ArgumentException("CustomerId is required.", nameof(customerId));
            if (purchaseOrderId == Guid.Empty) throw new ArgumentException("PurchaseOrderId is required.", nameof(purchaseOrderId));
            if (string.IsNullOrWhiteSpace(accessCode)) throw new ArgumentException("AccessCode is required.", nameof(accessCode));

            CustomerComboId = new CustomerComboId(Guid.NewGuid());
            Id = CustomerComboId.Value; // Single-Identity Pattern sync
            CustomerId = customerId;
            TemplateId = template.Id;
            PurchaseOrderId = purchaseOrderId;
            TemplateName = template.Name;
            ProductId = template.ProductId;
            ProductName = productName ?? string.Empty;
            TotalUnits = template.TotalUnits;
            PaidPrice = template.Price;
            ExpiresAt = template.ExpiryDays.HasValue ? DateTime.UtcNow.AddDays(template.ExpiryDays.Value) : null;
            UnitsRemaining = template.TotalUnits;
            AccessCode = accessCode.Trim();
            Status = CustomerComboStatus.Pending;
        }

        /// <summary>T9/T13: Pending → Active, idempotent — gọi lại khi đã Active là no-op của service.</summary>
        public void Activate()
        {
            if (Status != CustomerComboStatus.Pending)
                throw new InvalidOperationException($"Combo ở trạng thái {Status} — chỉ activate từ Pending.");
            if (IsExpiredAt(DateTime.UtcNow))
            {
                Status = CustomerComboStatus.Expired;
                UpdateAudit();
                return;
            }
            Status = CustomerComboStatus.Active;
            UpdateAudit();
        }

        public bool IsExpiredAt(DateTime utcNow)
            => ExpiresAt.HasValue && ExpiresAt.Value <= utcNow;

        /// <summary>Gọi khi đọc — chuyển Active → Expired nếu quá hạn (lazy transition).</summary>
        public bool RefreshExpiry(DateTime utcNow)
        {
            if (Status == CustomerComboStatus.Active && IsExpiredAt(utcNow))
            {
                Status = CustomerComboStatus.Expired;
                UpdateAudit();
                return true;
            }
            return false;
        }

        /// <summary>
        /// Service gọi sau khi atomic decrement (ExecuteUpdate) thành công — đồng bộ
        /// tracked entity với DB (ExecuteUpdate bypass change tracker) + flip Exhausted.
        /// </summary>
        public void ApplyRedeemedUnits(int units)
        {
            if (units <= 0) throw new ArgumentException("Units must be > 0.", nameof(units));
            UnitsRemaining = Math.Max(0, UnitsRemaining - units);
            if (UnitsRemaining == 0 && Status == CustomerComboStatus.Active)
                Status = CustomerComboStatus.Exhausted;
            UpdateAudit();
        }

        /// <summary>Reversal: hoàn suất. Nếu đang Exhausted → quay lại Active.</summary>
        public void RestoreUnits(int units)
        {
            if (units <= 0) throw new ArgumentException("Units must be > 0.", nameof(units));
            UnitsRemaining = Math.Min(TotalUnits, UnitsRemaining + units);
            if (Status == CustomerComboStatus.Exhausted && UnitsRemaining > 0)
                Status = CustomerComboStatus.Active;
            UpdateAudit();
        }

        public void Lock()
        {
            if (Status != CustomerComboStatus.Active && Status != CustomerComboStatus.Pending)
                throw new InvalidOperationException($"Không khoá được combo ở trạng thái {Status}.");
            Status = CustomerComboStatus.Locked;
            UpdateAudit();
        }

        /// <summary>Cấp lại thẻ: AccessCode mới; thẻ đang Locked → mở lại Active. Số dư giữ nguyên (T11).</summary>
        public void ReissueAccessCode(string newAccessCode)
        {
            if (string.IsNullOrWhiteSpace(newAccessCode)) throw new ArgumentException("AccessCode is required.", nameof(newAccessCode));
            AccessCode = newAccessCode.Trim();
            if (Status == CustomerComboStatus.Locked)
                Status = CustomerComboStatus.Active;
            UpdateAudit();
        }
    }

    /// <summary>
    /// Log append-only mỗi lượt trừ suất / hoàn suất — ledger chứng cứ, không update dòng cũ
    /// (ngoài cờ IsReversed). Reversal = dòng mới Units âm với ReversalOfId trỏ lượt gốc.
    /// IdempotencyKey unique per tenant — client POS sinh mỗi lần bấm; retry trả kết quả cũ (T5).
    /// </summary>
    public class ComboRedemption : BaseEntity, IMustHaveTenant
    {
        public ComboRedemptionId ComboRedemptionId { get; private set; } = null!; // business key VO (ignored in EF)
        public Guid CustomerComboId { get; protected set; }
        /// <summary>Order POS tạo để món vào kitchen — order gốc; reversal = null.</summary>
        public Guid? OrderId { get; protected set; }
        /// <summary>Dương = trừ suất; âm = reversal.</summary>
        public int Units { get; protected set; }
        public Guid PosUserId { get; protected set; }
        public string IdempotencyKey { get; protected set; } = string.Empty;
        public Guid? ReversalOfId { get; protected set; }
        public bool IsReversed { get; protected set; }
        public DateTime RedeemedAt { get; protected set; }

        protected ComboRedemption() { }

        public ComboRedemption(TenantId tenantId, Guid customerComboId, int units, Guid posUserId,
            string idempotencyKey, Guid? orderId = null, Guid? reversalOfId = null)
            : base(tenantId)
        {
            if (customerComboId == Guid.Empty) throw new ArgumentException("CustomerComboId is required.", nameof(customerComboId));
            if (units == 0) throw new ArgumentException("Units cannot be 0.", nameof(units));
            if (string.IsNullOrWhiteSpace(idempotencyKey)) throw new ArgumentException("IdempotencyKey is required.", nameof(idempotencyKey));

            ComboRedemptionId = new ComboRedemptionId(Guid.NewGuid());
            Id = ComboRedemptionId.Value; // Single-Identity Pattern sync
            CustomerComboId = customerComboId;
            OrderId = orderId;
            Units = units;
            PosUserId = posUserId;
            IdempotencyKey = idempotencyKey.Trim();
            ReversalOfId = reversalOfId;
            IsReversed = false;
            RedeemedAt = DateTime.UtcNow;
        }

        /// <summary>Append-only: đánh cờ lượt gốc đã hoàn — không sửa Units/OrderId.</summary>
        public void MarkReversed()
        {
            if (IsReversed) throw new InvalidOperationException("Redemption đã được hoàn trước đó.");
            IsReversed = true;
            UpdateAudit();
        }
    }

    public record ComboTemplateId(Guid Value);
    public record CustomerComboId(Guid Value);
    public record ComboRedemptionId(Guid Value);

    // =========================================================================
    // PR5A — PORTABLE CREDENTIALS & ISSUER TRUST REGISTRY (Phase 5)
    // =========================================================================

    public record CredentialIssuerId(Guid Value);
    public record CustomerCredentialId(Guid Value);
    public record CustomerCredentialEvidenceId(Guid Value);
    public record CustomerCredentialEventId(Guid Value);
    public record CredentialPresentationId(Guid Value);

    public enum CredentialIssuerType { Platform = 1, Htx = 2, TenantPartner = 3 }
    public enum CredentialIssuerTrustLevel { Self = 1, Tenant = 2, Partner = 3, Official = 4 }
    public enum CredentialIssuerStatus { PendingReview = 1, Active = 2, Suspended = 3, Revoked = 4 }

    public enum CustomerCredentialType { IdentityVerified = 1, BusinessLicenseVerified = 2, HtxMemberActive = 3 }
    public enum CustomerCredentialStatus { Active = 1, Suspended = 2, Revoked = 3, Expired = 4, Superseded = 5 }

    public enum CredentialEventType { Issued = 1, Suspended = 2, Reactivated = 3, Revoked = 4, Expired = 5, Superseded = 6 }

    public enum CredentialPresentationStatus { Active = 1, Consumed = 2, Expired = 3, Revoked = 4 }

    public class CredentialIssuer : BaseEntity
    {
        public CredentialIssuerId CredentialIssuerId { get; private set; } = new CredentialIssuerId(Guid.NewGuid());
        public CredentialIssuerType IssuerType { get; private set; }
        public CredentialIssuerTrustLevel TrustLevel { get; private set; }
        public Guid? TenantIdValue { get; private set; }
        public string DisplayName { get; private set; } = string.Empty;
        public string? LegalName { get; private set; }
        public CredentialIssuerStatus Status { get; private set; } = CredentialIssuerStatus.PendingReview;
        public Guid CreatedByUserId { get; private set; }
        public Guid? ReviewedByUserId { get; private set; }
        public DateTime? ReviewedAt { get; private set; }
        public string? ReviewNote { get; private set; }

        private CredentialIssuer() : base(new TenantId(PlatformIds.PlatformTenant)) { }

        public static CredentialIssuer Create(
            CredentialIssuerType issuerType,
            Guid? tenantIdValue,
            string displayName,
            string? legalName,
            Guid createdByUserId,
            CredentialIssuerTrustLevel? trustLevel = null)
        {
            if (!Enum.IsDefined(issuerType))
                throw new ArgumentException($"Unknown issuer type: {issuerType}.", nameof(issuerType));
            if (createdByUserId == Guid.Empty)
                throw new ArgumentException("CreatedByUserId cannot be empty.", nameof(createdByUserId));

            var trimmedDisplay = (displayName ?? string.Empty).Trim();
            if (trimmedDisplay.Length < 3 || trimmedDisplay.Length > 120)
                throw new ArgumentException("DisplayName must be between 3 and 120 characters.", nameof(displayName));

            var trimmedLegal = string.IsNullOrWhiteSpace(legalName) ? null : legalName.Trim();
            if (trimmedLegal is { Length: > 200 })
                throw new ArgumentException("LegalName must be at most 200 characters.", nameof(legalName));

            CredentialIssuerTrustLevel expectedTrust;
            switch (issuerType)
            {
                case CredentialIssuerType.Platform:
                    if (tenantIdValue.HasValue)
                        throw new ArgumentException("Platform issuer must not specify a TenantIdValue.", nameof(tenantIdValue));
                    expectedTrust = CredentialIssuerTrustLevel.Official;
                    break;
                case CredentialIssuerType.Htx:
                    if (!tenantIdValue.HasValue || tenantIdValue.Value == Guid.Empty)
                        throw new ArgumentException("HTX issuer requires a non-empty TenantIdValue.", nameof(tenantIdValue));
                    expectedTrust = CredentialIssuerTrustLevel.Tenant;
                    break;
                case CredentialIssuerType.TenantPartner:
                    if (!tenantIdValue.HasValue || tenantIdValue.Value == Guid.Empty)
                        throw new ArgumentException("TenantPartner issuer requires a non-empty TenantIdValue.", nameof(tenantIdValue));
                    expectedTrust = CredentialIssuerTrustLevel.Partner;
                    break;
                default:
                    throw new ArgumentException($"Unsupported issuer type: {issuerType}.", nameof(issuerType));
            }

            if (trustLevel.HasValue)
            {
                if (!Enum.IsDefined(trustLevel.Value) || trustLevel.Value == CredentialIssuerTrustLevel.Self)
                    throw new ArgumentException("TrustLevel Self is reserved and not allowed in v1.", nameof(trustLevel));
                if (trustLevel.Value != expectedTrust)
                    throw new ArgumentException($"Issuer type {issuerType} requires trust level {expectedTrust}.", nameof(trustLevel));
            }

            var key = new CredentialIssuerId(Guid.NewGuid());
            var entity = new CredentialIssuer
            {
                Id = key.Value,
                CredentialIssuerId = key,
                IssuerType = issuerType,
                TrustLevel = expectedTrust,
                TenantIdValue = tenantIdValue,
                DisplayName = trimmedDisplay,
                LegalName = trimmedLegal,
                Status = CredentialIssuerStatus.PendingReview,
                CreatedByUserId = createdByUserId
            };
            entity.SetTenantId(new TenantId(PlatformIds.PlatformTenant));
            return entity;
        }

        public void Activate(Guid reviewerUserId, string? note = null)
        {
            if (reviewerUserId == Guid.Empty)
                throw new ArgumentException("ReviewerUserId cannot be empty.", nameof(reviewerUserId));
            if (Status is not (CredentialIssuerStatus.PendingReview or CredentialIssuerStatus.Suspended))
                throw new InvalidOperationException($"Cannot activate issuer in status {Status}.");
            if (note is { Length: > 300 })
                throw new ArgumentException("ReviewNote must be at most 300 characters.", nameof(note));

            Status = CredentialIssuerStatus.Active;
            ReviewedByUserId = reviewerUserId;
            ReviewedAt = DateTime.UtcNow;
            ReviewNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            UpdateAudit();
        }

        public void Suspend(Guid actorUserId, string reason)
        {
            if (actorUserId == Guid.Empty)
                throw new ArgumentException("ActorUserId cannot be empty.", nameof(actorUserId));
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            if (reason.Trim().Length > 300)
                throw new ArgumentException("Reason must be at most 300 characters.", nameof(reason));
            if (Status is not (CredentialIssuerStatus.PendingReview or CredentialIssuerStatus.Active))
                throw new InvalidOperationException($"Cannot suspend issuer in status {Status}.");

            Status = CredentialIssuerStatus.Suspended;
            ReviewedByUserId = actorUserId;
            ReviewedAt = DateTime.UtcNow;
            ReviewNote = reason.Trim();
            UpdateAudit();
        }

        public void Revoke(Guid actorUserId, string reason)
        {
            if (actorUserId == Guid.Empty)
                throw new ArgumentException("ActorUserId cannot be empty.", nameof(actorUserId));
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            if (reason.Trim().Length > 300)
                throw new ArgumentException("Reason must be at most 300 characters.", nameof(reason));
            if (Status == CredentialIssuerStatus.Revoked)
                throw new InvalidOperationException("Issuer is already revoked (terminal).");

            Status = CredentialIssuerStatus.Revoked;
            ReviewedByUserId = actorUserId;
            ReviewedAt = DateTime.UtcNow;
            ReviewNote = reason.Trim();
            UpdateAudit();
        }
    }

    public class CustomerCredential : BaseEntity
    {
        public CustomerCredentialId CustomerCredentialId { get; private set; } = new CustomerCredentialId(Guid.NewGuid());
        public Guid CustomerId { get; private set; }
        public Guid IssuerId { get; private set; }
        public CustomerCredentialType CredentialType { get; private set; }
        public CustomerCredentialStatus Status { get; private set; } = CustomerCredentialStatus.Active;
        public DateTime IssuedAt { get; private set; }
        public DateTime? ExpiresAt { get; private set; }
        public Guid? SourceMemberId { get; private set; }
        public string? MetadataJson { get; private set; }

        private CustomerCredential() : base(new TenantId(PlatformIds.PlatformTenant)) { }

        public static CustomerCredential Issue(
            Guid customerId,
            Guid issuerId,
            CustomerCredentialType credentialType,
            DateTime issuedAtUtc,
            DateTime? expiresAtUtc = null,
            Guid? sourceMemberId = null,
            string? metadataJson = null)
        {
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            if (issuerId == Guid.Empty)
                throw new ArgumentException("IssuerId cannot be empty.", nameof(issuerId));
            if (!Enum.IsDefined(credentialType))
                throw new ArgumentException($"Unknown credential type: {credentialType}.", nameof(credentialType));

            var issuedUtc = issuedAtUtc.Kind == DateTimeKind.Utc ? issuedAtUtc : issuedAtUtc.ToUniversalTime();
            DateTime? expiresUtc = expiresAtUtc.HasValue
                ? (expiresAtUtc.Value.Kind == DateTimeKind.Utc ? expiresAtUtc.Value : expiresAtUtc.Value.ToUniversalTime())
                : null;
            if (expiresUtc.HasValue && expiresUtc.Value <= issuedUtc)
                throw new ArgumentException("ExpiresAt must be after IssuedAt.", nameof(expiresAtUtc));

            if (credentialType == CustomerCredentialType.HtxMemberActive)
            {
                if (!sourceMemberId.HasValue || sourceMemberId.Value == Guid.Empty)
                    throw new ArgumentException("HtxMemberActive credential requires SourceMemberId.", nameof(sourceMemberId));
            }
            else if (sourceMemberId.HasValue)
            {
                throw new ArgumentException("SourceMemberId is only valid for HtxMemberActive credentials.", nameof(sourceMemberId));
            }

            if (metadataJson is { Length: > 1000 })
                throw new ArgumentException("MetadataJson must be at most 1000 characters.", nameof(metadataJson));

            var key = new CustomerCredentialId(Guid.NewGuid());
            var entity = new CustomerCredential
            {
                Id = key.Value,
                CustomerCredentialId = key,
                CustomerId = customerId,
                IssuerId = issuerId,
                CredentialType = credentialType,
                Status = CustomerCredentialStatus.Active,
                IssuedAt = issuedUtc,
                ExpiresAt = expiresUtc,
                SourceMemberId = sourceMemberId,
                MetadataJson = string.IsNullOrWhiteSpace(metadataJson) ? null : metadataJson.Trim()
            };
            entity.SetTenantId(new TenantId(PlatformIds.PlatformTenant));
            return entity;
        }

        public bool IsActiveAt(DateTime utcNow)
            => Status == CustomerCredentialStatus.Active && (!ExpiresAt.HasValue || ExpiresAt.Value > utcNow);

        public CustomerCredentialEvent Suspend(Guid? actorUserId, string reason, string? metadataJson = null)
        {
            if (Status != CustomerCredentialStatus.Active)
                throw new InvalidOperationException($"Cannot suspend credential in status {Status}.");
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);

            Status = CustomerCredentialStatus.Suspended;
            UpdateAudit();
            return CustomerCredentialEvent.Create(Id, CredentialEventType.Suspended, actorUserId, reason, metadataJson);
        }

        public CustomerCredentialEvent Reactivate(Guid? actorUserId, string? reason = null, string? metadataJson = null)
        {
            if (Status != CustomerCredentialStatus.Suspended)
                throw new InvalidOperationException($"Cannot reactivate credential in status {Status}.");

            Status = CustomerCredentialStatus.Active;
            UpdateAudit();
            return CustomerCredentialEvent.Create(Id, CredentialEventType.Reactivated, actorUserId, reason, metadataJson);
        }

        public CustomerCredentialEvent Revoke(Guid? actorUserId, string reason, string? metadataJson = null)
        {
            if (Status is not (CustomerCredentialStatus.Active or CustomerCredentialStatus.Suspended))
                throw new InvalidOperationException($"Cannot revoke credential in status {Status}.");
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);

            Status = CustomerCredentialStatus.Revoked;
            UpdateAudit();
            return CustomerCredentialEvent.Create(Id, CredentialEventType.Revoked, actorUserId, reason, metadataJson);
        }

        public CustomerCredentialEvent Expire(Guid? actorUserId = null, string? reason = null, string? metadataJson = null)
        {
            if (Status is not (CustomerCredentialStatus.Active or CustomerCredentialStatus.Suspended))
                throw new InvalidOperationException($"Cannot expire credential in status {Status}.");

            Status = CustomerCredentialStatus.Expired;
            UpdateAudit();
            return CustomerCredentialEvent.Create(Id, CredentialEventType.Expired, actorUserId, reason, metadataJson);
        }

        public CustomerCredentialEvent Supersede(Guid? actorUserId = null, string? reason = null, string? metadataJson = null)
        {
            if (Status is not (CustomerCredentialStatus.Active or CustomerCredentialStatus.Suspended))
                throw new InvalidOperationException($"Cannot supersede credential in status {Status}.");

            Status = CustomerCredentialStatus.Superseded;
            UpdateAudit();
            return CustomerCredentialEvent.Create(Id, CredentialEventType.Superseded, actorUserId, reason, metadataJson);
        }
    }

    public class CustomerCredentialEvidence : BaseEntity
    {
        public CustomerCredentialEvidenceId CustomerCredentialEvidenceId { get; private set; } = new CustomerCredentialEvidenceId(Guid.NewGuid());
        public Guid CredentialId { get; private set; }
        public Guid VaultDocumentId { get; private set; }

        private CustomerCredentialEvidence() : base(new TenantId(PlatformIds.PlatformTenant)) { }

        public static CustomerCredentialEvidence Create(Guid credentialId, Guid vaultDocumentId)
        {
            if (credentialId == Guid.Empty)
                throw new ArgumentException("CredentialId cannot be empty.", nameof(credentialId));
            if (vaultDocumentId == Guid.Empty)
                throw new ArgumentException("VaultDocumentId cannot be empty.", nameof(vaultDocumentId));

            var key = new CustomerCredentialEvidenceId(Guid.NewGuid());
            var entity = new CustomerCredentialEvidence
            {
                Id = key.Value,
                CustomerCredentialEvidenceId = key,
                CredentialId = credentialId,
                VaultDocumentId = vaultDocumentId
            };
            entity.SetTenantId(new TenantId(PlatformIds.PlatformTenant));
            return entity;
        }
    }

    public class CustomerCredentialEvent : BaseEntity
    {
        public CustomerCredentialEventId CustomerCredentialEventId { get; private set; } = new CustomerCredentialEventId(Guid.NewGuid());
        public Guid CredentialId { get; private set; }
        public CredentialEventType EventType { get; private set; }
        public Guid? ActorUserId { get; private set; }
        public string? Reason { get; private set; }
        public string? MetadataJson { get; private set; }

        private CustomerCredentialEvent() : base(new TenantId(PlatformIds.PlatformTenant)) { }

        public static CustomerCredentialEvent Create(
            Guid credentialId,
            CredentialEventType eventType,
            Guid? actorUserId = null,
            string? reason = null,
            string? metadataJson = null)
        {
            if (credentialId == Guid.Empty)
                throw new ArgumentException("CredentialId cannot be empty.", nameof(credentialId));
            if (!Enum.IsDefined(eventType))
                throw new ArgumentException($"Unknown credential event type: {eventType}.", nameof(eventType));
            if (actorUserId == Guid.Empty)
                throw new ArgumentException("ActorUserId cannot be empty; use null for system events.", nameof(actorUserId));
            if (reason is { Length: > 300 })
                throw new ArgumentException("Reason must be at most 300 characters.", nameof(reason));
            if (metadataJson is { Length: > 1000 })
                throw new ArgumentException("MetadataJson must be at most 1000 characters.", nameof(metadataJson));

            var key = new CustomerCredentialEventId(Guid.NewGuid());
            var entity = new CustomerCredentialEvent
            {
                Id = key.Value,
                CustomerCredentialEventId = key,
                CredentialId = credentialId,
                EventType = eventType,
                ActorUserId = actorUserId,
                Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
                MetadataJson = string.IsNullOrWhiteSpace(metadataJson) ? null : metadataJson.Trim()
            };
            entity.SetTenantId(new TenantId(PlatformIds.PlatformTenant));
            return entity;
        }
    }

    public class CredentialPresentation : BaseEntity
    {
        public const int MinTtlMinutes = 2;
        public const int MaxTtlMinutes = 30;
        public const int DefaultTtlMinutes = 10;
        public const int MaxCredentialCount = 20;

        public CredentialPresentationId CredentialPresentationId { get; private set; } = new CredentialPresentationId(Guid.NewGuid());
        public Guid CustomerId { get; private set; }
        public Guid TargetTenantId { get; private set; }
        public string CodeHash { get; private set; } = string.Empty;
        public string CredentialIdsJson { get; private set; } = "[]";
        public CredentialPresentationStatus Status { get; private set; } = CredentialPresentationStatus.Active;
        public DateTime ExpiresAt { get; private set; }
        public DateTime? ConsumedAt { get; private set; }
        public Guid? ConsumedByUserId { get; private set; }
        public string ConsentEvidenceReference { get; private set; } = string.Empty;

        private CredentialPresentation() : base(new TenantId(PlatformIds.PlatformTenant)) { }

        public static CredentialPresentation Create(
            Guid id,
            Guid customerId,
            Guid targetTenantId,
            string codeHash,
            IReadOnlyCollection<Guid> credentialIds,
            DateTime createdAtUtc,
            int ttlMinutes,
            string consentEvidenceReference)
        {
            if (id == Guid.Empty)
                throw new ArgumentException("Presentation Id cannot be empty.", nameof(id));
            if (customerId == Guid.Empty)
                throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
            if (targetTenantId == Guid.Empty)
                throw new ArgumentException("TargetTenantId cannot be empty.", nameof(targetTenantId));
            ArgumentException.ThrowIfNullOrWhiteSpace(codeHash);
            var trimmedHash = codeHash.Trim();
            if (trimmedHash.StartsWith("VPC-", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("CodeHash must be a SHA256 hash, never a raw presentation code.", nameof(codeHash));
            if (trimmedHash.Length < 32 || trimmedHash.Length > 128)
                throw new ArgumentException("CodeHash length is invalid.", nameof(codeHash));

            ArgumentNullException.ThrowIfNull(credentialIds);
            var distinctIds = credentialIds.Where(g => g != Guid.Empty).Distinct().ToList();
            if (distinctIds.Count == 0 || distinctIds.Count != credentialIds.Count)
                throw new ArgumentException("CredentialIds must be non-empty and contain valid unique GUIDs.", nameof(credentialIds));
            if (distinctIds.Count > MaxCredentialCount)
                throw new ArgumentException($"At most {MaxCredentialCount} credentials may be presented at once.", nameof(credentialIds));

            if (ttlMinutes < MinTtlMinutes || ttlMinutes > MaxTtlMinutes)
                throw new ArgumentOutOfRangeException(nameof(ttlMinutes), $"TTL must be between {MinTtlMinutes} and {MaxTtlMinutes} minutes.");

            ArgumentException.ThrowIfNullOrWhiteSpace(consentEvidenceReference);
            if (consentEvidenceReference.Trim().Length > 100)
                throw new ArgumentException("ConsentEvidenceReference must be at most 100 characters.", nameof(consentEvidenceReference));

            var idsJson = System.Text.Json.JsonSerializer.Serialize(distinctIds);
            if (idsJson.Length > 2000)
                throw new ArgumentException("CredentialIdsJson exceeds 2000 characters.", nameof(credentialIds));

            var createdUtc = createdAtUtc.Kind == DateTimeKind.Utc ? createdAtUtc : createdAtUtc.ToUniversalTime();
            var key = new CredentialPresentationId(id);
            var entity = new CredentialPresentation
            {
                Id = key.Value,
                CredentialPresentationId = key,
                CustomerId = customerId,
                TargetTenantId = targetTenantId,
                CodeHash = trimmedHash,
                CredentialIdsJson = idsJson,
                Status = CredentialPresentationStatus.Active,
                ExpiresAt = createdUtc.AddMinutes(ttlMinutes),
                ConsentEvidenceReference = consentEvidenceReference.Trim()
            };
            entity.SetTenantId(new TenantId(PlatformIds.PlatformTenant));
            return entity;
        }

        public IReadOnlyList<Guid> GetCredentialIds()
            => System.Text.Json.JsonSerializer.Deserialize<List<Guid>>(CredentialIdsJson) ?? new List<Guid>();

        public void Consume(Guid staffUserId, DateTime consumedAtUtc)
        {
            if (staffUserId == Guid.Empty)
                throw new ArgumentException("StaffUserId cannot be empty.", nameof(staffUserId));
            if (Status != CredentialPresentationStatus.Active)
                throw new InvalidOperationException($"Cannot consume presentation in status {Status}.");
            var utc = consumedAtUtc.Kind == DateTimeKind.Utc ? consumedAtUtc : consumedAtUtc.ToUniversalTime();
            if (ExpiresAt <= utc)
                throw new InvalidOperationException("Presentation has expired.");

            Status = CredentialPresentationStatus.Consumed;
            ConsumedAt = utc;
            ConsumedByUserId = staffUserId;
            UpdateAudit();
        }

        public void Revoke(DateTime utcNow)
        {
            if (Status != CredentialPresentationStatus.Active)
                throw new InvalidOperationException($"Cannot revoke presentation in status {Status}.");

            Status = CredentialPresentationStatus.Revoked;
            UpdateAudit();
        }

        public void MarkExpired()
        {
            if (Status != CredentialPresentationStatus.Active)
                throw new InvalidOperationException($"Cannot expire presentation in status {Status}.");

            Status = CredentialPresentationStatus.Expired;
            UpdateAudit();
        }
    }
}
