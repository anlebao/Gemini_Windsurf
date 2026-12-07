using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate
{
    /// <summary>
    /// Cooperative Economic Engine CE-1.1 (2026-12-20): Sổ vốn góp append-only của HTX.
    /// Luật HTX 2023: Đ74 (vốn góp, cam kết, hạn góp) + Đ75 (giấy chứng nhận phần vốn góp).
    ///
    /// Data Integrity Contract:
    /// - APPEND-ONLY: không mutator, không xóa — mọi thay đổi là entry mới (đối chiếu/sửa = Adjustment).
    /// - Amount SIGNED: Contribution > 0, Return < 0 (factory đảo dấu), Adjustment signed tự do ≠ 0.
    ///   V_i(member, atDate) = SUM(Amount) WHERE EffectiveAt &lt;= atDate — point-in-time capital.
    /// - EffectiveAt = ngày hiệu lực kinh tế (có thể khác RecordedAt/CreatedAt audit).
    /// - CertificateRef = số/ký hiệu giấy chứng nhận phần vốn góp (Đ75) — evidence tham chiếu ngoài.
    /// - MemberId = FK Members.Id (PK thật — Restrict). TenantId (BaseEntity) = HTX chủ quản.
    /// - KHÔNG custodial: hệ thống chỉ ghi sổ — tiền chạy ngoài (bank/cash), khớp SRS §23.
    /// </summary>
    public class CoopCapitalEntry : BaseEntity
    {
        /// <summary>FK Members.Id — thành viên góp/hoàn vốn.</summary>
        public Guid MemberId { get; private set; }

        public CoopCapitalEntryKind Kind { get; private set; }

        /// <summary>Số tiền/giá trị SIGNED (VNĐ): + vào, − ra.</summary>
        public decimal Amount { get; private set; }

        /// <summary>Loại tài sản góp (Đ75) — mặc định Cash.</summary>
        public CoopAssetType AssetType { get; private set; } = CoopAssetType.Cash;

        /// <summary>Ngày hiệu lực kinh tế của bút toán (dùng cho point-in-time lookup).</summary>
        public DateTime EffectiveAt { get; private set; }

        /// <summary>Số/ký hiệu giấy chứng nhận phần vốn góp (Đ75) — nullable.</summary>
        public string? CertificateRef { get; private set; }

        public string? Note { get; private set; }

        /// <summary>User (SystemAdmin/HTX officer) ghi bút toán — audit.</summary>
        public Guid RecordedByUserId { get; private set; }

        // EF Core requires parameterless constructor
        private CoopCapitalEntry() { }

        /// <summary>
        /// Ghi 1 bút toán vốn góp. Amount truyền DƯƠNG cho Contribution/Return (factory đảo dấu Return);
        /// Adjustment truyền signed ≠ 0. Guards: memberId/recordedBy != Empty, effectiveAt hợp lệ.
        /// </summary>
        public static CoopCapitalEntry Record(
            TenantId htxTenantId,
            Guid memberId,
            CoopCapitalEntryKind kind,
            decimal amount,
            CoopAssetType assetType,
            DateTime effectiveAt,
            Guid recordedByUserId,
            string? certificateRef = null,
            string? note = null)
        {
            if (memberId == Guid.Empty)
                throw new ArgumentException("MemberId cannot be empty.", nameof(memberId));
            if (recordedByUserId == Guid.Empty)
                throw new ArgumentException("RecordedByUserId cannot be empty.", nameof(recordedByUserId));
            if (effectiveAt == default)
                throw new ArgumentException("EffectiveAt is required.", nameof(effectiveAt));

            decimal signedAmount;
            switch (kind)
            {
                case CoopCapitalEntryKind.Contribution:
                    if (amount <= 0)
                        throw new ArgumentException("Contribution amount must be > 0.", nameof(amount));
                    signedAmount = amount;
                    break;
                case CoopCapitalEntryKind.Return:
                    if (amount <= 0)
                        throw new ArgumentException("Return amount must be > 0 (factory stores negative).", nameof(amount));
                    signedAmount = -amount;
                    break;
                case CoopCapitalEntryKind.Adjustment:
                    if (amount == 0)
                        throw new ArgumentException("Adjustment amount cannot be zero.", nameof(amount));
                    signedAmount = amount;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown capital entry kind.");
            }

            var entry = new CoopCapitalEntry
            {
                MemberId = memberId,
                Kind = kind,
                Amount = signedAmount,
                AssetType = assetType,
                EffectiveAt = effectiveAt,
                CertificateRef = string.IsNullOrWhiteSpace(certificateRef) ? null : certificateRef.Trim(),
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                RecordedByUserId = recordedByUserId
            };
            entry.SetTenantId(htxTenantId);
            return entry;
        }
    }
}
