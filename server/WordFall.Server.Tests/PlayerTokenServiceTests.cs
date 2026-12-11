using Microsoft.Extensions.Configuration;
using WordFall.Server.Auth;

namespace WordFall.Server.Tests;

public sealed class PlayerTokenServiceTests
{
    private static PlayerTokenService CreateService() =>
        new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Jwt:Issuer"] = "wordfall-tests",
            ["Authentication:Jwt:Audience"] = "wordfall-tests-client",
            ["Authentication:Jwt:SigningKey"] = "a-long-test-signing-key-with-at-least-32-bytes",
            ["Authentication:Jwt:AccessTokenMinutes"] = "15"
        }).Build());

    [Theory]
    [InlineData("vk")]
    [InlineData("yandex")]
    [InlineData("guest")]
    public void IssuedTokenValidatesAndContainsProviderLocalIdentity(string provider)
    {
        var service = CreateService();
        var issued = service.Issue(provider, "player-123");

        Assert.True(service.TryValidate(issued.AccessToken, out var principal));
        Assert.True(service.TryReadIdentity(principal, out var actualProvider, out var playerId));
        Assert.Equal(provider, actualProvider);
        Assert.Equal("player-123", playerId);
    }

    [Fact]
    public void TamperedTokenIsRejected()
    {
        var service = CreateService();
        var issued = service.Issue("guest", "player-123");
        var parts = issued.AccessToken.Split('.');
        parts[1] = (parts[1][0] == 'a' ? 'b' : 'a') + parts[1][1..];
        var tampered = string.Join('.', parts);

        Assert.False(service.TryValidate(tampered, out _));
    }

    [Fact]
    public void UnsupportedProviderCannotReceiveToken()
    {
        var service = CreateService();

        Assert.Throws<ArgumentOutOfRangeException>(() => service.Issue("unknown", "player-123"));
    }
}
