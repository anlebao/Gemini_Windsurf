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

public class CustomerSearchResultDto
{
    public Guid CustomerId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Tier { get; set; } = string.Empty;
    public bool HasPreferredName { get; set; }
    public DateTime? LastOrderDate { get; set; }
}
