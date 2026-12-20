using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace WordFall.Server.Auth;

public static class PlayerProviders
{
    public const string Vk = "vk";
    public const string Yandex = "yandex";
    public const string Guest = "guest";

    public static bool IsSupported(string? provider) =>
        provider is Vk or Yandex or Guest;
}

public sealed record PlayerAccessToken(
    string AccessToken,
    string Provider,
    string PlayerId,
    DateTime ExpiresAtUtc);

/// <summary>
/// Issues and validates short-lived access JWTs. Provider and PlayerId claims are
/// populated only by server-side authentication handlers, never from client input.
/// </summary>
public sealed class PlayerTokenService
{
    public const string ProviderClaim = "provider";
    private readonly string issuer;
    private readonly string audience;
    private readonly SymmetricSecurityKey signingKey;
    private readonly TimeSpan lifetime;
    private readonly bool guestOnlyMode;
    private readonly TokenValidationParameters validationParameters;
    private readonly JwtSecurityTokenHandler handler = new() { MapInboundClaims = false };

    public PlayerTokenService(IConfiguration configuration)
    {
        guestOnlyMode = configuration.GetValue<bool>("Testing:GuestOnlyMode");
        var section = configuration.GetSection("Authentication:Jwt");
        issuer = section["Issuer"] ?? throw new InvalidOperationException("Authentication:Jwt:Issuer is required.");
        audience = section["Audience"] ?? throw new InvalidOperationException("Authentication:Jwt:Audience is required.");
        var secret = section["SigningKey"] ?? throw new InvalidOperationException("Authentication:Jwt:SigningKey is required.");
        var keyBytes = Encoding.UTF8.GetBytes(secret);
        if (keyBytes.Length < 32)
            throw new InvalidOperationException("Authentication:Jwt:SigningKey must contain at least 32 UTF-8 bytes.");
        signingKey = new SymmetricSecurityKey(keyBytes);
        var minutes = int.TryParse(section["AccessTokenMinutes"], out var configured) ? configured : 15;
        if (minutes is < 1 or > 60)
            throw new InvalidOperationException("JWT access-token lifetime must be between 1 and 60 minutes.");
        lifetime = TimeSpan.FromMinutes(minutes);
        validationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = issuer,
            ValidateAudience = true,
            ValidAudience = audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            NameClaimType = JwtRegisteredClaimNames.Sub
        };
    }

    public PlayerAccessToken Issue(string provider, string playerId, string name = "Player")
    {
        if (!PlayerProviders.IsSupported(provider) || (guestOnlyMode && provider != PlayerProviders.Guest))
            throw new ArgumentOutOfRangeException(nameof(provider), "Unsupported or disabled player provider.");
        if (string.IsNullOrWhiteSpace(playerId) || playerId.Length > 128)
            throw new ArgumentException("A valid provider-local PlayerId is required.", nameof(playerId));

        var now = DateTime.UtcNow;
        var expires = now.Add(lifetime);
        var token = handler.CreateJwtSecurityToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Subject = new ClaimsIdentity([
                new Claim(JwtRegisteredClaimNames.Sub, playerId),
                new Claim(ProviderClaim, provider),
                new Claim("name", CleanName(name)),
                new Claim(JwtRegisteredClaimNames.Jti, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)))
            ]),
            NotBefore = now,
            IssuedAt = now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256)
        });

        return new PlayerAccessToken(handler.WriteToken(token), provider, playerId, expires);
    }

    public TokenValidationParameters CreateValidationParameters() => validationParameters;

    public bool TryValidate(string? accessToken, out ClaimsPrincipal principal)
    {
        principal = new ClaimsPrincipal();
        if (string.IsNullOrWhiteSpace(accessToken) || accessToken.Length > 8192) return false;

        try
        {
            var validated = handler.ValidateToken(accessToken, CreateValidationParameters(), out var securityToken);
            if (securityToken is not JwtSecurityToken jwt ||
                !string.Equals(jwt.Header.Alg, SecurityAlgorithms.HmacSha256, StringComparison.Ordinal) ||
                !TryReadIdentity(validated, out _, out _, out _))
                return false;

            principal = validated;
            return true;
        }
        catch (Exception)
        {
            // Malformed bearer strings are untrusted input; reject them without aborting the socket.
            return false;
        }
    }

    public bool TryReadIdentity(ClaimsPrincipal principal, out string provider, out string playerId) =>
        TryReadIdentity(principal, out provider, out playerId, out _);

    public bool TryReadIdentity(
        ClaimsPrincipal principal, out string provider, out string playerId, out string name)
    {
        provider = principal.FindFirstValue(ProviderClaim) ?? "";
        playerId = principal.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? "";
        name = CleanName(principal.FindFirstValue("name"));
        return PlayerProviders.IsSupported(provider) &&
            (!guestOnlyMode || provider == PlayerProviders.Guest) &&
            !string.IsNullOrWhiteSpace(playerId) && playerId.Length <= 128;
    }

    private static string CleanName(string? value)
    {
        var clean = new string((value ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > 64) clean = clean[..64];
        return string.IsNullOrWhiteSpace(clean) ? "Player" : clean;
    }
}
