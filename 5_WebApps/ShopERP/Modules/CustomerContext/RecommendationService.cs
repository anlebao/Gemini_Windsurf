namespace VanAn.ShopERP.Modules.CustomerContext;

/// <summary>
/// CC-W3 (SRS §6.5, FR-RC-1..3): gợi ý 2 kiểu — "như lần trước" (từ đơn gần nhất) và
/// "hợp gu" (chỉ từ nhãn Confirmed, BẮT BUỘC có Reason — INV-04). Không dùng nhãn Proposed.
/// Combo giá (FR-RC-4) chưa có tín hiệu dữ liệu ở SQLite → bỏ qua v1.
/// </summary>
public class RecommendationService
{
    public List<CustomerContextRecommendationDto> Build(
        CustomerContextOrderDto? latestOrder,
        IReadOnlyList<CustomerContextLabelDto> labels)
    {
        var result = new List<CustomerContextRecommendationDto>();

        // FR-RC-1: "như lần trước" — luôn đứng đầu.
        if (latestOrder is not null && latestOrder.ItemSummaries.Count > 0)
        {
            result.Add(new CustomerContextRecommendationDto
            {
                Type = "repeat",
                Text = string.Join(", ", latestOrder.ItemSummaries),
                Reason = $"Đơn gần nhất {latestOrder.CreatedAt:dd/MM HH:mm}"
            });
        }

        // FR-RC-2: chỉ nhãn Confirmed, phải có lý do.
        var confirmed = labels
            .Where(l => string.Equals(l.Status, "Confirmed", StringComparison.Ordinal))
            .Where(l => !string.Equals(l.Kind, "Constraint", StringComparison.Ordinal));

        foreach (var label in confirmed.Take(3))
        {
            var text = label.Value ?? label.Label;
            var reason = label.ConfirmedAt is not null
                ? $"Đã xác nhận {label.ConfirmedAt:dd/MM} · {label.Evidence}"
                : label.Evidence;

            // FR-RC-3: không gợi ý chứa ràng buộc.
            if (IsConstraintText(text, labels))
                continue;

            result.Add(new CustomerContextRecommendationDto
            {
                Type = "preference",
                Text = $"Pha {text}",
                Reason = reason
            });
        }

        return result;
    }

    private static bool IsConstraintText(string text, IReadOnlyList<CustomerContextLabelDto> labels)
        => labels.Any(l => string.Equals(l.Kind, "Constraint", StringComparison.Ordinal)
            && string.Equals(l.Label, text, StringComparison.OrdinalIgnoreCase));
}
