namespace VanAn.Shared.Domain.Aggregates.TenantAggregate
{
    public record TenantLegalProfileId(Guid Value);

    public record TenantLegalPageId(Guid Value);

    /// <summary>Loại người bán theo hồ sơ thông báo website TMĐT (ca-nhan | doanh-nghiep).</summary>
    public enum SellerType
    {
        CaNhan = 1,
        DoanhNghiep = 2
    }

    /// <summary>Tiến độ hồ sơ Bộ Công Thương — do ops cập nhật, không ràng buộc thứ tự chuyển trạng thái ở MVP.</summary>
    public enum DossierStatus
    {
        NotStarted = 0,
        IntakeDone = 1,
        AuditPassed = 2,
        Submitted = 3,
        SupplementRequested = 4,
        Confirmed = 5
    }

    /// <summary>Phần hồ sơ pháp lý do tenant tự khai.</summary>
    public sealed record TenantLegalProfileDetails
    {
        public required SellerType SellerType { get; init; }
        public string? RepresentativeName { get; init; }
        public string? RepresentativeTitle { get; init; }
        public string? Cccd { get; init; }
        public string? BusinessLicenseNo { get; init; }
        public DateOnly? BusinessLicenseIssueDate { get; init; }
        public string? BusinessLicenseIssuePlace { get; init; }
        public string? BankName { get; init; }
        public string? BankAccountNumber { get; init; }
        public string? BankAccountHolder { get; init; }
        public string? IspName { get; init; }
        public DateOnly? LaunchDate { get; init; }
        public string? WorkingHours { get; init; }
    }
}
