using System.Collections.Concurrent;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.SeasonBadge;

/// <summary>
/// Computes and caches episode counts. The cache is invalidated whenever episodes, seasons or series change.
/// </summary>
public sealed class StatsService : IDisposable
{
    private const int MaxCacheEntries = 2000;
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

    private readonly ILibraryManager _libraryManager;
    private readonly ConcurrentDictionary<(Guid UserId, Guid SeriesId), CacheEntry> _cache = new();

    public StatsService(ILibraryManager libraryManager)
    {
        _libraryManager = libraryManager;
        _libraryManager.ItemAdded += OnLibraryChanged;
        _libraryManager.ItemUpdated += OnLibraryChanged;
        _libraryManager.ItemRemoved += OnLibraryChanged;
    }

    public SeriesStats GetSeriesStats(Series series, User? user, int graceDays)
    {
        DateTime now = DateTime.UtcNow;
        (Guid, Guid) key = (user?.Id ?? Guid.Empty, series.Id);
        if (_cache.TryGetValue(key, out CacheEntry? entry) && now - entry.Created < MaxAge && entry.GraceDays == graceDays)
        {
            return entry.Stats;
        }

        if (_cache.Count >= MaxCacheEntries)
        {
            PruneCache(now);
        }

        SeriesStats stats = EpisodeCounter.Compute(LoadEpisodes(series, user), now, graceDays);
        _cache[key] = new CacheEntry(now, graceDays, stats);
        return stats;
    }

    public void Dispose()
    {
        _libraryManager.ItemAdded -= OnLibraryChanged;
        _libraryManager.ItemUpdated -= OnLibraryChanged;
        _libraryManager.ItemRemoved -= OnLibraryChanged;
    }

    private IEnumerable<EpisodeInfo> LoadEpisodes(Series series, User? user)
    {
        // Without a user (posters are handed out without one): every episode of the series
        IEnumerable<BaseItem> items = user is not null
            ? series.GetEpisodes(user, new DtoOptions(false), true)
            : _libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = new[] { BaseItemKind.Episode },
                SeriesPresentationUniqueKey = series.GetPresentationUniqueKey(),
                Recursive = true,
                DtoOptions = new DtoOptions(false)
            });
        foreach (BaseItem item in items)
        {
            if (item is not Episode episode)
            {
                continue;
            }

            DateTime? premiereUtc = episode.PremiereDate switch
            {
                DateTime dt when dt.Kind == DateTimeKind.Local => dt.ToUniversalTime(),
                DateTime dt => dt,
                _ => null
            };

            yield return new EpisodeInfo(
                episode.Id,
                episode.SeasonId != Guid.Empty ? episode.SeasonId : episode.FindSeasonId(),
                episode.ParentIndexNumber,
                episode.IndexNumber,
                episode.IndexNumberEnd,
                episode.IsMissingEpisode,
                premiereUtc,
                episode.Name);
        }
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
        if (e.Item is not (Episode or Season or Series))
        {
            return;
        }

        Guid seriesId = e.Item switch
        {
            Series series => series.Id,
            Season season => season.SeriesId != Guid.Empty ? season.SeriesId : season.FindSeriesId(),
            Episode episode => episode.SeriesId != Guid.Empty ? episode.SeriesId : episode.FindSeriesId(),
            _ => Guid.Empty
        };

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

    private sealed record CacheEntry(DateTime Created, int GraceDays, SeriesStats Stats);
}
