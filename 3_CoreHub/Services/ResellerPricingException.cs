namespace VanAn.CoreHub.Services;

/// <summary>
/// CC-RC (task cards 04/05): strict-mode Reseller validation failure.
/// SnapshotCommerceModeAsync wraps all errors in a graceful catch (order degrades to
/// Marketplace) — this exception type is rethrown past that catch so checkout can
/// reject the order with a clear 400 instead of silently mispricing it.
/// </summary>
public class ResellerPricingException : InvalidOperationException
{
    public ResellerPricingException(string message) : base(message) { }
}
