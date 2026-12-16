using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;

namespace VanAn.CoreHub.Services.Privacy;

/// <summary>
/// PR1C: EF implementation of <see cref="IDataAccessAuditRecorder"/>. One SaveChanges per
/// record so an audit row is durable even when the caller's operation is a pure read.
/// Any persistence error becomes <see cref="PrivacyAuditWriteException"/> — fail-closed.
/// </summary>
public class DataAccessAuditRecorder : IDataAccessAuditRecorder
{
    private readonly IVanAnDbContext _context;
    private readonly ILogger<DataAccessAuditRecorder>? _logger;

    public DataAccessAuditRecorder(IVanAnDbContext context, ILogger<DataAccessAuditRecorder>? logger = null)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<DataAccessAudit> RecordAsync(DataAccessAuditEntry entry, CancellationToken ct)
    {
        try
        {
            var row = DataAccessAudit.Record(entry, DateTime.UtcNow);
            _context.DataAccessAudits.Add(row);
            await _context.SaveChangesAsync(ct);
            return row;
        }
        catch (ArgumentException)
        {
            // Caller bug (invalid entry) — propagate as-is; it is not an audit-store failure.
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // NEVER log entry payload — field names only are persisted, errors log the action only.
            _logger?.LogWarning(ex, "DataAccessAudit write failed: action={Action} outcome={Outcome}",
                entry.Action, entry.Outcome);
            throw new PrivacyAuditWriteException("Could not record the data-access audit row.", ex);
        }
    }
}
