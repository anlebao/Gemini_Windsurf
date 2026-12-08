namespace VanAn.Shared.Domain.Aggregates.ComplianceAggregate;

/// <summary>
/// A2 (task_p1_invoice_obligation): flow giao dịch mà obligation layer áp ma trận chứng từ.
/// Mỗi flow = một loại dòng tiền hệ thống đang ghi ledger.
/// </summary>
public enum ObligationFlow
{
    /// <summary>Bán hàng POS/checkout — tenant là seller.</summary>
    OrderSale = 1,

    /// <summary>Chi hoa hồng cho CTV/thành viên qua ví (platform → cá nhân).</summary>
    CommissionPayout = 2,

    /// <summary>Phí SaaS platform thu từ tenant/HTX (platform → tổ chức).</summary>
    SaasFeeBilling = 3,

    /// <summary>Phân phối thặng dư HTX → thành viên (Đ86 Luật HTX 2023).</summary>
    PatronageDistribution = 4,

    /// <summary>Thưởng giới thiệu trả cho cá nhân.</summary>
    ReferralBonus = 5,

    /// <summary>Chi rút ví (payout) cho chủ ví cá nhân.</summary>
    WithdrawalPayout = 6
}

/// <summary>Loại chủ thể trong quan hệ chứng từ.</summary>
public enum PartyKind
{
    /// <summary>Wildcard — match mọi party trong rule.</summary>
    Any = 0,

    /// <summary>Hộ kinh doanh (TenantType.HKD).</summary>
    HouseholdBusiness = 1,

    /// <summary>Doanh nghiệp (SME/Large/SuperSmall).</summary>
    Enterprise = 2,

    /// <summary>Hợp tác xã (TenantType.HTX).</summary>
    Cooperative = 3,

    /// <summary>Cá nhân không MST (người mua lẻ, CTV cá nhân).</summary>
    Individual = 4,

    /// <summary>Vạn An / chủ sở hữu nền tảng.</summary>
    Platform = 5
}

/// <summary>Loại chứng từ nghĩa vụ.</summary>
public enum RequiredDocKind
{
    /// <summary>Không bắt buộc chứng từ điện tử cho giao dịch (vẫn ghi sổ).</summary>
    None = 0,

    /// <summary>Hóa đơn GTGT điện tử (NĐ 123/2020).</summary>
    VatInvoice = 1,

    /// <summary>Chứng từ khấu trừ TNCN (bên chi trả xuất cho người nhận).</summary>
    WithholdingCertificate = 2,

    /// <summary>Phiếu chi / chứng từ chi tiền.</summary>
    PaymentVoucher = 3,

    /// <summary>Nghị quyết ĐHĐT/biên bản (gốc pháp lý của phân phối).</summary>
    Resolution = 4
}

/// <summary>Trạng thái chứng từ trên checklist compliance.</summary>
public enum ObligationStatus
{
    /// <summary>Flow không bắt buộc chứng từ loại này.</summary>
    NotRequired = 0,

    /// <summary>Bắt buộc nhưng hệ thống chưa thấy chứng từ — cần xử lý.</summary>
    Missing = 1,

    /// <summary>Chứng từ đã có (e-invoice approved / voucher / nghị quyết).</summary>
    Present = 2,

    /// <summary>Không xác định được (vd HKD chưa phân nhóm doanh thu).</summary>
    Unknown = 3
}

/// <summary>
/// Kết quả resolve của <see cref="InvoiceObligationMatrix"/> — chứng từ bắt buộc
/// cho 1 cặp (flow, seller, buyer) tại thời điểm, kèm meta pháp lý + version rule.
/// </summary>
public sealed record ObligationEvaluation(
    RequiredDocKind DocKind,
    PartyKind Issuer,
    PartyKind Recipient,
    string LegalRef,
    string RuleVersion,
    DateTime EffectiveFrom,
    bool NeedsHkdGroup = false);

/// <summary>
/// A2: ma trận nghĩa vụ chứng từ — versioned theo EffectiveFrom (pattern BaseHKDBookTemplate:
/// luật thay đổi → thêm rule mới với EffectiveFrom sau, rule cũ giữ nguyên cho backfill lịch sử).
/// Pure static domain — không I/O; service tầng ngoài quyết định status Present/Missing.
///
/// v1 = "warn not block": checklist chỉ báo Missing/Unknown, không chặn giao dịch (Q2).
/// </summary>
public static class InvoiceObligationMatrix
{
    private sealed record Rule(
        ObligationFlow Flow,
        PartyKind Seller,
        PartyKind Buyer,
        HKDRevenueGroup? Group,
        RequiredDocKind Doc,
        string LegalRef,
        string Version,
        DateTime EffectiveFrom,
        bool RequiresHkdGroup = false);

    private static readonly DateTime V1 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static readonly Rule[] Rules =
    [
        // ── OrderSale: seller xuất HĐGTGT (NĐ 123/2020 Đ13) ──
        new(ObligationFlow.OrderSale, PartyKind.Enterprise, PartyKind.Any, null,
            RequiredDocKind.VatInvoice, "NĐ 123/2020/NĐ-CP Đ13", "v1-nd123", V1),
        new(ObligationFlow.OrderSale, PartyKind.Cooperative, PartyKind.Any, null,
            RequiredDocKind.VatInvoice, "NĐ 123/2020/NĐ-CP Đ13", "v1-nd123", V1),
        // HKD: phân nhóm doanh thu — Group1 (≤1B) không bắt buộc HĐ từng giao dịch,
        // Group2+ phải xuất HĐGTGT (TT 40/2021 + NQ 198/2025 ngưỡng mới)
        new(ObligationFlow.OrderSale, PartyKind.HouseholdBusiness, PartyKind.Any,
            HKDRevenueGroup.Group1, RequiredDocKind.None,
            "TT 40/2021 — HKD ≤1 tỷ không bắt buộc HĐGTGT từng GD", "v1-tt40", V1),
        new(ObligationFlow.OrderSale, PartyKind.HouseholdBusiness, PartyKind.Any,
            HKDRevenueGroup.Group2, RequiredDocKind.VatInvoice,
            "TT 40/2021 — HKD >1 tỷ kê khai HĐGTGT", "v1-tt40", V1),
        new(ObligationFlow.OrderSale, PartyKind.HouseholdBusiness, PartyKind.Any,
            HKDRevenueGroup.Group3, RequiredDocKind.VatInvoice,
            "TT 40/2021 — HKD >1 tỷ kê khai HĐGTGT", "v1-tt40", V1),
        new(ObligationFlow.OrderSale, PartyKind.HouseholdBusiness, PartyKind.Any,
            HKDRevenueGroup.Group4, RequiredDocKind.VatInvoice,
            "TT 40/2021 — HKD >1 tỷ kê khai HĐGTGT", "v1-tt40", V1),
        // HKD chưa phân nhóm → không đoán, đánh dấu cần xác định
        new(ObligationFlow.OrderSale, PartyKind.HouseholdBusiness, PartyKind.Any, null,
            RequiredDocKind.VatInvoice, "TT 40/2021 — cần phân nhóm doanh thu HKD", "v1-tt40", V1,
            RequiresHkdGroup: true),

        // ── CommissionPayout: platform chi → khấu trừ + chứng từ TNCN (A1) ──
        new(ObligationFlow.CommissionPayout, PartyKind.Platform, PartyKind.Individual, null,
            RequiredDocKind.WithholdingCertificate, "TT 111/2013 Đ25 — khấu trừ 10% ≥2tr", "v1-tt111", V1),
        new(ObligationFlow.CommissionPayout, PartyKind.Cooperative, PartyKind.Individual, null,
            RequiredDocKind.WithholdingCertificate, "TT 111/2013 Đ25 — khấu trừ 10% ≥2tr", "v1-tt111", V1),

        // ── SaasFeeBilling: platform xuất HĐGTGT cho tenant ──
        new(ObligationFlow.SaasFeeBilling, PartyKind.Platform, PartyKind.Any, null,
            RequiredDocKind.VatInvoice, "NĐ 123/2020/NĐ-CP Đ13", "v1-nd123", V1),

        // ── PatronageDistribution: HTX chi → phiếu chi (kèm NQ ĐHĐT — adjunct) ──
        new(ObligationFlow.PatronageDistribution, PartyKind.Cooperative, PartyKind.Individual, null,
            RequiredDocKind.PaymentVoucher, "Luật HTX 2023 Đ86 + Điều lệ HTX", "v1-htx86", V1),
        new(ObligationFlow.PatronageDistribution, PartyKind.Cooperative, PartyKind.Any, null,
            RequiredDocKind.PaymentVoucher, "Luật HTX 2023 Đ86 + Điều lệ HTX", "v1-htx86", V1),

        // ── ReferralBonus: platform chi thưởng → khấu trừ TNCN ──
        new(ObligationFlow.ReferralBonus, PartyKind.Platform, PartyKind.Individual, null,
            RequiredDocKind.WithholdingCertificate, "TT 111/2013 Đ25", "v1-tt111", V1),

        // ── WithdrawalPayout: platform chi → phiếu chi (+ chứng từ TNCN nếu đã khấu trừ) ──
        new(ObligationFlow.WithdrawalPayout, PartyKind.Platform, PartyKind.Individual, null,
            RequiredDocKind.PaymentVoucher, "Quy chế quản lý nội bộ + A1 TNCN hook", "v1-wallet", V1),
    ];

    /// <summary>
    /// Resolve chứng từ bắt buộc cho (flow, seller, buyer) tại <paramref name="at"/>.
    /// Chọn rule cụ thể nhất (seller/buyer/group match) rồi mới nhất ≤ at.
    /// Flow chưa map → trả DocKind=None, RuleVersion="unmapped" (không throw — v1 warn-only).
    /// </summary>
    public static ObligationEvaluation Resolve(
        ObligationFlow flow, PartyKind seller, PartyKind buyer,
        HKDRevenueGroup? hkdGroup, DateTime at)
    {
        var best = Rules
            .Where(r => r.Flow == flow
                && (r.Seller == seller || r.Seller == PartyKind.Any)
                && (r.Buyer == buyer || r.Buyer == PartyKind.Any)
                && (r.Group == null || r.Group == hkdGroup)
                && r.EffectiveFrom <= at)
            .OrderByDescending(r => r.Seller != PartyKind.Any)
            .ThenByDescending(r => r.Buyer != PartyKind.Any)
            .ThenByDescending(r => r.Group != null)
            .ThenByDescending(r => r.EffectiveFrom)
            .FirstOrDefault();

        if (best is null)
        {
            return new ObligationEvaluation(
                RequiredDocKind.None, seller, buyer,
                "chưa map flow — cần bổ sung rule", "unmapped", DateTime.MinValue);
        }

        return new ObligationEvaluation(
            best.Doc, best.Seller == PartyKind.Any ? seller : best.Seller,
            best.Buyer == PartyKind.Any ? buyer : best.Buyer,
            best.LegalRef, best.Version, best.EffectiveFrom,
            NeedsHkdGroup: best.RequiresHkdGroup && hkdGroup is null);
    }
}
