using WordFall.Server;

namespace WordFall.Server.Tests;

public sealed class DailyChallengeScheduleTests
{
    [Fact]
    public void SameUtcDateAndLanguageProduceSameSeedButLanguagesDiffer()
    {
        var instant = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
        var first = DailyChallengeSchedule.Today("en", instant);
        var second = DailyChallengeSchedule.Today("en", instant.AddHours(8));
        var russian = DailyChallengeSchedule.Today("ru", instant);

        Assert.Equal(first, second);
        Assert.NotEqual(first.Seed, russian.Seed);
    }

    [Fact]
    public void ScheduleUsesUtcDateAcrossTimeZones()
    {
        var beforeUtcMidnight = new DateTimeOffset(2026, 12, 10, 23, 30, 0, TimeSpan.Zero);
        var afterUtcMidnight = beforeUtcMidnight.AddHours(1);

        Assert.NotEqual(
            DailyChallengeSchedule.Today("en", beforeUtcMidnight).Date,
            DailyChallengeSchedule.Today("en", afterUtcMidnight).Date);
    }

    [Fact]
    public void RejectsUnsupportedLanguage()
    {
        Assert.Throws<ArgumentException>(() => DailyChallengeSchedule.Today("fr"));
    }
}
