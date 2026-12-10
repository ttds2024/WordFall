using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using WordFall.Server;

namespace WordFall.Server.Tests;

/// <summary>Two players over real WebSockets, against the server in memory.</summary>
public sealed class MultiplayerTests : IAsyncLifetime
{
    private const uint Seed = 987654321;
    private readonly string dataPath = Directory.CreateTempSubdirectory("wordfall-").FullName;
    private readonly WebApplicationFactory<Program> factory;
    private readonly int[] seqs;
    private readonly string word;

    public MultiplayerTests()
    {
        // A word list holding just the word the round's first three letters spell.
        var tiles = MatchStateTests.TilesOf(Seed, "en", MatchStateTests.IsLetter).Take(3).ToList();
        seqs = tiles.Select(t => t.Seq).ToArray();
        word = string.Concat(tiles.Select(t => t.Spec.Letter)).ToLowerInvariant();
        File.WriteAllText(Path.Combine(dataPath, "words_en.txt"), word + "\n");
        File.WriteAllText(Path.Combine(dataPath, "words_ru.txt"), "слово\n");
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Multiplayer:DataPath", dataPath);
            builder.UseSetting("Multiplayer:Seed", Seed.ToString());
            builder.UseSetting("Multiplayer:RatingPath", Path.Combine(dataPath, "ratings.json"));
        });
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await factory.DisposeAsync();

        // The host may finish a final file operation as it shuts down.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(dataPath, true);
                return;
            }
            catch (IOException) when (attempt < 4)
            {
                await Task.Delay(50 * (attempt + 1));
            }
        }
    }

    private async Task<WebSocket> Connect()
    {
        var client = factory.Server.CreateWebSocketClient();
        return await client.ConnectAsync(new Uri(factory.Server.BaseAddress, "ws"), CancellationToken.None);
    }

    private static Task Send(WebSocket socket, object message) =>
        socket.SendAsync(
            JsonSerializer.SerializeToUtf8Bytes(message, Json.Options),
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
    public async Task QuickMatchPlaysARound()
    {
        using var alice = await Connect();
        using var bob = await Connect();
        await Send(alice, new { type = "quick", lang = "en", name = "Alice", playerId = "11111111-1111-4111-8111-111111111111" });
        await Expect(alice, "waiting");
        await Send(bob, new { type = "quick", lang = "en", name = "Bob", playerId = "22222222-2222-4222-8222-222222222222" });

        var aliceStart = await Expect(alice, "start");
        var bobStart = await Expect(bob, "start");
        Assert.Equal("Bob", aliceStart.GetProperty("opponent").GetString());
        Assert.Equal("Alice", bobStart.GetProperty("opponent").GetString());
        Assert.Equal(Seed, aliceStart.GetProperty("seed").GetUInt32());
        Assert.Equal(180_000, aliceStart.GetProperty("durationMs").GetInt32());
        Assert.Equal(5, aliceStart.GetProperty("stars").GetInt32());
        Assert.Equal(180_000, bobStart.GetProperty("durationMs").GetInt32());

        // Alice's picks show up for Bob.
        await Send(alice, new { type = "pick", tiles = seqs.Take(2) });
        var picks = await Expect(bob, "pick");
        Assert.Equal(seqs.Take(2), picks.GetProperty("tiles").EnumerateArray().Select(e => e.GetInt32()));

        // Alice claims the word; both hear about it.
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

        // Bob is too late.
        await Send(bob, new { type = "word", id = 1, tiles = seqs, word });
        var rejected = await Expect(bob, "rejected");
        Assert.Equal("taken", rejected.GetProperty("reason").GetString());

        // Bob leaves: Alice wins.
        await bob.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        var end = await Expect(alice, "end");
        Assert.Equal("left", end.GetProperty("reason").GetString());
        Assert.Equal(points, end.GetProperty("you").GetInt32());
        Assert.Equal(1516, end.GetProperty("rating").GetInt32());
        Assert.Equal(16, end.GetProperty("ratingChange").GetInt32());

        var leaderboardResponse = await factory.CreateClient().GetAsync(
            "/leaderboard?language=en&playerId=11111111-1111-4111-8111-111111111111");
        Assert.True(leaderboardResponse.IsSuccessStatusCode);
        using var leaderboard = JsonDocument.Parse(await leaderboardResponse.Content.ReadAsStringAsync());
        var leaderboardRoot = leaderboard.RootElement;
        var aliceEntry = leaderboardRoot.GetProperty("entries").EnumerateArray()
            .Single(entry => entry.GetProperty("name").GetString() == "Alice");
        Assert.Equal(1516, aliceEntry.GetProperty("rating").GetInt32());
        Assert.True(aliceEntry.GetProperty("isYou").GetBoolean());
        var ownPosition = leaderboardRoot.GetProperty("player");
        Assert.Equal("Alice", ownPosition.GetProperty("name").GetString());
        Assert.Equal(1, ownPosition.GetProperty("rank").GetInt32());
    }

    [Fact]
    public async Task QuickMatchQueuesAreSeparatedByGameLanguage()
    {
        using var englishOne = await Connect();
        using var russianOne = await Connect();
        using var englishTwo = await Connect();
        using var russianTwo = await Connect();

        await Send(englishOne, new { type = "quick", lang = "en", name = "English one" });
        await Expect(englishOne, "waiting");
        await Send(russianOne, new { type = "quick", lang = "ru", name = "Russian one" });
        await Expect(russianOne, "waiting");

        await Send(englishTwo, new { type = "quick", lang = "en", name = "English two" });
        var englishStartOne = await Expect(englishOne, "start");
        var englishStartTwo = await Expect(englishTwo, "start");
        Assert.Equal("en", englishStartOne.GetProperty("lang").GetString());
        Assert.Equal("en", englishStartTwo.GetProperty("lang").GetString());

        await Send(russianTwo, new { type = "quick", lang = "ru", name = "Russian two" });
        var russianStartOne = await Expect(russianOne, "start");
        var russianStartTwo = await Expect(russianTwo, "start");
        Assert.Equal("ru", russianStartOne.GetProperty("lang").GetString());
        Assert.Equal("ru", russianStartTwo.GetProperty("lang").GetString());
    }

    [Fact]
    public async Task FriendsMeetInAPrivateRoom()
    {
        using var host = await Connect();
        using var guest = await Connect();
        await Send(host, new { type = "create", lang = "en", name = "Host" });
        var code = (await Expect(host, "room")).GetProperty("code").GetString()!;
        Assert.Matches("^[A-HJKMNP-Z]{4}$", code);

        await Send(guest, new { type = "join", code = "ZZZZ" == code ? "YYYY" : "ZZZZ", lang = "en", name = "Guest" });
        Assert.Equal("noRoom", (await Expect(guest, "error")).GetProperty("reason").GetString());

        await Send(guest, new { type = "join", code = code.ToLowerInvariant(), lang = "ru", name = "Guest" });
        Assert.Equal("language", (await Expect(guest, "error")).GetProperty("reason").GetString());

        await Send(guest, new { type = "join", code, lang = "en", name = "Guest" });
        Assert.Equal("Guest", (await Expect(host, "start")).GetProperty("opponent").GetString());
        Assert.Equal("Host", (await Expect(guest, "start")).GetProperty("opponent").GetString());
    }

    [Fact]
    public async Task RefusesUnsupportedLanguages()
    {
        using var player = await Connect();
        await Send(player, new { type = "quick", lang = "de", name = "P" });
        Assert.Equal("badRequest", (await Expect(player, "error")).GetProperty("reason").GetString());
        await Send(player, new { nonsense = true });
        await Expect(player, "error");
    }

    [Fact]
    public async Task HealthCheckAnswers()
    {
        var response = await factory.CreateClient().GetAsync("/healthz");
        Assert.True(response.IsSuccessStatusCode);
    }
}
