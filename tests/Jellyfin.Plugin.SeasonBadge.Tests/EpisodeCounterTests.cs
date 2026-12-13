using Xunit;

namespace Jellyfin.Plugin.SeasonBadge.Tests;

public class EpisodeCounterTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid S1 = Guid.NewGuid();
    private static readonly Guid S2 = Guid.NewGuid();
    private static readonly Guid Specials = Guid.NewGuid();

    private static EpisodeInfo Ep(Guid seasonId, int season, int number, bool missing, DateTime? aired = null, int? end = null)
    {
        return new EpisodeInfo(Guid.NewGuid(), seasonId, season, number, end, missing, aired ?? Now.AddYears(-1), "Episode " + number);
    }

    [Fact]
    public void CountsFilesAndAiredPlaceholders()
    {
        SeriesStats stats = EpisodeCounter.Compute(
            new[]
            {
                Ep(S1, 1, 1, false),
                Ep(S1, 1, 2, false),
                Ep(S2, 2, 1, false),
                Ep(S2, 2, 2, true),
                Ep(S2, 2, 3, true, Now.AddDays(7)),
                Ep(Specials, 0, 1, true)
            },
            Now,
            graceDays: 0);

        Assert.Equal((2, 2), (stats.Seasons[S1].Have, stats.Seasons[S1].Total));
        Assert.Equal((1, 2), (stats.Seasons[S2].Have, stats.Seasons[S2].Total));
        Assert.Equal((3, 4), (stats.ForSeries(false).Have, stats.ForSeries(false).Total));
        Assert.Equal((3, 5), (stats.ForSeries(true).Have, stats.ForSeries(true).Total));
        Assert.Contains(Specials, stats.SpecialSeasonIds);
        Assert.Equal(2, stats.Missing.Count);
    }

    [Fact]
    public void UndatedPlaceholdersAreIgnored()
    {
        SeriesStats stats = EpisodeCounter.Compute(
            new[] { Ep(S1, 1, 1, false), new EpisodeInfo(Guid.NewGuid(), S1, 1, 2, null, true, null, "TBA") },
            Now,
            graceDays: 0);

        Assert.Equal((1, 1), (stats.All.Have, stats.All.Total));
    }

    [Theory]
    [InlineData(0, 2)] // aired yesterday: missing without a grace period
    [InlineData(1, 2)] // more than one day ago: missing with one day of grace
    [InlineData(2, 1)] // still within two days of grace
    public void GracePeriodDelaysMissingEpisodes(int graceDays, int expectedTotal)
    {
        // Air dates are date-only, stored as midnight UTC
        DateTime yesterday = Now.Date.AddDays(-1);
        SeriesStats stats = EpisodeCounter.Compute(
            new[] { Ep(S1, 1, 1, false), Ep(S1, 1, 2, true, yesterday) },
            Now,
            graceDays);

        Assert.Equal(expectedTotal, stats.Seasons[S1].Total);
    }

    [Fact]
    public void FilesWithoutAirDateStillCount()
    {
        SeriesStats stats = EpisodeCounter.Compute(
            new[] { new EpisodeInfo(Guid.NewGuid(), S1, 1, 1, null, false, null, "Pilot") },
            Now,
            graceDays: 2);

        Assert.Equal((1, 1), (stats.All.Have, stats.All.Total));
    }

    [Fact]
    public void MultiEpisodeFileCountsEveryEpisode()
    {
        SeriesStats stats = EpisodeCounter.Compute(
            new[] { Ep(S1, 1, 1, false, end: 2), Ep(S1, 1, 3, false) },
            Now,
            graceDays: 0);

        Assert.Equal((3, 3), (stats.Seasons[S1].Have, stats.Seasons[S1].Total));
    }

    [Fact]
    public void PlaceholderCoveredByMultiEpisodeFileIsNotMissing()
    {
        SeriesStats stats = EpisodeCounter.Compute(
            new[] { Ep(S1, 1, 1, false, end: 2), Ep(S1, 1, 2, true), Ep(S1, 1, 3, true) },
            Now,
            graceDays: 0);

        Assert.Equal((2, 3), (stats.Seasons[S1].Have, stats.Seasons[S1].Total));
        MissingEpisode missing = Assert.Single(stats.Missing);
        Assert.Equal(3, missing.Episode);
    }

    [Fact]
    public void SameEpisodeNumberInAnotherSeasonIsStillMissing()
    {
        SeriesStats stats = EpisodeCounter.Compute(
            new[] { Ep(S1, 1, 1, false, end: 2), Ep(S2, 2, 2, true) },
            Now,
            graceDays: 0);

        Assert.Equal((0, 1), (stats.Seasons[S2].Have, stats.Seasons[S2].Total));
    }

    [Fact]
    public void BrokenEpisodeRangeIsCapped()
    {
        SeriesStats stats = EpisodeCounter.Compute(
            new[] { Ep(S1, 1, 1, false, end: 9999) },
            Now,
            graceDays: 0);

        Assert.Equal(EpisodeCounter.MaxEpisodesPerFile, stats.All.Total);
    }
}
