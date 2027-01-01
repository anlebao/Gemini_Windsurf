using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Modules.Crm;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// WS-2: Promo campaign processing job — polls for Pending campaigns and sends push notifications
    /// to each recipient (batch 50, 100ms delay between sends to avoid push provider rate limits).
    /// Outbox pattern: campaign stays Pending → Processing → Completed/Failed.
    /// Per-recipient tracking: PromoCampaignRecipient.Status (Pending/Sent/Failed).
    /// CRM-4: after a successful send (MarkSent), grants the configured campaign reward
    /// (points/voucher) via ICampaignRewardService — best-effort, failures only log.
    /// </summary>
    public class PromoCampaignJob : BackgroundService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<PromoCampaignJob> _logger;
        private readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(30);
        private readonly TimeSpan _initialDelay = TimeSpan.FromSeconds(15);
        private const int BatchSize = 50;
        private const int SendDelayMs = 100;

        public PromoCampaignJob(
            IServiceProvider serviceProvider,
            ILogger<PromoCampaignJob> logger)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("PromoCampaignJob started — polls every {Interval}s, first run in {Delay}s",
                _pollInterval.TotalSeconds, _initialDelay.TotalSeconds);

            try { await Task.Delay(_initialDelay, stoppingToken); }
            catch (OperationCanceledException) { return; }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    // REQ-1.2: Runtime toggle — skip cycle if disabled via admin UI.
                    // Resolve the scoped toggle service per cycle (hosted services are singletons
                    // and must not capture scoped services in the constructor).
                    using (IServiceScope toggleScope = _serviceProvider.CreateScope())
                    {
                        var toggleService = toggleScope.ServiceProvider
                            .GetRequiredService<IBackgroundServiceToggleService>();
                        if (await toggleService.IsEnabledAsync("PromoCampaignJob", stoppingToken))
                            await ProcessPendingCampaignsAsync(stoppingToken);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "PromoCampaignJob: error during poll cycle");
                }

                try { await Task.Delay(_pollInterval, stoppingToken); }
                catch (OperationCanceledException) { break; }
            }

            _logger.LogInformation("PromoCampaignJob stopped");
        }

        private async Task ProcessPendingCampaignsAsync(CancellationToken cancellationToken)
        {
            using IServiceScope scope = _serviceProvider.CreateScope();
            var campaignRepository = scope.ServiceProvider.GetRequiredService<IPromoCampaignRepository>();

            var pendingCampaigns = await campaignRepository.GetPendingCampaignsAsync();
            if (pendingCampaigns.Count == 0) return;

            // E17: resolve push service only when there is real work — avoids ctor noise every 30s poll.
            var pushNotificationService = scope.ServiceProvider.GetService<PushNotificationService>();
            // CRM-4: reward service + tenant provider — resolved per cycle from the same scope.
            var rewardService = scope.ServiceProvider.GetService<ICampaignRewardService>();
            var tenantProvider = scope.ServiceProvider.GetService<ITenantProvider>();

            _logger.LogInformation("PromoCampaignJob: processing {Count} pending campaign(s)", pendingCampaigns.Count);

            foreach (var campaign in pendingCampaigns)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await ProcessOneCampaignAsync(campaign, campaignRepository, pushNotificationService, rewardService, tenantProvider, cancellationToken);
            }
        }

        private async Task ProcessOneCampaignAsync(
            PromoCampaign campaign,
            IPromoCampaignRepository campaignRepository,
            PushNotificationService? pushNotificationService,
            ICampaignRewardService? rewardService,
            ITenantProvider? tenantProvider,
            CancellationToken cancellationToken)
        {
            _logger.LogInformation("PromoCampaignJob: starting campaign {CampaignId} ('{Title}') with {Total} recipients",
                campaign.Id, campaign.Title, campaign.TotalRecipients);

            // CRM-4: set tenant context for reward issuance (AddPointsAsync attribution +
            // any tenant-scoped services). Background scope has no HTTP tenant claim.
            tenantProvider?.SetTenant(campaign.TenantId.Value);

            campaign.MarkProcessing();
            _ = await campaignRepository.UpdateAsync(campaign);

            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    // Re-check campaign status — admin may have cancelled while processing
                    var fresh = await campaignRepository.GetByIdAsync(campaign.Id);
                    if (fresh is null || fresh.Status == "Cancelled")
                    {
                        _logger.LogInformation("PromoCampaignJob: campaign {CampaignId} was cancelled — stopping processing", campaign.Id);
                        return;
                    }

                    var batch = await campaignRepository.GetPendingRecipientsAsync(campaign.Id, BatchSize);
                    if (batch.Count == 0) break; // All recipients processed

                    foreach (var recipient in batch)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        if (pushNotificationService == null)
                        {
                            recipient.MarkFailed("PushNotificationService unavailable");
                            await campaignRepository.UpdateRecipientAsync(recipient);
                            campaign.IncrementFailed();
                            continue;
                        }

                        try
                        {
                            int sent = await pushNotificationService.SendPromoNotificationAsync(
                                recipient.CustomerId, campaign.Title, campaign.Message, campaign.Url);

                            if (sent > 0)
                            {
                                recipient.MarkSent();
                                campaign.IncrementSent();
                            }
                            else
                            {
                                // No active subscriptions — not an error, just no channel
                                recipient.MarkSent(); // Mark as processed (no subscription = silently skipped)
                                campaign.IncrementSent();
                            }

                            // CRM-4: grant the configured campaign reward (points/voucher) after MarkSent.
                            // Best-effort: a reward failure must NOT mark the recipient failed —
                            // own try/catch, log warning, continue.
                            if (rewardService != null)
                            {
                                try
                                {
                                    _ = await rewardService.GrantRewardAsync(campaign, recipient, cancellationToken);
                                }
                                catch (Exception rex)
                                {
                                    _logger.LogWarning(rex, "PromoCampaignJob: reward grant failed for recipient {RecipientId} (campaign {CampaignId}, type {RewardType})",
                                        recipient.Id, campaign.Id, campaign.RewardType);
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            recipient.MarkFailed(ex.Message);
                            campaign.IncrementFailed();
                            _logger.LogWarning(ex, "PromoCampaignJob: failed to send to recipient {RecipientId} (customer {CustomerId})",
                                recipient.Id, recipient.CustomerId);
                        }

                        await campaignRepository.UpdateRecipientAsync(recipient);

                        // Rate limit — avoid push provider ban
                        try { await Task.Delay(SendDelayMs, cancellationToken); }
                        catch (OperationCanceledException) { throw; }
                    }

                    _ = await campaignRepository.UpdateAsync(campaign);
                }

                campaign.MarkCompleted();
                _ = await campaignRepository.UpdateAsync(campaign);
                _logger.LogInformation("PromoCampaignJob: campaign {CampaignId} completed — sent={Sent}, failed={Failed}, total={Total}",
                    campaign.Id, campaign.SentCount, campaign.FailedCount, campaign.TotalRecipients);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                campaign.MarkFailed(ex.Message);
                _ = await campaignRepository.UpdateAsync(campaign);
                _logger.LogError(ex, "PromoCampaignJob: campaign {CampaignId} failed with error: {Error}",
                    campaign.Id, ex.Message);
            }
        }
    }
}
