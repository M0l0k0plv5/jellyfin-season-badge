using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.SeasonBadge.Configuration;

/// <summary>
/// The settings the badge script needs. Holds no secrets: it is injected into every page
/// and served to every signed-in user.
/// </summary>
public sealed record ClientConfig(
    [property: JsonPropertyName("showOnSeasons")] bool ShowOnSeasons,
    [property: JsonPropertyName("showOnSeries")] bool ShowOnSeries,
    [property: JsonPropertyName("includeSpecials")] bool IncludeSpecials,
    [property: JsonPropertyName("hideComplete")] bool HideComplete,
    [property: JsonPropertyName("highlightMissing")] bool HighlightMissing,
    [property: JsonPropertyName("position")] string Position,
    [property: JsonPropertyName("completeColor")] string CompleteColor,
    [property: JsonPropertyName("incompleteColor")] string IncompleteColor,
    [property: JsonPropertyName("graceDays")] int GraceDays,
    [property: JsonPropertyName("excludedLibraryIds")] IReadOnlyList<string> ExcludedLibraryIds,
    [property: JsonPropertyName("excludedSeriesIds")] IReadOnlyList<string> ExcludedSeriesIds)
{
    /// <summary>
    /// Gets a value indicating whether counts come from the server (always true for the plugin).
    /// </summary>
    [JsonPropertyName("serverStats")]
    public bool ServerStats => true;

    /// <summary>
    /// Gets a value indicating whether the script should re-read settings from the server,
    /// so saved changes apply without reloading the web client.
    /// </summary>
    [JsonPropertyName("liveConfig")]
    public bool LiveConfig => true;

    public static ClientConfig From(PluginConfiguration cfg)
    {
        return new ClientConfig(
            cfg.ShowOnSeasons && !cfg.BadgesInPosters, // already in the pictures
            cfg.ShowOnSeries && !cfg.BadgesInPosters,
            cfg.IncludeSpecials,
            cfg.HideComplete,
            cfg.HighlightMissingEpisodes,
            PluginConfiguration.SanitizePosition(cfg.Position),
            PluginConfiguration.SanitizeColor(cfg.CompleteColor, PluginConfiguration.DefaultCompleteColor),
            PluginConfiguration.SanitizeColor(cfg.IncompleteColor, PluginConfiguration.DefaultIncompleteColor),
            PluginConfiguration.SanitizeGraceDays(cfg.GraceDays),
            cfg.ExcludedLibraryIds ?? Array.Empty<string>(),
            cfg.ExcludedSeriesIds ?? Array.Empty<string>());
    }
}
