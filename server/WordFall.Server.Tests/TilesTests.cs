using System.Text.Json;
using WordFall.Server;

namespace WordFall.Server.Tests;

public class TilesTests
{
    private sealed record Case(string Lang, uint Seed, int Index, string Kind, string Letter, double X, string[] Changed);

    private static Case[] Fixture() =>
        JsonSerializer.Deserialize<Case[]>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "tiles.json")),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    [Fact]
    public void MatchesTheGamesTiles()
    {
        var cases = Fixture();
        Assert.NotEmpty(cases);
        foreach (var c in cases.Where(c => c.Kind is not ("ghost" or "hat" or "joker")))
        {
            var spec = Tiles.Spec(c.Seed, c.Index, c.Lang);
            Assert.Equal(c.Kind, spec.Kind.ToString().ToLowerInvariant());
            Assert.Equal(c.Letter, spec.Letter);
            Assert.Equal(c.X, spec.X);
            // The letters magic hats turn it into, one change after another.
            for (var n = 0; n < c.Changed.Length; n++)
                Assert.Equal(c.Changed[n], Tiles.Letter(c.Seed, c.Index, c.Lang, n + 1));
        }
    }

    [Fact]
    public void DoesNotSpawnMagicHats()
    {
        for (uint seed = 0; seed < 100; seed++)
        {
            for (var index = 0; index < 1000; index++)
            {
                Assert.NotEqual(TileKind.Hat, Tiles.Spec(seed, index, "en").Kind);
                Assert.NotEqual(TileKind.Hat, Tiles.Spec(seed, index, "ru").Kind);
            }
        }
    }

    [Fact]
    public void NeverSpawnsFieldJokers()
    {
        for (uint seed = 0; seed < 100; seed++)
        for (var index = 0; index < 1000; index++)
            Assert.NotEqual(TileKind.Joker, Tiles.Spec(seed, index, "en").Kind);
    }

    [Fact]
    public void Mulberry32GivesNumbersInTheUnitInterval()
    {
        var random = new Mulberry32(42);
        for (var i = 0; i < 1000; i++)
        {
            var n = random.Next();
            Assert.InRange(n, 0, 0.9999999999);
        }
    }
}
