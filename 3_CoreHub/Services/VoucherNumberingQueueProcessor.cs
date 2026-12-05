using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services.Journal;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services;

/// <summary>
/// Edge-Cell S1/T3 production seam: reconnect processor for durable VoucherNumberingRequested
/// intents. The compliance invariant is absolute — a voucher number may only be allocated
/// inside the same transaction that writes the central accounting entry, so a rolled-back
/// write never consumes a sequence number (gap-free) and an entry is never born numberless.
/// </summary>
public interface IVoucherNumberingQueueProcessor
{
    /// <summary>Process one intent payload end-to-end. Throws when reconnect write is not complete — caller keeps the intent pending.</summary>
    Task ProcessIntentAsync(OutboxEvent intent, CancellationToken cancellationToken = default);
}

public sealed class VoucherNumberingQueueProcessor(
    IAccountingDbContext accountingDbContext,
    IAccountingEntryRepository entryRepository,
    IManualEntryJournalBridge journalBridge,
    ILogger<VoucherNumberingQueueProcessor> logger) : IVoucherNumberingQueueProcessor
{
    public const string EventType = "VoucherNumberingRequested";

    private readonly IAccountingDbContext _accountingDbContext = accountingDbContext;
    private readonly IAccountingEntryRepository _entryRepository = entryRepository;
    private readonly IManualEntryJournalBridge _journalBridge = journalBridge;
    private readonly ILogger<VoucherNumberingQueueProcessor> _logger = logger;

    public async Task ProcessIntentAsync(OutboxEvent intent, CancellationToken cancellationToken = default)
    {
        using JsonDocument payload = JsonDocument.Parse(intent.EventData);
        JsonElement root = payload.RootElement;

        Guid tenantGuid = root.GetProperty("tenantId").GetGuid();
        TenantId tenantId = new(tenantGuid);
        string entryType = root.GetProperty("entryType").GetString()
            ?? throw new InvalidOperationException("VoucherNumberingRequested missing entryType");
        string voucherType = root.GetProperty("voucherType").GetString()
            ?? throw new InvalidOperationException("VoucherNumberingRequested missing voucherType");
        int year = root.GetProperty("year").GetInt32();
        decimal amount = root.GetProperty("amount").GetDecimal();
        string description = root.GetProperty("description").GetString() ?? string.Empty;
        string? accountCode = TryGetString(root, "accountCode");
        string? vendor = TryGetString(root, "vendor");
        string? category = TryGetString(root, "category");
        string? industrySectorText = TryGetString(root, "industrySector");
        string? paymentMethod = TryGetString(root, "paymentMethod");
        string? cashAccountCode = TryGetString(root, "cashAccountCode");
        Guid correlationId = root.GetProperty("correlationId").GetGuid();
        DateTime? transactionDate = root.TryGetProperty("transactionDate", out JsonElement dateElement)
            && dateElement.ValueKind == JsonValueKind.String
            ? dateElement.GetDateTime()
            : null;

        // Idempotency: the deferred entry carries the intent correlationId. If a previous
        // attempt committed entry+number but crashed before the intent was marked processed,
        // the retry must no-op instead of duplicating the voucher.
        bool alreadyWritten = await _accountingDbContext.AccountingEntries
            .IgnoreQueryFilters()
            .AnyAsync(e => e.CorrelationId == correlationId, cancellationToken);
        if (alreadyWritten)
        {
            _logger.LogInformation(
                "VoucherNumberingQueueProcessor: entry for correlation {CorrelationId} already exists — intent complete",
                correlationId);
            return;
        }

        IndustrySector? sector = Enum.TryParse(industrySectorText, out IndustrySector parsed) ? parsed : null;
        AccountingPeriod period = new(
            (transactionDate ?? DateTime.UtcNow).Year,
            (transactionDate ?? DateTime.UtcNow).Month);

        var numberService = new VoucherNumberService(_accountingDbContext,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<VoucherNumberService>.Instance);

        // T3 core invariant: allocation and entry write share ONE transaction.
        // Commit → number consumed AND entry born with that number. Rollback → neither.
        // The sequence can therefore never gap because of a failed write.
        await using IDbContextTransaction transaction = await _accountingDbContext.BeginTransactionAsync(cancellationToken);
        string voucherNumber = await numberService.NextNumberAsync(tenantId, voucherType, year, cancellationToken);

        AccountingEntry entry = entryType == "Revenue"
            ? AccountingEntry.CreateRevenue(tenantId, period, new Money(amount), description,
                accountCode: accountCode, reference: null, industrySector: sector, correlationId: correlationId,
                transactionDate: transactionDate,
                postingPurpose: AccountingPostingPurposes.ManualReceipt,
                sourceEventType: "ManualEntry",
                voucherNumber: voucherNumber, paymentMethod: paymentMethod, cashAccountCode: cashAccountCode)
            : AccountingEntry.CreateExpense(tenantId, period, new Money(amount), description,
                accountCode: accountCode, vendor: vendor, category: category, reference: null, industrySector: sector,
                correlationId: correlationId, transactionDate: transactionDate,
                postingPurpose: AccountingPostingPurposes.ManualExpense,
                sourceEventType: "ManualEntry",
                voucherNumber: voucherNumber, paymentMethod: paymentMethod, cashAccountCode: cashAccountCode);

        await _entryRepository.AddAsync(entry, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        _logger.LogInformation(
            "VoucherNumberingQueueProcessor: allocated {VoucherNumber} for deferred {EntryType} entry {EntryId} tenant {TenantId}",
            voucherNumber, entryType, entry.Id, tenantGuid);

        // Post-commit side effects are fail-safe by design (bridge never throws into the caller).
        try
        {
            await _journalBridge.CreateForAccountingEntryAsync(entry, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "VoucherNumberingQueueProcessor: journal bridge failed for entry {EntryId} — retry worker will heal", entry.Id);
        }
    }

    private static string? TryGetString(JsonElement root, string property)
    {
        return root.TryGetProperty(property, out JsonElement element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;
    }
}
