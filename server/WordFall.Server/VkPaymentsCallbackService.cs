using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using WordFall.Server.Auth;
using WordFall.Server.Persistence;

namespace WordFall.Server;

/// <summary>Handles VK Payments API server-to-server notifications.</summary>
public sealed class VkPaymentsCallbackService(
    ProviderDbContextFactory databases,
    IConfiguration configuration,
    ILogger<VkPaymentsCallbackService> logger)
{
    private sealed record Product(string Key, long Gems, int Votes, string Title);

    private Product? FindProduct(string item)
    {
        var gems = item switch
        {
            "gems_100" => configuration.GetValue<long?>("Economy:VkPayments:Gems100"),
            "gems_500" => configuration.GetValue<long?>("Economy:VkPayments:Gems500"),
            "gems_1500" => configuration.GetValue<long?>("Economy:VkPayments:Gems1500"),
            _ => null
        };
        var votes = item switch
        {
            "gems_100" => configuration.GetValue<int?>("Economy:VkPayments:Votes100"),
            "gems_500" => configuration.GetValue<int?>("Economy:VkPayments:Votes500"),
            "gems_1500" => configuration.GetValue<int?>("Economy:VkPayments:Votes1500"),
            _ => null
        };
        if (gems is not (> 0 and <= 1_000_000) || votes is not (> 0 and <= 100_000)) return null;
        var title = item switch
        {
            "gems_100" => "100 Gems",
            "gems_500" => "500 Gems",
            "gems_1500" => "1500 Gems",
            _ => item
        };
        return new Product(item, gems.Value, votes.Value, title);
    }

    public async Task<IResult> HandleAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!request.HasFormContentType) return Error(11, "Expected form-encoded notification.", true);
        var form = await request.ReadFormAsync(cancellationToken);
        var secret = configuration["VK:PaymentsSecret"];
        var appId = configuration["VK:AppId"];
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(appId))
        {
            logger.LogError("VK Payments callback received but VK:PaymentsSecret or VK:AppId is not configured.");
            return Error(1, "Payments are not configured.", false);
        }

        var values = form.ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.Ordinal);
        if (!values.TryGetValue("sig", out var signature) ||
            !values.TryGetValue("notification_type", out var type) ||
            !values.TryGetValue("app_id", out var receivedAppId) ||
            !values.TryGetValue("user_id", out var userIdText) ||
            !int.TryParse(receivedAppId, NumberStyles.None, CultureInfo.InvariantCulture, out var receivedId) ||
            !int.TryParse(appId, NumberStyles.None, CultureInfo.InvariantCulture, out var expectedId) ||
            receivedId != expectedId ||
            !long.TryParse(userIdText, NumberStyles.None, CultureInfo.InvariantCulture, out var vkUserId) ||
            vkUserId <= 0 || !VerifySignature(values, secret, signature))
            return Error(10, "Invalid notification signature or identity.", true);

        if (type is "get_item" or "get_item_test")
        {
            if (!values.TryGetValue("item", out var itemName) || FindProduct(itemName) is not { } product)
                return Error(20, "Product does not exist.", true);
            return Results.Json(new
            {
                response = new { item_id = product.Key, title = product.Title, price = product.Votes, expiration = 600 }
            });
        }

        if (type is not ("order_status_change" or "order_status_change_test"))
            return Error(11, "Unsupported notification type.", true);
        if (!values.TryGetValue("status", out var status) ||
            !values.TryGetValue("order_id", out var orderText) ||
            !long.TryParse(orderText, NumberStyles.None, CultureInfo.InvariantCulture, out var orderId) ||
            orderId <= 0 || !values.TryGetValue("item", out var orderItem) ||
            FindProduct(orderItem) is not { } purchasedProduct)
            return Error(11, "Invalid order notification.", true);

        if (status is not ("chargeable" or "refunded"))
            return Error(100, "Unsupported order status.", true);

        try
        {
        var vkSubjectHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(vkUserId.ToString(CultureInfo.InvariantCulture))));
        await using var db = databases.Create(PlayerProviders.Vk);
        await using var transaction = await db.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, cancellationToken);

        var providerPaymentId = $"{type.EndsWith("_test", StringComparison.Ordinal)}:{orderId}";
        var payment = await db.PaymentTransactions.SingleOrDefaultAsync(
            x => x.Provider == "vk" && x.ProviderPaymentId == providerPaymentId, cancellationToken);

        if (status == "chargeable")
        {
            if (payment is not null)
            {
                var sameOrder = payment.ProductKey == purchasedProduct.Key &&
                    await db.ExternalIdentities.AnyAsync(
                        x => x.ProviderSubjectHash == vkSubjectHash && x.PlayerId == payment.PlayerId,
                        cancellationToken);
                await transaction.RollbackAsync(cancellationToken);
                return sameOrder
                    ? Results.Json(new { response = new { order_id = orderId } })
                    : Error(11, "Order identity or product does not match the original payment.", true);
            }

            var identity = await db.ExternalIdentities
                .Include(x => x.Player)
                .SingleOrDefaultAsync(x => x.ProviderSubjectHash == vkSubjectHash, cancellationToken);
            if (identity is null)
                return Error(22, "VK player is not registered in WordFall.", true);

            var now = DateTimeOffset.UtcNow;
            var isTestPayment = type.EndsWith("_test", StringComparison.Ordinal);
            payment = new PaymentTransactionEntity
            {
                PlayerId = identity.PlayerId, Provider = "vk", ProviderPaymentId = providerPaymentId,
                ProductKey = purchasedProduct.Key, Status = isTestPayment ? "test_verified" : "verified",
                CreatedAtUtc = now, VerifiedAtUtc = now
            };
            db.PaymentTransactions.Add(payment);

            // VK test payments must never credit the production Gems wallet.
            // We still persist the test order and event so callback delivery,
            // signature validation and idempotency can be verified end-to-end.
            if (!isTestPayment)
            {
                var wallet = await db.GemWallets.SingleOrDefaultAsync(
                    x => x.PlayerId == identity.PlayerId, cancellationToken);
                if (wallet is null)
                {
                    wallet = new GemWalletEntity { PlayerId = identity.PlayerId, UpdatedAtUtc = now };
                    db.GemWallets.Add(wallet);
                }
                wallet.Balance = checked(wallet.Balance + purchasedProduct.Gems);
                wallet.UpdatedAtUtc = now;
                db.GemLedger.Add(new GemLedgerEntity
                {
                    PlayerId = identity.PlayerId, Bucket = "unified", Delta = purchasedProduct.Gems,
                    Reason = "payment", Source = "payment", ExternalReference = providerPaymentId,
                    IdempotencyKey = $"vk-payment:{providerPaymentId}", CreatedAtUtc = now
                });
            }

            await db.SaveChangesAsync(cancellationToken);
            db.PlatformPaymentEvents.Add(new PlatformPaymentEventEntity
            {
                Provider = "vk", ProviderEventId = providerPaymentId, PaymentId = payment.PaymentId,
                PayloadHash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("&",
                    values.Where(x => x.Key != "sig").OrderBy(x => x.Key, StringComparer.Ordinal)
                        .Select(x => $"{x.Key}={x.Value}")))),
                ReceivedAtUtc = now
            });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.Json(new { response = new { order_id = orderId } });
        }

        if (payment is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Error(100, "Refund references an unknown order.", true);
        }
        // Bind every refund notification to the VK identity that owns the
        // original payment. This must run before the already-refunded
        // idempotency path so a different VK user cannot receive success.
        var refundBelongsToUser = await db.ExternalIdentities.AnyAsync(
            x => x.ProviderSubjectHash == vkSubjectHash && x.PlayerId == payment.PlayerId,
            cancellationToken);
        if (!refundBelongsToUser)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Error(11, "Order identity or product does not match the original payment.", true);
        }
        if (payment.ProductKey != purchasedProduct.Key)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Error(11, "Refund product does not match the original order.", true);
        }
        if (payment.Status == "refunded")
        {
            await transaction.RollbackAsync(cancellationToken);
            return Results.Json(new { response = new { order_id = orderId } });
        }

        // Test orders never touched the production wallet, so refunds only
        // transition their recorded status.
        if (payment.Status == "test_verified")
        {
            payment.Status = "refunded";
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.Json(new { response = new { order_id = orderId } });
        }

        var refundWallet = await db.GemWallets.SingleOrDefaultAsync(
            x => x.PlayerId == payment.PlayerId, cancellationToken);
        if (refundWallet is null)
            return Error(100, "Wallet not found for refund.", false);
        var refundAmount = Math.Min(refundWallet.Balance, purchasedProduct.Gems);
        refundWallet.Balance -= refundAmount;
        refundWallet.UpdatedAtUtc = DateTimeOffset.UtcNow;
        payment.Status = "refunded";
        if (refundAmount > 0)
        {
            db.GemLedger.Add(new GemLedgerEntity
            {
                PlayerId = payment.PlayerId, Bucket = "unified", Delta = -refundAmount,
                Reason = "refund", Source = "payment", ExternalReference = providerPaymentId,
                IdempotencyKey = $"vk-refund:{providerPaymentId}", CreatedAtUtc = DateTimeOffset.UtcNow
            });
        }
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Results.Json(new { response = new { order_id = orderId } });
        }
        catch (Exception exception) when (exception is DbException or DbUpdateException or TimeoutException)
        {
            logger.LogError(exception, "Temporary database failure while processing VK payment notification {NotificationType}.", type);
            return Error(2, "Temporary payment processing error. VK may retry this notification.", false);
        }
    }

    private static bool VerifySignature(
        IReadOnlyDictionary<string, string> values, string secret, string received)
    {
        var canonical = string.Concat(values.Where(x => x.Key != "sig")
            .OrderBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => $"{x.Key}={x.Value}")) + secret;
        var expected = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
        var a = Encoding.ASCII.GetBytes(expected);
        var b = Encoding.ASCII.GetBytes(received.ToLowerInvariant());
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static IResult Error(int code, string message, bool critical) =>
        Results.Json(new { error = new { error_code = code, error_msg = message, critical } });
}
