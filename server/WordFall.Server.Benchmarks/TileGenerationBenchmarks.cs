using BenchmarkDotNet.Attributes;
using WordFall.Server;

namespace WordFall.Server.Benchmarks;

[MemoryDiagnoser]
public class TileGenerationBenchmarks
{
    private const uint Seed = 0x5EED_2026;

    [Params("en", "ru")]
    public string Language { get; set; } = "en";

    [Benchmark(Baseline = true)]
    public TileSpec GenerateTile() => Tiles.Spec(Seed, 128, Language);

    [Benchmark]
    public string GenerateLetterWithoutHatChanges() => Tiles.Letter(Seed, 128, Language, 0);

    [Benchmark]
    public string GenerateLetterAfterThreeHatChanges() => Tiles.Letter(Seed, 128, Language, 3);
}

[MemoryDiagnoser]
public class TileBatchBenchmarks
{
    private const uint Seed = 0x5EED_2026;

    [Params(100, 1_000, 10_000)]
    public int TileCount { get; set; }

    [Params("en", "ru")]
    public string Language { get; set; } = "en";

    [Benchmark]
    public double GenerateTileBatch()
    {
        var checksum = 0.0;
        for (var index = 0; index < TileCount; index++)
        {
            var tile = Tiles.Spec(Seed, index, Language);
            checksum += tile.X + (int)tile.Kind * 0.001 + tile.Letter.Length;
        }

        return checksum;
    }
}
