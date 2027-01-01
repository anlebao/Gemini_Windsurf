namespace VanAn.Shared.Services
{
    /// <summary>
    /// CRM-4: optional reward attached to a promo campaign — granted to each recipient
    /// after a successful send (see CampaignRewardService / PromoCampaignJob).
    /// Type: "Points" (loyalty points via ILoyaltyRewardsService.AddPointsAsync) or
    /// "Voucher" (campaign-grant gift voucher issued from a RedemptionCatalogItem).
    /// </summary>
    public sealed record CampaignReward(string Type, int? Points, Guid? CatalogItemId);
}
