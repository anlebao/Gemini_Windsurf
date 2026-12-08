using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate
{
    /// <summary>
    /// Cooperative Economic Engine CE-2.2 (2026-12-21): Quỹ chung của HTX (singleton per HTX).
    /// Luật HTX 2023: Đ84 (nguồn hình thành) + Đ87 (sổ theo dõi quỹ theo nguồn) +
    /// Đ101 (định đoạt tài sản khi giải thể/chia tách).
    ///
    /// Data Integrity Contract:
    /// - MỘT fund per HTX (service get-or-create; EF unique index TenantId).
    /// - Balance DERIVED = SUM(entries.Amount) — không cột số dư, không phải ví.
    /// - TÁCH BIỆT khỏi platform wallet (WalletTransaction/CommunityFund=8 là Reseller — CẤM reuse).
    /// - DissolutionDisposition = metadata Đ101 (phương án xử lý khi giải thể) — optional.
    /// </summary>
    public class HtxCommonFund : BaseEntity
    {
        private readonly List<FundEntry> _entries = new();

        /// <summary>Sổ quỹ append-only — không mutator, mọi thay đổi là entry mới.</summary>
        public IReadOnlyList<FundEntry> Entries => _entries.AsReadOnly();

        /// <summary>Phương án định đoạt quỹ khi giải thể/chia tách/hợp nhất (Đ101) — nullable.</summary>
        public string? DissolutionDisposition { get; private set; }

        /// <summary>Số dư hiện tại — derived từ entries đã load (service query SUM khi cần).</summary>
        public decimal Balance => _entries.Sum(e => e.Amount);

        // EF Core requires parameterless constructor
        private HtxCommonFund() { }

        /// <summary>Tạo fund cho HTX. TenantId = HTX chủ quản.</summary>
        public static HtxCommonFund Create(TenantId htxTenantId)
        {
            var fund = new HtxCommonFund();
            fund.SetTenantId(htxTenantId);
            return fund;
        }

        /// <summary>
        /// Ghi 1 entry quỹ. Amount SIGNED: nguồn hình thành (Internal/External/AssetTransfer/Donation)
        /// phải &gt; 0; Usage phải &lt; 0. Period = kỳ kế toán dạng chuỗi ("2026-Q4").
        /// </summary>
        public FundEntry AddEntry(string period, FundEntrySource source, decimal amount,
            string? basis, string? documentRef, Guid recordedByUserId)
        {
            if (string.IsNullOrWhiteSpace(period))
                throw new ArgumentException("Period is required.", nameof(period));
            if (amount == 0)
                throw new ArgumentException("Amount cannot be zero.", nameof(amount));
            if (source == FundEntrySource.Usage ? amount > 0 : amount < 0)
                throw new ArgumentException(
                    source == FundEntrySource.Usage
                        ? "Usage entry must be negative (outflow)."
                        : "Inflow entry must be positive.", nameof(amount));
            if (recordedByUserId == Guid.Empty)
                throw new ArgumentException("RecordedByUserId cannot be empty.", nameof(recordedByUserId));

            var entry = new FundEntry(Id, period.Trim(), source, amount,
                string.IsNullOrWhiteSpace(basis) ? null : basis.Trim(),
                docRef: string.IsNullOrWhiteSpace(documentRef) ? null : documentRef.Trim(),
                recordedByUserId, TenantId);
            _entries.Add(entry);
            return entry;
        }

        /// <summary>Ghi phương án định đoạt quỹ khi giải thể (Đ101).</summary>
        public void SetDissolutionDisposition(string disposition)
        {
            if (string.IsNullOrWhiteSpace(disposition))
                throw new ArgumentException("Disposition is required.", nameof(disposition));
            DissolutionDisposition = disposition.Trim();
        }
    }

    /// <summary>
    /// Bút toán quỹ append-only (Đ87.1: sổ theo nguồn hình thành).
    /// Amount SIGNED: + trích vào, − chi ra. Basis = căn cứ (NQ/Điều lệ), DocumentRef = chứng từ.
    /// KHÔNG custodial — chỉ ghi sổ, tiền chạy ngoài hệ thống.
    /// </summary>
    public class FundEntry : BaseEntity
    {
        /// <summary>FK HtxCommonFunds.Id (Restrict).</summary>
        public Guid FundId { get; private set; }

        /// <summary>Kỳ kế toán dạng chuỗi — "2026-Q4", "2026".</summary>
        public string Period { get; private set; } = string.Empty;

        public FundEntrySource Source { get; private set; }

        /// <summary>Số tiền SIGNED (VNĐ): + vào, − ra.</summary>
        public decimal Amount { get; private set; }

        /// <summary>Căn cứ trích/chi — NQ số, điều Điều lệ, quyết định.</summary>
        public string? Basis { get; private set; }

        /// <summary>Số chứng từ — biên lai, phiếu chi, BL ngân hàng.</summary>
        public string? DocumentRef { get; private set; }

        /// <summary>User (SystemAdmin/HTX officer) ghi bút toán — audit.</summary>
        public Guid RecordedByUserId { get; private set; }

        // EF Core requires parameterless constructor
        private FundEntry() { }

        /// <summary>Chỉ <see cref="HtxCommonFund.AddEntry"/> tạo được — append-only qua aggregate root.</summary>
        internal FundEntry(Guid fundId, string period, FundEntrySource source, decimal amount,
            string? basis, string? docRef, Guid recordedByUserId, TenantId tenantId)
        {
            FundId = fundId;
            Period = period;
            Source = source;
            Amount = amount;
            Basis = basis;
            DocumentRef = docRef;
            RecordedByUserId = recordedByUserId;
            SetTenantId(tenantId);
        }
    }
}
