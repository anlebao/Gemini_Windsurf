using System.Text.RegularExpressions;

namespace VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate
{
    public enum PartnerNetworkStatus
    {
        Draft = 1,
        Active = 2,
        Suspended = 3,
        Archived = 4
    }

    public enum PartnerNetworkTenantStatus
    {
        PendingApproval = 1,
        Active = 2,
        Suspended = 3,
        Removed = 4
    }

    public enum PartnerNetworkTenantRole
    {
        Member = 1,
        Hub = 2
    }

    public enum RegistrationPartnerType
    {
        StandardMerchant = 1,
        CooperativeHtx = 2,
        NetworkPartner = 3
    }

    public static partial class PartnerNetworkSlug
    {
        public static string NormalizeAndValidate(string code, string paramName)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(code, paramName);
            var normalized = code.Trim().ToLowerInvariant();
            if (normalized.Length < 3 || normalized.Length > 64 || !SlugRegex().IsMatch(normalized))
                throw new ArgumentException("Network code must be 3-64 lowercase alphanumeric or hyphen characters ([a-z0-9-]).", paramName);
            return normalized;
        }

        [GeneratedRegex("^[a-z0-9-]{3,64}$", RegexOptions.CultureInvariant)]
        private static partial Regex SlugRegex();
    }

    public static class PartnerNetworkStatusReason
    {
        public const int MaxLength = 500;

        public static string NormalizeAndValidate(string reason, string paramName)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason, paramName);
            var trimmed = reason.Trim();
            if (trimmed.Length > MaxLength)
                throw new ArgumentException($"Status reason must not exceed {MaxLength} characters.", paramName);
            return trimmed;
        }
    }
}
