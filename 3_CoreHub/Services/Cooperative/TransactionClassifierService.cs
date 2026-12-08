using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;

namespace VanAn.CoreHub.Services.Cooperative
{
    /// <summary>Implementation — xem <see cref="ITransactionClassifier"/> cho contract.</summary>
    public class TransactionClassifierService(
        VanAnDbContext dbContext,
        IMembershipStatusLookup membershipLookup,
        IDistributionResolutionService resolutionService,
        ILogger<TransactionClassifierService> logger) : ITransactionClassifier
    {
        private const string RuleVersionPrefix = "cee-2.1";

        public async Task<TransactionClassificationDto> ClassifyOrderAsync(
            Guid htxTenantId, Guid orderId, Guid classifiedByUserId, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var order = await dbContext.Orders
                .IgnoreQueryFilters().AsNoTracking()
                .FirstOrDefaultAsync(o => o.Id == orderId && o.TenantId == htxVo, ct)
                ?? throw new KeyNotFoundException($"Order {orderId} not found on HTX {htxTenantId}.");

            var (member, buyerTenantId) = await ResolveBuyerMemberAsync(
                htxVo, order.CustomerId, order.OrderDate, ct);

            var label = member?.MembershipType == MembershipType.OfficialMember
                ? TransactionLabel.Internal
                : TransactionLabel.External;

            var ruleVersion = await ResolveRuleVersionAsync(htxTenantId, order.OrderDate, ct);
            var agreementRef = member is null ? null : await ResolveAgreementRefAsync(htxVo, member, ct);

            var internalAmt = label == TransactionLabel.Internal ? order.TotalAmount : 0m;
            var externalAmt = label == TransactionLabel.External ? order.TotalAmount : 0m;

            // Idempotent: latest entry giống hệt (label + split + rule) → trả lại, không tạo mới.
            var latest = await dbContext.TransactionClassifications
                .IgnoreQueryFilters()
                .Where(c => c.TenantId == htxVo
                    && c.SourceType == ClassificationSourceType.Order
                    && c.SourceId == orderId && c.IsLatest)
                .FirstOrDefaultAsync(ct);
            if (latest is not null
                && latest.Label == label
                && latest.InternalAmount == internalAmt
                && latest.ExternalAmount == externalAmt
                && latest.RuleVersion == ruleVersion)
            {
                return ToDto(latest, order.OrderDate, member?.MemberNumber);
            }

            var entry = TransactionClassification.Create(
                htxVo, ClassificationSourceType.Order, orderId, label,
                order.TotalAmount, internalAmt, externalAmt,
                order.CustomerId, member?.Id, agreementRef, ruleVersion,
                classifiedByUserId, latest?.Id);

            if (latest is not null)
                latest.MarkSuperseded();
            dbContext.TransactionClassifications.Add(entry);
            await dbContext.SaveChangesAsync(ct);

            logger.LogInformation(
                "Classified order {OrderId} on HTX {HtxId}: {Label} (member {MemberId}, rule {Rule})",
                orderId, htxTenantId, label, member?.Id, ruleVersion);
            return ToDto(entry, order.OrderDate, member?.MemberNumber);
        }

        public async Task<int> ClassifyPeriodAsync(
            Guid htxTenantId, DateTime? from, DateTime? to, Guid classifiedByUserId, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var query = dbContext.Orders
                .IgnoreQueryFilters().AsNoTracking()
                .Where(o => o.TenantId == htxVo);
            if (from is not null) query = query.Where(o => o.OrderDate >= from.Value);
            if (to is not null) query = query.Where(o => o.OrderDate < to.Value);

            var orderIds = await query.Select(o => o.Id).ToListAsync(ct);
            foreach (var orderId in orderIds)
                await ClassifyOrderAsync(htxTenantId, orderId, classifiedByUserId, ct);

            logger.LogInformation("ClassifyPeriod: {Count} orders on HTX {HtxId}", orderIds.Count, htxTenantId);
            return orderIds.Count;
        }

        public async Task<IReadOnlyList<TransactionClassificationDto>> ListAsync(
            Guid htxTenantId, DateTime? from, DateTime? to, string? label,
            bool includeHistory = false, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);
            var query = dbContext.TransactionClassifications
                .IgnoreQueryFilters().AsNoTracking()
                .Where(c => c.TenantId == htxVo);
            if (!includeHistory) query = query.Where(c => c.IsLatest);
            if (!string.IsNullOrWhiteSpace(label)
                && Enum.TryParse<TransactionLabel>(label, ignoreCase: true, out var labelEnum))
                query = query.Where(c => c.Label == labelEnum);
            if (from is not null) query = query.Where(c => c.ClassifiedAt >= from.Value);
            if (to is not null) query = query.Where(c => c.ClassifiedAt < to.Value);

            var rows = await query
                .OrderByDescending(c => c.ClassifiedAt)
                .ToListAsync(ct);

            // Join order dates + member numbers cho UI (in-memory — bounded per HTX).
            var orderIds = rows.Where(r => r.SourceType == ClassificationSourceType.Order)
                .Select(r => r.SourceId).Distinct().ToList();
            var orderDates = await dbContext.Orders
                .IgnoreQueryFilters().AsNoTracking()
                .Where(o => orderIds.Contains(o.Id))
                .ToDictionaryAsync(o => o.Id, o => o.OrderDate, ct);
            var memberIds = rows.Where(r => r.BuyerMemberId != null)
                .Select(r => r.BuyerMemberId!.Value).Distinct().ToList();
            var memberNumbers = await dbContext.Members
                .IgnoreQueryFilters().AsNoTracking()
                .Where(m => memberIds.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id, m => m.MemberNumber, ct);

            return rows.Select(r => ToDto(
                r,
                orderDates.GetValueOrDefault(r.SourceId),
                r.BuyerMemberId is not null ? memberNumbers.GetValueOrDefault(r.BuyerMemberId.Value) : null))
                .ToList();
        }

        public async Task<ReconcileReportDto> ReconcileAsync(
            Guid htxTenantId, DateTime? from, DateTime? to, CancellationToken ct = default)
        {
            var htxVo = new TenantId(htxTenantId);

            var orders = await dbContext.Orders
                .IgnoreQueryFilters().AsNoTracking()
                .Where(o => o.TenantId == htxVo
                    && (from == null || o.OrderDate >= from.Value)
                    && (to == null || o.OrderDate < to.Value))
                .Select(o => new { o.Id, o.OrderDate, o.TotalAmount, o.IsInternalToHtx, o.CustomerId })
                .ToListAsync(ct);

            var orderIds = orders.Select(o => o.Id).ToList();
            var latest = await dbContext.TransactionClassifications
                .IgnoreQueryFilters().AsNoTracking()
                .Where(c => c.TenantId == htxVo
                    && c.SourceType == ClassificationSourceType.Order
                    && orderIds.Contains(c.SourceId) && c.IsLatest)
                .ToListAsync(ct);
            var byOrder = latest.ToDictionary(c => c.SourceId);

            // Member lookup per mismatch để giải thích lý do (bounded — chỉ orders mismatch).
            var mismatches = new List<ReconcileMismatchDto>();
            decimal classifiedInternal = 0, classifiedExternal = 0, flagInternalTotal = 0, flagExternalTotal = 0;
            foreach (var o in orders)
            {
                var flagInternal = o.IsInternalToHtx == true;
                if (flagInternal) flagInternalTotal += o.TotalAmount; else flagExternalTotal += o.TotalAmount;

                if (!byOrder.TryGetValue(o.Id, out var cls))
                    continue; // chưa classify — không tính vào legal totals
                if (cls.Label == TransactionLabel.Internal) classifiedInternal += cls.InternalAmount;
                else classifiedExternal += cls.ExternalAmount;

                var legalInternal = cls.Label == TransactionLabel.Internal;
                if (flagInternal == legalInternal) continue;

                var reason = await ExplainMismatchAsync(htxVo, o.OrderDate, o.CustomerId, legalInternal, ct);
                mismatches.Add(new ReconcileMismatchDto(
                    o.Id, o.OrderDate, o.TotalAmount, flagInternal,
                    cls.Label.ToString(), reason));
            }

            // Journal 511 (ngoại) / 512 (nội bộ): Σ (Credit − Debit) trong kỳ theo EntryDate.
            var journalLines = await dbContext.JournalEntries
                .IgnoreQueryFilters().AsNoTracking()
                .Where(j => j.TenantId == htxVo
                    && (from == null || j.EntryDate >= from.Value)
                    && (to == null || j.EntryDate < to.Value))
                .SelectMany(j => j.Lines)
                .Where(l => l.AccountNumber.StartsWith("511") || l.AccountNumber.StartsWith("512"))
                .ToListAsync(ct);
            var journalInternal = journalLines
                .Where(l => l.AccountNumber.StartsWith("512"))
                .Sum(l => l.CreditAmount - l.DebitAmount);
            var journalExternal = journalLines
                .Where(l => l.AccountNumber.StartsWith("511"))
                .Sum(l => l.CreditAmount - l.DebitAmount);

            return new ReconcileReportDto(
                orders.Count,
                classifiedInternal, classifiedExternal,
                flagInternalTotal, flagExternalTotal,
                journalInternal, journalExternal,
                mismatches.Count, mismatches);
        }

        // ── Internals ──

        /// <summary>
        /// Buyer→Member tại T: ① trực tiếp MemberCustomerId == order.CustomerId;
        /// ② gián tiếp qua Tenant.OwnerCustomerId == order.CustomerId → MemberTenantId
        /// (pattern OrderService.IsBuyerHtxMemberAsync). Trả member (mọi type — type check ở caller).
        /// </summary>
        private async Task<(Member? member, Guid? buyerTenantId)> ResolveBuyerMemberAsync(
            TenantId htxVo, Guid? customerId, DateTime at, CancellationToken ct)
        {
            if (customerId is null || customerId == Guid.Empty)
                return (null, null);

            var direct = await membershipLookup.FindMembershipAtAsync(
                htxVo.Value, customerId, null, at, ct);
            if (direct is not null)
                return (await LoadMemberAsync(direct.MemberId, ct), null);

            var buyerTenantId = await dbContext.Tenants
                .IgnoreQueryFilters().AsNoTracking()
                .Where(t => t.OwnerCustomerId == customerId)
                .Select(t => (Guid?)t.Id)
                .FirstOrDefaultAsync(ct);
            if (buyerTenantId is null)
                return (null, null);

            var viaTenant = await membershipLookup.FindMembershipAtAsync(
                htxVo.Value, null, buyerTenantId, at, ct);
            return viaTenant is null
                ? (null, buyerTenantId)
                : (await LoadMemberAsync(viaTenant.MemberId, ct), buyerTenantId);
        }

        private async Task<Member?> LoadMemberAsync(Guid memberId, CancellationToken ct) =>
            await dbContext.Members.IgnoreQueryFilters().AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == memberId, ct);

        /// <summary>
        /// Agreement evidence: MembershipApplication Approved cho party → "MA:{id}";
        /// fallback "MBR:{memberNumber}" (kết nạp trực tiếp — hồ sơ giấy offline ở pilot).
        /// </summary>
        private async Task<string> ResolveAgreementRefAsync(TenantId htxVo, Member member, CancellationToken ct)
        {
            var applicationId = await dbContext.MembershipApplications
                .IgnoreQueryFilters().AsNoTracking()
                .Where(a => a.TenantId == htxVo && a.Status == ApplicationStatus.Approved
                    && (a.ApplicantCustomerId == member.MemberCustomerId
                        || (member.MemberTenantId != null && a.BusinessTenantId == member.MemberTenantId)))
                .OrderByDescending(a => a.ReviewedAt)
                .Select(a => (Guid?)a.Id)
                .FirstOrDefaultAsync(ct);
            return applicationId is not null ? $"MA:{applicationId:N}" : $"MBR:{member.MemberNumber}";
        }

        private async Task<string> ResolveRuleVersionAsync(Guid htxTenantId, DateTime at, CancellationToken ct)
        {
            var cfg = await resolutionService.GetConfigAsync(htxTenantId, at, ct);
            var suffix = cfg.IsCustom && cfg.EffectiveFrom is not null
                ? cfg.EffectiveFrom.Value.ToString("yyyyMMdd")
                : "default";
            return $"{RuleVersionPrefix}@{suffix}";
        }

        /// <summary>Lý do flag ≠ legal label — phục vụ reconcile explain.</summary>
        private async Task<string> ExplainMismatchAsync(
            TenantId htxVo, DateTime at, Guid? customerId, bool legalInternal, CancellationToken ct)
        {
            var (member, _) = await ResolveBuyerMemberAsync(htxVo, customerId, at, ct);
            if (member is null)
                return "Buyer không phải thành viên của HTX tại thời điểm giao dịch (Đ4.1).";
            if (member.MembershipType != MembershipType.OfficialMember)
                return $"Buyer là thành viên liên kết ({member.MembershipType}) — Đ4.1 chỉ tính thành viên chính thức.";
            return legalInternal
                ? "Flag ngoại nhưng legal nội bộ (member chính thức tại T) — kiểm tra thời điểm gắn flag."
                : "Flag nội bộ nhưng legal ngoại — kiểm tra tư cách tại T.";
        }

        private static TransactionClassificationDto ToDto(
            TransactionClassification c, DateTime? sourceDate, string? memberNumber) => new(
            c.Id, c.SourceType.ToString(), c.SourceId, c.Label.ToString(),
            c.Amount, c.InternalAmount, c.ExternalAmount,
            c.BuyerCustomerId, c.BuyerMemberId, memberNumber,
            c.AgreementRef, c.RuleVersion, c.ClassifiedAt, c.IsLatest, sourceDate);
    }
}
