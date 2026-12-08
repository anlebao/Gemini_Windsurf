using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.WalletAggregate
{
    /// <summary>
    /// TncnWithholding — sổ khấu trừ thuế TNCN tại nguồn (A1, TT 111/2013 sửa TT 92/2015).
    /// Append-only liability record: khi chi trả cá nhân ≥ threshold, phần khấu trừ ghi ở đây
    /// — KHÔNG phải WalletTransaction của owner (ví trừ gross, owner nhận net, phần withheld
    /// là nghĩa vụ của bên chi trả với ngân sách).
    /// Invariant: GrossAmount = NetAmount + WithheldAmount. Idempotent per WithdrawalRequestId.
    /// </summary>
    public class TncnWithholding : BaseEntity, IMustHaveTenant
    {
        public Guid WithdrawalRequestId { get; protected set; }
        public Guid PayeeCustomerId { get; protected set; }
        public decimal GrossAmount { get; protected set; }
        public decimal WithheldAmount { get; protected set; }
        public decimal NetAmount { get; protected set; }
        public decimal Rate { get; protected set; }

        protected TncnWithholding() { }

        public TncnWithholding(TenantId tenantId, Guid withdrawalRequestId, Guid payeeCustomerId,
            decimal grossAmount, decimal withheldAmount, decimal netAmount, decimal rate)
            : base(tenantId)
        {
            if (withdrawalRequestId == Guid.Empty)
                throw new ArgumentException("WithdrawalRequestId cannot be empty", nameof(withdrawalRequestId));
            if (payeeCustomerId == Guid.Empty)
                throw new ArgumentException("PayeeCustomerId cannot be empty", nameof(payeeCustomerId));
            if (grossAmount <= 0)
                throw new ArgumentOutOfRangeException(nameof(grossAmount), "Gross must be positive");
            if (withheldAmount <= 0)
                throw new ArgumentOutOfRangeException(nameof(withheldAmount), "Withheld must be positive — no entry for zero withholding");
            if (rate <= 0 || rate > 1)
                throw new ArgumentOutOfRangeException(nameof(rate), "Rate must be in (0, 1]");
            if (grossAmount != netAmount + withheldAmount)
                throw new ArgumentException("Ledger invariant violated: gross = net + withheld", nameof(netAmount));

            WithdrawalRequestId = withdrawalRequestId;
            PayeeCustomerId = payeeCustomerId;
            GrossAmount = grossAmount;
            WithheldAmount = withheldAmount;
            NetAmount = netAmount;
            Rate = rate;
        }
    }
}
