using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;

namespace VanAn.CoreHub.Services.Privacy;

/// <summary>
/// PR1C §6.2: typed legal-retention classification for erasure requests.
/// Output is typed — never free-form strings decided ad hoc by callers.
/// </summary>
public interface IPrivacyErasurePlanner
{
    Task<PrivacyErasurePlan> PlanAsync(Guid customerId, CancellationToken ct);
}

/// <summary>Phase-1 classification result for one customer.</summary>
public sealed record PrivacyErasurePlan(
    /// <summary>True when legal-hold business records exist → identifiers must NOT be pseudonymized.</summary>
    bool HasLegalHold,
    /// <summary>Category keys blocking full erasure (e.g. "orders_accounting_invoices").</summary>
    IReadOnlyList<string> LegalHoldCategories,
    /// <summary>Human-readable summary written to PrivacyRequest.LegalHoldSummary (encrypted column).</summary>
    string? LegalHoldSummary);

/// <summary>
/// PR1C §6.2 matrix — Phase 1: any Order (and the accounting/invoice/payment evidence that
/// hangs off it transitively) blocks pseudonymization of direct identifiers. The consent
/// ledger, DataAccessAudit and PrivacyRequest rows are legal evidence that is retained
/// regardless — they never block pseudonymization and are never deleted by erasure.
/// </summary>
public class PrivacyErasurePlanner(IVanAnDbContext context) : IPrivacyErasurePlanner
{
    public const string OrdersAccountingInvoicesKey = "orders_accounting_invoices";

    public async Task<PrivacyErasurePlan> PlanAsync(Guid customerId, CancellationToken ct)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));

        // PLATFORM-LEVEL: legal-hold classification scans across tenants by definition.
        var hasOrders = await context.Orders
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(o => o.CustomerId == customerId, ct);

        if (!hasOrders)
        {
            return new PrivacyErasurePlan(false, Array.Empty<string>(), null);
        }

        var categories = new[] { OrdersAccountingInvoicesKey };
        return new PrivacyErasurePlan(
            true,
            categories,
            "Dữ liệu giữ theo nghĩa vụ pháp lý/kế toán: đơn hàng, bút toán kế toán, hóa đơn và chứng từ thanh toán liên quan (orders_accounting_invoices).");
    }
}
