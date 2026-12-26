using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain.Aggregates.DocumentAggregate;

namespace VanAn.ShopERP.Services;

/// <summary>
/// Cooperative Economic Engine CE-1.1 (2026-12-20): ShopERP client cho /api/admin/htx/*
/// (SystemAdmin JWT) — sổ vốn góp + nhiệm kỳ/chức danh quản trị + point-in-time membership.
/// </summary>
public sealed class HtxAdminApiClient : GatewayAdminApiClientBase
{
    public HtxAdminApiClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        IJwtTokenService jwtTokenService,
        AuthenticationStateProvider authStateProvider,
        ILogger<HtxAdminApiClient> logger)
        : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger) { }

    protected override string GatewayRole => "SystemAdmin";

    // ── Capital ledger ──

    public async Task<List<CoopCapitalEntryApiDto>> ListCapitalEntriesAsync(
        Guid htxTenantId, Guid? memberId = null, DateTime? asOf = null, CancellationToken ct = default)
    {
        var uri = $"api/admin/htx/capital?htxTenantId={htxTenantId}";
        if (memberId is not null) uri += $"&memberId={memberId}";
        if (asOf is not null) uri += $"&asOf={asOf.Value:O}";
        var req = await CreateRequestAsync(HttpMethod.Get, uri);
        return await SendAndReadAsync<List<CoopCapitalEntryApiDto>>(HttpClient, req, ct) ?? new();
    }

    public async Task<List<MemberCapitalSummaryApiDto>> CapitalSummaryAsync(
        Guid htxTenantId, DateTime? asOf = null, CancellationToken ct = default)
    {
        var uri = $"api/admin/htx/capital/summary?htxTenantId={htxTenantId}";
        if (asOf is not null) uri += $"&asOf={asOf.Value:O}";
        var req = await CreateRequestAsync(HttpMethod.Get, uri);
        return await SendAndReadAsync<List<MemberCapitalSummaryApiDto>>(HttpClient, req, ct) ?? new();
    }

    public async Task<CoopCapitalMutationApiResult> RecordCapitalEntryAsync(
        Guid htxTenantId, Guid memberId, string kind, decimal amount, string assetType,
        DateTime effectiveAt, string? certificateRef = null, string? note = null,
        CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/htx/capital",
            new
            {
                HtxTenantId = htxTenantId,
                MemberId = memberId,
                Kind = kind,
                Amount = amount,
                AssetType = assetType,
                EffectiveAt = effectiveAt,
                CertificateRef = certificateRef,
                Note = note
            });
        return await SendAndReadAsync<CoopCapitalMutationApiResult>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("RecordCapitalEntry returned empty response.");
    }

    // ── Governance ──

    public async Task<List<CoopTermApiDto>> ListTermsAsync(Guid htxTenantId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get, $"api/admin/htx/governance/terms?htxTenantId={htxTenantId}");
        return await SendAndReadAsync<List<CoopTermApiDto>>(HttpClient, req, ct) ?? new();
    }

    public async Task<Guid> CreateTermAsync(
        Guid htxTenantId, string name, DateTime startDate, DateTime? endDate = null,
        string? resolutionRef = null, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/htx/governance/terms",
            new { HtxTenantId = htxTenantId, Name = name, StartDate = startDate, EndDate = endDate, ResolutionRef = resolutionRef });
        var result = await SendAndReadAsync<CreatedIdApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("CreateTerm returned empty response.");
        return result.TermId;
    }

    public async Task CloseTermAsync(Guid termId, string? resolutionRef = null, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/admin/htx/governance/terms/{termId}/close",
            new { ResolutionRef = resolutionRef });
        _ = await SendAndReadAsync<object>(HttpClient, req, ct);
    }

    public async Task<List<CoopPositionApiDto>> ListPositionsAsync(
        Guid htxTenantId, Guid? termId = null, CancellationToken ct = default)
    {
        var uri = $"api/admin/htx/governance/positions?htxTenantId={htxTenantId}";
        if (termId is not null) uri += $"&termId={termId}";
        var req = await CreateRequestAsync(HttpMethod.Get, uri);
        return await SendAndReadAsync<List<CoopPositionApiDto>>(HttpClient, req, ct) ?? new();
    }

    public async Task<CoopPositionMutationApiResult> AppointAsync(
        Guid htxTenantId, Guid termId, string role, Guid? memberId, string? externalName,
        DateTime appointedAt, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/htx/governance/positions",
            new
            {
                HtxTenantId = htxTenantId,
                TermId = termId,
                Role = role,
                MemberId = memberId,
                ExternalName = externalName,
                AppointedAt = appointedAt
            });
        return await SendAndReadAsync<CoopPositionMutationApiResult>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("Appoint returned empty response.");
    }

    public async Task EndPositionAsync(Guid positionId, DateTime? endedAt = null, string? reason = null, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/admin/htx/governance/positions/{positionId}/end",
            new { EndedAt = endedAt, Reason = reason });
        _ = await SendAndReadAsync<object>(HttpClient, req, ct);
    }

    // ── Distribution resolutions + charter config (CE-1.2) ──

    public async Task<List<DistributionResolutionApiDto>> ListResolutionsAsync(
        Guid htxTenantId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get, $"api/admin/htx/resolutions?htxTenantId={htxTenantId}");
        return await SendAndReadAsync<List<DistributionResolutionApiDto>>(HttpClient, req, ct) ?? new();
    }

    public async Task<DistributionResolutionApiDto?> GetApprovedResolutionAsync(
        Guid htxTenantId, string period, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get,
            $"api/admin/htx/resolutions/approved?htxTenantId={htxTenantId}&period={Uri.EscapeDataString(period)}");
        var dto = await SendAndReadAsync<DistributionResolutionApiDto>(HttpClient, req, ct);
        // Gateway trả { found:false } khi chưa có Approved — deserialize thành DTO rỗng (Id = Empty).
        return dto is null || dto.Id == Guid.Empty ? null : dto;
    }

    public async Task<DistributionResolutionApiDto> CreateResolutionDraftAsync(
        Guid htxTenantId, string period, decimal totalDistributable,
        decimal fundAllocationPct, decimal otherFundPct,
        decimal patronagePoolPct, decimal capitalPoolPct,
        string? resolutionRef, DateTime effectiveDate,
        decimal? quorumPct, decimal? approvalPct, string? minutesRef,
        CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/htx/resolutions",
            new
            {
                HtxTenantId = htxTenantId,
                Period = period,
                TotalDistributable = totalDistributable,
                FundAllocationPct = fundAllocationPct,
                OtherFundPct = otherFundPct,
                PatronagePoolPct = patronagePoolPct,
                CapitalPoolPct = capitalPoolPct,
                ResolutionRef = resolutionRef,
                EffectiveDate = effectiveDate,
                QuorumPct = quorumPct,
                ApprovalPct = approvalPct,
                MinutesRef = minutesRef
            });
        return await SendAndReadAsync<DistributionResolutionApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("CreateResolutionDraft returned empty response.");
    }

    public async Task<ResolutionValidationApiResult> ValidateResolutionAsync(
        Guid resolutionId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get, $"api/admin/htx/resolutions/{resolutionId}/validation");
        return await SendAndReadAsync<ResolutionValidationApiResult>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("ValidateResolution returned empty response.");
    }

    public async Task<ResolutionMutationApiResult> ApproveResolutionAsync(
        Guid resolutionId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/admin/htx/resolutions/{resolutionId}/approve",
            body: (object?)null);
        return await SendAndReadAsync<ResolutionMutationApiResult>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("ApproveResolution returned empty response.");
    }

    /// <summary>QC #222.2: DELETE /api/admin/htx/resolutions/{id} — xóa draft nhập sai.</summary>
    public async Task DeleteResolutionAsync(Guid resolutionId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Delete, $"api/admin/htx/resolutions/{resolutionId}");
        var resp = await HttpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"DeleteResolution failed ({(int)resp.StatusCode}): {body}");
        }
    }

    public async Task<CoopDistributionConfigApiDto> GetDistributionConfigAsync(
        Guid htxTenantId, DateTime? asOf = null, CancellationToken ct = default)
    {
        var uri = $"api/admin/htx/resolutions/config?htxTenantId={htxTenantId}";
        if (asOf is not null) uri += $"&asOf={asOf.Value:O}";
        var req = await CreateRequestAsync(HttpMethod.Get, uri);
        return await SendAndReadAsync<CoopDistributionConfigApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("GetDistributionConfig returned empty response.");
    }

    public async Task<CoopDistributionConfigApiDto> SaveDistributionConfigAsync(
        Guid htxTenantId, decimal patronagePoolMinPct, decimal fundMinPctExternal,
        decimal usageWeight, decimal laborWeight, DateTime effectiveFrom,
        CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/htx/resolutions/config",
            new
            {
                HtxTenantId = htxTenantId,
                PatronagePoolMinPct = patronagePoolMinPct,
                FundMinPctExternal = fundMinPctExternal,
                UsageWeight = usageWeight,
                LaborWeight = laborWeight,
                EffectiveFrom = effectiveFrom
            });
        return await SendAndReadAsync<CoopDistributionConfigApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("SaveDistributionConfig returned empty response.");
    }

    // ── Transaction classification (CE-2.1) ──

    public async Task<List<TransactionClassificationApiDto>> ListClassificationsAsync(
        Guid htxTenantId, string? label = null, DateTime? from = null, DateTime? to = null,
        bool includeHistory = false, CancellationToken ct = default)
    {
        var uri = $"api/admin/htx/classification?htxTenantId={htxTenantId}";
        if (!string.IsNullOrWhiteSpace(label)) uri += $"&label={Uri.EscapeDataString(label)}";
        if (from is not null) uri += $"&from={from.Value:O}";
        if (to is not null) uri += $"&to={to.Value:O}";
        if (includeHistory) uri += "&includeHistory=true";
        var req = await CreateRequestAsync(HttpMethod.Get, uri);
        return await SendAndReadAsync<List<TransactionClassificationApiDto>>(HttpClient, req, ct) ?? new();
    }

    public async Task<int> ClassifyPeriodAsync(
        Guid htxTenantId, DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/htx/classification/run",
            new { HtxTenantId = htxTenantId, From = from, To = to });
        var result = await SendAndReadAsync<ClassifiedCountApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("ClassifyPeriod returned empty response.");
        return result.Classified;
    }

    public async Task<ReconcileReportApiDto> ReconcileClassificationAsync(
        Guid htxTenantId, DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        var uri = $"api/admin/htx/classification/reconcile?htxTenantId={htxTenantId}";
        if (from is not null) uri += $"&from={from.Value:O}";
        if (to is not null) uri += $"&to={to.Value:O}";
        var req = await CreateRequestAsync(HttpMethod.Get, uri);
        return await SendAndReadAsync<ReconcileReportApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("ReconcileClassification returned empty response.");
    }

    // ── Patronage + Common Fund (CE-2.2) ──

    public async Task<PatronageReportApiDto> GetPatronageAsync(
        Guid htxTenantId, DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        var uri = $"api/admin/htx/patronage?htxTenantId={htxTenantId}";
        if (from is not null) uri += $"&from={from.Value:O}";
        if (to is not null) uri += $"&to={to.Value:O}";
        var req = await CreateRequestAsync(HttpMethod.Get, uri);
        return await SendAndReadAsync<PatronageReportApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("GetPatronage returned empty response.");
    }

    public async Task<FundReportApiDto> GetFundReportAsync(
        Guid htxTenantId, string? period = null, CancellationToken ct = default)
    {
        var uri = $"api/admin/htx/fund?htxTenantId={htxTenantId}";
        if (!string.IsNullOrWhiteSpace(period)) uri += $"&period={Uri.EscapeDataString(period)}";
        var req = await CreateRequestAsync(HttpMethod.Get, uri);
        return await SendAndReadAsync<FundReportApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("GetFundReport returned empty response.");
    }

    public async Task<FundEntryApiDto> RecordFundEntryAsync(
        Guid htxTenantId, string period, string source, decimal amount,
        string? basis, string? documentRef, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/htx/fund/entries",
            new
            {
                HtxTenantId = htxTenantId,
                Period = period,
                Source = source,
                Amount = amount,
                Basis = basis,
                DocumentRef = documentRef
            });
        return await SendAndReadAsync<FundEntryApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("RecordFundEntry returned empty response.");
    }

    public async Task SetFundDissolutionAsync(
        Guid htxTenantId, string disposition, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/htx/fund/dissolution",
            new { HtxTenantId = htxTenantId, Disposition = disposition });
        _ = await SendAndReadAsync<object>(HttpClient, req, ct);
    }

    public async Task SetPublishFinancialsAsync(
        Guid htxTenantId, bool publish, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/htx/fund/publish",
            new { HtxTenantId = htxTenantId, Publish = publish });
        _ = await SendAndReadAsync<object>(HttpClient, req, ct);
    }

    // ── CE-3.1: Revenue/cost ledger + distribution runs ──

    public async Task<RevenueCostReportApiDto> GetRevenueCostReportAsync(
        Guid htxTenantId, string period, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get,
            $"api/admin/htx/revenue-cost?htxTenantId={htxTenantId}&period={Uri.EscapeDataString(period)}");
        return await SendAndReadAsync<RevenueCostReportApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("GetRevenueCostReport returned empty response.");
    }

    public async Task<Guid> RecordRevenueEntryAsync(
        Guid htxTenantId, string period, string source, decimal amount,
        string? sourceRef, string? description, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/htx/revenue-entries",
            new
            {
                HtxTenantId = htxTenantId,
                Period = period,
                Source = source,
                Amount = amount,
                SourceRef = sourceRef,
                Description = description
            });
        var result = await SendAndReadAsync<CreatedIdResult>(HttpClient, req, ct);
        return result?.Id ?? Guid.Empty;
    }

    public async Task<Guid> RecordCostEntryAsync(
        Guid htxTenantId, string period, string category, decimal amount,
        string? sourceRef, string? description, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/htx/cost-entries",
            new
            {
                HtxTenantId = htxTenantId,
                Period = period,
                Category = category,
                Amount = amount,
                SourceRef = sourceRef,
                Description = description
            });
        var result = await SendAndReadAsync<CreatedIdResult>(HttpClient, req, ct);
        return result?.Id ?? Guid.Empty;
    }

    public async Task<int> CollectCommissionsAsync(
        Guid htxTenantId, string period, DateTime from, DateTime to, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/htx/revenue-entries/collect",
            new { HtxTenantId = htxTenantId, Period = period, From = from, To = to });
        var result = await SendAndReadAsync<ImportedCountApiDto>(HttpClient, req, ct);
        return result?.Imported ?? 0;
    }

    public async Task<DistributionRunApiDto> GenerateDistributionAsync(
        Guid htxTenantId, string period, DateTime periodFrom, DateTime periodTo, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, "api/admin/htx/distributions/generate",
            new { HtxTenantId = htxTenantId, Period = period, PeriodFrom = periodFrom, PeriodTo = periodTo });
        return await SendAndReadAsync<DistributionRunApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("GenerateDistribution returned empty response.");
    }

    public async Task<List<DistributionRunApiDto>> ListDistributionRunsAsync(
        Guid htxTenantId, string? period = null, CancellationToken ct = default)
    {
        var uri = $"api/admin/htx/distributions?htxTenantId={htxTenantId}";
        if (!string.IsNullOrWhiteSpace(period)) uri += $"&period={Uri.EscapeDataString(period)}";
        var req = await CreateRequestAsync(HttpMethod.Get, uri);
        return await SendAndReadAsync<List<DistributionRunApiDto>>(HttpClient, req, ct) ?? new();
    }

    public async Task<DistributionRunApiDto?> GetDistributionRunAsync(Guid runId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get, $"api/admin/htx/distributions/{runId}");
        return await SendAndReadAsync<DistributionRunApiDto>(HttpClient, req, ct);
    }

    public async Task CancelDistributionRunAsync(Guid runId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/admin/htx/distributions/{runId}/cancel", new { });
        _ = await SendAndReadAsync<object>(HttpClient, req, ct);
    }

    // ── CE-3.2: approve → voucher → mark-paid ──

    public async Task<DistributionRunApiDto> ApproveDistributionRunAsync(Guid runId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/admin/htx/distributions/{runId}/approve", new { });
        return await SendAndReadAsync<DistributionRunApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("ApproveDistributionRun returned empty response.");
    }

    public async Task<PayoutVoucherApiDto> CreatePayoutVoucherAsync(Guid runId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/admin/htx/distributions/{runId}/voucher", new { });
        return await SendAndReadAsync<PayoutVoucherApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("CreatePayoutVoucher returned empty response.");
    }

    public async Task<DistributionRunApiDto> MarkDistributionPaidAsync(Guid runId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/admin/htx/distributions/{runId}/mark-paid", new { });
        return await SendAndReadAsync<DistributionRunApiDto>(HttpClient, req, ct)
            ?? throw new InvalidOperationException("MarkDistributionPaid returned empty response.");
    }
    // ── B4: document templates ──

    public async Task<DocumentTemplateListApiDto?> ListDocumentTemplatesAsync(
        Guid htxTenantId, int? sector = null, LegalFormScope? legalForm = null, CancellationToken ct = default)
    {
        var uri = $"api/admin/htx/document-templates?htxTenantId={htxTenantId}";
        if (sector is not null) uri += $"&sector={sector}";
        if (legalForm is not null) uri += $"&legalForm={(int)legalForm.Value}";
        var req = await CreateRequestAsync(HttpMethod.Get, uri);
        return await SendAndReadAsync<DocumentTemplateListApiDto>(HttpClient, req, ct);
    }

    /// <summary>DOCLIB-D1: dict source-key → value cho auto-fill params.</summary>
    public async Task<Dictionary<string, string>> GetParamContextAsync(
        Guid htxTenantId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get,
            $"api/admin/htx/document-templates/param-context?htxTenantId={htxTenantId}");
        return await SendAndReadAsync<Dictionary<string, string>>(HttpClient, req, ct) ?? new();
    }

    public async Task<DocumentTemplateApiDto?> CloneTemplateAsync(
        Guid templateId, Guid htxTenantId, string? newName = null, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post,
            $"api/admin/htx/document-templates/{templateId}/clone",
            new { htxTenantId, newName });
        return await SendAndReadAsync<DocumentTemplateApiDto>(HttpClient, req, ct);
    }

    public async Task<GeneratedDocumentApiDto?> RenderDocumentAsync(
        Guid templateId, Guid htxTenantId, Dictionary<string, string> pars,
        string? sourceRef = null, int? annexSector = null, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post,
            $"api/admin/htx/document-templates/{templateId}/render",
            new { htxTenantId, @params = pars, sourceRef, annexSector });
        return await SendAndReadAsync<GeneratedDocumentApiDto>(HttpClient, req, ct);
    }

    public async Task<List<GeneratedDocumentApiDto>> ListGeneratedDocumentsAsync(
        Guid htxTenantId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Get,
            $"api/admin/htx/documents?htxTenantId={htxTenantId}");
        return await SendAndReadAsync<List<GeneratedDocumentApiDto>>(HttpClient, req, ct) ?? new();
    }
}

// ── API DTOs (camelCase JSON — System.Text.Json default) ────────────────────

public sealed record CoopCapitalEntryApiDto(
    Guid Id, Guid MemberId, string? MemberNumber, string Kind, decimal Amount,
    string AssetType, DateTime EffectiveAt, string? CertificateRef, string? Note,
    Guid RecordedByUserId, DateTime CreatedAt);

public sealed record MemberCapitalSummaryApiDto(Guid MemberId, string? MemberNumber, decimal TotalAmount, int EntryCount);

public sealed record CoopCapitalMutationApiResult(CoopCapitalEntryApiDto Entry, List<string> Warnings);

public sealed record CoopTermApiDto(
    Guid Id, string Name, DateTime StartDate, DateTime? EndDate,
    string? ResolutionRef, bool IsClosed, int ActivePositionCount);

public sealed record CoopPositionApiDto(
    Guid Id, Guid TermId, string Role, Guid? MemberId, string? MemberNumber,
    string? ExternalName, DateTime AppointedAt, DateTime? EndedAt, string? EndReason, bool IsActive);

public sealed record CoopPositionMutationApiResult(CoopPositionApiDto Position, List<string> Warnings);

public sealed record CreatedIdApiDto(Guid TermId);

// ── CE-1.2: Distribution resolution DTOs ──

public sealed record DistributionResolutionApiDto(
    Guid Id, string Period, decimal TotalDistributable,
    decimal FundAllocationPct, decimal OtherFundPct,
    decimal PatronagePoolPct, decimal CapitalPoolPct,
    string? ResolutionRef, DateTime EffectiveDate,
    decimal? QuorumPct, decimal? ApprovalPct, string? MinutesRef,
    string Status, Guid EnteredByUserId, Guid? ApprovedByUserId, DateTime? ApprovedAt,
    DateTime CreatedAt);

public sealed record ResolutionValidationApiResult(
    bool PatronagePoolOk, bool QuorumOk, bool ApprovalOk, bool PoolsSumOk,
    List<string> Warnings);

public sealed record ResolutionMutationApiResult(DistributionResolutionApiDto Resolution, List<string> Warnings);

public sealed record CoopDistributionConfigApiDto(
    decimal PatronagePoolMinPct, decimal FundMinPctExternal,
    decimal UsageWeight, decimal LaborWeight,
    DateTime? EffectiveFrom, bool IsCustom);

// ── CE-2.1: Transaction classification DTOs ──

public sealed record TransactionClassificationApiDto(
    Guid Id, string SourceType, Guid SourceId, string Label,
    decimal Amount, decimal InternalAmount, decimal ExternalAmount,
    Guid? BuyerCustomerId, Guid? BuyerMemberId, string? BuyerMemberNumber,
    string? AgreementRef, string RuleVersion, DateTime ClassifiedAt,
    bool IsLatest, DateTime? SourceDate);

public sealed record ClassifiedCountApiDto(int Classified);

public sealed record ReconcileReportApiDto(
    int OrderCount,
    decimal ClassifiedInternalTotal, decimal ClassifiedExternalTotal,
    decimal FlagInternalTotal, decimal FlagExternalTotal,
    decimal JournalInternalTotal, decimal JournalExternalTotal,
    int FlagMismatchCount,
    List<ReconcileMismatchApiDto> Mismatches);

public sealed record ReconcileMismatchApiDto(
    Guid OrderId, DateTime OrderDate, decimal Amount,
    bool FlagInternal, string ClassifiedLabel, string Reason);

// ── CE-2.2: Patronage report DTOs ──

public sealed record PatronageRowApiDto(
    Guid MemberId, string MemberNumber,
    decimal UsageAmount, decimal UsageShare,
    decimal LaborAmount, decimal LaborShare,
    decimal WeightedShare, decimal? EstimatedAmount);

public sealed record PatronageReportApiDto(
    Guid HtxTenantId, DateTime From, DateTime To, DateTime ComputedAt,
    decimal UsageWeight, decimal LaborWeight,
    decimal TotalUsage, decimal TotalLabor,
    bool IsEstimate, string? ResolutionRef,
    List<PatronageRowApiDto> Rows);

// ── CE-2.2: Fund DTOs ──

public sealed record FundEntryApiDto(
    Guid Id, string Period, string Source, decimal Amount,
    string? Basis, string? DocumentRef, DateTime CreatedAt);

public sealed record FundSourceTotalApiDto(string Source, decimal Total);

public sealed record FundReportApiDto(
    Guid HtxTenantId, string? Period,
    decimal OpeningBalance, decimal ClosingBalance,
    string? DissolutionDisposition, bool PublishFinancials,
    List<FundSourceTotalApiDto> BySource,
    List<FundEntryApiDto> Entries);

// ── CE-3.1: Revenue/cost ledger + distribution run DTOs ──

public sealed record RevenueEntryApiDto(
    Guid Id, string Period, string Source, decimal Amount,
    string? SourceRef, string? Description, DateTime CreatedAt);

public sealed record CostEntryApiDto(
    Guid Id, string Period, string Category, decimal Amount,
    string? SourceRef, string? Description, DateTime CreatedAt);

public sealed record SourceTotalApiDto(string Key, decimal Total);

public sealed record RevenueCostReportApiDto(
    List<RevenueEntryApiDto> Revenues,
    List<CostEntryApiDto> Costs,
    List<SourceTotalApiDto> RevenueBySource,
    List<SourceTotalApiDto> CostByCategory,
    decimal TotalRevenue, decimal TotalCost, decimal Net);

public sealed record CreatedIdResult(Guid Id);


public sealed record ImportedCountApiDto(int Imported);

public sealed record DistributionDetailApiDto(
    Guid Id, Guid MemberId, string? MemberNumber,
    decimal WeightedShare, decimal CapitalShare,
    decimal PatronageAmount, decimal CapitalAmount, decimal TotalAmount,
    decimal WithheldAmount, decimal NetAmount);

public sealed record DistributionRunApiDto(
    Guid Id, Guid ResolutionId, string Period, string Status, int Version,
    decimal TotalDistributable, decimal FundTrich, decimal OtherTrich, decimal Remainder,
    decimal PatronagePool, decimal CapitalPool, decimal Undistributed,
    List<string> Warnings, DateTime ComputedAt, Guid ComputedByUserId,
    Guid? ApprovedByUserId, DateTime? ApprovedAt,
    Guid? PaidByUserId, DateTime? PaidAt,
    string? PayoutVoucherNumber, Guid? PayoutJournalEntryId,
    List<DistributionDetailApiDto> Details);

public sealed record PayoutVoucherApiDto(Guid JournalEntryId, string? VoucherNumber, int LineCount);

public sealed record DocumentTemplateApiDto(
    Guid Id, string Code, string Name, DocumentKind Kind, int Version,
    DateTime EffectiveFrom, HtxSector Sector, string? ParentCode,
    string BodyMarkdown, string ParamSchemaJson, LegalFormScope Scope,
    bool IsPlatformDefault, bool IsActive);

public sealed record DocumentTemplateListApiDto(
    List<DocumentTemplateApiDto> Platform, List<DocumentTemplateApiDto> Clones);

public sealed record GeneratedDocumentApiDto(
    Guid Id, Guid TemplateId, int TemplateVersion, string Title,
    string ParamsJson, string? SourceRef, string RenderedMarkdown,
    string RenderedHash, Guid? GeneratedByUserId, DateTime GeneratedAt);
