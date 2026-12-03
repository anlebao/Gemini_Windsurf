namespace VanAn.ShopERP.Modules.CustomerContext;

/// <summary>
/// Customer Context CC-W1 (SRS_Customer_Context_Greeting_v1.0 §7.2): card ngữ cảnh cho nhân viên.
/// Chỉ chứa dữ liệu tenant hiện tại; không PII thô ngoài tên hiển thị.
/// </summary>
public class CustomerContextDto
{
    public Guid? CustomerId { get; set; }

    /// <summary>Chuỗi chào đã áp INV-01: "Anh Hùng" hoặc "Anh/Chị".</summary>
    public string DisplayName { get; set; } = "Anh/Chị";

    public string? PreferredName { get; set; }
    public string? Salutation { get; set; }

    /// <summary>INV-01: true chỉ khi NameSource ∈ {Customer, StaffConfirmed}.</summary>
    public bool NameConfirmed { get; set; }

    /// <summary>CC-W4-V6-3: personel profil formu için — ad, tel, doğum yılı, not.</summary>
    public string? FullName { get; set; }
    public string? PhoneNumber { get; set; }
    public int? BirthYear { get; set; }
    public string? StaffNote { get; set; }

    public string Tier { get; set; } = string.Empty;
    public int LoyaltyPoints { get; set; }
    public decimal TotalSpent { get; set; }
    public DateTime? LastOrderDate { get; set; }
    public int OrderCount { get; set; }

    /// <summary>FR-VS-4: số lần đến (Confirmed + Pseudonymous, loại Inferred).</summary>
    public int VisitCount { get; set; }

    public DateTime? LastVisitAt { get; set; }

    /// <summary>Biển số đã chuẩn hoá khi tra theo xe (W2).</summary>
    public string? PlateNormalized { get; set; }

    public List<CustomerContextOrderDto> RecentOrders { get; set; } = new();
    public List<CustomerContextPreferenceDto> Preferences { get; set; } = new();

    /// <summary>CC-W3: nhãn gu (Constraint luôn đứng đầu — INV-03).</summary>
    public List<CustomerContextLabelDto> Labels { get; set; } = new();

    /// <summary>CC-W3: sự cố nội bộ 24 tháng (D12).</summary>
    public List<CustomerContextIncidentDto> Incidents { get; set; } = new();

    /// <summary>CC-W3: gợi ý có lý do (INV-04).</summary>
    public List<CustomerContextRecommendationDto> Recommendations { get; set; } = new();

    /// <summary>confirmed | pseudonymous | none — mức tin cậy của việc resolve (SRS §4.2).</summary>
    public string Confidence { get; set; } = "none";
}

public class CustomerContextOrderDto
{
    public Guid OrderId { get; set; }
    public DateTime CreatedAt { get; set; }
    public decimal TotalAmount { get; set; }
    public string OrderType { get; set; } = string.Empty;
    public List<string> ItemSummaries { get; set; } = new();
}

public class CustomerContextPreferenceDto
{
    public string ProductName { get; set; } = string.Empty;
    public string LatestNote { get; set; } = string.Empty;
    public int OrderCount { get; set; }
    public string Confidence { get; set; } = "high";
}

public class CustomerContextLabelDto
{
    public Guid Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string? Value { get; set; }
    public string Evidence { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string ProposedBy { get; set; } = string.Empty;
    public DateTime? ConfirmedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
}

public class CustomerContextIncidentDto
{
    public Guid Id { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime OpenedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public int ReopenCount { get; set; }
}

public class CustomerContextRecommendationDto
{
    public string Type { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

public class CustomerSearchResultDto
{
    public Guid CustomerId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Tier { get; set; } = string.Empty;
    public bool HasPreferredName { get; set; }
    public DateTime? LastOrderDate { get; set; }
}

/// <summary>CC-W4: một lượt ghé gần đây cho panel "Vừa ghé" tại quầy.</summary>
public class RecentArrivalDto
{
    public Guid VisitId { get; set; }
    public Guid? CustomerId { get; set; }
    /// <summary>Tên hiển thị — chỉ khi khách xác định &amp; tên đã confirmed; null = bí danh.</summary>
    public string? DisplayName { get; set; }
    public string? PlateNormalized { get; set; }
    /// <summary>Phiên QR giữ xe — dùng lấy ảnh chụp khách/xe cho board.</summary>
    public Guid? VehicleSessionId { get; set; }
    public string Source { get; set; } = string.Empty;
    public string Confidence { get; set; } = string.Empty;
    public DateTime OccurredAtUtc { get; set; }
    /// <summary>Số lần ghé đã đếm (Confirmed+Pseudonymous) kể cả lần này — "lần thứ N".</summary>
    public int VisitCount { get; set; }
    /// <summary>Ghi chú bảo vệ (JSON vehicleType/partySize/appearance/note) — null nếu không có.</summary>
    public string? ArrivalNote { get; set; }
}
