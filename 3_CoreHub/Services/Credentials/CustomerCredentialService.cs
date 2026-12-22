using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Services.Credentials;

public class CustomerCredentialService : ICustomerCredentialService
{
    private readonly VanAnDbContext _context;
    private readonly ILogger<CustomerCredentialService>? _logger;

    public CustomerCredentialService(VanAnDbContext context, ILogger<CustomerCredentialService>? logger = null)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<Guid> IssuePlatformCredentialAsync(
        Guid customerId,
        CustomerCredentialType type,
        Guid actorUserId,
        string? idempotencyKey,
        CancellationToken ct)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
        if (actorUserId == Guid.Empty)
            throw new ArgumentException("ActorUserId cannot be empty.", nameof(actorUserId));
        if (type == CustomerCredentialType.HtxMemberActive)
            throw new InvalidOperationException("HtxMemberActive cannot be issued via platform manual endpoint; it is issued by HTX reconciliation.");
        if (!Enum.IsDefined(type))
            throw new ArgumentException($"Unknown credential type: {type}.", nameof(type));

        var platformIssuer = await _context.CredentialIssuers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(i => !i.IsDeleted
                && i.IssuerType == CredentialIssuerType.Platform
                && i.Status == CredentialIssuerStatus.Active, ct)
            ?? throw new InvalidOperationException("No active Platform CredentialIssuer is provisioned.");

        // Idempotent active lookup
        var existing = await _context.CustomerCredentials
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => !c.IsDeleted
                && c.CustomerId == customerId
                && c.CredentialType == type
                && c.IssuerId == platformIssuer.Id
                && c.Status == CustomerCredentialStatus.Active, ct);
        if (existing is not null)
            return existing.Id;

        var evidenceDocIds = await ResolveRequiredVaultEvidenceAsync(customerId, type, ct);

        var credential = CustomerCredential.Issue(
            customerId,
            platformIssuer.Id,
            type,
            DateTime.UtcNow);

        var issuedEvent = CustomerCredentialEvent.Create(
            credential.Id,
            CredentialEventType.Issued,
            actorUserId,
            reason: "platform_verified");

        _context.CustomerCredentials.Add(credential);
        foreach (var docId in evidenceDocIds)
            _context.CustomerCredentialEvidences.Add(CustomerCredentialEvidence.Create(credential.Id, docId));
        _context.CustomerCredentialEvents.Add(issuedEvent);

        try
        {
            await _context.SaveChangesAsync(ct);
            return credential.Id;
        }
        catch (DbUpdateException)
        {
            DetachAddedCredentialEntries();
            var raceExisting = await _context.CustomerCredentials
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(c => !c.IsDeleted
                    && c.CustomerId == customerId
                    && c.CredentialType == type
                    && c.IssuerId == platformIssuer.Id
                    && c.Status == CustomerCredentialStatus.Active, ct);
            if (raceExisting is not null)
                return raceExisting.Id;
            throw;
        }
    }

    public async Task RevokeCredentialAsync(Guid credentialId, Guid actorUserId, string reason, CancellationToken ct)
    {
        if (credentialId == Guid.Empty)
            throw new ArgumentException("CredentialId cannot be empty.", nameof(credentialId));
        if (actorUserId == Guid.Empty)
            throw new ArgumentException("ActorUserId cannot be empty.", nameof(actorUserId));
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        var cred = await _context.CustomerCredentials
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Id == credentialId && !c.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"Credential {credentialId} not found.");

        var evt = cred.Revoke(actorUserId, reason);
        _context.CustomerCredentialEvents.Add(evt);
        await _context.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<CustomerCredentialDto>> ListForCustomerAsync(Guid customerId, CancellationToken ct)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));

        var creds = await _context.CustomerCredentials
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => !c.IsDeleted && c.CustomerId == customerId)
            .OrderByDescending(c => c.IssuedAt)
            .ToListAsync(ct);

        if (creds.Count == 0)
            return Array.Empty<CustomerCredentialDto>();

        var issuerIds = creds.Select(c => c.IssuerId).Distinct().ToList();
        var issuers = await _context.CredentialIssuers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(i => issuerIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, ct);

        return creds.Select(c =>
        {
            issuers.TryGetValue(c.IssuerId, out var issuer);
            return new CustomerCredentialDto(
                c.Id,
                c.IssuerId,
                issuer?.DisplayName ?? "Unknown Issuer",
                issuer?.TrustLevel ?? CredentialIssuerTrustLevel.Self,
                c.CredentialType,
                c.Status,
                c.IssuedAt,
                c.ExpiresAt);
        }).ToList();
    }

    public async Task<CredentialValidationResult> ValidateForPresentationAsync(Guid credentialId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var cred = await _context.CustomerCredentials
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == credentialId && !c.IsDeleted, ct);
        if (cred is null)
            return new CredentialValidationResult(false, "credential_not_found", null);

        if (!cred.IsActiveAt(now))
            return new CredentialValidationResult(false, "credential_not_active", null);

        var issuer = await _context.CredentialIssuers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == cred.IssuerId && !i.IsDeleted, ct);
        if (issuer is null || issuer.Status != CredentialIssuerStatus.Active)
            return new CredentialValidationResult(false, "issuer_not_active", null);

        switch (cred.CredentialType)
        {
            case CustomerCredentialType.IdentityVerified:
            case CustomerCredentialType.BusinessLicenseVerified:
                var evidenceOk = await AreEvidenceDocsCurrentlyValidAsync(cred.Id, cred.CustomerId, cred.CredentialType, ct);
                if (!evidenceOk)
                    return new CredentialValidationResult(false, "evidence_invalid", null);
                break;

            case CustomerCredentialType.HtxMemberActive:
                if (!cred.SourceMemberId.HasValue || !issuer.TenantIdValue.HasValue)
                    return new CredentialValidationResult(false, "member_reference_missing", null);

                var member = await _context.Members
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(m => m.Id == cred.SourceMemberId.Value && !m.IsDeleted, ct);

                if (member is null
                    || member.Status != MemberStatus.Active
                    || member.MemberCustomerId != cred.CustomerId
                    || member.TenantId != new TenantId(issuer.TenantIdValue.Value))
                {
                    return new CredentialValidationResult(false, "member_not_active", null);
                }
                break;

            default:
                return new CredentialValidationResult(false, "unknown_credential_type", null);
        }

        var summary = new CustomerCredentialSummaryDto(
            cred.CredentialType,
            issuer.DisplayName,
            issuer.TrustLevel,
            cred.Status,
            cred.IssuedAt,
            cred.ExpiresAt);

        return new CredentialValidationResult(true, null, summary, issuer.TenantIdValue);
    }

    public async Task<int> ReconcileHtxMemberCredentialsAsync(int batchSize, CancellationToken ct)
    {
        if (batchSize <= 0) batchSize = 100;
        var changes = 0;

        var activeHtxIssuers = await _context.CredentialIssuers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(i => !i.IsDeleted
                && i.IssuerType == CredentialIssuerType.Htx
                && i.Status == CredentialIssuerStatus.Active
                && i.TenantIdValue != null)
            .ToListAsync(ct);

        var issuerByTenant = activeHtxIssuers.ToDictionary(i => i.TenantIdValue!.Value, i => i);

        // 1. Revoke active HtxMemberActive credentials whose member is no longer Active (or issuer no longer active)
        var activeMemberCreds = await _context.CustomerCredentials
            .IgnoreQueryFilters()
            .Where(c => !c.IsDeleted
                && c.CredentialType == CustomerCredentialType.HtxMemberActive
                && c.Status == CustomerCredentialStatus.Active)
            .Take(batchSize)
            .ToListAsync(ct);

        if (activeMemberCreds.Count > 0)
        {
            var memberIds = activeMemberCreds.Where(c => c.SourceMemberId.HasValue).Select(c => c.SourceMemberId!.Value).Distinct().ToList();
            var members = await _context.Members
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(m => memberIds.Contains(m.Id) && !m.IsDeleted)
                .ToDictionaryAsync(m => m.Id, ct);

            foreach (var cred in activeMemberCreds)
            {
                var valid = cred.SourceMemberId.HasValue
                    && members.TryGetValue(cred.SourceMemberId.Value, out var m)
                    && m.Status == MemberStatus.Active
                    && m.MemberCustomerId == cred.CustomerId
                    && issuerByTenant.TryGetValue(m.TenantId.Value, out var iss)
                    && iss.Id == cred.IssuerId;

                if (!valid)
                {
                    var evt = cred.Revoke(actorUserId: null, reason: "member_not_active");
                    _context.CustomerCredentialEvents.Add(evt);
                    changes++;
                }
            }

            if (changes > 0)
                await _context.SaveChangesAsync(ct);
        }

        // 2. Issue HtxMemberActive for Active individual members at Active HTX issuers who don't yet have an Active credential
        if (activeHtxIssuers.Count == 0)
            return changes;

        var htxTenantIds = activeHtxIssuers.Select(i => new TenantId(i.TenantIdValue!.Value)).ToList();
        var activeIndividualMembers = await _context.Members
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => !m.IsDeleted
                && m.Status == MemberStatus.Active
                && m.MemberCustomerId != null
                && htxTenantIds.Contains(m.TenantId))
            .Take(batchSize)
            .ToListAsync(ct);

        foreach (var member in activeIndividualMembers)
        {
            if (!issuerByTenant.TryGetValue(member.TenantId.Value, out var issuer))
                continue;

            var customerId = member.MemberCustomerId!.Value;
            var hasActive = await _context.CustomerCredentials
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(c => !c.IsDeleted
                    && c.CustomerId == customerId
                    && c.CredentialType == CustomerCredentialType.HtxMemberActive
                    && c.IssuerId == issuer.Id
                    && c.Status == CustomerCredentialStatus.Active, ct);

            if (hasActive)
                continue;

            var cred = CustomerCredential.Issue(
                customerId,
                issuer.Id,
                CustomerCredentialType.HtxMemberActive,
                DateTime.UtcNow,
                expiresAtUtc: null,
                sourceMemberId: member.Id);

            var evt = CustomerCredentialEvent.Create(
                cred.Id,
                CredentialEventType.Issued,
                actorUserId: null,
                reason: "htx_member_reconcile");

            _context.CustomerCredentials.Add(cred);
            _context.CustomerCredentialEvents.Add(evt);
            changes++;
        }

        if (changes > 0)
            await _context.SaveChangesAsync(ct);

        _logger?.LogInformation("ReconcileHtxMemberCredentials completed: changes={Changes}", changes);
        return changes;
    }

    public async Task<int> ReconcileEvidenceCredentialsAsync(int batchSize, CancellationToken ct)
    {
        if (batchSize <= 0) batchSize = 100;
        var changes = 0;

        var activeEvidenceCreds = await _context.CustomerCredentials
            .IgnoreQueryFilters()
            .Where(c => !c.IsDeleted
                && c.Status == CustomerCredentialStatus.Active
                && (c.CredentialType == CustomerCredentialType.IdentityVerified
                    || c.CredentialType == CustomerCredentialType.BusinessLicenseVerified))
            .Take(batchSize)
            .ToListAsync(ct);

        foreach (var cred in activeEvidenceCreds)
        {
            var valid = await AreEvidenceDocsCurrentlyValidAsync(cred.Id, cred.CustomerId, cred.CredentialType, ct);
            if (!valid)
            {
                // OQ-5: terminal Revoked with reason evidence_invalid (never auto-reactivated).
                var evt = cred.Revoke(actorUserId: null, reason: "evidence_invalid");
                _context.CustomerCredentialEvents.Add(evt);
                changes++;
            }
        }

        if (changes > 0)
            await _context.SaveChangesAsync(ct);

        _logger?.LogInformation("ReconcileEvidenceCredentials completed: changes={Changes}", changes);
        return changes;
    }

    private async Task<IReadOnlyList<Guid>> ResolveRequiredVaultEvidenceAsync(
        Guid customerId, CustomerCredentialType type, CancellationToken ct)
    {
        var verifiedDocs = await _context.CustomerIdentityDocuments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(d => !d.IsDeleted
                && d.CustomerId == customerId
                && d.Status == IdentityDocumentStatus.Verified)
            .OrderByDescending(d => d.VerifiedAt ?? d.CreatedAt)
            .ToListAsync(ct);

        switch (type)
        {
            case CustomerCredentialType.IdentityVerified:
                var front = verifiedDocs.FirstOrDefault(d => d.DocType == IdentityDocumentType.IdCardFront);
                var back = verifiedDocs.FirstOrDefault(d => d.DocType == IdentityDocumentType.IdCardBack);
                if (front is null || back is null)
                    throw new InvalidOperationException("IdentityVerified requires both IdCardFront and IdCardBack documents in Verified status.");
                return new[] { front.Id, back.Id };

            case CustomerCredentialType.BusinessLicenseVerified:
                var gpkd = verifiedDocs.FirstOrDefault(d => d.DocType == IdentityDocumentType.BusinessLicense);
                if (gpkd is null)
                    throw new InvalidOperationException("BusinessLicenseVerified requires a BusinessLicense document in Verified status.");
                return new[] { gpkd.Id };

            default:
                throw new ArgumentException($"Unsupported platform credential type: {type}.", nameof(type));
        }
    }

    private async Task<bool> AreEvidenceDocsCurrentlyValidAsync(
        Guid credentialId, Guid customerId, CustomerCredentialType type, CancellationToken ct)
    {
        var evidenceDocIds = await _context.CustomerCredentialEvidences
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => !e.IsDeleted && e.CredentialId == credentialId)
            .Select(e => e.VaultDocumentId)
            .ToListAsync(ct);

        if (evidenceDocIds.Count == 0)
            return false;

        var docs = await _context.CustomerIdentityDocuments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(d => evidenceDocIds.Contains(d.Id)
                && !d.IsDeleted
                && d.CustomerId == customerId
                && d.Status == IdentityDocumentStatus.Verified)
            .ToListAsync(ct);

        if (docs.Count != evidenceDocIds.Count)
            return false;

        return type switch
        {
            CustomerCredentialType.IdentityVerified =>
                docs.Any(d => d.DocType == IdentityDocumentType.IdCardFront)
                && docs.Any(d => d.DocType == IdentityDocumentType.IdCardBack),
            CustomerCredentialType.BusinessLicenseVerified =>
                docs.Any(d => d.DocType == IdentityDocumentType.BusinessLicense),
            _ => false
        };
    }

    private void DetachAddedCredentialEntries()
    {
        foreach (var entry in _context.ChangeTracker.Entries()
            .Where(e => e.State == EntityState.Added
                && (e.Entity is CustomerCredential || e.Entity is CustomerCredentialEvidence || e.Entity is CustomerCredentialEvent))
            .ToList())
        {
            entry.State = EntityState.Detached;
        }
    }
}
