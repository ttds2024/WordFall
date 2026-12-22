using BenchmarkDotNet.Attributes;
using WordFall.Server;

namespace WordFall.Server.Benchmarks;

[MemoryDiagnoser]
public class MatchStateClaimWordBenchmarks
{
    private const uint Seed = 0x5EED_2026;

    private WordList _words = null!;
    private int?[] _tiles = [];
    private string _word = "";
    private string _mismatchedWord = "";
    private double _elapsedMs;

    [GlobalSetup]
    public void Setup()
    {
        var letters = new List<(int Index, string Letter)>(3);
        for (var index = 0; letters.Count < 3; index++)
        {
            var spec = Tiles.Spec(Seed, index, "en");
            if (spec.Kind is TileKind.Pumpkin or TileKind.Double or TileKind.Golden or TileKind.Ghost)
                letters.Add((index, spec.Letter));
        }

        _tiles = letters.Select(item => (int?)item.Index).ToArray();
        _word = string.Concat(letters.Select(item => item.Letter)).ToLowerInvariant();
        _mismatchedWord = _word[..^1] + (_word[^1] == 'a' ? 'b' : 'a');
        _words = new WordList(new[] { _word });
        _elapsedMs = (letters[^1].Index + 1) * (double)MatchState.SpawnIntervalMs;
    }

    [Benchmark(Baseline = true)]
    public WordResult CreateStateAndClaimValidWord()
    {
        var state = new MatchState(Seed, "en", _words);
        return state.ClaimWord(0, _tiles, _word, _elapsedMs);
    }

    [Benchmark]
    public WordResult CreateStateAndRejectMismatchedWord()
    {
        var state = new MatchState(Seed, "en", _words);
        return state.ClaimWord(0, _tiles, _mismatchedWord, _elapsedMs);
    }
}
