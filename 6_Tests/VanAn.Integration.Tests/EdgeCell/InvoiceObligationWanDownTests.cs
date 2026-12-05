using FluentAssertions;
using VanAn.Shared.Domain;

namespace VanAn.Integration.Tests.EdgeCell;

public sealed class InvoiceObligationWanDownTests
{
    [Fact]
    [Trait("Category", EdgeCellWanDownContracts.Category)]
    public void T4_InvoiceObligationOffline_RequiresIssuedAtSubmittedAtSplitAndOrderedSubmission()
    {
        List<string> missing = [];

        if (typeof(PendingInvoiceQueue).GetProperty("IssuedAt") is null)
        {
            missing.Add("PendingInvoiceQueue.IssuedAt (actual invoice obligation time)");
        }

        if (typeof(PendingInvoiceQueue).GetProperty("SubmittedAt") is null)
        {
            missing.Add("PendingInvoiceQueue.SubmittedAt (provider submission/posting time)");
        }

        Type? processorContract = EdgeCellWanDownContracts.FindCoreHubType(
            EdgeCellWanDownContracts.InvoiceObligationProcessorContract);
        if (processorContract is null)
        {
            missing.Add($"'{EdgeCellWanDownContracts.InvoiceObligationProcessorContract}' ordered offline submission processor contract");
        }
        else if (!processorContract.GetMethods().Any(m =>
                     m.Name.Contains("Process", StringComparison.Ordinal) &&
                     m.GetParameters().Any(p => p.ParameterType == typeof(CancellationToken))))
        {
            missing.Add("processor method accepting CancellationToken");
        }

        missing.Should().BeEmpty(
            "S1/T4 requires invoice obligations queued offline with IssuedAt preserved, SubmittedAt set only when posted, and submission in original obligation order");
    }
}
