using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace VanAn.CoreHub.Services.BusinessRegistration
{
    /// <summary>
    /// BR-5: background poller — chỉ poll khi BizReg.MailIngest.Enabled=true VÀ
    /// Provider=gmail (brevo/cloudflare là webhook push, không cần worker).
    /// Toggle runtime qua SystemSetting — đọc lại settings mỗi vòng, không restart.
    /// App password đọc từ settings, KHÔNG bao giờ log.
    /// </summary>
    public sealed class RegistrationMailIngestWorker(
        IServiceProvider services,
        ILogger<RegistrationMailIngestWorker> logger) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var pollSeconds = 60;
                try
                {
                    await using var scope = services.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<VanAn.CoreHub.Infrastructure.IVanAnDbContext>();

                    var enabled = await SettingAsync(db, "BizReg.MailIngest.Enabled", stoppingToken) == "true";
                    var provider = (await SettingAsync(db, "BizReg.MailIngest.Provider", stoppingToken) ?? "gmail")
                        .Trim().ToLowerInvariant();
                    if (int.TryParse(await SettingAsync(db, "BizReg.MailIngest.PollSeconds", stoppingToken),
                            out var ps) && ps >= 15)
                        pollSeconds = ps;

                    if (enabled && provider == "gmail")
                    {
                        var user = await SettingAsync(db, "BizReg.MailIngest.Gmail.User", stoppingToken);
                        var pass = await SettingAsync(db, "BizReg.MailIngest.Gmail.AppPassword", stoppingToken);
                        if (!string.IsNullOrWhiteSpace(user) && !string.IsNullOrWhiteSpace(pass))
                        {
                            var ingest = scope.ServiceProvider.GetRequiredService<RegistrationMailIngestService>();
                            var source = new GmailImapSource(user, pass);
                            foreach (var mail in await source.FetchNewAsync(stoppingToken))
                            {
                                try { await ingest.ProcessAsync(mail, stoppingToken); }
                                catch (Exception ex)
                                { logger.LogWarning(ex, "MailIngestWorker: mail xử lý lỗi — tiếp tục."); }
                            }
                        }
                        else
                            logger.LogWarning("MailIngestWorker: enabled nhưng thiếu Gmail.User/AppPassword.");
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    logger.LogError(ex, "MailIngestWorker: poll cycle lỗi — retry sau {Seconds}s.", pollSeconds);
                }
                await Task.Delay(TimeSpan.FromSeconds(pollSeconds), stoppingToken);
            }
        }

        private static async Task<string?> SettingAsync(VanAn.CoreHub.Infrastructure.IVanAnDbContext db,
            string key, CancellationToken ct)
            => (await db.SystemSettings.IgnoreQueryFilters().AsNoTracking()
                .FirstOrDefaultAsync(s => s.Key == key, ct))?.Value;
    }
}
