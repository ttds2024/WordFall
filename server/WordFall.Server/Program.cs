using WordFall.Server;
using WordFall.Server.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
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
builder.Services.AddSingleton<VkLaunchParamsService>();
builder.Services.AddSingleton(_ => Dictionaries.Load(options["DataPath"]));
var connectionString = builder.Configuration.GetConnectionString("WordFall")
    ?? builder.Configuration["POSTGRES_CONNECTION_STRING"];
if (string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("Set ConnectionStrings:WordFall (or POSTGRES_CONNECTION_STRING) to enable PostgreSQL storage.");

var postgres = new PostgresStateStore(connectionString);
await postgres.InitializeAsync();
var economy = new PlayerEconomyStore(connectionString);
await economy.InitializeAsync();
builder.Services.AddSingleton(postgres);
builder.Services.AddSingleton(economy);
builder.Services.AddDbContext<WordFallDbContext>(db => db.UseNpgsql(connectionString));
builder.Services.AddScoped<PlayerEconomyRepository>();
builder.Services.AddSingleton(services => new DailyChallengeStore(
    services.GetRequiredService<PostgresStateStore>()));
builder.Services.AddSingleton(services => new RatingStore(
    services.GetRequiredService<PostgresStateStore>(),
    builder.Configuration["Multiplayer:RatingPath"]));
builder.Services.AddSingleton(services => new Lobby(
    services.GetRequiredService<Dictionaries>(),
    services.GetRequiredService<ILogger<Lobby>>(),
    services.GetRequiredService<RatingStore>(),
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

app.MapGet("/economy/inventory", async (
    HttpContext context, RatingStore ratings, PlayerEconomyRepository economy,
    CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !ratings.TryResolveSessionToken(authorization["Bearer ".Length..].Trim(), out var player))
        return (IResult)Results.Unauthorized();
    var inventory = await economy.GetInventoryAsync(player.PlayerId, cancellationToken);
    return (IResult)Results.Ok(new { playerId = player.PlayerId, items = inventory });
});

app.MapGet("/economy/rewards", async (PlayerEconomyRepository economy, CancellationToken cancellationToken) =>
    Results.Ok(await economy.GetRewardCatalogAsync(cancellationToken)));

app.MapPost("/economy/ads/{provider}/callback", async (
    string provider, HttpContext context, IEnumerable<IRewardedAdsProvider> providers,
    PlayerEconomyRepository economy, CancellationToken cancellationToken) =>
{
    // A concrete provider adapter must validate the provider's signed server callback/SSV.
    // No client-originated "ad watched" event is accepted as proof.
    var adapter = providers.FirstOrDefault(candidate =>
        string.Equals(candidate.Provider, provider, StringComparison.Ordinal));
    if (adapter is null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    var verified = await adapter.VerifyServerCallbackAsync(context.Request, cancellationToken);
    if (verified is null)
        return Results.Unauthorized();
    var granted = await economy.GrantVerifiedRewardAsync(
        provider, verified.ProviderEventId, verified.PlayerId, verified.RewardKey, cancellationToken);
    return granted ? Results.Ok(new { granted = true }) : Results.Conflict(new { granted = false });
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

app.MapGet("/leaderboard", (HttpContext context, HttpRequest request, RatingStore ratings) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var language = request.Query["language"].ToString();
    if (!Tiles.IsLanguage(language)) return (IResult)Results.BadRequest(new { error = "Unsupported leaderboard language." });
    var limit = int.TryParse(request.Query["limit"], out var requested) ? requested : 50;
    var authorization = context.Request.Headers.Authorization.ToString();
    string playerId;
    if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
    {
        if (!ratings.TryResolveSessionToken(authorization["Bearer ".Length..].Trim(), out var account))
            return (IResult)Results.Unauthorized();
        playerId = account.PlayerId;
    }
    else
    {
        playerId = Guid.TryParse(request.Query["playerId"].ToString(), out var id) ? id.ToString("N") : "";
    }

    var entries = ratings.GetLeaderboard(language, limit).Select(p => new
    {
        p.Name, p.Rating, p.Wins, p.Losses, p.Draws,
        IsYou = string.Equals(p.PlayerId, playerId, StringComparison.Ordinal),
    });
    var ownPosition = ratings.GetLeaderboardPosition(language, playerId);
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

    return (IResult)Results.Ok(new { Entries = entries, Player = player });
});

app.MapGet("/leaderboard/vk", (HttpContext context, HttpRequest request, RatingStore ratings) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var language = request.Query["language"].ToString();
    if (!Tiles.IsLanguage(language))
        return (IResult)Results.BadRequest(new { error = "Unsupported leaderboard language." });

    var limit = int.TryParse(request.Query["limit"], out var requested) ? requested : 50;
    var authorization = context.Request.Headers.Authorization.ToString();
    string playerId = "";
    if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
    {
        if (!ratings.TryResolveSessionToken(authorization["Bearer ".Length..].Trim(), out var account) ||
            !ratings.IsLinkedPlayerId(account.PlayerId))
            return (IResult)Results.Unauthorized();
        playerId = account.PlayerId;
    }

    var entries = ratings.GetVkLeaderboard(language, limit).Select(player => new
    {
        player.Name,
        player.Rating,
        player.Wins,
        player.Losses,
        player.Draws,
        IsYou = string.Equals(player.PlayerId, playerId, StringComparison.Ordinal),
    }).ToArray();

    var ownPosition = ratings.GetVkLeaderboardPosition(language, playerId);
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

    return (IResult)Results.Ok(new { Entries = entries, Player = player });
});

app.Map("/ws", async (HttpContext context, Lobby lobby, ILogger<PlayerSession> logger) =>
{
    if (!context.WebSockets.IsWebSocketRequest) return Results.BadRequest("WebSocket only");
    // Only the game's own pages may connect, when the allowed origins are set.
    var origin = context.Request.Headers.Origin.ToString();
    if (allowedOrigins.Length > 0 && !allowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase))
        return Results.StatusCode(StatusCodes.Status403Forbidden);

    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    await new PlayerSession(socket, lobby, logger).RunAsync(context.RequestAborted);
    return Results.Empty;
});

app.Run();

public sealed record VkAuthRequest(string? AccessToken, string? GuestPlayerId);
public sealed record VkLaunchAuthRequest(string? LaunchParams, string? Name, string? GuestPlayerId);

/// <summary>For the integration tests (WebApplicationFactory).</summary>
public partial class Program;
