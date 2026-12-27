using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.TenantAggregate
{
    /// <summary>
    /// Hồ sơ pháp lý TMĐT của tenant (thông báo website với Bộ Công Thương) — một hồ sơ mỗi tenant.
    /// Tên, địa chỉ, MST, SĐT, email vẫn thuộc <see cref="TenantSettings"/>.
    /// </summary>
    public class TenantLegalProfile : BaseEntity, IMustHaveTenant
    {
        public TenantLegalProfileId ProfileId { get; private set; } = null!;

        public SellerType SellerType { get; private set; }
        public string RepresentativeName { get; private set; } = string.Empty;
        public string? RepresentativeTitle { get; private set; }

        /// <summary>Chỉ có với cá nhân. Không bao giờ trả qua public endpoint.</summary>
        public string? Cccd { get; private set; }

        public string? BusinessLicenseNo { get; private set; }
        public DateOnly? BusinessLicenseIssueDate { get; private set; }
        public string? BusinessLicenseIssuePlace { get; private set; }

        public string? BankName { get; private set; }
        public string? BankAccountNumber { get; private set; }
        public string? BankAccountHolder { get; private set; }

        public string IspName { get; private set; } = string.Empty;
        public DateOnly LaunchDate { get; private set; }
        public string? WorkingHours { get; private set; }

        public DossierStatus DossierStatus { get; private set; } = DossierStatus.NotStarted;
        public string? MoitPublicUrl { get; private set; }
        public string? MoitBadgeHtml { get; private set; }

        private TenantLegalProfile() { }

        public TenantLegalProfile(TenantId tenantId, TenantLegalProfileDetails details) : base(tenantId)
        {
            ArgumentNullException.ThrowIfNull(tenantId);
            if (tenantId.Value == Guid.Empty)
                throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));

            ProfileId = new TenantLegalProfileId(Guid.NewGuid());
            Id = ProfileId.Value;
            Apply(details);
        }

        /// <summary>Tenant cập nhật phần tự khai; không ảnh hưởng trạng thái hồ sơ hay badge.</summary>
        public void UpdateDetails(TenantLegalProfileDetails details, string? updatedBy = null)
        {
            Apply(details);
            UpdateAudit(updatedBy);
        }

        public void MarkIntakeDone()
        {
            if (DossierStatus != DossierStatus.NotStarted)
                return;
            DossierStatus = DossierStatus.IntakeDone;
            UpdateAudit();
        }

        /// <summary>Ops cập nhật tiến độ và kết quả xác nhận của Bộ Công Thương.</summary>
        public void UpdateDossier(DossierStatus status, string? moitPublicUrl, string? moitBadgeHtml, string? updatedBy = null)
        {
            if (!Enum.IsDefined(status))
                throw new ArgumentException($"Invalid DossierStatus: {status}.", nameof(status));

            string? url = Normalize(moitPublicUrl);
            if (url is not null
                && (url.Length > 1000
                    || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
                    || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)))
            {
                throw new ArgumentException("MoitPublicUrl must be an absolute http(s) URL of at most 1000 characters.", nameof(moitPublicUrl));
            }

            DossierStatus = status;
            MoitPublicUrl = url;
            MoitBadgeHtml = Normalize(moitBadgeHtml);
            UpdateAudit(updatedBy);
        }

        private void Apply(TenantLegalProfileDetails details)
        {
            Dictionary<string, string> errors = TenantLegalProfileValidator.ValidateDetails(details);
            if (errors.Count > 0)
                throw new ArgumentException(string.Join(" ", errors.Values), nameof(details));

            bool isIndividual = details.SellerType == SellerType.CaNhan;

            SellerType = details.SellerType;
            RepresentativeName = details.RepresentativeName!.Trim();
            RepresentativeTitle = Normalize(details.RepresentativeTitle);
            // Chỉ giữ giấy tờ đúng loại người bán (SRS §4: CCCD chỉ cá nhân, ĐKDN chỉ doanh nghiệp).
            Cccd = isIndividual ? Normalize(details.Cccd) : null;
            BusinessLicenseNo = isIndividual ? null : Normalize(details.BusinessLicenseNo);
            BusinessLicenseIssueDate = isIndividual ? null : details.BusinessLicenseIssueDate;
            BusinessLicenseIssuePlace = isIndividual ? null : Normalize(details.BusinessLicenseIssuePlace);
            BankName = Normalize(details.BankName);
            BankAccountNumber = Normalize(details.BankAccountNumber);
            BankAccountHolder = Normalize(details.BankAccountHolder);
            IspName = details.IspName!.Trim();
            LaunchDate = details.LaunchDate!.Value;
            WorkingHours = Normalize(details.WorkingHours);
        }

        private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
