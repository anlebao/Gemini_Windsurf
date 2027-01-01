using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.ShopERP.Modules.Crm;

/// <summary>
/// CRM-4: campaign reward issuance (ShopERP SQLite, tenant-scoped).
/// "Points" → ILoyaltyRewardsService.AddPointsAsync (Silo award for the campaign tenant).
/// "Voucher" → RedemptionRecord.CreateCampaignGrant (Source="Campaign", PointsSpent=0,
///   Status=Fulfilled) + Voucher with code "CMP-XXXXXXXX" (crypto-random, same unambiguous
///   charset as RedemptionService.GenerateVoucherCode; expiry = item.VoucherExpiryDays)
///   → record.AssignVoucher + recipient.AttachVoucher.
/// The recipient entity is saved by the caller (PromoCampaignJob.UpdateRecipientAsync) —
/// UpdateRecordAsync already flushes the tracked AttachVoucher change in shared-context scopes.
/// </summary>
public class CampaignRewardService(
    IRedemptionRepository redemptionRepository,
    ILoyaltyRewardsService loyaltyRewardsService,
    ITenantProvider tenantProvider,
    ILogger<CampaignRewardService> logger) : ICampaignRewardService
{
    /// <inheritdoc />
    public async Task<Guid?> GrantRewardAsync(PromoCampaign campaign, PromoCampaignRecipient recipient, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(campaign.RewardType))
            return null;

        // Tenant context: prefer ITenantProvider; fall back to the campaign's own TenantId —
        // background jobs run without an HTTP tenant claim if the caller skipped SetTenant.
        Guid tenantGuid = tenantProvider.TenantId != Guid.Empty
            ? tenantProvider.TenantId
            : campaign.TenantId.Value;
        var tenantId = new TenantId(tenantGuid);

        if (campaign.RewardType == "Points")
        {
            int points = campaign.RewardPoints ?? 0;
            if (points <= 0)
            {
                logger.LogWarning("CampaignReward: campaign {CampaignId} has Points reward but RewardPoints={Points} — skipping",
                    campaign.Id, campaign.RewardPoints);
                return null;
            }

            bool awarded = await loyaltyRewardsService.AddPointsAsync(
                recipient.CustomerId, tenantGuid, points, $"Chiến dịch: {campaign.Title}");
            if (!awarded)
            {
                logger.LogWarning("CampaignReward: AddPointsAsync returned false for customer {CustomerId} (campaign {CampaignId}, {Points} pts)",
                    recipient.CustomerId, campaign.Id, points);
            }
            return null;
        }

        if (campaign.RewardType == "Voucher")
        {
            if (!campaign.RewardCatalogItemId.HasValue)
            {
                logger.LogWarning("CampaignReward: campaign {CampaignId} has Voucher reward but no RewardCatalogItemId — skipping",
                    campaign.Id);
                return null;
            }

            RedemptionCatalogItem? item = await redemptionRepository.GetCatalogItemByIdAsync(campaign.RewardCatalogItemId.Value);
            if (item is null || !item.IsAvailable)
            {
                // Do NOT throw — reward unavailability must not fail the send.
                logger.LogWarning("CampaignReward: catalog item {CatalogItemId} for campaign {CampaignId} not found or unavailable — skipping voucher grant",
                    campaign.RewardCatalogItemId.Value, campaign.Id);
                return null;
            }

            // Campaign grant: 0 points spent, immediately Fulfilled, Source="Campaign".
            var record = RedemptionRecord.CreateCampaignGrant(tenantId, recipient.CustomerId, item.Id, campaign.Id);
            record = await redemptionRepository.AddRecordAsync(record);

            string voucherCode = await GenerateUniqueVoucherCodeAsync();
            var voucher = new Voucher(tenantId, record.Id, recipient.CustomerId, voucherCode,
                DateTime.UtcNow.AddDays(item.VoucherExpiryDays));
            voucher = await redemptionRepository.AddVoucherAsync(voucher);

            record.AssignVoucher(voucher.Id);
            _ = await redemptionRepository.UpdateRecordAsync(record);

            // Linked on the tracked entity — persisted by the caller's UpdateRecipientAsync
            // (or by the UpdateRecordAsync save above when repositories share the scoped DbContext).
            recipient.AttachVoucher(voucher.Id);

            logger.LogInformation("CampaignReward: granted voucher {VoucherCode} to customer {CustomerId} (campaign {CampaignId}, item {CatalogItemId})",
                voucherCode, recipient.CustomerId, campaign.Id, item.Id);
            return voucher.Id;
        }

        logger.LogWarning("CampaignReward: campaign {CampaignId} has unknown RewardType '{RewardType}' — skipping",
            campaign.Id, campaign.RewardType);
        return null;
    }

    /// <summary>
    /// Generates "CMP-" + 8 crypto-random chars from the same unambiguous charset as
    /// RedemptionService.GenerateVoucherCode (no 0/O, 1/I). Retries once on collision.
    /// </summary>
    private async Task<string> GenerateUniqueVoucherCodeAsync()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        for (int attempt = 0; attempt < 2; attempt++)
        {
            string code = "CMP-" + new string(Enumerable.Range(0, 8)
                .Select(_ => chars[RandomNumberGenerator.GetInt32(chars.Length)]).ToArray());
            if (await redemptionRepository.GetVoucherByCodeAsync(code) is null)
                return code;
        }

        // Back-to-back collision is ~1 in 10^24 — return the fresh code anyway;
        // the DB unique index on VoucherCode is the final guard.
        return "CMP-" + new string(Enumerable.Range(0, 8)
            .Select(_ => chars[RandomNumberGenerator.GetInt32(chars.Length)]).ToArray());
    }
}
