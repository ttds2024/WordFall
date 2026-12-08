using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace WordFall.Server;

public sealed record VkLaunchIdentity(string UserId);

/// <summary>Verifies VK-signed launch parameters for VK Games on web, Android and iOS.</summary>
public sealed class VkLaunchParamsService(IConfiguration configuration)
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(15);

    public async Task<VkLaunchIdentity?> VerifyAsync(string rawQuery, CancellationToken cancellationToken)
    {
        var appId = configuration["VK:AppId"];
        var appSecret = configuration["VK:AppSecret"];
        if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(appSecret))
            throw new InvalidOperationException("VK:AppId and VK:AppSecret must be configured.");

        if (string.IsNullOrWhiteSpace(rawQuery) || rawQuery.Length > 8192) return null;
        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var segment in rawQuery.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = segment.IndexOf('=');
            var key = Uri.UnescapeDataString(separator < 0 ? segment : segment[..separator]);
            var value = Uri.UnescapeDataString(separator < 0 ? "" : segment[(separator + 1)..]);
            if (!query.TryAdd(key, value)) return null;
        }

        if (!query.TryGetValue("sign", out var signature) ||
            !query.TryGetValue("vk_app_id", out var receivedAppId) ||
            !string.Equals(receivedAppId, appId, StringComparison.Ordinal) ||
            !query.TryGetValue("vk_user_id", out var userIdText) ||
            !long.TryParse(userIdText, NumberStyles.None, CultureInfo.InvariantCulture, out var userId) ||
            userId <= 0 ||
            !query.TryGetValue("vk_ts", out var timestampText) ||
            !long.TryParse(timestampText, NumberStyles.None, CultureInfo.InvariantCulture, out var timestamp))
            return null;

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (timestamp < now - (long)MaxAge.TotalSeconds || timestamp > now + (long)MaxAge.TotalSeconds) return null;

        var signed = query
            .Where(pair => pair.Key.StartsWith("vk_", StringComparison.Ordinal))
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new KeyValuePair<string, string>(pair.Key, pair.Value))
            .ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        await Task.CompletedTask.ConfigureAwait(false);
        // VK's signature uses encodeURIComponent(value), not HTML form encoding (+ for spaces).
        var canonical = string.Join("&", signed.Select(pair =>
            $"{pair.Key}={EncodeURIComponent(pair.Value)}"));
        var digest = HMACSHA256.HashData(Encoding.UTF8.GetBytes(appSecret), Encoding.UTF8.GetBytes(canonical));
        var expected = Convert.ToBase64String(digest).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var actualBytes = Encoding.ASCII.GetBytes(signature.ToString());
        var expectedBytes = Encoding.ASCII.GetBytes(expected);
        if (actualBytes.Length != expectedBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes))
            return null;

        return new VkLaunchIdentity(userId.ToString(CultureInfo.InvariantCulture));
    }

    private static string EncodeURIComponent(string value) =>
        Uri.EscapeDataString(value)
            .Replace("%21", "!", StringComparison.OrdinalIgnoreCase)
            .Replace("%27", "'", StringComparison.OrdinalIgnoreCase)
            .Replace("%28", "(", StringComparison.OrdinalIgnoreCase)
            .Replace("%29", ")", StringComparison.OrdinalIgnoreCase)
            .Replace("%2A", "*", StringComparison.OrdinalIgnoreCase);
}
