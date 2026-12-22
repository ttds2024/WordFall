using System.Text.Json;

namespace WordFall.Server;

public sealed record VkVerifiedProfile(string UserId, string Name, string? AvatarUrl);

/// <summary>
/// Validates a VK ID access token by asking VK ID for the user profile from the server.
/// The client never gets to choose the external account identifier used for rating sync.
/// </summary>
public sealed class VkIdentityService(HttpClient http, IConfiguration configuration)
{
    public async Task<VkVerifiedProfile?> VerifyAsync(string accessToken, CancellationToken cancellationToken)
    {
        var appId = configuration["VK:AppId"];
        if (string.IsNullOrWhiteSpace(appId))
            throw new InvalidOperationException("VK:AppId is not configured.");

        if (string.IsNullOrWhiteSpace(accessToken) || accessToken.Length > 8192)
            return null;

        var uri = "https://id.vk.ru/oauth2/user_info?client_id=" + Uri.EscapeDataString(appId);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["access_token"] = accessToken,
        });
        using var response = await http.PostAsync(uri, content, cancellationToken);
        if (!response.IsSuccessStatusCode) return null;

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        if (!document.RootElement.TryGetProperty("user", out var user) ||
            !user.TryGetProperty("user_id", out var id))
            return null;

        var userId = id.ValueKind switch
        {
            JsonValueKind.String => id.GetString(),
            JsonValueKind.Number => id.GetRawText(),
            _ => null,
        };
        if (string.IsNullOrWhiteSpace(userId)) return null;

        var first = user.TryGetProperty("first_name", out var firstName) ? firstName.GetString() : null;
        var last = user.TryGetProperty("last_name", out var lastName) ? lastName.GetString() : null;
        var name = string.Join(" ", new[] { first, last }.Where(part => !string.IsNullOrWhiteSpace(part)));
        var avatarUrl = user.TryGetProperty("avatar", out var avatar) && avatar.ValueKind == JsonValueKind.String
            ? avatar.GetString()
            : null;
        return new VkVerifiedProfile(userId, string.IsNullOrWhiteSpace(name) ? "VK Player" : name, avatarUrl);
    }
}
