using System.Text.Json;

namespace WordFall.Server.Auth;

public sealed record YandexVerifiedProfile(string UserId, string Name, string? AvatarUrl);

/// <summary>Verifies a Yandex OAuth token server-to-server and extracts the stable account ID.</summary>
public sealed class YandexIdentityService(HttpClient http)
{
    public async Task<YandexVerifiedProfile?> VerifyAsync(string accessToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(accessToken) || accessToken.Length > 8192)
            return null;

        using var request = new HttpRequestMessage(HttpMethod.Get, "https://login.yandex.ru/info?format=json");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("OAuth", accessToken);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode) return null;

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = document.RootElement;
        if (!root.TryGetProperty("id", out var idElement)) return null;
        var userId = idElement.ValueKind == JsonValueKind.String ? idElement.GetString() : idElement.GetRawText();
        if (string.IsNullOrWhiteSpace(userId)) return null;

        var name = ReadString(root, "display_name") ?? ReadString(root, "real_name") ??
            ReadString(root, "login") ?? "Yandex Player";
        var avatarId = ReadString(root, "default_avatar_id");
        var avatarIsEmpty = root.TryGetProperty("is_avatar_empty", out var emptyValue) &&
            emptyValue.ValueKind == JsonValueKind.True;
        var avatarUrl = !avatarIsEmpty && !string.IsNullOrWhiteSpace(avatarId)
            ? $"https://avatars.yandex.net/get-yapic/{Uri.EscapeDataString(avatarId)}/islands-68"
            : null;
        return new YandexVerifiedProfile(userId, name, avatarUrl);
    }

    private static string? ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
