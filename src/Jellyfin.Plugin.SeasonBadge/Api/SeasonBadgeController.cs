using System.Text.Json.Serialization;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.SeasonBadge.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.SeasonBadge.Api;

public record BadgeResult(
    [property: JsonPropertyName("have")] int Have,
    [property: JsonPropertyName("total")] int Total);

public record HealthResult(
    [property: JsonPropertyName("missingEpisodes")] int MissingEpisodes);

public record IncompleteSeason(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("index")] int? Index,
    [property: JsonPropertyName("have")] int Have,
    [property: JsonPropertyName("total")] int Total);

public record MissingEpisodeResult(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("season")] int? Season,
    [property: JsonPropertyName("episode")] int? Episode,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("airDate")] string? AirDate);

public record IncompleteSeries(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("year")] int? Year,
    [property: JsonPropertyName("have")] int Have,
    [property: JsonPropertyName("total")] int Total,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("seasons")] IReadOnlyList<IncompleteSeason> Seasons,
    [property: JsonPropertyName("missing")] IReadOnlyList<MissingEpisodeResult> Missing);

public record SonarrSearchRequest(
    [property: JsonPropertyName("seriesId")] string? SeriesId);

public record SonarrTestRequest(
    [property: JsonPropertyName("url")] string? Url,
    [property: JsonPropertyName("apiKey")] string? ApiKey);

public record SonarrResponse(
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("queued")] int Queued = 0,
    [property: JsonPropertyName("unmatched")] int Unmatched = 0);

/// <summary>
/// Returns badge counts for many seasons and series in one request.
/// </summary>
[ApiController]
[Authorize]
[Route("SeasonBadge")]
public class SeasonBadgeController : ControllerBase
{
    private const int MaxIds = 200;
    private static readonly TimeSpan SonarrTimeout = TimeSpan.FromSeconds(15);

    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly StatsService _stats;
    private readonly IHttpClientFactory _httpClientFactory;

    public SeasonBadgeController(ILibraryManager libraryManager, IUserManager userManager, StatsService stats, IHttpClientFactory httpClientFactory)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _stats = stats;
        _httpClientFactory = httpClientFactory;
    }

    /// <summary>
    /// Gets the current badge settings, so the web client picks up changes without a reload.
    /// </summary>
    [HttpGet("Config")]
    public ActionResult<ClientConfig> GetConfig()
    {
        return ClientConfig.From(Plugin.Instance?.Configuration ?? new PluginConfiguration());
    }

    /// <summary>
    /// Gets have/total counts for the given season and series ids (comma separated).
    /// </summary>
    [HttpGet("Stats")]
    public ActionResult<Dictionary<string, BadgeResult>> GetStats([FromQuery] string? ids, CancellationToken cancellationToken)
    {
        User? user = GetUser();
        if (user is null)
        {
            return Unauthorized();
        }

        PluginConfiguration cfg = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        HashSet<Guid> excludedLibraries = ToGuids(cfg.ExcludedLibraryIds);
        HashSet<Guid> excludedSeries = ToGuids(cfg.ExcludedSeriesIds);
        int graceDays = PluginConfiguration.SanitizeGraceDays(cfg.GraceDays);
        Dictionary<string, BadgeResult> result = new();

        IEnumerable<string> requested = (ids ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxIds);

        foreach (string raw in requested)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!Guid.TryParse(raw, out Guid id))
            {
                continue;
            }

            BaseItem? item = _libraryManager.GetItemById(id);
            Series? series = item switch
            {
                Series s => s,
                Season season => _libraryManager.GetItemById(season.SeriesId != Guid.Empty ? season.SeriesId : season.FindSeriesId()) as Series,
                _ => null
            };

            if (item is null || series is null || !item.IsVisible(user) || !series.IsVisible(user) || excludedSeries.Contains(series.Id))
            {
                continue;
            }

            if (excludedLibraries.Count > 0
                && _libraryManager.GetCollectionFolders(series).Any(f => excludedLibraries.Contains(f.Id)))
            {
                continue;
            }

            SeriesStats stats = _stats.GetSeriesStats(series, user, graceDays);
            Counts? counts = item is Series
                ? stats.ForSeries(cfg.IncludeSpecials)
                : stats.Seasons.GetValueOrDefault(item.Id);

            if (counts is not null && counts.Total > 0)
            {
                result[raw] = new BadgeResult(counts.Have, counts.Total);
            }
        }

        return result;
    }

    /// <summary>
    /// Lists every series with missing aired episodes, most missing first.
    /// </summary>
    [HttpGet("Incomplete")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult<List<IncompleteSeries>> GetIncomplete(CancellationToken cancellationToken)
    {
        User? user = GetUser();
        if (user is null)
        {
            return Unauthorized();
        }

        PluginConfiguration cfg = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        HashSet<Guid> excludedLibraries = ToGuids(cfg.ExcludedLibraryIds);
        HashSet<Guid> excludedSeries = ToGuids(cfg.ExcludedSeriesIds);
        int graceDays = PluginConfiguration.SanitizeGraceDays(cfg.GraceDays);
        List<IncompleteSeries> result = new();

        IReadOnlyList<BaseItem> allSeries = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = new[] { BaseItemKind.Series },
            Recursive = true
        });

        foreach (BaseItem item in allSeries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (item is not Series series || excludedSeries.Contains(series.Id))
            {
                continue;
            }

            if (excludedLibraries.Count > 0
                && _libraryManager.GetCollectionFolders(series).Any(f => excludedLibraries.Contains(f.Id)))
            {
                continue;
            }

            SeriesStats stats = _stats.GetSeriesStats(series, user, graceDays);
            Counts counts = stats.ForSeries(cfg.IncludeSpecials);
            if (counts.Total == 0 || counts.Have >= counts.Total)
            {
                continue;
            }

            List<IncompleteSeason> seasons = new();
            foreach (KeyValuePair<Guid, Counts> entry in stats.Seasons)
            {
                if (entry.Key == Guid.Empty || entry.Value.Have >= entry.Value.Total)
                {
                    continue;
                }

                BaseItem? season = _libraryManager.GetItemById(entry.Key);
                int? index = season?.IndexNumber;
                bool isSpecialSeason = index == 0 || (index is null && stats.SpecialSeasonIds.Contains(entry.Key));
                if (isSpecialSeason && !cfg.IncludeSpecials)
                {
                    continue;
                }

                seasons.Add(new IncompleteSeason(entry.Key.ToString("N"), season?.Name ?? "Unknown season", index, entry.Value.Have, entry.Value.Total));
            }

            seasons.Sort((a, b) => (a.Index ?? int.MaxValue).CompareTo(b.Index ?? int.MaxValue));

            List<MissingEpisodeResult> missing = stats.Missing
                .Where(e => cfg.IncludeSpecials || e.Season != 0)
                .OrderBy(e => e.Season ?? int.MaxValue)
                .ThenBy(e => e.Episode ?? int.MaxValue)
                .Select(e => new MissingEpisodeResult(
                    e.Id.ToString("N"),
                    e.Season,
                    e.Episode,
                    e.Name,
                    e.PremiereDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)))
                .ToList();

            result.Add(new IncompleteSeries(series.Id.ToString("N"), series.Name, series.ProductionYear, counts.Have, counts.Total, series.Status?.ToString(), seasons, missing));
        }

        result.Sort((a, b) =>
        {
            int byMissing = (b.Total - b.Have).CompareTo(a.Total - a.Have);
            return byMissing != 0 ? byMissing : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });

        return result;
    }

    /// <summary>
    /// Reports how many missing-episode placeholders exist, so the settings page can warn when there are none.
    /// </summary>
    [HttpGet("Health")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult<HealthResult> GetHealth()
    {
        return new HealthResult(_stats.CountMissingEpisodes());
    }

    /// <summary>
    /// Asks Sonarr to search for the missing aired episodes of a series.
    /// </summary>
    [HttpPost("Sonarr/Search")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult<SonarrResponse>> SonarrSearch([FromBody] SonarrSearchRequest request, CancellationToken cancellationToken)
    {
        User? user = GetUser();
        if (user is null)
        {
            return Unauthorized();
        }

        if (!Guid.TryParse(request?.SeriesId, out Guid seriesId) || _libraryManager.GetItemById(seriesId) is not Series series)
        {
            return BadRequest();
        }

        PluginConfiguration cfg = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        if (!SonarrClient.TryParseBaseUri(cfg.SonarrUrl, out Uri baseUri) || string.IsNullOrWhiteSpace(cfg.SonarrApiKey))
        {
            return new SonarrResponse(false, "Sonarr is not set up. Enter its URL and API key in the Season Badge settings.");
        }

        string? tvdb = series.GetProviderId(MediaBrowser.Model.Entities.MetadataProvider.Tvdb);
        if (!int.TryParse(tvdb, out int tvdbId))
        {
            return new SonarrResponse(false, "This series has no TheTVDB id, so it can't be matched in Sonarr.");
        }

        SeriesStats stats = _stats.GetSeriesStats(series, user, PluginConfiguration.SanitizeGraceDays(cfg.GraceDays));
        List<(int Season, int Episode)> missing = stats.Missing
            .Where(e => e.Season is int && e.Episode is int && (cfg.IncludeSpecials || e.Season != 0))
            .Select(e => (e.Season!.Value, e.Episode!.Value))
            .ToList();
        if (missing.Count == 0)
        {
            return new SonarrResponse(true, "No missing episodes.");
        }

        try
        {
            SonarrSearchResult result = await CreateSonarr(baseUri, cfg.SonarrApiKey).SearchAsync(tvdbId, missing, cancellationToken).ConfigureAwait(false);
            string message = result.Queued == 0
                ? "Sonarr already has files for these episodes."
                : "Sonarr is searching for " + result.Queued + " episode" + (result.Queued == 1 ? string.Empty : "s") + ".";
            if (result.Unmatched > 0)
            {
                message += " " + result.Unmatched + " episode" + (result.Unmatched == 1 ? " is" : "s are") + " numbered differently in Sonarr.";
            }

            return new SonarrResponse(true, message, result.Queued, result.Unmatched);
        }
        catch (SonarrException ex)
        {
            return new SonarrResponse(false, ex.Message);
        }
    }

    /// <summary>
    /// Checks a Sonarr URL and API key (without a key the saved one is used, but only for the saved URL).
    /// </summary>
    [HttpPost("Sonarr/Test")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult<SonarrResponse>> SonarrTest([FromBody] SonarrTestRequest request, CancellationToken cancellationToken)
    {
        if (!SonarrClient.TryParseBaseUri(request?.Url, out Uri baseUri))
        {
            return new SonarrResponse(false, "Enter the Sonarr URL, e.g. http://localhost:8989.");
        }

        string? apiKey = request?.ApiKey?.Trim();
        PluginConfiguration? cfg = Plugin.Instance?.Configuration;
        if (string.IsNullOrEmpty(apiKey) && SonarrClient.IsSameServer(cfg?.SonarrUrl, baseUri))
        {
            apiKey = cfg?.SonarrApiKey;
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new SonarrResponse(false, "Enter the API key (Sonarr: Settings > General).");
        }

        try
        {
            string version = await CreateSonarr(baseUri, apiKey).GetVersionAsync(cancellationToken).ConfigureAwait(false);
            return new SonarrResponse(true, "Connected to Sonarr " + version + ".");
        }
        catch (SonarrException ex)
        {
            return new SonarrResponse(false, ex.Message);
        }
    }

    private SonarrClient CreateSonarr(Uri baseUri, string apiKey)
    {
        HttpClient http = _httpClientFactory.CreateClient();
        http.Timeout = SonarrTimeout;
        return new SonarrClient(http, baseUri, apiKey.Trim());
    }

    private User? GetUser()
    {
        string? claim = User.FindFirst("Jellyfin-UserId")?.Value;
        return Guid.TryParse(claim, out Guid userId) ? _userManager.GetUserById(userId) : null;
    }

    private static HashSet<Guid> ToGuids(IEnumerable<string>? values)
    {
        HashSet<Guid> set = new();
        if (values is null)
        {
            return set;
        }

        foreach (string value in values)
        {
            if (Guid.TryParse(value, out Guid guid))
            {
                set.Add(guid);
            }
        }

        return set;
    }
}
