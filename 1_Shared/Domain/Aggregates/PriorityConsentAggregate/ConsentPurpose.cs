using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

/// <summary>
/// PR1A: versioned legal purpose catalog for VanAn Priority. Platform-level PG-only row:
/// Base TenantId is the platform sentinel; real tenant scoping never uses this catalog row.
/// </summary>
public class ConsentPurpose : BaseEntity
{
    public ConsentPurposeId ConsentPurposeId { get; private set; } = null!;
    public ConsentPurposeKind Purpose { get; private set; }
    public int Version { get; private set; }
    public string TitleVi { get; private set; } = string.Empty;
    public string DescriptionVi { get; private set; } = string.Empty;
    public string LegalBasis { get; private set; } = string.Empty;
    public bool IsSensitive { get; private set; }
    public bool IsRequiredForPriority { get; private set; }
    public bool IsActive { get; private set; }
    public DateTime EffectiveFrom { get; private set; }
    public DateTime? EffectiveTo { get; private set; }

    private ConsentPurpose() : base(new TenantId(PlatformIds.PlatformTenant)) { }

    public static ConsentPurpose Create(
        ConsentPurposeKind purpose,
        int version,
        string titleVi,
        string descriptionVi,
        string legalBasis,
        bool isSensitive,
        bool isRequiredForPriority,
        DateTime effectiveFrom,
        DateTime? effectiveTo = null,
        bool isActive = true,
        Guid? id = null)
    {
        if (!Enum.IsDefined(purpose))
            throw new ArgumentException($"Unknown consent purpose: {purpose}.", nameof(purpose));
        if (version <= 0)
            throw new ArgumentOutOfRangeException(nameof(version), "Purpose version must be positive.");
        ArgumentException.ThrowIfNullOrWhiteSpace(titleVi);
        ArgumentException.ThrowIfNullOrWhiteSpace(descriptionVi);
        ArgumentException.ThrowIfNullOrWhiteSpace(legalBasis);
        if (titleVi.Length > 200) throw new ArgumentException("TitleVi must be at most 200 characters.", nameof(titleVi));
        if (descriptionVi.Length > 2000) throw new ArgumentException("DescriptionVi must be at most 2000 characters.", nameof(descriptionVi));
        if (legalBasis.Length > 300) throw new ArgumentException("LegalBasis must be at most 300 characters.", nameof(legalBasis));
        if (effectiveTo.HasValue && effectiveTo.Value <= effectiveFrom)
            throw new ArgumentException("EffectiveTo must be after EffectiveFrom.", nameof(effectiveTo));

        var key = new ConsentPurposeId(id ?? Guid.NewGuid());
        var entity = new ConsentPurpose
        {
            Id = key.Value,
            ConsentPurposeId = key,
            Purpose = purpose,
            Version = version,
            TitleVi = titleVi.Trim(),
            DescriptionVi = descriptionVi.Trim(),
            LegalBasis = legalBasis.Trim(),
            IsSensitive = isSensitive,
            IsRequiredForPriority = isRequiredForPriority,
            IsActive = isActive,
            EffectiveFrom = AsUtc(effectiveFrom),
            EffectiveTo = effectiveTo.HasValue ? AsUtc(effectiveTo.Value) : null
        };
        entity.SetTenantId(new TenantId(PlatformIds.PlatformTenant));
        return entity;
    }

    public bool IsEffectiveAt(DateTime utcNow)
    {
        var now = AsUtc(utcNow);
        return IsActive && EffectiveFrom <= now && (EffectiveTo == null || EffectiveTo > now);
    }

    /// <summary>Catalog lifecycle close. This is not the append-only customer ledger.</summary>
    public void Deactivate()
    {
        IsActive = false;
        UpdateAudit();
    }

    /// <summary>Catalog lifecycle close at a specific instant. This is not the append-only customer ledger.</summary>
    public void Close(DateTime effectiveTo)
    {
        if (effectiveTo <= EffectiveFrom)
            throw new ArgumentException("EffectiveTo must be after EffectiveFrom.", nameof(effectiveTo));
        EffectiveTo = AsUtc(effectiveTo);
        UpdateAudit();
    }

    private static DateTime AsUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
}
