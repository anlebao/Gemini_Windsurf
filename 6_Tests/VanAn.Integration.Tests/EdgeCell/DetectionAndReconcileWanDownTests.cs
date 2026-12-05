using FluentAssertions;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Integration.Tests.EdgeCell;

public sealed class DetectionAndReconcileWanDownTests
{
    private static readonly TenantId Tenant = new(Guid.Parse("e1ce0005-0000-0000-0000-000000000005"));

    [Fact]
    [Trait("Category", EdgeCellWanDownContracts.Category)]
    public void T5_DetectorJob_FindsOrderWithoutAccountingEntry_RequeuesAndAlerts()
    {
        // Divergence fixture descriptor: a paid order exists locally, while the corresponding
        // accounting entry/posting status is absent centrally. S1 must make the detector
        // consume this class of fixture; S0 only needs the production seam to be absent/red.
        Guid divergentOrderId = Guid.NewGuid();
        string expectedAlertPayloadFragment = divergentOrderId.ToString();
        expectedAlertPayloadFragment.Should().NotBeEmpty();

        Type? detectorContract = EdgeCellWanDownContracts.FindCoreHubType(
            EdgeCellWanDownContracts.AccountingDivergenceDetectorContract);

        List<string> missing = [];
        if (detectorContract is null)
        {
            missing.Add($"'{EdgeCellWanDownContracts.AccountingDivergenceDetectorContract}' production contract");
        }
        else
        {
            if (!detectorContract.GetMethods().Any(m =>
                    m.Name.Contains("Detect", StringComparison.OrdinalIgnoreCase) &&
                    typeof(Task).IsAssignableFrom(m.ReturnType)))
            {
                missing.Add("async detection method");
            }

            bool hasImplementation = typeof(OrderService).Assembly.GetTypes().Any(t =>
                detectorContract.IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract);
            if (!hasImplementation)
            {
                missing.Add("detector implementation registered as production infrastructure");
            }
        }

        missing.Should().BeEmpty(
            "S1/T5 requires the detector to find orders without accounting entries, requeue posting intent, and emit an alert such as '" +
            EdgeCellWanDownContracts.AccountingDivergenceAlertEvent + "'");
    }

    [Fact]
    [Trait("Category", EdgeCellWanDownContracts.Category)]
    public void T6_PerCellDailyReconcile_ComparesOrderAndEntryCountSum_AndReportsMismatch()
    {
        List<string> missing = [];

        if (typeof(TenantEntity).GetProperty("CellId") is null)
        {
            missing.Add("Tenant.CellId (blocked pending Gate 5/D-6)");
        }

        if (typeof(ShopInstance).GetProperty("CellId") is null)
        {
            missing.Add("ShopInstance.CellId (blocked pending Gate 5/D-6)");
        }

        Type? reconcileContract = EdgeCellWanDownContracts.FindCoreHubType(
            EdgeCellWanDownContracts.PerCellAccountingReconcileContract);
        if (reconcileContract is null)
        {
            missing.Add($"'{EdgeCellWanDownContracts.PerCellAccountingReconcileContract}' production contract");
        }
        else if (!reconcileContract.GetMethods().Any(m =>
                     typeof(Task).IsAssignableFrom(m.ReturnType) &&
                     m.GetParameters().Any(p =>
                         p.Name?.Contains("cell", StringComparison.OrdinalIgnoreCase) == true ||
                         p.ParameterType.Name.Contains("Cell", StringComparison.OrdinalIgnoreCase))))
        {
            missing.Add("reconcile method with explicit per-cell scope");
        }

        if (EdgeCellWanDownContracts.FindCoreHubType(EdgeCellWanDownContracts.PerCellAccountingReconcileReportContract) is null)
        {
            missing.Add($"'{EdgeCellWanDownContracts.PerCellAccountingReconcileReportContract}' mismatch report contract");
        }

        missing.Should().BeEmpty(
            "S1/T6 requires daily per-cell reconciliation of order count/sum versus accounting entry count/sum, plus an explicit mismatch report. " +
            "The CellId portions intentionally expose the open Gate 5/D-6 decision; S0 must not implement them.");
    }
}
