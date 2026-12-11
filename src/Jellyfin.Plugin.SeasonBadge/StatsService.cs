using System.Collections.Concurrent;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.SeasonBadge;

/// <summary>
/// Episode counts for one season or series.
/// </summary>
public sealed class Counts
{
    public int Have { get; set; }

    public int Total { get; set; }

    public void Add(bool have)
    {
        Total++;
        if (have)
        {
            Have++;
        }
    }
}

/// <summary>
/// An aired episode that has no file.
/// </summary>
public sealed record MissingEpisode(Guid Id, int? Season, int? Episode, string Name, DateTime? PremiereDate);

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
/// Computes and caches episode counts. The cache is invalidated whenever episodes, seasons or series change.
/// </summary>
public sealed class StatsService : IDisposable
{
    private const int MaxCacheEntries = 2000;
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

    private readonly ILibraryManager _libraryManager;
    private readonly ConcurrentDictionary<(Guid UserId, Guid SeriesId), (DateTime Created, SeriesStats Stats)> _cache = new();

    public StatsService(ILibraryManager libraryManager)
    {
        _libraryManager = libraryManager;
        _libraryManager.ItemAdded += OnLibraryChanged;
        _libraryManager.ItemUpdated += OnLibraryChanged;
        _libraryManager.ItemRemoved += OnLibraryChanged;
    }

    public SeriesStats GetSeriesStats(Series series, User user)
    {
        DateTime now = DateTime.UtcNow;
        (Guid, Guid) key = (user.Id, series.Id);
        if (_cache.TryGetValue(key, out var entry) && now - entry.Created < MaxAge)
        {
            return entry.Stats;
        }

        if (_cache.Count >= MaxCacheEntries)
        {
            PruneCache(now);
        }

        SeriesStats stats = Compute(series, user);
        _cache[key] = (now, stats);
        return stats;
    }

    public int CountMissingEpisodes()
    {
        return _libraryManager.GetCount(new InternalItemsQuery
        {
            IncludeItemTypes = new[] { BaseItemKind.Episode },
            IsVirtualItem = true,
            Recursive = true
        });
    }

    public void Dispose()
    {
        _libraryManager.ItemAdded -= OnLibraryChanged;
        _libraryManager.ItemUpdated -= OnLibraryChanged;
        _libraryManager.ItemRemoved -= OnLibraryChanged;
    }

    private static SeriesStats Compute(Series series, User user)
    {
        DateTime now = DateTime.UtcNow;
        SeriesStats stats = new();

        foreach (BaseItem item in series.GetEpisodes(user, new DtoOptions(false), true))
        {
            if (item is not Episode episode)
            {
                continue;
            }

            bool missing = episode.IsMissingEpisode;
            DateTime? premiereUtc = episode.PremiereDate switch
            {
                DateTime dt when dt.Kind == DateTimeKind.Local => dt.ToUniversalTime(),
                DateTime dt => dt,
                _ => null
            };
            bool aired = premiereUtc.HasValue && premiereUtc.Value <= now;
            if (missing && !aired)
            {
                // Unaired or undated placeholder
                continue;
            }

            Guid seasonId = episode.SeasonId != Guid.Empty ? episode.SeasonId : episode.FindSeasonId();
            if (seasonId != Guid.Empty)
            {
                if (!stats.Seasons.TryGetValue(seasonId, out Counts? season))
                {
                    season = new Counts();
                    stats.Seasons[seasonId] = season;
                }

                season.Add(!missing);
                if (episode.ParentIndexNumber == 0)
                {
                    stats.SpecialSeasonIds.Add(seasonId);
                }
            }

            stats.All.Add(!missing);
            if (episode.ParentIndexNumber == 0)
            {
                stats.Specials.Add(!missing);
            }

            if (missing)
            {
                stats.Missing.Add(new MissingEpisode(episode.Id, episode.ParentIndexNumber, episode.IndexNumber, episode.Name, premiereUtc));
            }
        }

        return stats;
    }

    private void PruneCache(DateTime now)
    {
        foreach (var kv in _cache)
        {
            if (now - kv.Value.Created >= MaxAge)
            {
                _cache.TryRemove(kv.Key, out _);
            }
        }

        if (_cache.Count >= MaxCacheEntries)
        {
            _cache.Clear();
        }
    }

    private void OnLibraryChanged(object? sender, ItemChangeEventArgs e)
    {
        Guid seriesId = e.Item switch
        {
            Series series => series.Id,
            Season season => season.SeriesId != Guid.Empty ? season.SeriesId : season.FindSeriesId(),
            Episode episode => episode.SeriesId != Guid.Empty ? episode.SeriesId : episode.FindSeriesId(),
            _ => Guid.Empty
        };

        if (e.Item is not (Episode or Season or Series))
        {
            return;
        }

        if (seriesId == Guid.Empty)
        {
            _cache.Clear();
            return;
        }

        foreach (var key in _cache.Keys)
        {
            if (key.SeriesId == seriesId)
            {
                _cache.TryRemove(key, out _);
            }
        }
    }
}
