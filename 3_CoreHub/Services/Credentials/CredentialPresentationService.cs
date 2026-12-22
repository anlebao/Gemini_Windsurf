using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.PartnerNetworks;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Services.Privacy;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;

namespace VanAn.CoreHub.Services.Credentials;

public class CredentialPresentationService : ICredentialPresentationService
{
    public const string GenericInvalidCode = "presentation_invalid";

    private readonly VanAnDbContext _context;
    private readonly ICustomerCredentialService _credentialService;
    private readonly IConsentService _consentService;
    private readonly ISharingGrantService _sharingGrantService;
    private readonly IDataAccessAuditRecorder _auditRecorder;
    private readonly IPriorityShopInternalClient _shopClient;
    private readonly IShopFeatureSettingsService _featureSettings;
    private readonly IConfiguration _configuration;
    private readonly ILogger<CredentialPresentationService>? _logger;
    private readonly IPartnerNetworkTrustService? _trustService;

    public CredentialPresentationService(
        VanAnDbContext context,
        ICustomerCredentialService credentialService,
        IConsentService consentService,
        ISharingGrantService sharingGrantService,
        IDataAccessAuditRecorder auditRecorder,
        IPriorityShopInternalClient shopClient,
        IShopFeatureSettingsService featureSettings,
        IConfiguration configuration,
        ILogger<CredentialPresentationService>? logger = null,
        IPartnerNetworkTrustService? trustService = null)
    {
        _context = context;
        _credentialService = credentialService;
        _consentService = consentService;
        _sharingGrantService = sharingGrantService;
        _auditRecorder = auditRecorder;
        _shopClient = shopClient;
        _featureSettings = featureSettings;
        _configuration = configuration;
        _logger = logger;
        _trustService = trustService;
    }

    public async Task<CreateCredentialPresentationResult> CreateAsync(
        Guid customerId, CreateCredentialPresentationRequest request, CancellationToken ct)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
        ArgumentNullException.ThrowIfNull(request);
        if (request.TargetTenantId == Guid.Empty)
            throw new ArgumentException("TargetTenantId is required.", nameof(request));
        if (request.CredentialIds is null || request.CredentialIds.Count == 0)
            throw new ArgumentException("At least one credentialId is required.", nameof(request));
        if (request.CredentialIds.Count > CredentialPresentation.MaxCredentialCount)
            throw new ArgumentException($"At most {CredentialPresentation.MaxCredentialCount} credentials may be presented.", nameof(request));

        // 1. Validate target tenant exists, is Active, and participates in Priority or HTX network
        var targetTenant = await _context.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == new TenantId(request.TargetTenantId) && !t.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"Target tenant {request.TargetTenantId} not found.");

        if (!targetTenant.IsActive())
            throw new InvalidOperationException("Target tenant is not active.");
        var priorityEnabled = await _featureSettings.IsEnabledAsync(
            request.TargetTenantId, nameof(ShopFeatureSettingsDto.Priority_Enabled), ct);
        if (!priorityEnabled && targetTenant.Type != TenantType.HTX)
            throw new InvalidOperationException("Target tenant is not enabled for Priority or HTX credential verification.");

        // 2. Validate ALL credentials belong to customer, are active, and are real-time valid (all-or-nothing)
        var distinctIds = request.CredentialIds.Distinct().ToList();
        var ownedCreds = await _context.CustomerCredentials
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => !c.IsDeleted && c.CustomerId == customerId && distinctIds.Contains(c.Id))
            .ToListAsync(ct);

        if (ownedCreds.Count != distinctIds.Count)
            throw new InvalidOperationException("One or more requested credentials do not belong to this customer.");

        foreach (var credId in distinctIds)
        {
            var validation = await _credentialService.ValidateForPresentationAsync(credId, ct);
            if (!validation.IsValid)
                throw new InvalidOperationException($"Credential {credId} is not currently valid for presentation.");
        }

        // 3. Pre-generate presentationId -> grant consent (EvidenceReference = presentationId) -> persist presentation in same UOW
        var presentationId = Guid.NewGuid();
        var ttlMinutes = ResolveTtlMinutes();
        var rawCode = GenerateRawCode();
        var codeHash = HashCode(rawCode);
        var now = DateTime.UtcNow;

        var strategy = _context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            var manageTx = _context.Database.CurrentTransaction is null;
            await using var tx = manageTx ? await _context.Database.BeginTransactionAsync(ct) : null;

            var consent = await _consentService.GrantAsync(new GrantConsentCommand(
                CustomerId: customerId,
                Purpose: ConsentPurposeKind.CredentialSharing,
                TenantScopeId: request.TargetTenantId,
                Source: ConsentSource.Api,
                EvidenceReference: presentationId.ToString()), ct);

            if (consent.ConsentId is null || consent.ConsentId == Guid.Empty)
                throw new InvalidOperationException("Failed to record CredentialSharing consent.");

            var presentation = CredentialPresentation.Create(
                presentationId,
                customerId,
                request.TargetTenantId,
                codeHash,
                distinctIds,
                now,
                ttlMinutes,
                consent.ConsentId.Value.ToString());

            _context.CredentialPresentations.Add(presentation);
            await _context.SaveChangesAsync(ct);

            if (tx is not null)
                await tx.CommitAsync(ct);

            return new CreateCredentialPresentationResult(presentation.Id, rawCode, presentation.ExpiresAt);
        });
    }

    public async Task<VerifyCredentialPresentationResult> VerifyAsync(
        Guid staffUserId, Guid tenantId, string rawCode, string? idempotencyKey, CancellationToken ct)
    {
        if (staffUserId == Guid.Empty || tenantId == Guid.Empty || string.IsNullOrWhiteSpace(rawCode))
            return InvalidResult();

        var inputHash = HashCode(rawCode.Trim());
        var now = DateTime.UtcNow;

        var presentation = await _context.CredentialPresentations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => !p.IsDeleted && p.CodeHash == inputHash, ct);

        if (presentation is null)
            return InvalidResult();

        // Constant-time hash comparison at application layer
        if (!CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(presentation.CodeHash),
            Encoding.UTF8.GetBytes(inputHash)))
        {
            return InvalidResult();
        }

        if (presentation.TargetTenantId != tenantId
            || presentation.Status != CredentialPresentationStatus.Active
            || presentation.ExpiresAt <= now)
        {
            return InvalidResult();
        }

        // Atomic Active -> Consumed transition so concurrent verifies succeed for at most one caller
        var affected = await _context.CredentialPresentations
            .IgnoreQueryFilters()
            .Where(p => p.Id == presentation.Id
                && p.Status == CredentialPresentationStatus.Active
                && p.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(p => p.Status, CredentialPresentationStatus.Consumed)
                .SetProperty(p => p.ConsumedAt, now)
                .SetProperty(p => p.ConsumedByUserId, staffUserId)
                .SetProperty(p => p.UpdatedAt, now), ct);

        if (affected != 1)
            return InvalidResult();

        // Keep change tracker consistent if caller reuses the same DbContext (e.g. tests or same-scope reads)
        var tracked = _context.ChangeTracker.Entries<CredentialPresentation>()
            .FirstOrDefault(e => e.Entity.Id == presentation.Id);
        if (tracked is not null)
            tracked.State = EntityState.Detached;

        var credentialIds = presentation.GetCredentialIds();
        var validSummaries = new List<CustomerCredentialSummaryDto>();
        foreach (var credId in credentialIds)
        {
            var validation = await _credentialService.ValidateForPresentationAsync(credId, ct);
            if (validation.IsValid && validation.Summary is not null)
                validSummaries.Add(await EnrichWithTrustPolicyAsync(tenantId, validation, ct));
        }

        // Mandatory PR1C DataAccessAudit record
        await _auditRecorder.RecordAsync(new DataAccessAuditEntry(
            CustomerId: presentation.CustomerId,
            ActorType: DataAccessActorType.Staff,
            ActorUserId: staffUserId,
            AccessorTenantId: tenantId,
            Action: DataAccessAction.ViewProfile,
            Purpose: ConsentPurposeKind.CredentialSharing,
            DataCategory: SharingDataCategory.Credentials,
            FieldsAccessed: $"presentation:{presentation.Id:N};count:{validSummaries.Count}",
            Endpoint: "/api/v1/partner/credentials/verify-presentation",
            Outcome: DataAccessOutcome.Allowed), ct);

        return new VerifyCredentialPresentationResult(
            Valid: true,
            AllValid: validSummaries.Count == credentialIds.Count,
            RequestedCredentialCount: credentialIds.Count,
            ValidCredentialCount: validSummaries.Count,
            Credentials: validSummaries);
    }

    public async Task RevokeAsync(Guid presentationId, Guid customerId, CancellationToken ct)
    {
        if (presentationId == Guid.Empty)
            throw new ArgumentException("PresentationId cannot be empty.", nameof(presentationId));
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));

        var pres = await _context.CredentialPresentations
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.Id == presentationId && !p.IsDeleted && p.CustomerId == customerId, ct)
            ?? throw new KeyNotFoundException($"Presentation {presentationId} not found.");

        pres.Revoke(DateTime.UtcNow);
        await _context.SaveChangesAsync(ct);
    }

    public async Task<CreateCredentialSharingResult> CreatePersistentSharingGrantAsync(
        Guid customerId, Guid credentialId, CreateCredentialSharingRequest request, CancellationToken ct)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
        if (credentialId == Guid.Empty)
            throw new ArgumentException("CredentialId cannot be empty.", nameof(credentialId));
        ArgumentNullException.ThrowIfNull(request);

        var cred = await _context.CustomerCredentials
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == credentialId && !c.IsDeleted && c.CustomerId == customerId, ct)
            ?? throw new KeyNotFoundException($"Credential {credentialId} not found.");

        var category = MapCredentialTypeToCategory(cred.CredentialType);

        // Ensure CredentialSharing consent exists for target tenant + create PR1B SharingGrant (no parallel grant table)
        await _consentService.GrantAsync(new GrantConsentCommand(
            CustomerId: customerId,
            Purpose: ConsentPurposeKind.CredentialSharing,
            TenantScopeId: request.TenantId,
            Source: ConsentSource.Api,
            EvidenceReference: $"credential-sharing:{credentialId:N}"), ct);

        var grant = await _sharingGrantService.CreateOrReactivateAsync(new CreateSharingGrantCommand(
            CustomerId: customerId,
            TenantId: request.TenantId,
            DataCategory: category,
            ExpiresAt: request.ExpiresAt,
            Source: ConsentSource.Api), ct);

        return new CreateCredentialSharingResult(grant.GrantId, grant.TenantId, grant.DataCategory, grant.ExpiresAt);
    }

    public async Task<IReadOnlyList<CustomerCredentialSummaryDto>> ListSharedForSessionAsync(
        Guid staffUserId, Guid tenantId, Guid prioritySessionId, CancellationToken ct)
    {
        if (staffUserId == Guid.Empty)
            throw new ArgumentException("StaffUserId cannot be empty.", nameof(staffUserId));
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));
        if (prioritySessionId == Guid.Empty)
            throw new ArgumentException("PrioritySessionId cannot be empty.", nameof(prioritySessionId));

        var route = await _shopClient.ResolveRouteAsync(
            tenantId, prioritySessionId, customerId: null, staffUserId: staffUserId, escalationLevel: 0, ct);

        if (route is null || !route.Found || !route.Active || !route.CustomerId.HasValue || route.CustomerId.Value == Guid.Empty)
            throw new KeyNotFoundException($"Active priority session {prioritySessionId} not found for tenant.");

        var customerId = route.CustomerId.Value;

        // Fail-closed consent check (no positive cache)
        var consentDecision = await _consentService.CheckAsync(
            customerId, ConsentPurposeKind.CredentialSharing, tenantId, ct);
        if (!consentDecision.Allowed)
        {
            await _auditRecorder.RecordAsync(new DataAccessAuditEntry(
                CustomerId: customerId,
                ActorType: DataAccessActorType.Staff,
                ActorUserId: staffUserId,
                AccessorTenantId: tenantId,
                Action: DataAccessAction.ViewProfile,
                Purpose: ConsentPurposeKind.CredentialSharing,
                DataCategory: SharingDataCategory.Credentials,
                FieldsAccessed: $"session:{prioritySessionId:N}",
                Endpoint: "/api/v1/partner/credentials/by-session",
                Outcome: DataAccessOutcome.Denied,
                ReasonCode: consentDecision.ReasonCode), ct);
            return Array.Empty<CustomerCredentialSummaryDto>();
        }

        // Check legacy superset Credentials=5 and granular categories 7/8/9
        var hasAll = await _sharingGrantService.HasValidGrantAsync(customerId, tenantId, SharingDataCategory.Credentials, ct);
        var allowedTypes = new HashSet<CustomerCredentialType>();
        if (hasAll)
        {
            allowedTypes.Add(CustomerCredentialType.IdentityVerified);
            allowedTypes.Add(CustomerCredentialType.BusinessLicenseVerified);
            allowedTypes.Add(CustomerCredentialType.HtxMemberActive);
        }
        else
        {
            if (await _sharingGrantService.HasValidGrantAsync(customerId, tenantId, SharingDataCategory.CredentialIdentity, ct))
                allowedTypes.Add(CustomerCredentialType.IdentityVerified);
            if (await _sharingGrantService.HasValidGrantAsync(customerId, tenantId, SharingDataCategory.CredentialBusiness, ct))
                allowedTypes.Add(CustomerCredentialType.BusinessLicenseVerified);
            if (await _sharingGrantService.HasValidGrantAsync(customerId, tenantId, SharingDataCategory.CredentialMembership, ct))
                allowedTypes.Add(CustomerCredentialType.HtxMemberActive);
        }

        if (allowedTypes.Count == 0)
        {
            await _auditRecorder.RecordAsync(new DataAccessAuditEntry(
                CustomerId: customerId,
                ActorType: DataAccessActorType.Staff,
                ActorUserId: staffUserId,
                AccessorTenantId: tenantId,
                Action: DataAccessAction.ViewProfile,
                Purpose: ConsentPurposeKind.CredentialSharing,
                DataCategory: SharingDataCategory.Credentials,
                FieldsAccessed: $"session:{prioritySessionId:N}",
                Endpoint: "/api/v1/partner/credentials/by-session",
                Outcome: DataAccessOutcome.Denied,
                ReasonCode: "NO_SHARING_GRANT"), ct);
            return Array.Empty<CustomerCredentialSummaryDto>();
        }

        var creds = await _context.CustomerCredentials
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => !c.IsDeleted
                && c.CustomerId == customerId
                && c.Status == CustomerCredentialStatus.Active
                && allowedTypes.Contains(c.CredentialType))
            .ToListAsync(ct);

        var validSummaries = new List<CustomerCredentialSummaryDto>();
        foreach (var cred in creds)
        {
            var validation = await _credentialService.ValidateForPresentationAsync(cred.Id, ct);
            if (validation.IsValid && validation.Summary is not null)
                validSummaries.Add(await EnrichWithTrustPolicyAsync(tenantId, validation, ct));
        }

        await _auditRecorder.RecordAsync(new DataAccessAuditEntry(
            CustomerId: customerId,
            ActorType: DataAccessActorType.Staff,
            ActorUserId: staffUserId,
            AccessorTenantId: tenantId,
            Action: DataAccessAction.ViewProfile,
            Purpose: ConsentPurposeKind.CredentialSharing,
            DataCategory: SharingDataCategory.Credentials,
            FieldsAccessed: $"session:{prioritySessionId:N};count:{validSummaries.Count}",
            Endpoint: "/api/v1/partner/credentials/by-session",
            Outcome: DataAccessOutcome.Allowed), ct);

        return validSummaries;
    }

    public static SharingDataCategory MapCredentialTypeToCategory(CustomerCredentialType type) => type switch
    {
        CustomerCredentialType.IdentityVerified => SharingDataCategory.CredentialIdentity,
        CustomerCredentialType.BusinessLicenseVerified => SharingDataCategory.CredentialBusiness,
        CustomerCredentialType.HtxMemberActive => SharingDataCategory.CredentialMembership,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, $"Unknown CustomerCredentialType: {type}.")
    };

    private async Task<CustomerCredentialSummaryDto> EnrichWithTrustPolicyAsync(
        Guid verifierTenantId,
        CredentialValidationResult validation,
        CancellationToken ct)
    {
        var summary = validation.Summary!;
        if (_trustService is null)
            return summary;

        try
        {
            var issuerScope = validation.IssuerTenantIdValue ?? PlatformIds.PlatformTenant;
            var decision = await _trustService.ResolveAsync(verifierTenantId, summary.CredentialType, issuerScope, ct);
            return summary with
            {
                AcceptedByTenantPolicy = decision.Accepted,
                AcceptanceReason = decision.Reason
            };
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "PartnerNetworkTrustService failed for verifier tenant {TenantId} credentialType={CredentialType}; failing safe with policy_unavailable",
                verifierTenantId, summary.CredentialType);
            return summary with
            {
                AcceptedByTenantPolicy = false,
                AcceptanceReason = "policy_unavailable"
            };
        }
    }

    private int ResolveTtlMinutes()
    {
        var raw = _configuration["Priority:CredentialPresentationTtlMinutes"];
        if (int.TryParse(raw, out var configured))
            return Math.Clamp(configured, CredentialPresentation.MinTtlMinutes, CredentialPresentation.MaxTtlMinutes);
        return CredentialPresentation.DefaultTtlMinutes;
    }

    private static string GenerateRawCode()
    {
        // 16 bytes = 128-bit cryptographic entropy, base64url encoded
        var bytes = RandomNumberGenerator.GetBytes(16);
        var encoded = Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
        return $"VPC-{encoded}";
    }

    private static string HashCode(string rawCode)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawCode));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static VerifyCredentialPresentationResult InvalidResult() => new(
        Valid: false,
        AllValid: false,
        RequestedCredentialCount: 0,
        ValidCredentialCount: 0,
        Credentials: Array.Empty<CustomerCredentialSummaryDto>(),
        ErrorCode: GenericInvalidCode);
}
