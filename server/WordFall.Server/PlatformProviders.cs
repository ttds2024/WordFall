namespace WordFall.Server;

/// <summary>Platform identifiers are stable internal keys, not display names or profile data.</summary>
public static class PlatformProviders
{
    public const string Vk = "vk";
    public const string Odnoklassniki = "ok";
    public const string Yandex = "yandex";
    public const string Web = "web";
}

/// <summary>
/// Platform adapters verify identity/payment/reward callbacks. The game client must never
/// be allowed to call inventory grant methods merely by reporting a successful ad or payment.
/// </summary>
public interface IPlatformIdentityProvider
{
    string Provider { get; }
    Task<VerifiedPlatformIdentity?> VerifyAsync(string credential, CancellationToken cancellationToken);
}

public sealed record VerifiedPlatformIdentity(string Provider, string ProviderSubject);

public interface IRewardedAdsProvider
{
    string Provider { get; }
    Task<VerifiedAdReward?> VerifyServerCallbackAsync(
        HttpRequest request, CancellationToken cancellationToken);
}

public sealed record VerifiedAdReward(
    string ProviderEventId, string PlayerId, string RewardKey);

public interface IPlatformPaymentProvider
{
    string Provider { get; }
    Task<VerifiedPlatformPayment?> VerifyServerCallbackAsync(
        HttpRequest request, CancellationToken cancellationToken);
}

public sealed record VerifiedPlatformPayment(
    string ProviderEventId, string ProviderPaymentId, string PlayerId,
    string ProductKey, bool IsRefund);
