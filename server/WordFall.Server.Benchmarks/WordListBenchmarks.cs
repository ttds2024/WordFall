using BenchmarkDotNet.Attributes;
using WordFall.Server;

namespace WordFall.Server.Benchmarks;

[MemoryDiagnoser]
public class WordListParseBenchmarks
{
    private string _dictionaryText = "";

    [Params("en", "ru")]
    public string Language { get; set; } = "en";

    [GlobalSetup]
    public void Setup()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", $"words_{Language}.txt");
        _dictionaryText = File.ReadAllText(path);
    }

    [Benchmark]
    public int ParseDictionary() => WordList.Parse(_dictionaryText, Language).Count;
}

[MemoryDiagnoser]
public class WordListLookupBenchmarks
{
    private WordList _words = null!;
    private string _existingWord = "";
    private string _missingWord = "";

    [Params("en", "ru")]
    public string Language { get; set; } = "en";

    [GlobalSetup]
    public void Setup()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", $"words_{Language}.txt");
        var text = File.ReadAllText(path);
        _words = WordList.Parse(text, Language);

        _existingWord = text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .First(word => word.Length >= WordList.MinWordLength &&
                           word == word.ToLowerInvariant() &&
                           _words.Contains(word));

        var repeatedLetter = Language == "ru" ? 'я' : 'z';
        _missingWord = new string(repeatedLetter, 64);
        while (_words.Contains(_missingWord))
            _missingWord += repeatedLetter;
    }

    [Benchmark(Baseline = true)]
    public bool ContainsExistingWord() => _words.Contains(_existingWord);

    [Benchmark]
    public bool ContainsMissingWord() => _words.Contains(_missingWord);
}

[MemoryDiagnoser]
public class WordListNormalizationBenchmarks
{
    private string _mixedCaseWord = "";

    [Params("en", "ru")]
    public string Language { get; set; } = "en";

    [GlobalSetup]
    public void Setup()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", $"words_{Language}.txt");
        var text = File.ReadAllText(path);
        var words = WordList.Parse(text, Language);
        var existingWord = text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .First(word => word.Length >= WordList.MinWordLength &&
                           word == word.ToLowerInvariant() &&
                           words.Contains(word));

        _mixedCaseWord = $"  {existingWord.ToUpperInvariant()}  ";
    }

    [Benchmark]
    public string NormalizeWord() => WordList.Normalize(_mixedCaseWord);
}
