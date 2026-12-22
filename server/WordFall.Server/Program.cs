using WordFall.Server;
using WordFall.Server.Auth;
using WordFall.Server.Persistence;
using Microsoft.EntityFrameworkCore;

var migrateProviderDatabases = args.Contains("--migrate-provider-databases", StringComparer.Ordinal);
var importLegacyVk = args.Contains("--import-legacy-vk", StringComparer.Ordinal);
var importLegacyDailyVk = args.Contains("--import-legacy-daily-vk", StringComparer.Ordinal);
var importCommands = new[] { "--migrate-provider-databases", "--import-legacy-vk", "--import-legacy-daily-vk" };
var builder = WebApplication.CreateBuilder(args.Where(argument => !importCommands.Contains(argument, StringComparer.Ordinal)).ToArray());
var guestOnlyMode = builder.Configuration.GetValue<bool>("Testing:GuestOnlyMode");
if (guestOnlyMode)
    Console.WriteLine("GUEST-ONLY MODE ENABLED: VK/Yandex authentication, tokens, databases and payments are disabled.");

if (migrateProviderDatabases)
{
    var factory = new ProviderDbContextFactory(builder.Configuration);
    foreach (var provider in guestOnlyMode
        ? new[] { PlayerProviders.Guest }
        : new[] { PlayerProviders.Vk, PlayerProviders.Yandex, PlayerProviders.Guest })
    {
        await using var db = factory.Create(provider);
        await db.Database.MigrateAsync();
        Console.WriteLine($"EF Core migrations applied successfully for provider '{provider}'.");
    }
    return;
}


if (importLegacyVk || importLegacyDailyVk)
{
    if (guestOnlyMode)
        throw new InvalidOperationException("Legacy VK import is disabled when Testing:GuestOnlyMode is enabled.");
    var vkConnection = builder.Configuration.GetConnectionString("WordFallVk")
        ?? throw new InvalidOperationException("ConnectionStrings:WordFallVk is required for VK import.");

    if (importLegacyVk)
    {
        var legacyConnection = builder.Configuration.GetConnectionString("LegacyWordFall")
            ?? throw new InvalidOperationException("ConnectionStrings:LegacyWordFall is required for VK import.");
        var report = await LegacyVkIdentityImporter.ImportAsync(legacyConnection, vkConnection);
        var economyReport = await LegacyVkEconomyImporter.ImportAsync(legacyConnection, vkConnection);
        Console.WriteLine($"Legacy VK identity import completed: {report.MappingsFound} mappings found, " +
            $"{report.PlayersCreated} players created, {report.MappingsCreated} identities created, " +
            $"{report.RatingsCreated} language ratings imported.");
        Console.WriteLine($"Legacy VK economy import completed: {economyReport.WalletsImported} wallets, " +
            $"{economyReport.InventoryItemsImported} inventory rows, {economyReport.RewardCatalogRowsImported} rewards, " +
            $"{economyReport.AdRewardEventsImported} ad events, {economyReport.InventoryTransactionsImported} inventory ledger rows, " +
            $"{economyReport.PaymentsImported} payments, {economyReport.PaymentEventsImported} payment events.");
    }

    if (importLegacyDailyVk)
    {
        var legacyDailyPath = builder.Configuration["Legacy:DailyChallengePath"]
            ?? throw new InvalidOperationException("Legacy:DailyChallengePath is required for Daily Challenge import.");
        var dailyReport = await LegacyVkDailyChallengeImporter.ImportAsync(legacyDailyPath, vkConnection);
        Console.WriteLine($"Legacy VK Daily Challenge import completed: {dailyReport.ScoresImported} imported, " +
            $"{dailyReport.ScoresAlreadyPresent} already present, " +
            $"{dailyReport.UnmappedPlayersSkipped} rows skipped because VK ownership could not be verified. " +
            $"Unmapped PlayerIds: {string.Join(", ", dailyReport.UnmappedPlayerIds)}");
    }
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
builder.Services.AddSingleton<GemWalletRepository>();
builder.Services.AddScoped<VkPaymentsCallbackService>();
builder.Services.AddSingleton(_ => Dictionaries.Load(options["DataPath"]));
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

// VK server-to-server payment notifications; never trust the client-side order dialog result.
app.MapPost("/payments/vk/callback", async (HttpRequest request, VkPaymentsCallbackService payments,
    IConfiguration configuration, CancellationToken cancellationToken) =>
{
    if (configuration.GetValue<bool>("Testing:GuestOnlyMode"))
        return Results.NotFound();
    return await payments.HandleAsync(request, cancellationToken);
});

// Provider-isolated authentication API. All player sessions are JWT-backed and provider-scoped.
app.MapPost("/auth/v2/guest", async (
    HttpContext context, GuestAuthRequest request, PlayerAuthService auth, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var result = await auth.CreateGuestAsync(request.Name, cancellationToken);
    return (IResult)Results.Ok(result);
});

app.MapPost("/auth/v2/vk/launch", async (
    HttpContext context, VkLaunchAuthRequest request, VkLaunchParamsService vk,
    PlayerAuthService auth, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    if (guestOnlyMode) return (IResult)Results.NotFound();
    var identity = await vk.VerifyAsync(request.LaunchParams ?? "", cancellationToken);
    if (identity is null) return (IResult)Results.Unauthorized();
    var result = await auth.AuthenticateExternalAsync(PlayerProviders.Vk, identity.UserId,
        request.Name ?? "VK Player", cancellationToken, request.AvatarUrl);
    return (IResult)Results.Ok(result);
});

app.MapPost("/auth/v2/vk", async (
    HttpContext context, VkAuthRequest request, VkIdentityService vk,
    PlayerAuthService auth, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    if (guestOnlyMode) return (IResult)Results.NotFound();
    var profile = await vk.VerifyAsync(request.AccessToken ?? "", cancellationToken);
    if (profile is null) return (IResult)Results.Unauthorized();
    var result = await auth.AuthenticateExternalAsync(PlayerProviders.Vk, profile.UserId,
        profile.Name, cancellationToken, profile.AvatarUrl);
    return (IResult)Results.Ok(result);
});

app.MapPost("/auth/v2/yandex", async (
    HttpContext context, YandexAuthRequest request, YandexIdentityService yandex,
    PlayerAuthService auth, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    if (guestOnlyMode) return (IResult)Results.NotFound();
    var profile = await yandex.VerifyAsync(request.AccessToken ?? "", cancellationToken);
    if (profile is null) return (IResult)Results.Unauthorized();
    var result = await auth.AuthenticateExternalAsync(PlayerProviders.Yandex, profile.UserId,
        profile.Name, cancellationToken, profile.AvatarUrl);
    return (IResult)Results.Ok(result);
});

app.MapPost("/auth/v2/refresh", async (
    HttpContext context, RefreshAuthRequest request, PlayerAuthService auth, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var requestedProvider = request.Provider ?? "";
    if (guestOnlyMode && requestedProvider != PlayerProviders.Guest)
        return (IResult)Results.NotFound();
    var result = await auth.RefreshAsync(requestedProvider, request.RefreshToken ?? "", cancellationToken);
    if (result is null) return (IResult)Results.Unauthorized();
    return (IResult)Results.Ok(result);
});

app.MapPost("/profile/v2/avatar", async (
    HttpContext context, AvatarUpdateRequest request, PlayerTokenService tokens,
    PlayerAuthService auth, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out var playerId))
        return (IResult)Results.Unauthorized();

    var updated = await auth.UpdateAvatarAsync(provider, playerId, request.AvatarUrl, cancellationToken);
    return updated
        ? (IResult)Results.Ok(new { success = true })
        : (IResult)Results.BadRequest(new { error = "A trusted HTTPS profile image URL is required." });
});

app.MapGet("/daily-challenge/today", (HttpRequest request) =>
{
    var language = request.Query["language"].ToString();
    if (language is not ("en" or "ru")) return Results.BadRequest();
    var challenge = DailyChallengeSchedule.Today(language);
    return Results.Ok(new { date = challenge.Date, seed = challenge.Seed, durationMs = 60_000 });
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
        p.Name, p.AvatarUrl, p.Rating, p.Wins, p.Losses, p.Draws,
        IsYou = string.Equals(p.PlayerId, playerId, StringComparison.Ordinal),
    });
    var player = ownPosition is { } position ? new
    {
        position.Entry.Name,
        position.Entry.AvatarUrl,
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

// Server-owned VK payment catalog. The client can select an item but cannot set its value.
app.MapGet("/economy/v3/gem-products", (HttpContext context, PlayerTokenService tokens, IConfiguration configuration) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out _) || provider != PlayerProviders.Vk)
        return (IResult)Results.NotFound();

    var products = new[]
    {
        new { itemKey = "gems_100", gems = configuration.GetValue<long?>("Economy:VkPayments:Gems100"), votes = configuration.GetValue<int?>("Economy:VkPayments:Votes100") },
        new { itemKey = "gems_500", gems = configuration.GetValue<long?>("Economy:VkPayments:Gems500"), votes = configuration.GetValue<int?>("Economy:VkPayments:Votes500") },
    }.Where(x => x.gems is > 0 and <= 1_000_000 && x.votes is > 0 and <= 100_000)
     .Select(x => new { x.itemKey, gems = x.gems!.Value, votes = x.votes!.Value });
    return (IResult)Results.Ok(products);
});

app.MapGet("/economy/v3/gems", async (
    HttpContext context, PlayerTokenService tokens, GemWalletRepository gems,
    CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out var playerId))
        return (IResult)Results.Unauthorized();

    var wallet = await gems.GetAsync(provider, playerId, cancellationToken);
    return (IResult)Results.Ok(new
    {
        currency = "GEM",
        balance = wallet.Balance
    });
});

// Daily VK rewarded-video bonus. The authenticated player can claim only once per UTC day.
app.MapGet("/economy/v3/rewarded-ad/status", async (
    HttpContext context, PlayerTokenService tokens, GemWalletRepository gems,
    CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out var playerId))
        return (IResult)Results.Unauthorized();
    if (provider != PlayerProviders.Vk) return (IResult)Results.NotFound();

    var wallet = await gems.GetAsync(provider, playerId, cancellationToken);
    var claimedToday = await gems.GetDailyRewardedAdCountAsync(provider, playerId, cancellationToken);
    var remainingToday = Math.Max(0, 5 - claimedToday);
    return (IResult)Results.Ok(new
    {
        eligible = remainingToday > 0,
        claimedToday,
        remainingToday,
        dailyLimit = 5,
        rewardGems = 10,
        balance = wallet.Balance
    });
});

app.MapPost("/economy/v3/rewarded-ad/claim", async (
    HttpContext context, RewardedAdClaimRequest request, PlayerTokenService tokens,
    GemWalletRepository gems, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out var playerId))
        return (IResult)Results.Unauthorized();
    if (provider != PlayerProviders.Vk) return (IResult)Results.NotFound();

    var adEventId = request.AdEventId ?? "";
    if (!Guid.TryParse(adEventId, out _))
        return (IResult)Results.BadRequest(new { error = "A valid rewarded-ad event ID is required." });

    var granted = await gems.GrantDailyRewardedAdAsync(provider, playerId, adEventId, cancellationToken);
    if (!granted)
        return (IResult)Results.Conflict(new { error = "The daily rewarded-ad bonus has already been claimed." });

    var wallet = await gems.GetAsync(provider, playerId, cancellationToken);
    return (IResult)Results.Ok(new { success = true, rewardGems = 10, balance = wallet.Balance });
});

// VK-only Gems shop. Prices are server configuration; clients can never submit price or quantity.
app.MapGet("/economy/v3/shop", async (
    HttpContext context, PlayerTokenService tokens, IConfiguration configuration,
    GemWalletRepository gems, ProviderEconomyRepository economy, PlayerAuthService auth,
    CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out var playerId))
        return (IResult)Results.Unauthorized();
    if (provider != PlayerProviders.Vk) return (IResult)Results.NotFound();

    // Existing VK sessions may predate the Gems wallet. Backfill their one-time starter
    // pack when the Shop is opened, without overwriting any existing balance.
    await auth.EnsureVkStarterPackForPlayerAsync(provider, playerId, cancellationToken);
    var wallet = await gems.GetAsync(provider, playerId, cancellationToken);
    var inventory = await economy.GetInventoryAsync(provider, playerId, cancellationToken);
    var products = new[]
    {
        new { itemKey = "joker", quantity = 1, priceGems = configuration.GetValue<long?>("Economy:VkShop:JokerPriceGems") },
        new { itemKey = "shield", quantity = 1, priceGems = configuration.GetValue<long?>("Economy:VkShop:ShieldPriceGems") }
    }.Where(x => x.priceGems is > 0 and <= 1_000_000)
     .Select(x => new
     {
         x.itemKey,
         x.quantity,
         ownedQuantity = inventory.FirstOrDefault(item => item.ItemKey == x.itemKey)?.Quantity ?? 0,
         priceGems = x.priceGems!.Value,
         canAfford = wallet.Balance >= x.priceGems.Value
     }).ToArray();

    return (IResult)Results.Ok(new
    {
        currency = "GEM",
        balance = wallet.Balance,
        items = products
    });
});

app.MapPost("/economy/v3/shop/purchase", async (
    HttpContext context, VkShopPurchaseRequest request, PlayerTokenService tokens,
    IConfiguration configuration, GemWalletRepository gems, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out var playerId))
        return (IResult)Results.Unauthorized();
    if (provider != PlayerProviders.Vk) return (IResult)Results.NotFound();

    var item = request.ItemKey switch
    {
        "joker" => (Quantity: 1, Price: configuration.GetValue<long?>("Economy:VkShop:JokerPriceGems")),
        "shield" => (Quantity: 1, Price: configuration.GetValue<long?>("Economy:VkShop:ShieldPriceGems")),
        _ => (Quantity: 0, Price: (long?)null)
    };
    if (item.Quantity == 0 || item.Price is not (> 0 and <= 1_000_000) ||
        string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 110)
        return (IResult)Results.BadRequest(new { error = "Invalid or unavailable shop item." });

    var purchased = await gems.PurchaseAsync(provider, playerId, request.ItemKey!,
        item.Quantity, item.Price.Value, request.IdempotencyKey, cancellationToken);
    if (!purchased)
        return (IResult)Results.Conflict(new { error = "Insufficient Gems or conflicting purchase request." });

    var wallet = await gems.GetAsync(provider, playerId, cancellationToken);

    return (IResult)Results.Ok(new
    {
        success = true, itemKey = request.ItemKey, quantity = item.Quantity,
        balance = wallet.Balance
    });
});

app.MapPost("/economy/v3/shop/sell", async (
    HttpContext context, VkShopSellRequest request, PlayerTokenService tokens,
    IConfiguration configuration, GemWalletRepository gems, CancellationToken cancellationToken) =>
{
    context.Response.Headers["Cache-Control"] = "no-store";
    var authorization = context.Request.Headers.Authorization.ToString();
    if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        !tokens.TryValidate(authorization["Bearer ".Length..].Trim(), out var principal) ||
        !tokens.TryReadIdentity(principal, out var provider, out var playerId))
        return (IResult)Results.Unauthorized();
    if (provider != PlayerProviders.Vk) return (IResult)Results.NotFound();

    var refundGems = request.ItemKey switch
    {
        "joker" => configuration.GetValue<long?>("Economy:VkShop:JokerPriceGems"),
        "shield" => configuration.GetValue<long?>("Economy:VkShop:ShieldPriceGems"),
        _ => null
    };
    if (refundGems is not (> 0 and <= 1_000_000) ||
        string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 110)
        return (IResult)Results.BadRequest(new { error = "Invalid or unavailable shop item." });

    var sold = await gems.SellAsync(provider, playerId, request.ItemKey!, 1,
        refundGems.Value, request.IdempotencyKey, cancellationToken);
    if (!sold)
        return (IResult)Results.Conflict(new { error = "Insufficient inventory or conflicting sell request." });

    var wallet = await gems.GetAsync(provider, playerId, cancellationToken);
    return (IResult)Results.Ok(new
    {
        success = true, itemKey = request.ItemKey, quantity = 1,
        balance = wallet.Balance
    });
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
        !tokens.TryReadIdentity(principal, out var provider, out var playerId))
        return (IResult)Results.Unauthorized();

    var date = request.Query["date"].ToString();
    var language = request.Query["language"].ToString();
    var limit = int.TryParse(request.Query["limit"], out var requested) ? requested : 10;
    var entries = await daily.GetLeaderboardAsync(provider, date, language, limit, cancellationToken);
    var position = await daily.GetPlayerPositionAsync(provider, playerId, date, language, cancellationToken);
    var player = position is { } own
        ? new
        {
            own.Entry.PlayerId,
            own.Entry.Name,
            own.Entry.AvatarUrl,
            own.Entry.Score,
            own.Entry.Language,
            own.Entry.Date,
            own.Rank
        }
        : null;
    return (IResult)Results.Ok(new { Entries = entries, Player = player });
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

public sealed record GuestAuthRequest(string? Name);
public sealed record VkAuthRequest(string? AccessToken);
public sealed record VkLaunchAuthRequest(string? LaunchParams, string? Name, string? AvatarUrl);
public sealed record YandexAuthRequest(string? AccessToken);
public sealed record RefreshAuthRequest(string? Provider, string? RefreshToken);
public sealed record SpendItemRequest(string? ItemKey, int Quantity, string? IdempotencyKey);
public sealed record VkShopPurchaseRequest(string? ItemKey, string? IdempotencyKey);
public sealed record VkShopSellRequest(string? ItemKey, string? IdempotencyKey);
public sealed record RewardedAdClaimRequest(string? AdEventId);
public sealed record AvatarUpdateRequest(string? AvatarUrl);

/// <summary>For the integration tests (WebApplicationFactory).</summary>
public partial class Program;
