using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using WordFall.Server;
using WordFall.Server.Auth;
using WordFall.Server.Persistence;

namespace WordFall.Server.Tests;

/// <summary>Two authenticated players over real WebSockets, against the server in memory.</summary>
public sealed class MultiplayerTests : IAsyncLifetime
{
    private const uint Seed = 987654321;
    private readonly string dataPath = Directory.CreateTempSubdirectory("wordfall-").FullName;
    private readonly CapturingLoggerProvider logProvider = new();
    private readonly WebApplicationFactory<Program> factory;
    private readonly int[] seqs;
    private readonly string word;

    public MultiplayerTests()
    {
        var tiles = MatchStateTests.TilesOf(Seed, "en", MatchStateTests.IsLetter).Take(3).ToList();
        seqs = tiles.Select(t => t.Seq).ToArray();
        word = string.Concat(tiles.Select(t => t.Spec.Letter)).ToLowerInvariant();
        File.WriteAllText(Path.Combine(dataPath, "words_en.txt"), word + "\n");
        File.WriteAllText(Path.Combine(dataPath, "words_ru.txt"), "слово\n");
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureLogging(logging =>
            {
                logging.SetMinimumLevel(LogLevel.Debug);
                logging.AddProvider(logProvider);
            });
            builder.UseSetting("Multiplayer:DataPath", dataPath);
            builder.UseSetting("Multiplayer:Seed", Seed.ToString());
            builder.UseSetting("Multiplayer:RatingPath", Path.Combine(dataPath, "ratings.json"));
            builder.UseSetting("Authentication:Jwt:Issuer", "wordfall-tests");
            builder.UseSetting("Authentication:Jwt:Audience", "wordfall-tests-client");
            builder.UseSetting("Authentication:Jwt:SigningKey", "a-test-signing-key-with-at-least-32-bytes");
            builder.UseSetting("Authentication:Jwt:AccessTokenMinutes", "15");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IProviderRatingRepository>();
                services.AddSingleton<IProviderRatingRepository, InMemoryProviderRatingRepository>();
            });
        });
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await factory.DisposeAsync();
        for (var attempt = 0; ; attempt++)
        {
            try { Directory.Delete(dataPath, true); return; }
            catch (IOException) when (attempt < 4) { await Task.Delay(50 * (attempt + 1)); }
        }
    }

    private string Token(string provider, string name, string playerId) =>
        factory.Services.GetRequiredService<PlayerTokenService>()
            .Issue(provider, playerId, name).AccessToken;

    private async Task<WebSocket> Connect(string provider = "guest", string name = "Player", string? playerId = null)
    {
        var client = factory.Server.CreateWebSocketClient();
        var socket = await client.ConnectAsync(new Uri(factory.Server.BaseAddress, "ws"), CancellationToken.None);
        var id = playerId ?? Guid.NewGuid().ToString("N");
        await Send(socket, new { type = "auth", accessToken = Token(provider, name, id) });
        return socket;
    }

    private static Task Send(WebSocket socket, object message) =>
        socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, Json.Options),
            WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<JsonElement> Receive(WebSocket socket)
    {
        var buffer = new byte[8192];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await socket.ReceiveAsync(buffer, timeout.Token);
        return JsonDocument.Parse(Encoding.UTF8.GetString(buffer, 0, result.Count)).RootElement;
    }

    private static async Task<JsonElement> Expect(WebSocket socket, string type)
    {
        var message = await Receive(socket);
        Assert.Equal(type, message.GetProperty("type").GetString());
        return message;
    }

    [Fact]
    public async Task MatchCountReturnsToZeroWhenBothPlayersDisconnectDuringRatingPersistence()
    {
        var ratings = Assert.IsType<InMemoryProviderRatingRepository>(
            factory.Services.GetRequiredService<IProviderRatingRepository>());
        ratings.MatchPersistenceDelay = TimeSpan.FromMilliseconds(500);

        using var alice = await Connect("guest", "Alice");
        using var bob = await Connect("guest", "Bob");
        await Send(alice, new { type = "quick", lang = "en" });
        await Expect(alice, "waiting");
        await Send(bob, new { type = "quick", lang = "en" });
        await Expect(alice, "start");
        await Expect(bob, "start");

        using var client = factory.CreateClient();
        async Task<int> ReadMatchCountAsync()
        {
            using var response = await client.GetAsync("/healthz");
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.GetProperty("matches").GetInt32();
        }

        Assert.Equal(1, await ReadMatchCountAsync());

        await Task.WhenAll(
            alice.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None),
            bob.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None));

        var deadline = DateTime.UtcNow.AddSeconds(5);
        var matchCount = await ReadMatchCountAsync();
        while (matchCount != 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25);
            matchCount = await ReadMatchCountAsync();
        }

        Assert.Equal(0, matchCount);
    }

    [Fact]
    public async Task ClosedOutboxDuringMatchCompletionIsNotReportedAsQueueOverflow()
    {
        var ratings = Assert.IsType<InMemoryProviderRatingRepository>(
            factory.Services.GetRequiredService<IProviderRatingRepository>());
        ratings.MatchPersistenceDelay = TimeSpan.FromMilliseconds(500);

        using var alice = await Connect("guest", "Alice");
        using var bob = await Connect("guest", "Bob");
        await Send(alice, new { type = "quick", lang = "en" });
        await Expect(alice, "waiting");
        await Send(bob, new { type = "quick", lang = "en" });
        await Expect(alice, "start");
        await Expect(bob, "start");

        await Task.WhenAll(
            alice.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None),
            bob.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None));

        using var client = factory.CreateClient();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        var matchCount = -1;
        while (matchCount != 0 && DateTime.UtcNow < deadline)
        {
            using var response = await client.GetAsync("/healthz");
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            matchCount = document.RootElement.GetProperty("matches").GetInt32();
            if (matchCount != 0) await Task.Delay(25);
        }

        Assert.Equal(0, matchCount);
        Assert.Contains(logProvider.Messages, message =>
            message.Contains("session outbox is closed", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(logProvider.Messages, message =>
            message.Contains("outbound queue is full", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task QuickMatchPlaysARoundAndPersistsProviderRating()
    {
        const string aliceId = "11111111111141118111111111111111";
        using var alice = await Connect("guest", "Alice", aliceId);
        using var bob = await Connect("guest", "Bob", "22222222222242228222222222222222");
        await Send(alice, new { type = "quick", lang = "en" });
        await Expect(alice, "waiting");
        await Send(bob, new { type = "quick", lang = "en" });

        var aliceStart = await Expect(alice, "start");
        var bobStart = await Expect(bob, "start");
        Assert.Equal("Bob", aliceStart.GetProperty("opponent").GetString());
        Assert.Equal("Alice", bobStart.GetProperty("opponent").GetString());
        Assert.Equal(Seed, aliceStart.GetProperty("seed").GetUInt32());
        Assert.Equal(100_000, aliceStart.GetProperty("durationMs").GetInt32());
        Assert.Equal(5, aliceStart.GetProperty("stars").GetInt32());
        Assert.Equal(100_000, bobStart.GetProperty("durationMs").GetInt32());

        await Send(alice, new { type = "pick", tiles = seqs.Take(2) });
        var picks = await Expect(bob, "pick");
        Assert.Equal(seqs.Take(2), picks.GetProperty("tiles").EnumerateArray().Select(e => e.GetInt32()));

        await Send(alice, new { type = "word", id = 7, tiles = seqs, word });
        var mine = await Expect(alice, "claimed");
        Assert.Equal("you", mine.GetProperty("by").GetString());
        Assert.Equal(7, mine.GetProperty("id").GetInt32());
        var points = mine.GetProperty("points").GetInt32();
        Assert.True(points >= 300);
        Assert.Equal(points, mine.GetProperty("you").GetInt32());
        var theirs = await Expect(bob, "claimed");
        Assert.Equal("opponent", theirs.GetProperty("by").GetString());
        Assert.False(theirs.TryGetProperty("id", out _));
        Assert.Equal(points, theirs.GetProperty("opponent").GetInt32());

        await bob.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        var end = await Expect(alice, "end");
        Assert.Equal("left", end.GetProperty("reason").GetString());
        Assert.Equal(points, end.GetProperty("you").GetInt32());
        Assert.Equal(1516, end.GetProperty("rating").GetInt32());
        Assert.Equal(16, end.GetProperty("ratingChange").GetInt32());

        var token = Token("guest", "Alice", aliceId);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/leaderboard?language=en");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        var response = await factory.CreateClient().SendAsync(request);
        Assert.True(response.IsSuccessStatusCode);
        using var leaderboard = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = leaderboard.RootElement;
        var aliceEntry = root.GetProperty("entries").EnumerateArray()
            .Single(entry => entry.GetProperty("name").GetString() == "Alice");
        Assert.Equal(1516, aliceEntry.GetProperty("rating").GetInt32());
        Assert.True(aliceEntry.GetProperty("isYou").GetBoolean());
        Assert.Equal(1, root.GetProperty("player").GetProperty("rank").GetInt32());
    }

    [Fact]
    public async Task QuickMatchKeepsSearchingWhenTwoSessionsBelongToSamePlayer()
    {
        const string playerId = "11111111111141118111111111111111";
        using var firstSession = await Connect("guest", "Player", playerId);
        using var secondSession = await Connect("guest", "Player", playerId);
        using var opponent = await Connect("guest", "Opponent");

        await Send(firstSession, new { type = "quick", lang = "en" });
        await Expect(firstSession, "waiting");
        await Send(secondSession, new { type = "quick", lang = "en" });
        await Expect(secondSession, "waiting");

        await Send(opponent, new { type = "quick", lang = "en" });
        Assert.Equal("Opponent", (await Expect(secondSession, "start")).GetProperty("opponent").GetString());
        Assert.Equal("Player", (await Expect(opponent, "start")).GetProperty("opponent").GetString());
    }

    [Fact]
    public async Task OneAccountCanOnlyWaitInOneQueueAcrossLanguages()
    {
        const string playerId = "11111111111141118111111111111111";
        using var oldSession = await Connect("guest", "Player", playerId);
        using var currentSession = await Connect("guest", "Player", playerId);
        using var englishOpponent = await Connect("guest", "English opponent");
        using var russianOpponent = await Connect("guest", "Russian opponent");

        await Send(oldSession, new { type = "quick", lang = "en" });
        await Expect(oldSession, "waiting");

        await Send(currentSession, new { type = "quick", lang = "ru" });
        await Expect(currentSession, "waiting");

        // The newer session replaces the old pending presence in the other language.
        await Send(englishOpponent, new { type = "quick", lang = "en" });
        await Expect(englishOpponent, "waiting");

        await Send(russianOpponent, new { type = "quick", lang = "ru" });
        Assert.Equal("Russian opponent",
            (await Expect(currentSession, "start")).GetProperty("opponent").GetString());
        Assert.Equal("Player",
            (await Expect(russianOpponent, "start")).GetProperty("opponent").GetString());
    }

    [Fact]
    public async Task AccountAlreadyInMatchCannotStartAnotherMatchThroughAnotherSession()
    {
        const string playerId = "11111111111141118111111111111111";
        using var player = await Connect("guest", "Player", playerId);
        using var opponent = await Connect("guest", "Opponent");
        using var duplicateSession = await Connect("guest", "Player", playerId);
        using var challenger = await Connect("guest", "Challenger");

        await Send(player, new { type = "quick", lang = "en" });
        await Expect(player, "waiting");
        await Send(opponent, new { type = "quick", lang = "en" });
        await Expect(player, "start");
        await Expect(opponent, "start");

        await Send(duplicateSession, new { type = "quick", lang = "ru" });
        Assert.Equal("alreadyInMatch",
            (await Expect(duplicateSession, "error")).GetProperty("reason").GetString());

        await opponent.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        await Expect(player, "end");

        using var client = factory.CreateClient();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        var matchCount = -1;
        while (matchCount != 0 && DateTime.UtcNow < deadline)
        {
            using var response = await client.GetAsync("/healthz");
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            matchCount = document.RootElement.GetProperty("matches").GetInt32();
            if (matchCount != 0) await Task.Delay(25);
        }
        Assert.Equal(0, matchCount);

        // Once the first match has completed, the same account can queue again.
        await Send(duplicateSession, new { type = "quick", lang = "ru" });
        await Expect(duplicateSession, "waiting");
        await Send(challenger, new { type = "quick", lang = "ru" });
        await Expect(duplicateSession, "start");
        await Expect(challenger, "start");
    }

    [Fact]
    public async Task NewSessionReplacesSameAccountPrivateRoomPresence()
    {
        const string playerId = "11111111111141118111111111111111";
        using var oldHostSession = await Connect("guest", "Host", playerId);
        using var currentSession = await Connect("guest", "Host", playerId);
        using var friend = await Connect("guest", "Friend");

        await Send(oldHostSession, new { type = "create", lang = "en" });
        var code = (await Expect(oldHostSession, "room")).GetProperty("code").GetString()!;

        await Send(currentSession, new { type = "quick", lang = "ru" });
        await Expect(currentSession, "waiting");

        await Send(friend, new { type = "join", code, lang = "en" });
        Assert.Equal("noRoom", (await Expect(friend, "error")).GetProperty("reason").GetString());
    }

    [Fact]
    public async Task PrivateRoomRejectsAnotherSessionOfTheSamePlayer()
    {
        const string playerId = "11111111111141118111111111111111";
        using var host = await Connect("guest", "Host", playerId);
        using var samePlayer = await Connect("guest", "Host", playerId);
        using var friend = await Connect("guest", "Friend");

        await Send(host, new { type = "create", lang = "en" });
        var code = (await Expect(host, "room")).GetProperty("code").GetString()!;
        await Send(samePlayer, new { type = "join", code, lang = "en" });
        Assert.Equal("selfMatch", (await Expect(samePlayer, "error")).GetProperty("reason").GetString());

        await Send(friend, new { type = "join", code, lang = "en" });
        Assert.Equal("Friend", (await Expect(host, "start")).GetProperty("opponent").GetString());
        Assert.Equal("Host", (await Expect(friend, "start")).GetProperty("opponent").GetString());
    }

    [Fact]
    public async Task QuickMatchQueuesAreSeparatedByProviderAndLanguage()
    {
        using var guestOne = await Connect("guest", "Guest one");
        using var vkOne = await Connect("vk", "VK one");
        using var guestTwo = await Connect("guest", "Guest two");
        using var vkTwo = await Connect("vk", "VK two");

        await Send(guestOne, new { type = "quick", lang = "en" });
        await Expect(guestOne, "waiting");
        await Send(vkOne, new { type = "quick", lang = "en" });
        await Expect(vkOne, "waiting");

        await Send(guestTwo, new { type = "quick", lang = "en" });
        Assert.Equal("Guest two", (await Expect(guestOne, "start")).GetProperty("opponent").GetString());
        Assert.Equal("Guest one", (await Expect(guestTwo, "start")).GetProperty("opponent").GetString());

        await Send(vkTwo, new { type = "quick", lang = "en" });
        Assert.Equal("VK two", (await Expect(vkOne, "start")).GetProperty("opponent").GetString());
        Assert.Equal("VK one", (await Expect(vkTwo, "start")).GetProperty("opponent").GetString());
    }

    [Fact]
    public async Task PrivateRoomRejectsAnotherProvider()
    {
        using var host = await Connect("guest", "Guest host");
        using var otherProvider = await Connect("vk", "VK visitor");
        await Send(host, new { type = "create", lang = "en" });
        var code = (await Expect(host, "room")).GetProperty("code").GetString()!;
        await Send(otherProvider, new { type = "join", code, lang = "en" });
        Assert.Equal("provider", (await Expect(otherProvider, "error")).GetProperty("reason").GetString());
        await Send(host, new { type = "quick", lang = "en" });
        await Expect(host, "waiting");
    }

    [Fact]
    public async Task FriendsMeetInAPrivateRoom()
    {
        using var host = await Connect("guest", "Host");
        using var guest = await Connect("guest", "Guest");
        await Send(host, new { type = "create", lang = "en" });
        var code = (await Expect(host, "room")).GetProperty("code").GetString()!;
        Assert.Matches("^[A-HJKMNP-Z]{4}$", code);

        await Send(guest, new { type = "join", code = "ZZZZ" == code ? "YYYY" : "ZZZZ", lang = "en" });
        Assert.Equal("noRoom", (await Expect(guest, "error")).GetProperty("reason").GetString());

        await Send(guest, new { type = "join", code = code.ToLowerInvariant(), lang = "ru" });
        Assert.Equal("language", (await Expect(guest, "error")).GetProperty("reason").GetString());

        await Send(guest, new { type = "join", code, lang = "en" });
        Assert.Equal("Guest", (await Expect(host, "start")).GetProperty("opponent").GetString());
        Assert.Equal("Host", (await Expect(guest, "start")).GetProperty("opponent").GetString());
    }

    [Fact]
    public async Task RefusesUnsupportedLanguages()
    {
        using var player = await Connect();
        await Send(player, new { type = "quick", lang = "de" });
        Assert.Equal("badRequest", (await Expect(player, "error")).GetProperty("reason").GetString());
        await Send(player, new { nonsense = true });
        await Expect(player, "error");
    }

    [Fact]
    public async Task RejectsConnectionWithoutJwtHandshake()
    {
        var client = factory.Server.CreateWebSocketClient();
        using var socket = await client.ConnectAsync(new Uri(factory.Server.BaseAddress, "ws"), CancellationToken.None);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
    }

    [Fact]
    public async Task MatchIdentityComesFromJwtNotClientMessageFields()
    {
        using var trusted = await Connect("guest", "Trusted Alice", "aaaaaaaaaaaa4aaa8aaaaaaaaaaaaaaa");
        using var bob = await Connect("guest", "Bob", "bbbbbbbbbbbb4bbb8bbbbbbbbbbbbbbb");

        await Send(trusted, new {
            type = "quick", lang = "en", name = "Impostor",
            playerId = "cccccccccccc4ccc8ccccccccccccccc", provider = "vk"
        });
        await Expect(trusted, "waiting");
        await Send(bob, new { type = "quick", lang = "en", name = "Fake Bob", playerId = "not-bob" });

        Assert.Equal("Bob", (await Expect(trusted, "start")).GetProperty("opponent").GetString());
        Assert.Equal("Trusted Alice", (await Expect(bob, "start")).GetProperty("opponent").GetString());
    }

    [Fact]
    public async Task UnauthenticatedWebSocketIsClosedAfterHandshakeTimeout()
    {
        var client = factory.Server.CreateWebSocketClient();
        using var socket = await client.ConnectAsync(new Uri(factory.Server.BaseAddress, "ws"), CancellationToken.None);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buffer = new byte[8192];
        while (true)
        {
            var received = await socket.ReceiveAsync(buffer, timeout.Token);
            if (received.MessageType != WebSocketMessageType.Close) continue;
            Assert.Equal(WebSocketCloseStatus.PolicyViolation, socket.CloseStatus);
            break;
        }
    }

    [Fact]
    public async Task InvalidJwtIsClosedBeforePlayerCanEnterLobby()
    {
        var client = factory.Server.CreateWebSocketClient();
        using var socket = await client.ConnectAsync(new Uri(factory.Server.BaseAddress, "ws"), CancellationToken.None);
        await Send(socket, new { type = "auth", accessToken = "not.a.valid.jwt" });

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var buffer = new byte[8192];
        while (true)
        {
            var received = await socket.ReceiveAsync(buffer, timeout.Token);
            if (received.MessageType != WebSocketMessageType.Close) continue;
            Assert.Equal(WebSocketCloseStatus.PolicyViolation, socket.CloseStatus);
            break;
        }
    }

    [Fact]
    public async Task HealthCheckAnswers()
    {
        var response = await factory.CreateClient().GetAsync("/healthz");
        Assert.True(response.IsSuccessStatusCode);
    }
}

internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<string> messages = new();

    public IReadOnlyCollection<string> Messages => messages.ToArray();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(messages);

    public void Dispose() { }

    private sealed class CapturingLogger(ConcurrentQueue<string> messages) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Debug;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) messages.Enqueue(formatter(state, exception));
        }
    }
}

internal sealed class InMemoryProviderRatingRepository : IProviderRatingRepository
{
    private readonly object gate = new();
    private readonly Dictionary<(string Provider, string Language, string Player), RatingEntry> ratings = [];
    private readonly HashSet<(string Provider, string Match)> matches = [];

    public TimeSpan MatchPersistenceDelay { get; set; }

    public async Task<RatingUpdate> RecordMatchAsync(
        string provider, string language, string matchId, string firstId, string firstName,
        string secondId, string secondName, int winnerSeat, CancellationToken cancellationToken = default)
    {
        if (MatchPersistenceDelay > TimeSpan.Zero)
            await Task.Delay(MatchPersistenceDelay, cancellationToken);

        lock (gate)
        {
            var first = Get(provider, language, firstId, firstName);
            var second = Get(provider, language, secondId, secondName);
            if (!matches.Add((provider, matchId)))
                return new RatingUpdate(first, 0, second, 0);

            var delta = winnerSeat is 0 or 1
                ? (int)Math.Round(32 * ((winnerSeat == 0 ? 1d : 0d) -
                    1d / (1d + Math.Pow(10d, (second.Rating - first.Rating) / 400d))),
                    MidpointRounding.AwayFromZero)
                : 0;
            first = first with {
                Rating = first.Rating + delta,
                Wins = first.Wins + (winnerSeat == 0 ? 1 : 0),
                Losses = first.Losses + (winnerSeat == 1 ? 1 : 0),
                Draws = first.Draws + (winnerSeat == -1 ? 1 : 0)
            };
            second = second with {
                Rating = second.Rating - delta,
                Wins = second.Wins + (winnerSeat == 1 ? 1 : 0),
                Losses = second.Losses + (winnerSeat == 0 ? 1 : 0),
                Draws = second.Draws + (winnerSeat == -1 ? 1 : 0)
            };
            ratings[(provider, language, firstId)] = first;
            ratings[(provider, language, secondId)] = second;
            return new RatingUpdate(first, delta, second, -delta);
        }
    }

    public Task<IReadOnlyList<RatingEntry>> GetLeaderboardAsync(
        string provider, string language, int limit = 50, CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            IReadOnlyList<RatingEntry> result = ratings
                .Where(x => x.Key.Provider == provider && x.Key.Language == language)
                .Select(x => x.Value)
                .OrderByDescending(x => x.Rating).ThenByDescending(x => x.Wins)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Take(Math.Clamp(limit, 1, 100)).ToArray();
            return Task.FromResult(result);
        }
    }

    public async Task<(RatingEntry Entry, int Rank)?> GetLeaderboardPositionAsync(
        string provider, string language, string playerId, CancellationToken cancellationToken = default)
    {
        var entries = await GetLeaderboardAsync(provider, language, 100_000, cancellationToken);
        var index = entries.ToList().FindIndex(x => x.PlayerId == playerId);
        return index < 0 ? null : (entries[index], index + 1);
    }

    private RatingEntry Get(string provider, string language, string playerId, string name)
    {
        var key = (provider, language, playerId);
        if (!ratings.TryGetValue(key, out var value))
            ratings[key] = value = new RatingEntry(playerId, name, 1500, 0, 0, 0);
        return value;
    }
}
