using VanAn.Shared.Domain;

namespace VanAn.ShopERP.Modules.Crm;

/// <summary>
/// CRM-4: grants the configured campaign reward (loyalty points or gift voucher)
/// to a single recipient. Called by PromoCampaignJob after a successful send
/// (recipient.MarkSent) — reward failure must NOT mark the recipient failed.
/// </summary>
public interface ICampaignRewardService
{
    /// <summary>
    /// Grants campaign.RewardType reward to recipient.CustomerId.
    /// Returns the issued voucher Id for "Voucher" rewards (also linked via
    /// recipient.AttachVoucher — the caller persists the recipient), or null for
    /// "Points" rewards, no reward configured, or an unavailable catalog item.
    /// Business-level failures log a warning and return null — never throw.
    /// </summary>
    Task<Guid?> GrantRewardAsync(PromoCampaign campaign, PromoCampaignRecipient recipient, CancellationToken ct = default);
}
