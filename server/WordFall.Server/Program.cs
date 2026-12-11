using WordFall.Server;
using WordFall.Server.Auth;
using WordFall.Server.Persistence;

var importLegacyVk = args.Contains("--import-legacy-vk", StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(argument => argument != "--import-legacy-vk").ToArray());

if (importLegacyVk)
{
    var legacyConnection = builder.Configuration.GetConnectionString("LegacyWordFall")
        ?? throw new InvalidOperationException("ConnectionStrings:LegacyWordFall is required for VK import.");
    var vkConnection = builder.Configuration.GetConnectionString("WordFallVk")
        ?? throw new InvalidOperationException("ConnectionStrings:WordFallVk is required for VK import.");
    var report = await LegacyVkIdentityImporter.ImportAsync(legacyConnection, vkConnection);
    var economyReport = await LegacyVkEconomyImporter.ImportAsync(legacyConnection, vkConnection);
    Console.WriteLine($"Legacy VK identity import completed: {report.MappingsFound} mappings found, " +
        $"{report.PlayersCreated} players created, {report.MappingsCreated} identities created, " +
        $"{report.RatingsCreated} language ratings imported.");
    Console.WriteLine($"Legacy VK economy import completed: {economyReport.WalletsImported} wallets, " +
        $"{economyReport.InventoryItemsImported} inventory rows, {economyReport.RewardCatalogRowsImported} rewards, " +
        $"{economyReport.AdRewardEventsImported} ad events, {economyReport.InventoryTransactionsImported} inventory ledger rows, " +
        $"{economyReport.PaymentsImported} payments, {economyReport.PaymentEventsImported} payment events.");
    return;
}
// The port comes from PORT (as most container hosts set it), else ASPNETCORE_URLS, else 8080.
if (Environment.GetEnvironmentVariable("PORT") is { Length: > 0 } port)
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
else if (string.IsNullOrEmpty(builder.Configuration["ASPNETCORE_URLS"]) && string.IsNullOrEmpty(builder.Configuration["urls"]))
    builder.WebHost.UseUrls("http://0.0.0.0:8080");

var options = builder.Configuration.GetSection("Multiplayer");
var allowedOrigins = (options.GetSection("AllowedOrigins").Get<string[]>() ?? [])
    .Where(origin => !string.IsNullOrWhiteSpace(origin)).ToArray();
builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy =>
    policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod()));
uint? fixedSeed = uint.TryParse(options["Seed"], out var seed) ? seed : null;

builder.Services.AddHttpClient<VkIdentityService>();
builder.Services.AddHttpClient<YandexIdentityService>();
builder.Services.AddSingleton<VkLaunchParamsService>();
builder.Services.AddSingleton<PlayerTokenService>();
builder.Services.AddSingleton<ProviderDbContextFactory>();
builder.Services.AddSingleton<PlayerAuthService>();
builder.Services.AddSingleton<ProviderRatingRepository>();
builder.Services.AddSingleton<IProviderRatingRepository>(services =>
    services.GetRequiredService<ProviderRatingRepository>());
builder.Services.AddSingleton<ProviderDailyChallengeRepository>();
builder.Services.AddSingleton<ProviderEconomyRepository>();
builder.Services.AddSingleton(_ => Dictionaries.Load(options["DataPath"]));
builder.Services.AddSingleton(services => new DailyChallengeStore(
    builder.Configuration["Multiplayer:DailyChallengePath"] ?? Path.Combine(AppContext.BaseDirectory, "daily-challenge.json")));
builder.Services.AddSingleton(services => new RatingStore(
    builder.Configuration["Multiplayer:RatingPath"] ?? Path.Combine(AppContext.BaseDirectory, "ratings.json")));
builder.Services.AddSingleton(services => new Lobby(
    services.GetRequiredService<Dictionaries>(),
    services.GetRequiredService<ILogger<Lobby>>(),
    services.GetRequiredService<IProviderRatingRepository>(),
    fixedSeed));

var app = builder.Build();
app.UseCors();

var dictionaries = app.Services.GetRequiredService<Dictionaries>();
if (!dictionaries.Languages.Any())
    app.Logger.LogWarning("No word lists found: set Multiplayer:DataPath to the folder with words_<lang>.txt");
foreach (var lang in dictionaries.Languages)
    app.Logger.LogInformation("Words ({Lang}): {Count}", lang, dictionaries.For(lang)!.Count);

app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });

app.MapGet("/", () => "WordFall multiplayer server. Connect a WebSocket to /ws.");
app.MapGet("/healthz", (Lobby lobby) => Results.Ok(new { status = "ok", matches = lobby.MatchCount }));

// Provider-isolated authentication API. These endpoints use only the selected provider database.
// The legacy /auth/vk endpoints remain temporarily for clients that have not migrated to JWT.
app.MapPost("/auth/v2/guest", async (
    HttpContext context, GuestAuthRequest request, PlayerAuthService auth, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var result = await auth.CreateGuestAsync("Guest", cancellationToken);
    return (IResult)Results.Ok(result);
});

app.MapPost("/auth/v2/vk/launch", async (
    HttpContext context, VkLaunchAuthRequest request, VkLaunchParamsService vk,
    PlayerAuthService auth, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var identity = await vk.VerifyAsync(request.LaunchParams ?? "", cancellationToken);
    if (identity is null) return (IResult)Results.Unauthorized();
    var result = await auth.AuthenticateExternalAsync(PlayerProviders.Vk, identity.UserId,
        "VK Player", cancellationToken);
    return (IResult)Results.Ok(result);
});

app.MapPost("/auth/v2/vk", async (
    HttpContext context, VkAuthRequest request, VkIdentityService vk,
    PlayerAuthService auth, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var profile = await vk.VerifyAsync(request.AccessToken ?? "", cancellationToken);
    if (profile is null) return (IResult)Results.Unauthorized();
    var result = await auth.AuthenticateExternalAsync(PlayerProviders.Vk, profile.UserId,
        profile.Name, cancellationToken);
    return (IResult)Results.Ok(result);
});

app.MapPost("/auth/v2/yandex", async (
    HttpContext context, YandexAuthRequest request, YandexIdentityService yandex,
    PlayerAuthService auth, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var profile = await yandex.VerifyAsync(request.AccessToken ?? "", cancellationToken);
    if (profile is null) return (IResult)Results.Unauthorized();
    var result = await auth.AuthenticateExternalAsync(PlayerProviders.Yandex, profile.UserId,
        profile.Name, cancellationToken);
    return (IResult)Results.Ok(result);
});

app.MapPost("/auth/v2/refresh", async (
    HttpContext context, RefreshAuthRequest request, PlayerAuthService auth,
    CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var result = await auth.RefreshAsync(request.Provider ?? "", request.RefreshToken ?? "", cancellationToken);
    return result is null ? (IResult)Results.Unauthorized() : (IResult)Results.Ok(result);
});

app.MapPost("/auth/vk/launch", async (
    HttpContext context, VkLaunchAuthRequest request, VkLaunchParamsService vk, RatingStore ratings,
    CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var identity = await vk.VerifyAsync(request.LaunchParams ?? "", cancellationToken);
    if (identity is null) return (IResult)Results.Unauthorized();
    var displayName = Lobby.CleanName(request.Name);
    var session = ratings.CreateVkSession(identity.UserId,
        string.IsNullOrWhiteSpace(displayName) ? "VK Player" : displayName, request.GuestPlayerId);
    return (IResult)Results.Ok(new
    {
        session.PlayerId,
        session.Name,
        session.Rating,
        session.SessionToken,
    });
});

app.MapPost("/auth/vk", async (
    HttpContext context, VkAuthRequest request, VkIdentityService vk, RatingStore ratings,
    CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var profile = await vk.VerifyAsync(request.AccessToken ?? "", cancellationToken);
    if (profile is null) return (IResult)Results.Unauthorized();
    var session = ratings.CreateVkSession(profile.UserId, profile.Name, request.GuestPlayerId);
    return (IResult)Results.Ok(new
    {
        session.PlayerId,
        session.Name,
        session.Rating,
        session.SessionToken,
    });
});

app.MapGet("/daily-challenge/today", (HttpRequest request) =>
{
    var language = request.Query["language"].ToString();
    if (language is not ("en" or "ru")) return Results.BadRequest();
    var challenge = DailyChallengeStore.Today(language);
    return Results.Ok(new { date = challenge.Date, seed = challenge.Seed, durationMs = 60_000 });
});

app.MapGet("/daily-challenge/leaderboard", (HttpRequest request, DailyChallengeStore daily) =>
{
    var date = request.Query["date"].ToString();
    var language = request.Query["language"].ToString();
    var limit = int.TryParse(request.Query["limit"], out var requested) ? requested : 50;
    return Results.Ok(daily.GetLeaderboard(date, language, limit));
});

app.MapPost("/daily-challenge/score", (DailyChallengeSubmission submission, DailyChallengeStore daily) =>
{
    var entry = daily.Submit(submission);
    return entry is null ? Results.BadRequest(new { error = "Invalid or expired challenge result." }) : Results.Ok(entry);
});

app.MapGet("/leaderboard", async (
    HttpContext context, HttpRequest request, PlayerTokenService tokens,
    IProviderRatingRepository ratings, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var language = request.Query["language"].ToString();
    if (!Tiles.IsLanguage(language))
        return (IResult)Results.BadRequest(new { error = "Unsupported leaderboard language." });

    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out var playerId))
        return (IResult)Results.Unauthorized();

    var limit = int.TryParse(request.Query["limit"], out var requested) ? requested : 50;
    var entries = await ratings.GetLeaderboardAsync(provider, language, limit, cancellationToken);
    var ownPosition = await ratings.GetLeaderboardPositionAsync(provider, language, playerId, cancellationToken);
    var responseEntries = entries.Select(p => new
    {
        p.Name, p.Rating, p.Wins, p.Losses, p.Draws,
        IsYou = string.Equals(p.PlayerId, playerId, StringComparison.Ordinal),
    });
    var player = ownPosition is { } position ? new
    {
        position.Entry.Name,
        position.Entry.Rating,
        position.Entry.Wins,
        position.Entry.Losses,
        position.Entry.Draws,
        IsYou = true,
        Rank = position.Rank,
    } : null;

    return (IResult)Results.Ok(new { Entries = responseEntries, Player = player });
});

app.MapGet("/economy/v2/inventory", async (
    HttpContext context, PlayerTokenService tokens, ProviderEconomyRepository economy,
    CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out var playerId))
        return (IResult)Results.Unauthorized();

    var inventory = await economy.GetInventoryAsync(provider, playerId, cancellationToken);
    return (IResult)Results.Ok(inventory);
});

app.MapGet("/economy/v2/rewards", async (
    HttpContext context, PlayerTokenService tokens, ProviderEconomyRepository economy,
    CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out _))
        return (IResult)Results.Unauthorized();

    var rewards = await economy.GetRewardCatalogAsync(provider, cancellationToken);
    return (IResult)Results.Ok(rewards);
});

app.MapGet("/economy/v2/wallet", async (
    HttpContext context, PlayerTokenService tokens, ProviderEconomyRepository economy,
    CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out var playerId))
        return (IResult)Results.Unauthorized();

    var wallet = await economy.GetWalletAsync(provider, playerId, cancellationToken);
    return (IResult)Results.Ok(wallet);
});

app.MapPost("/economy/v2/items/spend", async (
    HttpContext context, SpendItemRequest request, PlayerTokenService tokens,
    ProviderEconomyRepository economy, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out var playerId))
        return (IResult)Results.Unauthorized();

    var spent = await economy.SpendItemAsync(provider, playerId, request.ItemKey ?? "",
        request.Quantity, request.IdempotencyKey ?? "", cancellationToken);
    return spent
        ? (IResult)Results.Ok(new { success = true })
        : (IResult)Results.Conflict(new { error = "Insufficient inventory or conflicting idempotency key." });
});

app.MapGet("/daily-challenge/v2/leaderboard", async (
    HttpContext context, HttpRequest request, PlayerTokenService tokens,
    ProviderDailyChallengeRepository daily, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out _))
        return (IResult)Results.Unauthorized();

    var date = request.Query["date"].ToString();
    var language = request.Query["language"].ToString();
    var limit = int.TryParse(request.Query["limit"], out var requested) ? requested : 50;
    var entries = await daily.GetLeaderboardAsync(provider, date, language, limit, cancellationToken);
    return (IResult)Results.Ok(entries);
});

app.MapPost("/daily-challenge/v2/score", async (
    HttpContext context, DailyChallengeSubmission submission, PlayerTokenService tokens,
    ProviderDailyChallengeRepository daily, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out var playerId))
        return (IResult)Results.Unauthorized();

    var entry = await daily.SubmitAsync(provider, playerId, submission.Score,
        submission.Language, submission.Date, cancellationToken);
    return entry is null
        ? (IResult)Results.BadRequest(new { error = "Invalid or expired challenge result." })
        : (IResult)Results.Ok(entry);
});

app.Map("/ws", async (HttpContext context, Lobby lobby, PlayerTokenService tokens, ILogger<PlayerSession> logger) =>
{
    if (!context.WebSockets.IsWebSocketRequest) return Results.BadRequest("WebSocket only");
    // Only the game's own pages may connect, when the allowed origins are set.
    var origin = context.Request.Headers.Origin.ToString();
    if (allowedOrigins.Length > 0 && !allowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase))
        return Results.StatusCode(StatusCodes.Status403Forbidden);

    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    await new PlayerSession(socket, lobby, tokens, logger).RunAsync(context.RequestAborted);
    return Results.Empty;
});

app.Run();

public sealed record VkAuthRequest(string? AccessToken, string? GuestPlayerId);
public sealed record VkLaunchAuthRequest(string? LaunchParams, string? Name, string? GuestPlayerId);
public sealed record YandexAuthRequest(string? AccessToken);
public sealed record GuestAuthRequest(string? Name);
public sealed record RefreshAuthRequest(string? Provider, string? RefreshToken);
public sealed record SpendItemRequest(string? ItemKey, int Quantity, string? IdempotencyKey);

/// <summary>For the integration tests (WebApplicationFactory).</summary>
public partial class Program;
