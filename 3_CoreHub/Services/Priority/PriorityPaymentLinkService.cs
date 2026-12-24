using VanAn.CoreHub.Services.Payments;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR3B: adapter IPriorityPaymentLinkService → PaymentGatewayService.CreateSubscriptionLinkAsync
/// (platform-level Tingee config, TenantId.Empty). Tách interface để subscription service
/// test được không cần dựng toàn bộ payment stack.
/// </summary>
public sealed class PriorityPaymentLinkService(PaymentGatewayService gateway) : IPriorityPaymentLinkService
{
    public async Task<PriorityPaymentLink> CreateLinkAsync(
        Guid subscriptionId, decimal amountVnd, SubscriptionPeriod period, string? returnUrl = null, CancellationToken ct = default)
    {
        var description = $"Vanan An Priority {(period == SubscriptionPeriod.Annual ? "nam" : "thang")} — PS{subscriptionId:N}";
        var gp = await gateway.CreateSubscriptionLinkAsync(subscriptionId, amountVnd, description, returnUrl, ct: ct);
        return new PriorityPaymentLink(gp.Id, gp.CheckoutUrl);
    }
}
