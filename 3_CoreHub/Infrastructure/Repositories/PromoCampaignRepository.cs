using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Infrastructure.Repositories
{
    /// <summary>
    /// WS-2: PromoCampaign repository implementation (ShopERP SQLite, tenant-scoped).
    /// </summary>
    public class PromoCampaignRepository : IPromoCampaignRepository
    {
        private readonly IVanAnDbContext _context;
        private readonly ITenantProvider? _tenantProvider;

        public PromoCampaignRepository(IVanAnDbContext context, ITenantProvider? tenantProvider = null)
        {
            _context = context;
            _tenantProvider = tenantProvider;
        }

        private DbSet<PromoCampaign> Campaigns => _context.PromoCampaigns;
        private DbSet<PromoCampaignRecipient> Recipients => _context.PromoCampaignRecipients;

        // QC BUG-1 (cross-tenant leak): ShopERPDbContext (SQLite) has no global TenantId
        // filter — only VanAnDbContext (PG) does. Scope every read when an ambient tenant
        // exists (UI/API paths); background jobs (HasTenant=false) keep unscoped behavior.
        private IQueryable<T> ScopeToCurrentTenant<T>(IQueryable<T> query) where T : BaseEntity
        {
            if (_tenantProvider is not { HasTenant: true }) return query;
            var tid = new TenantId(_tenantProvider.TenantId);
            return query.Where(e => e.TenantId == tid);
        }

        public Task<PromoCampaign?> GetByIdAsync(Guid id)
            => ScopeToCurrentTenant(Campaigns).FirstOrDefaultAsync(c => c.Id == id && !c.IsDeleted);

        public async Task<IReadOnlyList<PromoCampaign>> GetAllAsync(int page, int pageSize)
        {
            return await ScopeToCurrentTenant(Campaigns)
                .Where(c => !c.IsDeleted)
                .OrderByDescending(c => c.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();
        }

        public async Task<IReadOnlyList<PromoCampaign>> GetPendingCampaignsAsync()
        {
            return await ScopeToCurrentTenant(Campaigns)
                .Where(c => !c.IsDeleted && c.Status == "Pending")
                .OrderBy(c => c.CreatedAt)
                .ToListAsync();
        }

        public async Task<PromoCampaign> AddAsync(PromoCampaign campaign)
        {
            _ = await Campaigns.AddAsync(campaign);
            _ = await _context.SaveChangesAsync();
            return campaign;
        }

        public async Task<PromoCampaign> UpdateAsync(PromoCampaign campaign)
        {
            _ = Campaigns.Update(campaign);
            _ = await _context.SaveChangesAsync();
            return campaign;
        }

        public async Task<IReadOnlyList<PromoCampaignRecipient>> GetPendingRecipientsAsync(Guid campaignId, int batchSize)
        {
            return await ScopeToCurrentTenant(Recipients)
                .Where(r => !r.IsDeleted && r.PromoCampaignId == campaignId && r.Status == "Pending")
                .OrderBy(r => r.CreatedAt)
                .Take(batchSize)
                .ToListAsync();
        }

        public async Task<IReadOnlyList<PromoCampaignRecipient>> GetRecipientsAsync(Guid campaignId, int page, int pageSize)
        {
            return await ScopeToCurrentTenant(Recipients)
                .Where(r => !r.IsDeleted && r.PromoCampaignId == campaignId)
                .OrderByDescending(r => r.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();
        }

        public async Task<int> GetRecipientCountByStatusAsync(Guid campaignId, string status)
        {
            return await ScopeToCurrentTenant(Recipients)
                .CountAsync(r => !r.IsDeleted && r.PromoCampaignId == campaignId && r.Status == status);
        }

        public async Task AddRecipientsAsync(IEnumerable<PromoCampaignRecipient> recipients)
        {
            await Recipients.AddRangeAsync(recipients);
            _ = await _context.SaveChangesAsync();
        }

        public async Task UpdateRecipientAsync(PromoCampaignRecipient recipient)
        {
            _ = Recipients.Update(recipient);
            _ = await _context.SaveChangesAsync();
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<(PromoCampaign Campaign, PromoCampaignRecipient Recipient)>> GetCampaignsForCustomerAsync(Guid customerId, int take = 20)
        {
            var rows = await ScopeToCurrentTenant(Recipients)
                .Where(r => !r.IsDeleted && r.CustomerId == customerId)
                .Join(ScopeToCurrentTenant(Campaigns).Where(c => !c.IsDeleted),
                    r => r.PromoCampaignId,
                    c => c.Id,
                    (r, c) => new { Campaign = c, Recipient = r })
                .OrderByDescending(x => x.Campaign.CreatedAt)
                .Take(take)
                .ToListAsync();
            return rows.Select(x => (x.Campaign, x.Recipient)).ToList();
        }

        /// <inheritdoc />
        public async Task<int> GetRecipientReturnCountAsync(Guid campaignId, int windowDays)
        {
            // Distinct sent recipients who placed >=1 order within windowDays after their SentAt.
            var sentRecipients = await ScopeToCurrentTenant(Recipients)
                .Where(r => !r.IsDeleted && r.PromoCampaignId == campaignId && r.Status == "Sent" && r.SentAt != null)
                .Select(r => new { r.CustomerId, SentAt = r.SentAt!.Value })
                .ToListAsync();
            if (sentRecipients.Count == 0) return 0;

            var customerIds = sentRecipients.Select(r => r.CustomerId).Distinct().ToList();
            var minSentAt = sentRecipients.Min(r => r.SentAt);
            var maxEnd = sentRecipients.Max(r => r.SentAt).AddDays(windowDays);

            // Narrow the order scan to the union window, then match per-recipient in memory
            // (SQLite can't express per-row window joins cleanly; recipient sets are small).
            var orders = await ScopeToCurrentTenant(_context.Orders)
                .AsNoTracking()
                .Where(o => o.CustomerId != null && customerIds.Contains(o.CustomerId.Value)
                            && o.CreatedAt >= minSentAt && o.CreatedAt <= maxEnd)
                .Select(o => new { o.CustomerId, o.CreatedAt })
                .ToListAsync();

            var ordersByCustomer = orders
                .GroupBy(o => o.CustomerId!.Value)
                .ToDictionary(g => g.Key, g => g.Select(o => o.CreatedAt).ToList());

            int returned = sentRecipients.Count(r =>
                ordersByCustomer.TryGetValue(r.CustomerId, out var dates)
                && dates.Any(d => d >= r.SentAt && d <= r.SentAt.AddDays(windowDays)));
            return returned;
        }
    }
}
