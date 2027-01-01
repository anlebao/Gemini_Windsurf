using VanAn.Shared.Domain;

namespace VanAn.Shared.Services
{
    /// <summary>
    /// WS-2: Promo campaign service contract — create + track bulk marketing push campaigns.
    /// Used by ShopERP admin UI + PromoCampaignJob (HostedService).
    /// </summary>
    public interface IPromoCampaignService
    {
        /// <summary>Preview segment (dry-run filter) — returns matching customers without creating a campaign.</summary>
        Task<IReadOnlyList<Customer>> PreviewSegmentAsync(CustomerSegmentCriteria criteria);

        /// <summary>
        /// Create a new campaign + recipient records. Returns campaign with TotalRecipients count.
        /// CRM-4: optional <paramref name="reward"/> configures the per-recipient reward
        /// ("Points" → loyalty points; "Voucher" → catalog gift voucher) granted on send.
        /// </summary>
        Task<PromoCampaign> CreateCampaignAsync(
            string title, string message, string? url, CustomerSegmentCriteria criteria,
            CampaignReward? reward = null);

        /// <summary>
        /// AF-P2-T1/T2: Create a new campaign targeting an explicit list of customer IDs
        /// (per-row "Gửi" + bulk select). Recipients are resolved by ICustomerRepository.GetByIdAsync
        /// (tenant-scoped, active, non-deleted). Unknown/inactive IDs are silently skipped.
        /// SegmentSnapshotJson captures the explicit ID list for audit trail.
        /// CRM-4: optional <paramref name="reward"/> configures the per-recipient reward
        /// ("Points" → loyalty points; "Voucher" → catalog gift voucher) granted on send.
        /// </summary>
        Task<PromoCampaign> CreateCampaignAsync(
            string title, string message, string? url, IReadOnlyList<Guid> selectedCustomerIds,
            CampaignReward? reward = null);

        /// <summary>Get campaign by ID.</summary>
        Task<PromoCampaign?> GetCampaignAsync(Guid id);

        /// <summary>List campaigns (paginated, newest first).</summary>
        Task<IReadOnlyList<PromoCampaign>> GetCampaignsAsync(int page, int pageSize);

        /// <summary>Cancel a pending/processing campaign. Returns false if campaign cannot be cancelled.</summary>
        Task<bool> CancelCampaignAsync(Guid id);

        /// <summary>Get recipients for a campaign (paginated).</summary>
        Task<IReadOnlyList<PromoCampaignRecipient>> GetRecipientsAsync(Guid campaignId, int page, int pageSize);

        /// <summary>Get recipient status summary (sent/failed/pending counts).</summary>
        Task<(int Pending, int Sent, int Failed)> GetRecipientStatusSummaryAsync(Guid campaignId);

        /// <summary>
        /// CRM-1/3: reverse lookup — campaigns a customer received (with per-recipient status), newest first.
        /// Powers the "Chiến dịch đã nhận" section on the Customer 360 page.
        /// </summary>
        Task<IReadOnlyList<CustomerCampaignEntry>> GetCampaignsForCustomerAsync(Guid customerId, int take = 20);

        /// <summary>
        /// CRM-3: campaign effectiveness — delivery counts + recipients who ordered within 7 days of send.
        /// </summary>
        Task<CampaignPerformance> GetCampaignPerformanceAsync(Guid campaignId);
    }

    /// <summary>CRM-1: one row of the customer-facing campaign history.</summary>
    public sealed record CustomerCampaignEntry(
        Guid CampaignId, string Title, string CampaignStatus,
        string RecipientStatus, DateTime? SentAt, DateTime CreatedAt);

    /// <summary>CRM-3: campaign delivery + return effectiveness.</summary>
    public sealed record CampaignPerformance(
        int Total, int Sent, int Failed, int Pending, int ReturnedWithin7d);
}
