using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.SeasonBadge.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.SeasonBadge;

/// <summary>
/// The counts a badge shows for a series or season, with everything the settings exclude left out.
/// </summary>
public sealed class BadgeCounts
{
    private readonly ILibraryManager _libraryManager;
    private readonly StatsService _stats;
    private readonly PlaceholderService _placeholders;

    public BadgeCounts(ILibraryManager libraryManager, StatsService stats, PlaceholderService placeholders)
    {
        _libraryManager = libraryManager;
        _stats = stats;
        _placeholders = placeholders;
    }

    /// <summary>
    /// The series an item belongs to, or null if it is neither a series nor a season.
    /// </summary>
    public Series? SeriesOf(BaseItem? item)
    {
        return item switch
        {
            Series series => series,
            Season season => _libraryManager.GetItemById(season.SeriesId != Guid.Empty ? season.SeriesId : season.FindSeriesId()) as Series,
            _ => null
        };
    }

    /// <summary>
    /// Whether the settings leave this series out.
    /// </summary>
    public bool IsExcluded(Series series, PluginConfiguration config)
    {
        return Contains(config.ExcludedSeriesIds, series.Id)
            || (config.ExcludedLibraryIds is { Length: > 0 }
                && _libraryManager.GetCollectionFolders(series).Any(f => Contains(config.ExcludedLibraryIds, f.Id)));
    }

    /// <summary>
    /// The counts, or null for no badge: excluded, empty, or complete as far as is known although nobody looks for
    /// missing episodes.
    /// </summary>
    /// <param name="item">A series or season.</param>
    /// <param name="user">Counts what this user may see; null for everything.</param>
    /// <param name="config">The settings.</param>
    public Counts? Get(BaseItem item, User? user, PluginConfiguration config)
    {
        Series? series = SeriesOf(item);
        if (series is null || IsExcluded(series, config))
        {
            return null;
        }

        SeriesStats stats = _stats.GetSeriesStats(series, user, PluginConfiguration.SanitizeGraceDays(config.GraceDays));
        Counts? counts = item is Series ? stats.ForSeries(config.IncludeSpecials) : stats.Seasons.GetValueOrDefault(item.Id);
        return counts is { Total: > 0 } && (counts.Have < counts.Total || _placeholders.WouldKnowMissing(series)) ? counts : null;
    }

    private static bool Contains(string[]? ids, Guid id) => ids is not null && ids.Any(x => Guid.TryParse(x, out Guid guid) && guid == id);
}
