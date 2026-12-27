using System.Globalization;
using System.Text.RegularExpressions;

namespace VanAn.Shared.Domain.Aggregates.TenantAggregate
{
    /// <summary>
    /// Port của validate_profile.py (skill thong-bao-website-bct).
    /// Kết quả: tên trường (camelCase) → thông báo lỗi; rỗng nghĩa là hợp lệ.
    /// </summary>
    public static partial class TenantLegalProfileValidator
    {
        public const string DateFormat = "dd/MM/yyyy";

        public static Dictionary<string, string> ValidateDetails(TenantLegalProfileDetails details)
        {
            ArgumentNullException.ThrowIfNull(details);
            Dictionary<string, string> errors = [];

            Require(errors, "representativeName", details.RepresentativeName);
            Require(errors, "ispName", details.IspName);
            if (details.LaunchDate is null)
                errors["launchDate"] = "launchDate là bắt buộc.";

            switch (details.SellerType)
            {
                case SellerType.CaNhan:
                    if (!CccdRegex().IsMatch(details.Cccd?.Trim() ?? string.Empty))
                        errors["cccd"] = "cccd phải gồm đúng 12 chữ số khi sellerType là ca-nhan.";
                    break;
                case SellerType.DoanhNghiep:
                    Require(errors, "representativeTitle", details.RepresentativeTitle);
                    Require(errors, "businessLicenseNo", details.BusinessLicenseNo);
                    Require(errors, "businessLicenseIssuePlace", details.BusinessLicenseIssuePlace);
                    if (details.BusinessLicenseIssueDate is null)
                        errors["businessLicenseIssueDate"] = "businessLicenseIssueDate là bắt buộc.";
                    break;
                default:
                    errors["sellerType"] = "sellerType phải là ca-nhan hoặc doanh-nghiep.";
                    break;
            }

            CheckLength(errors, "representativeName", details.RepresentativeName, 200);
            CheckLength(errors, "representativeTitle", details.RepresentativeTitle, 100);
            CheckLength(errors, "businessLicenseNo", details.BusinessLicenseNo, 50);
            CheckLength(errors, "businessLicenseIssuePlace", details.BusinessLicenseIssuePlace, 200);
            CheckLength(errors, "bankName", details.BankName, 200);
            CheckLength(errors, "bankAccountNumber", details.BankAccountNumber, 50);
            CheckLength(errors, "bankAccountHolder", details.BankAccountHolder, 200);
            CheckLength(errors, "ispName", details.IspName, 200);
            CheckLength(errors, "workingHours", details.WorkingHours, 200);
            return errors;
        }

        /// <summary>Kiểm tra thông tin liên hệ lấy từ TenantSettings (profile không lưu bản sao).</summary>
        public static Dictionary<string, string> ValidateContact(string? taxCode, string? address, string? phone, string? email)
        {
            Dictionary<string, string> errors = [];
            if (!IsValidTaxCode(taxCode))
                errors["taxCode"] = "Mã số thuế phải là 10 số, 10 số + '-xxx', hoặc 12 số. Cập nhật trong cài đặt cửa hàng.";
            if (string.IsNullOrWhiteSpace(address))
                errors["address"] = "Địa chỉ là bắt buộc. Cập nhật trong cài đặt cửa hàng.";
            if (!IsValidPhone(phone))
                errors["contactPhone"] = "Số điện thoại Việt Nam không hợp lệ. Cập nhật trong cài đặt cửa hàng.";
            if (!IsValidEmail(email))
                errors["contactEmail"] = "Email không hợp lệ. Cập nhật trong cài đặt cửa hàng.";
            return errors;
        }

        public static bool IsValidTaxCode(string? value) =>
            value is not null && TaxCodeRegex().IsMatch(WhitespaceRegex().Replace(value, string.Empty));

        public static bool IsValidPhone(string? value) =>
            value is not null && PhoneRegex().IsMatch(PhoneSeparatorRegex().Replace(value, string.Empty));

        public static bool IsValidEmail(string? value) =>
            value is not null && EmailRegex().IsMatch(value.Trim());

        public static bool TryParseDate(string? value, out DateOnly date) =>
            DateOnly.TryParseExact(value?.Trim(), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

        public static bool TryParseSellerType(string? value, out SellerType sellerType)
        {
            sellerType = value?.Trim().ToLowerInvariant() switch
            {
                "ca-nhan" or "canhan" => SellerType.CaNhan,
                "doanh-nghiep" or "doanhnghiep" => SellerType.DoanhNghiep,
                _ => default
            };
            return sellerType != default;
        }

        /// <summary>
        /// Mã số thuế an toàn để công khai: mã 12 số chính là số định danh cá nhân (CCCD) nên phải che.
        /// </summary>
        public static string? ToPublicTaxCode(string? taxCode)
        {
            if (string.IsNullOrWhiteSpace(taxCode))
                return null;
            string digits = NonDigitRegex().Replace(taxCode, string.Empty);
            return digits.Length == 12 ? MaskCccd(digits) : taxCode.Trim();
        }

        public static string? MaskCccd(string? cccd) =>
            string.IsNullOrEmpty(cccd) ? null
            : cccd.Length <= 4 ? new string('*', cccd.Length)
            : new string('*', cccd.Length - 4) + cccd[^4..];

        private static void Require(Dictionary<string, string> errors, string field, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                errors[field] = $"{field} là bắt buộc.";
        }

        private static void CheckLength(Dictionary<string, string> errors, string field, string? value, int max)
        {
            if (value?.Trim().Length > max)
                errors[field] = $"{field} không được vượt quá {max} ký tự.";
        }

        [GeneratedRegex(@"^(?:[0-9]{10}(?:-[0-9]{3})?|[0-9]{12})\z")]
        private static partial Regex TaxCodeRegex();

        [GeneratedRegex(@"^(?:\+84|0)[0-9]{9,10}\z")]
        private static partial Regex PhoneRegex();

        [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+\z")]
        private static partial Regex EmailRegex();

        [GeneratedRegex(@"^[0-9]{12}\z")]
        private static partial Regex CccdRegex();

        [GeneratedRegex(@"\s")]
        private static partial Regex WhitespaceRegex();

        [GeneratedRegex(@"[\s.\-]")]
        private static partial Regex PhoneSeparatorRegex();

        [GeneratedRegex(@"[^0-9]")]
        private static partial Regex NonDigitRegex();
    }
}
