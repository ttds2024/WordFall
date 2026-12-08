using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using WordFall.Server;

namespace WordFall.Server.Tests;

public sealed class VkLaunchParamsServiceTests
{
    private const string AppId = "123456";
    private const string AppSecret = "server-only-test-secret";

    private static VkLaunchParamsService CreateService() =>
        new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["VK:AppId"] = AppId,
            ["VK:AppSecret"] = AppSecret,
        }).Build());

    private static async Task<string> SignedQuery(long timestamp, string userId = "987654321")
    {
        var parameters = new Dictionary<string, string>
        {
            ["vk_app_id"] = AppId,
            ["vk_user_id"] = userId,
            ["vk_ts"] = timestamp.ToString(),
            ["vk_platform"] = "mobile_android",
            ["vk_ref"] = "space value!()*'",
            ["vk_access_token_settings"] = "",
        };
        var canonical = string.Join("&", parameters.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}={EncodeURIComponent(pair.Value)}"));
        var digest = HMACSHA256.HashData(Encoding.UTF8.GetBytes(AppSecret), Encoding.UTF8.GetBytes(canonical));
        var signature = Convert.ToBase64String(digest).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return canonical + "&sign=" + signature;
    }

    private static string EncodeURIComponent(string value) =>
        Uri.EscapeDataString(value)
            .Replace("%21", "!", StringComparison.OrdinalIgnoreCase)
            .Replace("%27", "'", StringComparison.OrdinalIgnoreCase)
            .Replace("%28", "(", StringComparison.OrdinalIgnoreCase)
            .Replace("%29", ")", StringComparison.OrdinalIgnoreCase)
            .Replace("%2A", "*", StringComparison.OrdinalIgnoreCase);

    [Fact]
    public async Task AcceptsValidSignedLaunchParams()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var identity = await CreateService().VerifyAsync(await SignedQuery(now), CancellationToken.None);

        Assert.NotNull(identity);
        Assert.Equal("987654321", identity.UserId);
    }

    [Fact]
    public async Task RejectsTamperedLaunchParams()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var query = await SignedQuery(now);
        query = query.Replace("vk_user_id=987654321", "vk_user_id=987654322");

        Assert.Null(await CreateService().VerifyAsync(query, CancellationToken.None));
    }

    [Fact]
    public async Task RejectsCaseChangedIdentityParameterNames()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var query = await SignedQuery(now);
        query = query.Replace("vk_user_id=", "VK_USER_ID=");

        Assert.Null(await CreateService().VerifyAsync(query, CancellationToken.None));
    }

    [Fact]
    public async Task RejectsExpiredLaunchParams()
    {
        var expired = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 3600;

        Assert.Null(await CreateService().VerifyAsync(await SignedQuery(expired), CancellationToken.None));
    }
}
