using VanAn.Shared.Domain.Aggregates.ComplianceAggregate;

namespace VanAn.CoreHub.Services.Compliance;

/// <summary>
/// A2 (task_p1_invoice_obligation): obligation layer — map dòng tiền → chứng từ bắt buộc.
/// v1 = warn-not-block: chỉ báo Missing/Unknown trên checklist, không chặn giao dịch.
/// </summary>
public interface IInvoiceObligationService
{
    /// <summary>Evaluate nghĩa vụ chứng từ cho 1 cặp (flow, tenant-seller, buyer) tại thời điểm.</summary>
    Task<ObligationEvaluation> EvaluateAsync(
        ObligationFlow flow, Guid tenantId, PartyKind buyer, DateTime at, CancellationToken ct = default);

    /// <summary>Checklist chứng từ theo kỳ — gom tất cả nguồn dòng tiền của tenant.</summary>
    Task<List<ComplianceChecklistItem>> GetChecklistAsync(
        Guid tenantId, DateTime from, DateTime to, CancellationToken ct = default);
}

/// <summary>1 dòng checklist: 1 chứng từ bắt buộc trên 1 nghiệp vụ nguồn.</summary>
public sealed record ComplianceChecklistItem(
    ObligationFlow Flow,
    RequiredDocKind DocKind,
    ObligationStatus Status,
    Guid SourceId,
    string SourceLabel,
    PartyKind Issuer,
    PartyKind Recipient,
    string LegalRef,
    decimal? Amount);
