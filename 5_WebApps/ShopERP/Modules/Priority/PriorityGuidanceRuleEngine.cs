using VanAn.ShopERP.Modules.CustomerContext;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>PR4B §4.1: input cho rule engine — labels đã map + latest order cùng tenant/customer.</summary>
public sealed record PriorityGuidanceInput(
    IReadOnlyList<CustomerContextLabelDto> Labels,
    CustomerContextOrderDto? LatestOrder,
    string Locale = "vi-VN");

/// <summary>Card guidance cho staff — deterministic, không identity fields.</summary>
public sealed record PriorityGuidanceCard(
    string Type,          // constraint | preference | repeat_order | service_sequence
    string Title,
    string Body,
    string Severity,      // info | warning | critical
    string Reason,
    int SortOrder);

/// <summary>
/// PR4B (task_pr4b §4.1): rule-based guidance là source of truth — pure, deterministic,
/// không EF/DbContext, không suy diễn. Constraint luôn đứng đầu và KHÔNG BAO GIỜ trở
/// thành gợi ý bán hàng. Chỉ labels Confirmed + chưa hết hạn (defense-in-depth — service
/// đã filter nhưng engine vẫn kiểm lại).
/// </summary>
public static class PriorityGuidanceRuleEngine
{
    private const int MaxPerKind = 3;

    /// <summary>Từ khoá sức khoẻ → severity critical (cảnh báo phục vụ bắt buộc).</summary>
    private static readonly string[] HealthKeywords =
        { "dị ứng", "kiêng", "sức khỏe", "allerg", "bệnh", "đái tháo đường", "cao huyết áp", "thai" };

    public static IReadOnlyList<PriorityGuidanceCard> Build(PriorityGuidanceInput input)
    {
        if (input.Labels.Count == 0 && input.LatestOrder is null)
            return Array.Empty<PriorityGuidanceCard>();

        var now = DateTime.UtcNow;
        var confirmed = input.Labels
            .Where(l => string.Equals(l.Status, "Confirmed", StringComparison.Ordinal))
            .Where(l => l.ExpiresAt is null || l.ExpiresAt > now)
            .ToList();

        var cards = new List<PriorityGuidanceCard>();

        // 1) Constraints trước — cảnh báo phục vụ, severity theo từ khoá sức khoẻ.
        foreach (var c in confirmed
                     .Where(l => string.Equals(l.Kind, "Constraint", StringComparison.Ordinal))
                     .Take(MaxPerKind))
        {
            var text = c.Value ?? c.Label;
            var severity = HealthKeywords.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase)
                || c.Label.Contains(k, StringComparison.OrdinalIgnoreCase))
                ? "critical" : "warning";
            cards.Add(new PriorityGuidanceCard(
                "constraint", "Ràng buộc khách", text, severity,
                Reason(c), SortOrder: 0));
        }

        // 2) Repeat order — item summary, KHÔNG giá tiền.
        if (input.LatestOrder is { ItemSummaries.Count: > 0 } order)
        {
            cards.Add(new PriorityGuidanceCard(
                "repeat_order", "Đơn gần nhất",
                $"Lần trước khách gọi: {string.Join(", ", order.ItemSummaries)}.",
                "info", $"Đơn gần nhất {order.CreatedAt:dd/MM HH:mm}", SortOrder: 10));
        }

        // 3) Preferences (không Constraint) — tối đa 3, Reason bắt buộc.
        foreach (var p in confirmed
                     .Where(l => !string.Equals(l.Kind, "Constraint", StringComparison.Ordinal))
                     .Take(MaxPerKind))
        {
            cards.Add(new PriorityGuidanceCard(
                "preference", "Gu khách",
                p.Value ?? p.Label, "info",
                Reason(p), SortOrder: 20));
        }

        // 4) Service sequence — chỉ khi có ít nhất 1 constraint/preference.
        if (cards.Any(c => c.Type is "constraint" or "preference"))
        {
            var hasConstraint = cards.Any(c => c.Type == "constraint");
            var seq = hasConstraint
                ? "Chào đúng tên → xác nhận ràng buộc → đề xuất theo preference."
                : "Chào đúng tên → đề xuất theo preference.";
            cards.Add(new PriorityGuidanceCard(
                "service_sequence", "Trình tự phục vụ", seq, "info",
                "Sinh từ rule guidance v1", SortOrder: 30));
        }

        return cards.OrderBy(c => c.SortOrder).ToList();
    }

    private static string Reason(CustomerContextLabelDto l)
        => l.ConfirmedAt is not null
            ? $"Đã xác nhận {l.ConfirmedAt:dd/MM} · {l.Evidence}"
            : l.Evidence;
}
