using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;

namespace VanAn.ShopERP.Services;

/// <summary>
/// Member-as-User (2026-12-30): ShopERP client cho member-facing Gateway endpoints.
/// Mint JWT role "HtxMember" với sub = user đang đăng nhập + tenant_id = HTX tenant —
/// Gateway resolve member qua MemberUserId (IDOR-safe, UX_Members_MemberUserId).
/// </summary>
public sealed class MemberPortalApiClient : GatewayAdminApiClientBase
{
    public MemberPortalApiClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        IJwtTokenService jwtTokenService,
        AuthenticationStateProvider authStateProvider,
        ILogger<MemberPortalApiClient> logger)
        : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger) { }

    protected override string GatewayRole => "HtxMember";

    /// <summary>GET /api/membership/members/me — member record của user đang login (null = chưa link).</summary>
    public async Task<MyMemberApiDto?> GetMyMemberAsync(CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get, "api/membership/members/me");
        var resp = await HttpClient.SendAsync(req, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<MyMemberApiDto>(GatewayJsonOptions, ct);
    }

    /// <summary>GET /api/member/me/statement — statement + money story của chính member.</summary>
    public async Task<OfficerMemberStatementApiDto?> GetMyStatementAsync(CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get, "api/member/me/statement");
        var resp = await HttpClient.SendAsync(req, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<OfficerMemberStatementApiDto>(GatewayJsonOptions, ct);
    }
}

/// <summary>Slim mirror MemberDto cho member "me".</summary>
public sealed record MyMemberApiDto(
    Guid Id, string MemberNumber, string MembershipType, string Status,
    decimal? CapitalContributionAmount, string? DisplayName);
