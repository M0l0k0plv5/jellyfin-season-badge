using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.SeasonBadge.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    public const string DefaultPosition = "top-left";
    public const string DefaultCompleteColor = "#2e7d32";
    public const string DefaultIncompleteColor = "#c62828";

    public bool ShowOnSeasons { get; set; } = true;

    public bool ShowOnSeries { get; set; } = true;

    public bool IncludeSpecials { get; set; }

    public bool HideComplete { get; set; }

    public bool HighlightMissingEpisodes { get; set; } = true;

    public string Position { get; set; } = DefaultPosition;

    public string CompleteColor { get; set; } = DefaultCompleteColor;

    public string IncompleteColor { get; set; } = DefaultIncompleteColor;

    public string[] ExcludedLibraryIds { get; set; } = Array.Empty<string>();

    public string[] ExcludedSeriesIds { get; set; } = Array.Empty<string>();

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
