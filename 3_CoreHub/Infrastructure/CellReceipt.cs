namespace VanAn.CoreHub.Infrastructure
{
    /// <summary>
    /// PA-10 (edge cell write-path): central mirror of a cell-issued local receipt.
    /// When a cell POS confirms payment it assigns "RC-&lt;cellcode&gt;-&lt;seq&gt;" locally
    /// (gap-free, allocated inside the same transaction as the order update). The number
    /// rides the OrderPaymentStatusChanged/Confirmed sync event; the central ingest upserts
    /// one row per receipt here so reconcile can map receipt ↔ central accounting voucher.
    /// Not a business entity — pure sync/reconcile infrastructure.
    /// </summary>
    public sealed class CellReceipt
    {
        public Guid Id { get; set; }
        public Guid TenantId { get; set; }
        public Guid OrderId { get; set; }
        /// <summary>Cell code that issued the receipt (e.g. "drill-610143").</summary>
        public string CellCode { get; set; } = string.Empty;
        /// <summary>Local receipt number — unique per cell (e.g. "RC-drill-610143-000042").</summary>
        public string LocalReceiptNumber { get; set; } = string.Empty;
        public DateTime IssuedAt { get; set; }

        /// <summary>Linked central accounting entry (revenue leg) — filled by reconcile.</summary>
        public Guid? AccountingEntryId { get; set; }
        /// <summary>Voucher number of the linked entry, when the entry carries one.</summary>
        public string? VoucherNumber { get; set; }
        public DateTime? LinkedAt { get; set; }

        /// <summary>First time this receipt was observed by central ingest.</summary>
        public DateTime ReceivedAt { get; set; }
    }

    /// <summary>
    /// PA-10: per-cell monotonic receipt counter, persisted in the cell's ShopERP SQLite.
    /// The increment is staged on the same DbContext as the order update so the
    /// SaveChanges that commits "order paid" also commits "next seq consumed" —
    /// a rolled-back order write never consumes a number (gap-free, same invariant
    /// as VoucherNumberingQueueProcessor for central vouchers).
    /// </summary>
    public sealed class CellReceiptSequence
    {
        /// <summary>Cell code — the row key (one counter row per cell).</summary>
        public string CellCode { get; set; } = string.Empty;
        /// <summary>Next sequence value to hand out (starts at 1).</summary>
        public long NextValue { get; set; } = 1;
    }
}
