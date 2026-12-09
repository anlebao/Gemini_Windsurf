using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace VanAn.CoreHub.Services.BusinessRegistration;

/// <summary>Mã ngành VSIC cấp 4 + cờ ngành có điều kiện (Phụ lục IV Luật Đầu tư 2020).</summary>
public sealed record VsicIndustry(string Code, string Name, bool IsConditional, string? ConditionNote);

/// <summary>
/// BR-2 (SRS §3.5, [G3]): VSIC catalog — embedded JSON resource (không bảng DB).
/// Search server-side normalize không dấu, match code-prefix hoặc tên chứa.
/// ⚠️ DATA: hiện là SUBSET (~75 mã phổ biến) — nhập đủ ~730 mã cấp 4 từ văn bản
/// mới nhất trước khi go-live (stop rule card BR-2 §4).
/// </summary>
public sealed class VsicCatalog
{
    private const string ResourceName = "VanAn.CoreHub.Services.BusinessRegistration.vsic-level4.json";

    private static readonly Lazy<IReadOnlyList<VsicIndustry>> LazyAll = new(Load);
    private static IReadOnlyList<VsicIndustry> AllItems => LazyAll.Value;

    public IReadOnlyList<VsicIndustry> All => AllItems;

    public VsicIndustry? Find(string code)
        => AllItems.FirstOrDefault(v => string.Equals(v.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<VsicIndustry> Search(string? q, int take = 50)
    {
        if (string.IsNullOrWhiteSpace(q))
            return AllItems.Take(take).ToList();
        var norm = Normalize(q);
        return AllItems
            .Where(v => v.Code.StartsWith(norm, StringComparison.OrdinalIgnoreCase)
                     || Normalize(v.Name).Contains(norm))
            .Take(Math.Clamp(take, 1, 200))
            .ToList();
    }

    /// <summary>Bỏ dấu + lowercase — "Nhà hàng" → "nha hang".</summary>
    internal static string Normalize(string input)
    {
        var decomposed = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString().Normalize(NormalizationForm.FormC).Replace('đ', 'd');
    }

    private static IReadOnlyList<VsicIndustry> Load()
    {
        var asm = typeof(VsicCatalog).Assembly;
        using var stream = asm.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' missing.");
        var items = JsonSerializer.Deserialize<List<Dto>>(stream,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? new List<Dto>();
        return items.Select(i => new VsicIndustry(i.Code, i.Name, i.IsConditional, i.ConditionNote)).ToList();
    }

    private sealed class Dto
    {
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public bool IsConditional { get; set; }
        public string? ConditionNote { get; set; }
    }
}
