using VanAn.CoreHub.Services;

namespace VanAn.Integration.Tests.EdgeCell;

[CollectionDefinition(Name)]
public sealed class EdgeCellWanDownCollection : ICollectionFixture<EdgeCellAccountingWanFixture>
{
    public const string Name = "EdgeCellWanDown";
}

/// <summary>
/// S0 proposed test contracts. These names intentionally describe the behavior that
/// S1 must implement; they are not production code and do not change the domain model.
/// </summary>
internal static class EdgeCellWanDownContracts
{
    public const string Category = EdgeCellAccountingWanFixture.Category;

    public const string AccountingPostingRequestedEvent = "AccountingPostingRequested";
    public const string VoucherNumberingRequestedEvent = "VoucherNumberingRequested";
    public const string InvoiceObligationQueuedEvent = "InvoiceObligationQueued";
    public const string AccountingDivergenceAlertEvent = "AccountingDivergenceAlert";

    public const string VoucherNumberingQueueProcessorContract = "IVoucherNumberingQueueProcessor";
    public const string InvoiceObligationProcessorContract = "IInvoiceObligationQueueProcessor";
    public const string AccountingDivergenceDetectorContract = "IAccountingDivergenceDetector";
    public const string PerCellAccountingReconcileContract = "IPerCellAccountingReconcileService";
    public const string PerCellAccountingReconcileReportContract = "CellAccountingReconcileReport";

    public static Type? FindCoreHubType(string typeName)
    {
        return typeof(OrderService).Assembly.GetTypes()
            .FirstOrDefault(t => t.Name == typeName || t.FullName == typeName);
    }

    public static string MissingContractMessage(string requirement, string contract)
    {
        return $"{requirement} requires production contract '{contract}'. " +
               "S0 expects this test to be RED until S1 implements the seam; " +
               "then this probe must be upgraded into a full behavioral assertion before claiming green.";
    }
}
