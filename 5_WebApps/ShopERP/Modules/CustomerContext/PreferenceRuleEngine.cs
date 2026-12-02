using VanAn.Shared.Domain;

namespace VanAn.ShopERP.Modules.CustomerContext;

/// <summary>
/// CC-W3 (SRS §6.4 tầng T2, FR-PF-1/FR-PF-5): rule deterministic đề xuất nhãn gu từ
/// ghi chú món (ItemNoteText). KHÔNG LLM v1 (D15) — mọi nhãn đều ở trạng thái Proposed,
/// chờ nhân viên duyệt (INV-09). Ngưỡng: ≥3 lần cùng pattern mới đề xuất.
/// </summary>
public static class PreferenceRuleEngine
{
    public const int MinOccurrences = 3;

    private sealed record Rule(string Token, PreferenceKind Kind, string Label, string Value);

    private static readonly Rule[] Rules =
    {
        new("ít đá", PreferenceKind.Like, "ít đá", "ít đá"),
        new("nhiều đá", PreferenceKind.Like, "nhiều đá", "nhiều đá"),
        new("ít đường", PreferenceKind.Like, "ít đường", "ít đường"),
        new("ít ngọt", PreferenceKind.Like, "ít ngọt", "ít ngọt"),
        new("không đường", PreferenceKind.Constraint, "không đường", "không đường"),
        new("không sữa", PreferenceKind.Constraint, "không sữa", "không sữa"),
        new("dị ứng", PreferenceKind.Constraint, "dị ứng", null),
        new("mang đi", PreferenceKind.Like, "mang đi", "mang đi"),
        new("nóng", PreferenceKind.Like, "nóng", "nóng")
    };

    public sealed record Proposal(PreferenceKind Kind, string Label, string? Value, string Evidence);

    /// <summary>
    /// Trả về các đề xuất mới. <paramref name="notes"/> là ghi chú món của N đơn gần nhất
    /// (đã lọc rỗng), <paramref name="orderSample"/> là số đơn dùng để tính tỷ lệ.
    /// </summary>
    public static List<Proposal> Propose(IReadOnlyList<string> notes, int orderSample)
    {
        var result = new List<Proposal>();
        if (notes.Count == 0 || orderSample <= 0)
            return result;

        var folded = notes.Select(n => n.ToLowerInvariant()).ToList();

        foreach (var rule in Rules)
        {
            var hits = folded.Count(n => n.Contains(rule.Token, StringComparison.Ordinal));
            if (hits < MinOccurrences)
                continue;

            var evidence = $"{hits}/{orderSample} đơn gần nhất ghi chú \"{rule.Token}\"";
            result.Add(new Proposal(rule.Kind, rule.Label, rule.Value, evidence));
        }

        return result;
    }
}
