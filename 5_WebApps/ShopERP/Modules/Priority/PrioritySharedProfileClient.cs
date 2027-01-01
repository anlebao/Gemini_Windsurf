using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>Canonical basic-profile section từ PR1B shared-profile response.</summary>
public sealed record SharedBasicProfileData(
    string? FullName, string? PreferredName, string? Salutation,
    string? CustomerTier, string? IdentityLevel);

/// <summary>Canonical loyalty summary section (points + tier — KHÔNG ledger).</summary>
public sealed record SharedLoyaltySummaryData(int? Points, string? Tier);

/// <summary>
/// Kết quả gọi /api/internal/priority/shared-profile — sections + access decision.
/// allowedCategories là NGUỒN QUYẾT ĐỊNH duy nhất (B8): section có mặt ≠ grant.
/// </summary>
public sealed record SharedProfileResult(
    SharedBasicProfileData? BasicProfile,
    SharedLoyaltySummaryData? LoyaltySummary,
    IReadOnlyList<string> AllowedCategories,
    IReadOnlyList<string> RedactedCategories);

/// <summary>
/// PR2B (task card §4.5/B8 + OQ-1 RESOLVED): consume PR1B's enforcement contract
/// GET /api/internal/priority/shared-profile qua named client "GatewayInternal"
/// (X-Internal-Api-Key — pattern TokenVersionApiClient, KHÔNG owner JWT).
/// Fail-closed: 404 not_shared / 503 / network error → null (không phân biệt).
/// </summary>
public interface IPrioritySharedProfileClient
{
    /// <param name="actorUserId">PV1: staff/owner đang xem — forward vào access audit
    /// (display label phía customer; null = không xác định actor).</param>
    Task<SharedProfileResult?> GetAsync(Guid customerId, Guid accessorTenantId, Guid? actorUserId, CancellationToken ct);
}

public sealed class PrioritySharedProfileClient(
    IHttpClientFactory httpClientFactory,
    ILogger<PrioritySharedProfileClient>? logger = null) : IPrioritySharedProfileClient
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>Categories the mini-profile may surface (card §4.5 request shape).</summary>
    private static readonly string[] RequestedCategories =
        { "BasicProfile", "ContactInfo", "Preferences", "VisitHistory", "LoyaltySummary" };

    public async Task<SharedProfileResult?> GetAsync(
        Guid customerId, Guid accessorTenantId, Guid? actorUserId, CancellationToken ct)
    {
        if (customerId == Guid.Empty || accessorTenantId == Guid.Empty)
            return null;

        try
        {
            var http = httpClientFactory.CreateClient("GatewayInternal");
            // visitHistoryPurpose=Presence REQUIRED whenever VisitHistory is requested
            // (PR1B contract — explicit, no implicit default).
            var url = $"/api/internal/priority/shared-profile"
                + $"?customerId={customerId}"
                + $"&accessorTenantId={accessorTenantId}"
                + $"&visitHistoryPurpose=Presence"
                + string.Concat(RequestedCategories.Select(c => $"&categories={c}"))
                + (actorUserId.HasValue ? $"&actorUserId={actorUserId.Value}" : "");

            using var resp = await http.GetAsync(url, ct);
            if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.ServiceUnavailable)
                return null;
            if (!resp.IsSuccessStatusCode)
            {
                logger?.LogWarning("Shared-profile call failed: {Status} customer={CustomerId}",
                    (int)resp.StatusCode, customerId);
                return null;
            }

            var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            return new SharedProfileResult(
                BasicProfile: ParseBasic(root),
                LoyaltySummary: ParseLoyalty(root),
                AllowedCategories: ParseStringList(root, "allowedCategories"),
                RedactedCategories: ParseStringList(root, "redactedCategories"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Shared-profile call error customer={CustomerId} — fail-closed", customerId);
            return null;
        }
    }

    private static SharedBasicProfileData? ParseBasic(JsonElement root)
    {
        if (!root.TryGetProperty("basicProfile", out var bp) || bp.ValueKind != JsonValueKind.Object)
            return null;
        return new SharedBasicProfileData(
            GetStr(bp, "fullName"), GetStr(bp, "preferredName"), GetStr(bp, "salutation"),
            GetStr(bp, "customerTier"), GetStr(bp, "identityLevel"));
    }

    private static SharedLoyaltySummaryData? ParseLoyalty(JsonElement root)
    {
        if (!root.TryGetProperty("loyaltySummary", out var ls) || ls.ValueKind != JsonValueKind.Object)
            return null;
        int? points = ls.TryGetProperty("points", out var p) && p.ValueKind == JsonValueKind.Number
            ? p.GetInt32() : null;
        return new SharedLoyaltySummaryData(points, GetStr(ls, "tier"));
    }

    private static IReadOnlyList<string> ParseStringList(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();
        var list = new List<string>();
        foreach (var el in arr.EnumerateArray())
        {
            // Enum members may serialize as strings ("BasicProfile") or numbers.
            if (el.ValueKind == JsonValueKind.String && el.GetString() is { } s)
                list.Add(s);
            else if (el.ValueKind == JsonValueKind.Number
                     && Enum.GetName(typeof(VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate.SharingDataCategory),
                         el.GetInt32()) is { } n)
                list.Add(n);
        }
        return list;
    }

    private static string? GetStr(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;
}
