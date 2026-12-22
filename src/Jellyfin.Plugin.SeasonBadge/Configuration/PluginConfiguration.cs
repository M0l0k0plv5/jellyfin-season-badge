using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.SeasonBadge.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    public const string DefaultPosition = "top-left";
    public const string DefaultCompleteColor = "#2e7d32";
    public const string DefaultIncompleteColor = "#c62828";
    public const int DefaultGraceDays = 2;
    public const int MaxGraceDays = 30;

    public bool ShowOnSeasons { get; set; } = true;

    public bool ShowOnSeries { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the server draws the badges into the posters, for every app,
    /// instead of the script in the web client.
    /// </summary>
    public bool BadgesInPosters { get; set; }

    public bool IncludeSpecials { get; set; }

    public bool HideComplete { get; set; }

    public bool HighlightMissingEpisodes { get; set; } = true;

    public string Position { get; set; } = DefaultPosition;

    public string CompleteColor { get; set; } = DefaultCompleteColor;

    public string IncompleteColor { get; set; } = DefaultIncompleteColor;

    public string[] ExcludedLibraryIds { get; set; } = Array.Empty<string>();

    public string[] ExcludedSeriesIds { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Gets or sets the days after the air date before an episode without a file counts as missing.
    /// Air dates have no time of day, so without a grace period an episode airing tonight
    /// would already count as missing this morning.
    /// </summary>
    public int GraceDays { get; set; } = DefaultGraceDays;

    /// <summary>
    /// Gets or sets the Sonarr base URL, e.g. http://localhost:8989. Empty disables the Sonarr button.
    /// </summary>
    public string SonarrUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Sonarr API key. Never sent to the web client outside the admin pages.
    /// </summary>
    public string SonarrApiKey { get; set; } = string.Empty;

    public static int SanitizeGraceDays(int value)
    {
        return Math.Clamp(value, 0, MaxGraceDays);
    }

    public static string SanitizePosition(string? value)
    {
        return value switch
        {
            "top-left" or "top-right" or "bottom-left" or "bottom-right" => value,
            _ => DefaultPosition
        };
    }

    public static string SanitizeColor(string? value, string fallback)
    {
        if (value is not { Length: 7 } || value[0] != '#')
        {
            return fallback;
        }

        for (int i = 1; i < 7; i++)
        {
            if (!Uri.IsHexDigit(value[i]))
            {
                return fallback;
            }
        }

        return value;
    }
}
