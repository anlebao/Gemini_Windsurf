using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
namespace VanAn.CoreHub.Services.Membership
{
    /// <summary>
    /// HTX Admission Rules Phase 2c (task card: htx_admission_rules — 2026-12-24).
    /// CRUD rulesets + evaluate preview. Enforcement logic nằm ở MembershipApplicationService.ApproveAsync —
    /// EvaluateApplicationAsync ở đây là preview-only mirror (cùng evaluator, cùng rule-loading query).
    /// </summary>
    public class HtxAdmissionRuleService(
        IVanAnDbContext dbContext,
        ILogger<HtxAdmissionRuleService> logger) : IHtxAdmissionRuleService
    {
        public async Task<IReadOnlyList<HtxAdmissionRuleSetDto>> ListAsync(Guid htxTenantId, CancellationToken ct = default)
        {
            var tenantVo = new TenantId(htxTenantId);
            var ruleSets = await dbContext.HtxAdmissionRuleSets
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.TenantId == tenantVo)
                .OrderBy(r => r.AppliesToMembershipType)
                .ThenByDescending(r => r.EffectiveFrom)
                .ToListAsync(ct);
            return ruleSets.Select(MapToDto).ToList();
        }

        public async Task<Guid> CreateAsync(Guid htxTenantId, UpsertHtxAdmissionRuleSetRequest request, CancellationToken ct = default)
        {
            var tenantVo = new TenantId(htxTenantId);
            var membershipType = ParseMembershipType(request.MembershipType);
            var requiredLevel = ParseVerificationLevel(request.RequiredVerificationLevel);

            // Versioning: deactivate ruleset active cùng loại — version mới thay thế (OQ#3: không retroactive,
            // rule mới chỉ áp cho hồ sơ duyệt SAU EffectiveFrom).
            var existingActive = await dbContext.HtxAdmissionRuleSets
                .IgnoreQueryFilters()
                .Where(r => r.TenantId == tenantVo
                    && r.AppliesToMembershipType == membershipType
                    && r.IsActive)
                .ToListAsync(ct);
            foreach (var old in existingActive) old.Deactivate();

            var ruleSet = HtxAdmissionRuleSet.Create(
                tenantVo, membershipType, request.EffectiveFrom,
                requiredLevel, request.CapitalFeeMustBeSatisfied,
                request.AllowedRegions, request.AllowedExpectedRoles, request.MaxActiveMembers);
            dbContext.HtxAdmissionRuleSets.Add(ruleSet);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation(
                "Admission ruleset {RuleSetId} created for HTX {HtxId} type {Type} effective {EffectiveFrom} ({Deactivated} previous deactivated)",
                ruleSet.Id, htxTenantId, membershipType, request.EffectiveFrom, existingActive.Count);
            return ruleSet.Id;
        }

        public async Task UpdateAsync(Guid ruleSetId, Guid htxTenantId, UpsertHtxAdmissionRuleSetRequest request, CancellationToken ct = default)
        {
            var tenantVo = new TenantId(htxTenantId);
            var ruleSet = await dbContext.HtxAdmissionRuleSets
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(r => r.Id == ruleSetId && r.TenantId == tenantVo, ct)
                ?? throw new KeyNotFoundException($"Admission ruleset {ruleSetId} not found for HTX {htxTenantId}.");
            ruleSet.Update(
                ParseVerificationLevel(request.RequiredVerificationLevel),
                request.CapitalFeeMustBeSatisfied,
                request.AllowedRegions, request.AllowedExpectedRoles, request.MaxActiveMembers);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Admission ruleset {RuleSetId} updated for HTX {HtxId}", ruleSetId, htxTenantId);
        }

        public async Task DeactivateAsync(Guid ruleSetId, Guid htxTenantId, CancellationToken ct = default)
        {
            var tenantVo = new TenantId(htxTenantId);
            var ruleSet = await dbContext.HtxAdmissionRuleSets
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(r => r.Id == ruleSetId && r.TenantId == tenantVo, ct)
                ?? throw new KeyNotFoundException($"Admission ruleset {ruleSetId} not found for HTX {htxTenantId}.");
            ruleSet.Deactivate();
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Admission ruleset {RuleSetId} deactivated for HTX {HtxId}", ruleSetId, htxTenantId);
        }

        public async Task<AdmissionRuleCheckResult?> EvaluateApplicationAsync(Guid applicationId, CancellationToken ct = default)
        {
            var application = await dbContext.MembershipApplications
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == applicationId, ct)
                ?? throw new KeyNotFoundException($"Membership application {applicationId} not found.");

            var today = DateTime.UtcNow.Date;
            var ruleSet = await dbContext.HtxAdmissionRuleSets
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.TenantId == application.TenantId
                    && r.AppliesToMembershipType == application.MembershipType
                    && r.IsActive
                    && r.EffectiveFrom <= today)
                .OrderByDescending(r => r.EffectiveFrom)
                .FirstOrDefaultAsync(ct);
            if (ruleSet is null) return null;

            var activeMemberCount = await dbContext.Members
                .IgnoreQueryFilters()
                .CountAsync(m => m.TenantId == application.TenantId
                    && m.MembershipType == application.MembershipType
                    && m.Status == MemberStatus.Active, ct);

            var input = new AdmissionEvaluationInput(
                application.IdentityVerificationLevel,
                application.CapitalFeeStatus,
                application.Region,
                application.ExpectedRole,
                activeMemberCount);
            var violations = HtxAdmissionRuleEvaluator.Evaluate(ruleSet, input);
            return new AdmissionRuleCheckResult(
                violations.Count > 0,
                violations.Any(v => v.Severity == AdmissionViolationSeverity.Blocker),
                violations.Select(v => new AdmissionRuleCheckItem(
                    v.Code.ToString(),
                    v.Severity.ToString(),
                    v.Message)).ToList());
        }

        private static HtxAdmissionRuleSetDto MapToDto(HtxAdmissionRuleSet r) => new(
            r.Id,
            r.AppliesToMembershipType.ToString(),
            r.RequiredVerificationLevel?.ToString(),
            r.CapitalFeeMustBeSatisfied,
            r.AllowedRegions,
            r.AllowedExpectedRoles,
            r.MaxActiveMembers,
            r.EffectiveFrom,
            r.IsActive,
            r.CreatedAt);

        private static MembershipType ParseMembershipType(string value) =>
            Enum.TryParse<MembershipType>(value, ignoreCase: true, out var t)
                ? t
                : throw new ArgumentException($"Invalid membership type: '{value}'.", nameof(value));

        private static IdentityVerificationLevel? ParseVerificationLevel(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            return Enum.TryParse<IdentityVerificationLevel>(value, ignoreCase: true, out var l)
                ? l
                : throw new ArgumentException($"Invalid verification level: '{value}'.", nameof(value));
        }
    }
}
