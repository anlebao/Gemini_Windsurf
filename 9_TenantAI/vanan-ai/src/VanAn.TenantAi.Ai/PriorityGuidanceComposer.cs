using System.Text.Json;
using Microsoft.Extensions.Logging;
using VanAn.TenantAi.Contracts;

namespace VanAn.TenantAi.Ai;

/// <summary>
/// PR4B (task_pr4b §4.5, G-2/G-8): AI chỉ "diễn đạt/gợi ý thêm" — rule engine là
/// source of truth. LLM off/error/malformed → Degraded=true, không throw.
/// KHÔNG persistence, KHÔNG retrieval corpus, KHÔNG suy diễn sự thật mới.
/// </summary>
public sealed class PriorityGuidanceComposer(ILlmChatClient llm, ILogger<PriorityGuidanceComposer>? logger = null)
{
    private const int MaxLabels = 8;
    private const int MaxTextLen = 120;
    private const int MaxTotalChars = 1200;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public static bool Validate(PriorityGuidanceAssistRequest req, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(req.RequestId) || req.RequestId.Length > 64)
            error = "requestId required (max 64).";
        else if (req.Labels.Count > MaxLabels || req.ConstraintTexts.Count > MaxLabels || req.RuleSummaries.Count > MaxLabels)
            error = "too many items (max 8 each).";
        else if (req.Labels.Any(l => l.Text.Length > MaxTextLen || l.Kind.Length > 24)
                 || req.ConstraintTexts.Any(t => t.Length > MaxTextLen)
                 || req.RuleSummaries.Any(t => t.Length > MaxTextLen))
            error = $"text exceeds {MaxTextLen} chars.";
        else if (req.Labels.Sum(l => l.Text.Length) + req.ConstraintTexts.Sum(t => t.Length)
                 + req.RuleSummaries.Sum(t => t.Length) > MaxTotalChars)
            error = $"total input exceeds {MaxTotalChars} chars.";
        return error is null;
    }

    public async Task<PriorityGuidanceAssistResponse> ComposeAsync(PriorityGuidanceAssistRequest req, CancellationToken ct)
    {
        if (!llm.Enabled)
            return new PriorityGuidanceAssistResponse("unavailable", null, new[] { "LLM provider disabled." }, true);

        try
        {
            var prompt = BuildPrompt(req);
            var raw = await llm.GenerateAsync(prompt, schemaHint: "json", ct);
            if (raw is null || string.IsNullOrWhiteSpace(raw.Text))
                return new PriorityGuidanceAssistResponse("unavailable", null, new[] { "LLM không phản hồi." }, true);

            if (TryParse(raw.Text) is not { } parsed)
                return new PriorityGuidanceAssistResponse("unavailable", null,
                    new[] { "AI output không hợp lệ — dùng rule cards." }, true);

            return new PriorityGuidanceAssistResponse("ready", parsed.Text,
                parsed.Cautions.Count > 0 ? parsed.Cautions : new[] { "AI chỉ hỗ trợ diễn đạt — kiểm tra trước khi áp dụng." },
                false);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "PriorityGuidance composer failed — degraded");
            return new PriorityGuidanceAssistResponse("unavailable", null,
                new[] { "AI tạm thời lỗi — dùng rule cards." }, true);
        }
    }

    /// <summary>
    /// Prompt chặt (G-2): chỉ diễn đạt cho nhân viên, không thêm sự thật, không chẩn
    /// đoán y khoa, không upsell khi conflict constraint. Input chỉ là text labels —
    /// không có identity fields trong schema (G-6 enforcement by construction).
    /// </summary>
    private static string BuildPrompt(PriorityGuidanceAssistRequest req)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Bạn là trợ lý diễn đạt cho nhân viên phục vụ khách hàng ưu tiên.");
        sb.AppendLine("NHIỆM VỤ: viết 1-2 câu gợi ý ngắn bằng tiếng Việt cho nhân viên, dựa trên dữ liệu sau.");
        sb.AppendLine("QUY TẮC TUYỆT ĐỐI: chỉ dùng thông tin được cung cấp; KHÔNG suy diễn sức khoẻ, thu nhập hay đời tư;");
        sb.AppendLine("KHÔNG chẩn đoán y khoa; KHÔNG đề xuất món xung đột với RÀNG BUỘC; KHÔNG thêm sự thật mới.");
        if (req.ConstraintTexts.Count > 0)
            sb.AppendLine("RÀNG BUỘC (tôn trọng tuyệt đối): " + string.Join("; ", req.ConstraintTexts));
        if (req.Labels.Count > 0)
            sb.AppendLine("SỞ THÍCH: " + string.Join("; ", req.Labels.Select(l => l.Text)));
        if (req.RuleSummaries.Count > 0)
            sb.AppendLine("GỢI Ý RULE HIỆN CÓ: " + string.Join("; ", req.RuleSummaries));
        sb.AppendLine("Trả JSON đúng schema: {\"text\": \"...\", \"cautions\": [\"...\"]}.");
        return sb.ToString();
    }

    private static (string Text, IReadOnlyList<string> Cautions)? TryParse(string raw)
    {
        try
        {
            // LLM có thể bọc JSON trong ``` fences — strip trước parse.
            var json = raw.Trim();
            if (json.StartsWith("```"))
            {
                var start = json.IndexOf('{');
                var end = json.LastIndexOf('}');
                if (start < 0 || end <= start) return null;
                json = json[start..(end + 1)];
            }

            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
            var root = doc.RootElement;
            if (!root.TryGetProperty("text", out var t) || t.ValueKind != JsonValueKind.String)
                return null;
            var text = t.GetString();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 600)
                return null;

            var cautions = new List<string>();
            if (root.TryGetProperty("cautions", out var c) && c.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in c.EnumerateArray().Take(5))
                    if (e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } s)
                        cautions.Add(s.Length > 200 ? s[..200] : s);
            }
            return (text, cautions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
