using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Orchestration;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.ComplianceAggregate;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using VanAn.Shared.Domain.Aggregates.WalletAggregate;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Services.Compliance;

/// <summary>
/// A2: gom nguồn dòng tiền (Orders, WithdrawalRequests, Distribution details) →
/// checklist chứng từ bắt buộc per <see cref="InvoiceObligationMatrix"/>.
/// Tenant HKD cần revenue group qua <see cref="IHKDRevenueClassificationService"/> —
/// thiếu/thất bại → status Unknown (không đoán).
/// </summary>
public sealed class InvoiceObligationService(
    VanAnDbContext db,
    IHKDRevenueClassificationService? hkdClassification,
    ILogger<InvoiceObligationService> logger) : IInvoiceObligationService
{
    public async Task<ObligationEvaluation> EvaluateAsync(
        ObligationFlow flow, Guid tenantId, PartyKind buyer, DateTime at, CancellationToken ct = default)
    {
        var tenant = await db.Tenants.IgnoreQueryFilters().FirstOrDefaultAsync(
            t => t.Id == new TenantId(tenantId), ct)
            ?? throw new InvalidOperationException($"Tenant {tenantId} not found.");
        var group = await ResolveHkdGroupAsync(tenant, at, ct);
        return InvoiceObligationMatrix.Resolve(flow, SellerKind(tenant), buyer, group, at);
    }

    public async Task<List<ComplianceChecklistItem>> GetChecklistAsync(
        Guid tenantId, DateTime from, DateTime to, CancellationToken ct = default)
    {
        var tenant = await db.Tenants.IgnoreQueryFilters().FirstOrDefaultAsync(
            t => t.Id == new TenantId(tenantId), ct)
            ?? throw new InvalidOperationException($"Tenant {tenantId} not found.");
        var tid = new TenantId(tenantId);
        var seller = SellerKind(tenant);
        var group = await ResolveHkdGroupAsync(tenant, from, ct);
        var items = new List<ComplianceChecklistItem>();

        // ── Nguồn 1: Orders → HĐGTGT ──
        var orders = await db.Orders.IgnoreQueryFilters()
            .Where(o => o.TenantId == tid && o.OrderDate >= from && o.OrderDate <= to)
            .Select(o => new { o.Id, o.OrderDate, o.TotalAmount })
            .ToListAsync(ct);
        var approvedInvoices = (await db.ElectronicInvoices.IgnoreQueryFilters()
            .Where(i => i.TenantId == tid && i.Status == InvoiceStatus.TaxApproved)
            .Select(i => i.OrderId.Value)
            .ToListAsync(ct))
            .ToHashSet();
        foreach (var o in orders)
        {
            var eval = InvoiceObligationMatrix.Resolve(
                ObligationFlow.OrderSale, seller, PartyKind.Individual, group, o.OrderDate);
            var status = eval.NeedsHkdGroup ? ObligationStatus.Unknown
                : eval.DocKind == RequiredDocKind.None ? ObligationStatus.NotRequired
                : approvedInvoices.Contains(o.Id) ? ObligationStatus.Present
                : ObligationStatus.Missing;
            items.Add(new ComplianceChecklistItem(
                ObligationFlow.OrderSale, eval.DocKind, status, o.Id,
                $"Đơn {o.Id.ToString()[..8]}", eval.Issuer, eval.Recipient,
                eval.LegalRef, o.TotalAmount));
        }

        // ── Nguồn 2: WithdrawalRequests Paid → phiếu chi + chứng từ TNCN ──
        var paid = await db.WithdrawalRequests.IgnoreQueryFilters()
            .Where(w => w.TenantId == tid && w.Status == WithdrawalStatus.Paid
                && w.ProcessedAt >= from && w.ProcessedAt <= to)
            .ToListAsync(ct);
        var withdrawalIds = paid.Select(w => w.Id).ToHashSet();
        var withholdings = (await db.TncnWithholdings.IgnoreQueryFilters()
            .Where(t => t.TenantId == tid)
            .Select(t => t.WithdrawalRequestId)
            .ToListAsync(ct))
            .Where(withdrawalIds.Contains).ToHashSet();
        foreach (var w in paid)
        {
            var eval = InvoiceObligationMatrix.Resolve(
                ObligationFlow.WithdrawalPayout, PartyKind.Platform, PartyKind.Individual,
                null, w.ProcessedAt ?? w.RequestedAt);
            items.Add(new ComplianceChecklistItem(
                ObligationFlow.WithdrawalPayout, eval.DocKind,
                ObligationStatus.Missing, // v1: chưa link phiếu chi nào tới withdrawal
                w.Id, $"Rút ví {w.Amount:N0}đ", eval.Issuer, eval.Recipient,
                eval.LegalRef, w.Amount));
            if (withholdings.Contains(w.Id))
            {
                items.Add(new ComplianceChecklistItem(
                    ObligationFlow.WithdrawalPayout, RequiredDocKind.WithholdingCertificate,
                    ObligationStatus.Present, w.Id, $"Khấu trừ TNCN {w.Amount:N0}đ",
                    PartyKind.Platform, PartyKind.Individual, "TT 111/2013 Đ25", w.Amount));
            }
        }

        // ── Nguồn 3: Distribution runs Paid → phiếu chi + NQ + chứng từ TNCN per detail ──
        var runs = await db.CoopDistributionRuns.IgnoreQueryFilters()
            .Include(r => r.Details)
            .Where(r => r.TenantId == tid && r.Status == CoopDistributionRunStatus.Paid
                && r.PaidAt >= from && r.PaidAt <= to)
            .ToListAsync(ct);
        foreach (var run in runs)
        {
            var eval = InvoiceObligationMatrix.Resolve(
                ObligationFlow.PatronageDistribution, seller, PartyKind.Individual,
                null, run.PaidAt ?? DateTime.UtcNow);
            foreach (var d in run.Details)
            {
                // Nghị quyết ĐHĐT — gốc pháp lý, luôn Present vì run chỉ gen từ resolution Approved
                items.Add(new ComplianceChecklistItem(
                    ObligationFlow.PatronageDistribution, RequiredDocKind.Resolution,
                    ObligationStatus.Present, run.ResolutionId,
                    $"NQ ĐHĐT kỳ {run.Period}", PartyKind.Cooperative, PartyKind.Cooperative,
                    "Luật HTX 2023 Đ86", null));
                items.Add(new ComplianceChecklistItem(
                    ObligationFlow.PatronageDistribution, eval.DocKind,
                    run.PayoutJournalEntryId is not null ? ObligationStatus.Present : ObligationStatus.Missing,
                    d.Id, $"Phiếu chi {run.PayoutVoucherNumber ?? "?"} → {d.MemberNumber}",
                    eval.Issuer, eval.Recipient, eval.LegalRef, d.TotalAmount));
                if (d.WithheldAmount > 0)
                {
                    items.Add(new ComplianceChecklistItem(
                        ObligationFlow.PatronageDistribution, RequiredDocKind.WithholdingCertificate,
                        ObligationStatus.Present, d.Id, $"Khấu trừ TNCN {d.WithheldAmount:N0}đ",
                        PartyKind.Cooperative, PartyKind.Individual, "TT 111/2013 Đ25", d.WithheldAmount));
                }
            }
        }

        logger.LogInformation("A2 checklist tenant {TenantId}: {Count} items ({Missing} missing, {Unknown} unknown)",
            tenantId, items.Count,
            items.Count(i => i.Status == ObligationStatus.Missing),
            items.Count(i => i.Status == ObligationStatus.Unknown));
        return items;
    }

    private static PartyKind SellerKind(TenantEntity tenant) => tenant.Type switch
    {
        TenantType.HKD => PartyKind.HouseholdBusiness,
        TenantType.HTX => PartyKind.Cooperative,
        _ => PartyKind.Enterprise
    };

    private async Task<HKDRevenueGroup?> ResolveHkdGroupAsync(
        TenantEntity tenant, DateTime at, CancellationToken ct)
    {
        if (tenant.Type != TenantType.HKD || hkdClassification is null)
            return null;
        try
        {
            return await hkdClassification.CalculateRevenueGroupAsync(
                tenant.Id, AccountingPeriod.FromDateTime(at), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "A2: không phân nhóm được HKD {TenantId} → Unknown", tenant.Id);
            return null;
        }
    }
}
