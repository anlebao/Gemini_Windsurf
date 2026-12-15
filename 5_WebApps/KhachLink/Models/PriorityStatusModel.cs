namespace VanAn.KhachLink.Models;

/// <summary>PR1D — client mirror of the Gateway PriorityStatusDto (camelCase JSON).</summary>
public sealed class PriorityStatusModel
{
    public Guid CustomerId { get; set; }
    public Guid TenantId { get; set; }
    public bool FeatureEnabled { get; set; }
    public bool PriorityEnabled { get; set; }
    public bool PriorityMode { get; set; }
    public bool MinorRestricted { get; set; }
    public List<PriorityPurposeModel> Purposes { get; set; } = new();
    public List<string> MissingRequiredPurposes { get; set; } = new();
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class PriorityPurposeModel
{
    public string Purpose { get; set; } = string.Empty;
    public int Version { get; set; }
    public bool Required { get; set; }
    public bool Sensitive { get; set; }
    public bool Granted { get; set; }
    public string TitleVi { get; set; } = string.Empty;
    public string DescriptionVi { get; set; } = string.Empty;
}
