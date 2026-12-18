using WordFall.Server;

namespace WordFall.Server.Tests;

public class MatchStateTests
{
    private const uint Seed = 123456789;

    [Fact]
    public void PvPRoundDurationIs100Seconds() => Assert.Equal(100_000, MatchState.RoundMs);
    /// <summary>Late enough in the round that the first 40 tiles have all fallen.</summary>
    private const double Late = 60_000;

    /// <summary>The first tiles of the round of this kind (letters only, or stars).</summary>
    internal static List<(int Seq, TileSpec Spec)> TilesOf(uint seed, string lang, Func<TileSpec, bool> keep, int max = 40) =>
        Enumerable.Range(0, max)
            .Select(seq => (seq, Tiles.Spec(seed, seq, lang)))
            .Where(t => keep(t.Item2))
            .ToList();

    internal static bool IsLetter(TileSpec spec) => spec.Kind is TileKind.Pumpkin or TileKind.Double or TileKind.Golden or TileKind.Ghost;

    /// <summary>Three letter tiles and the "word" they spell, which the test word list accepts.</summary>
    private static (int[] Seqs, string Word, int Multiplier) ThreeLetters(int skip = 0)
    {
        var tiles = TilesOf(Seed, "en", IsLetter).Skip(skip).Take(3).ToList();
        var word = string.Concat(tiles.Select(t => t.Spec.Letter)).ToLowerInvariant();
        return (
            tiles.Select(t => t.Seq).ToArray(),
            word,
            tiles.Any(t => t.Spec.Kind == TileKind.Golden) ? 2 : 1);
    }

    private static MatchState NewState(params string[] words) => new(Seed, "en", new WordList(words));

    private static int?[] AsClaim(IEnumerable<int> seqs) => seqs.Select(s => (int?)s).ToArray();

    [Fact]
    public void ScoresFirstWordOfLengthWithBonusAndTakesItsTiles()
    {
        var (seqs, word, multiplier) = ThreeLetters();
        var state = NewState(word);
        var result = state.ClaimWord(0, AsClaim(seqs), word, Late);
        Assert.Equal(Rejection.None, result.Rejection);
        var expected = 300 * multiplier + 300;
        Assert.Equal(300, result.BonusPoints);
        Assert.Equal(expected, result.Points);
        Assert.Equal(expected, state.Scores[0]);
        Assert.Equal(0, state.Scores[1]);

        // The other player is too late for the same tiles.
        Assert.Equal(Rejection.Taken, state.ClaimWord(1, AsClaim(seqs), word, Late).Rejection);
    }

    [Fact]
    public void SameWordCanBeScoredAgainWithOtherTilesWithoutRepeatingLengthBonus()
    {
        var first = ThreeLetters();
        var state = NewState(first.Word);
        var firstResult = state.ClaimWord(0, AsClaim(first.Seqs), first.Word, Late);
        Assert.Equal(Rejection.None, firstResult.Rejection);
        // The same word from a star and two other letters, if the round has them.
        var others = TilesOf(Seed, "en", IsLetter).Skip(3).ToList();
        var second = others.FirstOrDefault(t => t.Spec.Letter.ToLowerInvariant() == first.Word[1..2]);
        var third = others.FirstOrDefault(t => t.Seq != second.Seq && t.Spec.Letter.ToLowerInvariant() == first.Word[2..3]);
        if (second.Spec.Letter is null || third.Spec.Letter is null) return;
        var claim = new int?[] { null, second.Seq, third.Seq };
        var result = state.ClaimWord(0, claim, first.Word, Late);
        Assert.Equal(Rejection.None, result.Rejection);
        Assert.Equal(0, result.BonusPoints);
        var secondMultiplier =
            second.Spec.Kind == TileKind.Golden || third.Spec.Kind == TileKind.Golden ? 2 : 1;
        Assert.Equal(first.Word.Length * 100 * secondMultiplier, result.Points);
        Assert.Equal(firstResult.Points + first.Word.Length * 100 * secondMultiplier, state.Scores[0]);
    }

    [Fact]
    public void RefusesWordsThatDoNotFitTheTiles()
    {
        var (seqs, word, _) = ThreeLetters();
        var wrong = word[..2] + (word[2] == 'z' ? 'y' : 'z');
        var state = NewState(word, wrong);
        Assert.Equal(Rejection.Invalid, state.ClaimWord(0, AsClaim(seqs), wrong, Late).Rejection);
    }

    [Fact]
    public void RefusesWordsNotInTheList()
    {
        var (seqs, word, _) = ThreeLetters();
        var state = NewState();
        Assert.Equal(Rejection.Invalid, state.ClaimWord(0, AsClaim(seqs), word, Late).Rejection);
    }

    [Fact]
    public void RefusesTilesThatHaveNotFallenYet()
    {
        var (seqs, word, _) = ThreeLetters();
        var state = NewState(word);
        // At the very start only the first few tiles can exist.
        var late = TilesOf(Seed, "en", IsLetter, 200).Where(t => t.Seq > 100).Take(3).ToList();
        var lateWord = string.Concat(late.Select(t => t.Spec.Letter)).ToLowerInvariant();
        var lateState = NewState(lateWord);
        Assert.Equal(Rejection.Invalid, lateState.ClaimWord(0, AsClaim(late.Select(t => t.Seq)), lateWord, 0).Rejection);
        Assert.Equal(Rejection.None, lateState.ClaimWord(0, AsClaim(late.Select(t => t.Seq)), lateWord, 200_000).Rejection);
        Assert.Equal(Rejection.None, state.ClaimWord(0, AsClaim(seqs), word, Late).Rejection);
    }

    [Fact]
    public void RefusesBombsStarsAndGreenPumpkinsInWords()
    {
        var notLetter = TilesOf(Seed, "en", s => !IsLetter(s)).First();
        var (seqs, word, _) = ThreeLetters();
        var claim = AsClaim(seqs);
        claim[0] = notLetter.Seq;
        Assert.Equal(Rejection.Invalid, NewState(word).ClaimWord(0, claim, word, Late).Rejection);
    }

    [Fact]
    public void EachPlayerStartsWithFiveJokersAndSpendsThemFromTheirStock()
    {
        var (seqs, word, _) = ThreeLetters();
        var state = NewState(word);
        Assert.Equal(5, state.Stars[0]);
        Assert.Equal(5, state.Stars[1]);
        var claim = new int?[] { seqs[0], null, seqs[2] };
        Assert.Equal(Rejection.None, state.ClaimWord(0, claim, word, Late).Rejection);
        Assert.Equal(4, state.Stars[0]);
        Assert.Equal(5, state.Stars[1]);
    }

    [Fact]
    public void FieldNeverGeneratesJokerTiles()
    {
        for (uint seed = 0; seed < 100; seed++)
        for (var index = 0; index < 1000; index++)
            Assert.NotEqual(TileKind.Joker, Tiles.Spec(seed, index, "en").Kind);
    }

    [Fact]
    public void AStartingJokerStandsForALetterAndIsSpent()
    {
        var (seqs, word, _) = ThreeLetters();
        var state = NewState(word);
        var claim = new int?[] { seqs[0], null, seqs[2] };
        Assert.Equal(5, state.Stars[0]);
        Assert.Equal(Rejection.None, state.ClaimWord(0, claim, word, Late).Rejection);
        Assert.Equal(4, state.Stars[0]);

    }

}
