using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;

namespace VanAn.CoreHub.Services.Privacy;

/// <summary>
/// PR1C: appends DataAccessAudit rows for every personal-data access surface.
/// Compliance-critical: implementations throw <see cref="PrivacyAuditWriteException"/>
/// on persistence failure so callers fail closed (no data is returned without audit).
/// </summary>
public interface IDataAccessAuditRecorder
{
    Task<DataAccessAudit> RecordAsync(DataAccessAuditEntry entry, CancellationToken ct);
}
