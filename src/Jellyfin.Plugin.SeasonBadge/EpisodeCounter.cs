namespace Jellyfin.Plugin.SeasonBadge;

/// <summary>
/// Episode counts for one season or series.
/// </summary>
public sealed class Counts
{
    public int Have { get; set; }

    public int Total { get; set; }

    public void Add(bool have, int weight = 1)
    {
        Total += weight;
        if (have)
        {
            Have += weight;
        }
    }
}

/// <summary>
/// An aired episode that has no file.
/// </summary>
public sealed record MissingEpisode(Guid Id, int? Season, int? Episode, string Name, DateTime? PremiereDate);

/// <summary>
/// The parts of an episode the counter needs, independent of Jellyfin's entity classes.
/// </summary>
/// <param name="Id">Episode id.</param>
/// <param name="SeasonId">Season id, or <see cref="Guid.Empty"/> if unknown.</param>
/// <param name="Season">Season number (0 = specials).</param>
/// <param name="Number">Episode number.</param>
/// <param name="NumberEnd">Last episode number for files that contain several episodes (S01E01-E02).</param>
/// <param name="Missing">True for placeholders without a file.</param>
/// <param name="PremiereUtc">Air date in UTC.</param>
/// <param name="Name">Episode title.</param>
public sealed record EpisodeInfo(
    Guid Id,
    Guid SeasonId,
    int? Season,
    int? Number,
    int? NumberEnd,
    bool Missing,
    DateTime? PremiereUtc,
    string Name);

/// <summary>
/// Counts for all seasons of a series.
/// </summary>
public sealed class SeriesStats
{
    public Dictionary<Guid, Counts> Seasons { get; } = new();

    public HashSet<Guid> SpecialSeasonIds { get; } = new();

    public Counts All { get; } = new();

    public Counts Specials { get; } = new();

    public List<MissingEpisode> Missing { get; } = new();

    public Counts ForSeries(bool includeSpecials)
    {
        return includeSpecials
            ? All
            : new Counts { Have = All.Have - Specials.Have, Total = All.Total - Specials.Total };
    }
}

/// <summary>
/// Turns a series' episodes into have/total counts.
/// </summary>
public static class EpisodeCounter
{
    /// <summary>
    /// Upper bound for one multi-episode file, guards against broken numbering like E01-E9999.
    /// </summary>
    public const int MaxEpisodesPerFile = 50;

    /// <summary>
    /// Counts episodes per season and for the whole series.
    /// </summary>
    /// <param name="episodes">All episodes of the series, placeholders included.</param>
    /// <param name="nowUtc">Current time.</param>
    /// <param name="graceDays">Days after the air date before a placeholder counts as missing.</param>
    public static SeriesStats Compute(IEnumerable<EpisodeInfo> episodes, DateTime nowUtc, int graceDays)
    {
        List<EpisodeInfo> list = episodes.ToList();
        DateTime airedBefore = nowUtc.AddDays(-Math.Max(0, graceDays));

        // Episode numbers covered by files, so a placeholder for E02 next to a S01E01-E02 file
        // isn't counted as missing.
        HashSet<(int Season, Guid SeasonId, int Number)> covered = new();
        foreach (EpisodeInfo e in list)
        {
            if (e.Missing || e.Number is not int first)
            {
                continue;
            }

            int span = Span(e);
            for (int n = first; n < first + span; n++)
            {
                covered.Add(Key(e, n));
            }
        }

        SeriesStats stats = new();
        foreach (EpisodeInfo e in list)
        {
            int weight = 1;
            if (e.Missing)
            {
                bool aired = e.PremiereUtc.HasValue && e.PremiereUtc.Value <= airedBefore;
                if (!aired)
                {
                    // Unaired, undated, or still within the grace period
                    continue;
                }

                if (e.Number is int n && covered.Contains(Key(e, n)))
                {
                    // Already part of a multi-episode file
                    continue;
                }
            }
            else
            {
                weight = Span(e);
            }

            bool have = !e.Missing;
            if (e.SeasonId != Guid.Empty)
            {
                if (!stats.Seasons.TryGetValue(e.SeasonId, out Counts? season))
                {
                    season = new Counts();
                    stats.Seasons[e.SeasonId] = season;
                }

                season.Add(have, weight);
                if (e.Season == 0)
                {
                    stats.SpecialSeasonIds.Add(e.SeasonId);
                }
            }

            stats.All.Add(have, weight);
            if (e.Season == 0)
            {
                stats.Specials.Add(have, weight);
            }

            if (e.Missing)
            {
                stats.Missing.Add(new MissingEpisode(e.Id, e.Season, e.Number, e.Name, e.PremiereUtc));
            }
        }

        return stats;
    }

    private static int Span(EpisodeInfo e)
    {
        if (e.Number is int first && e.NumberEnd is int last && last > first)
        {
            return Math.Min(last - first + 1, MaxEpisodesPerFile);
        }

        return 1;
    }

    private static (int Season, Guid SeasonId, int Number) Key(EpisodeInfo e, int number)
    {
        // Prefer the season number; fall back to the season id when the number is unknown.
        return e.Season is int season
            ? (season, Guid.Empty, number)
            : (int.MinValue, e.SeasonId, number);
    }
}
