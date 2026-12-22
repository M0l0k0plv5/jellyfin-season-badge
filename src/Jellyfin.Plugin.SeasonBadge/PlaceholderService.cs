using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using Jellyfin.Data.Enums;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.SeasonBadge;

/// <summary>
/// Where a TV library's placeholders for missing episodes come from.
/// </summary>
/// <param name="Id">Library id.</param>
/// <param name="Name">Library name.</param>
/// <param name="Placeholders">Episodes without a file the library knows of.</param>
/// <param name="TmdbEnabled">Whether Jellyfin's TMDb plugin creates placeholders for this library.</param>
public sealed record LibraryPlaceholders(Guid Id, string Name, int Placeholders, bool TmdbEnabled);

/// <summary>
/// Knows whether missing episodes would show up at all. Without placeholders every series looks complete,
/// so a complete badge would be a guess.
/// </summary>
public sealed class PlaceholderService : IDisposable
{
    /// <summary>
    /// Id of the TMDb plugin that comes with Jellyfin.
    /// </summary>
    public static readonly Guid TmdbPluginId = Guid.Parse("b8715ed1-6c47-4528-9ad3-f72deb539cd4");

    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(1);

    private readonly ILibraryManager _libraryManager;
    private readonly IPluginManager _pluginManager;
    private readonly ConcurrentDictionary<Guid, (DateTime Created, int Count)> _counts = new();

    public PlaceholderService(ILibraryManager libraryManager, IPluginManager pluginManager)
    {
        _libraryManager = libraryManager;
        _pluginManager = pluginManager;
        _libraryManager.ItemAdded += OnItemChanged;
        _libraryManager.ItemRemoved += OnItemChanged;
    }

    /// <summary>
    /// Whether the TMDb plugin (Jellyfin 12 and later) can create placeholders.
    /// </summary>
    public bool TmdbAvailable => TmdbConfiguration() is { } config && Property(config, "ImportMissingEpisodes") is bool;

    /// <summary>
    /// Whether a missing episode of this series would be known: its library has placeholders,
    /// or Jellyfin's TMDb plugin looks for them.
    /// </summary>
    public bool WouldKnowMissing(Series series)
    {
        List<Guid> libraries = _libraryManager.GetCollectionFolders(series).Select(f => f.Id).ToList();
        return libraries.Any(id => Count(id) > 0)
            || (series.HasProviderId(MetadataProvider.Tmdb) && libraries.Any(TmdbLibraries().Contains));
    }

    /// <summary>
    /// Lists all TV and mixed libraries.
    /// </summary>
    public IReadOnlyList<LibraryPlaceholders> GetLibraries()
    {
        HashSet<Guid> tmdb = TmdbLibraries();
        return _libraryManager.GetVirtualFolders()
            .Where(f => f.CollectionType is null or CollectionTypeOptions.tvshows or CollectionTypeOptions.mixed)
            .Select(f => (Folder: f, Ok: Guid.TryParse(f.ItemId, out Guid id), Id: id))
            .Where(f => f.Ok)
            .Select(f => new LibraryPlaceholders(f.Id, f.Folder.Name ?? string.Empty, Count(f.Id), tmdb.Contains(f.Id)))
            .ToList();
    }

    public void Dispose()
    {
        _libraryManager.ItemAdded -= OnItemChanged;
        _libraryManager.ItemRemoved -= OnItemChanged;
    }

    /// <summary>
    /// Reads the libraries the TMDb plugin creates missing episodes for from its settings. They are read by name:
    /// the plugin is part of the server and has no public package to reference.
    /// </summary>
    internal static HashSet<Guid> ReadTmdbLibraries(object? config)
    {
        HashSet<Guid> result = new();
        if (Property(config, "ImportMissingEpisodes") is true
            && Property(config, "EnabledMissingEpisodeLibraries") is IEnumerable ids)
        {
            foreach (object? id in ids)
            {
                if (Guid.TryParse(Convert.ToString(id, CultureInfo.InvariantCulture), out Guid guid))
                {
                    result.Add(guid);
                }
            }
        }

        return result;
    }

    private static object? Property(object? target, string name) => target?.GetType().GetProperty(name)?.GetValue(target);

    private HashSet<Guid> TmdbLibraries() => ReadTmdbLibraries(TmdbConfiguration());

    private object? TmdbConfiguration() => (_pluginManager.GetPlugin(TmdbPluginId)?.Instance as IHasPluginConfiguration)?.Configuration;

    private int Count(Guid libraryId)
    {
        DateTime now = DateTime.UtcNow;
        if (_counts.TryGetValue(libraryId, out (DateTime Created, int Count) entry) && now - entry.Created < MaxAge)
        {
            return entry.Count;
        }

        int count = _libraryManager.GetCount(new InternalItemsQuery
        {
            IncludeItemTypes = new[] { BaseItemKind.Episode },
            AncestorIds = new[] { libraryId },
            IsVirtualItem = true,
            Recursive = true
        });
        _counts[libraryId] = (now, count);
        return count;
    }

    private void OnItemChanged(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is Episode { IsVirtualItem: true })
        {
            _counts.Clear();
        }
    }
}
