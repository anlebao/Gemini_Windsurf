namespace VanAn.ShopERP.Modules.CustomerContext;

/// <summary>
/// CC-W2 (SRS FR-VS-5): chuẩn hoá biển số để "59X1-123.45", "59x1 12345", "59-X1.123.45"
/// cùng một khoá. Biển số VN chỉ dùng chữ Latin + số nên bỏ mọi ký tự không phải chữ/số
/// là đủ (không cần fold dấu tiếng Việt).
/// </summary>
public static class PlateNormalizer
{
    public const int MaxLength = 20;

    public static string? Normalize(string? plate)
    {
        if (string.IsNullOrWhiteSpace(plate))
            return null;

        var chars = plate.Where(char.IsLetterOrDigit).ToArray();
        if (chars.Length == 0)
            return null;

        var normalized = new string(chars).ToUpperInvariant();
        return normalized.Length > MaxLength ? normalized[..MaxLength] : normalized;
    }
}
