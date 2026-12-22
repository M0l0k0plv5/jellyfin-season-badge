using System.Globalization;
using Jellyfin.Plugin.SeasonBadge.Configuration;

namespace Jellyfin.Plugin.SeasonBadge.Posters;

/// <summary>
/// What is drawn on a poster.
/// </summary>
/// <param name="Text">"✓ 13" or "11/13".</param>
/// <param name="Color">Background, #rrggbb.</param>
/// <param name="Position">One of the four corners, e.g. top-left.</param>
public sealed record PosterBadge(string Text, string Color, string Position)
{
    /// <summary>
    /// Raise when the drawing changes, so that clients fetch the posters again.
    /// </summary>
    private const int DrawingVersion = 1;

    /// <summary>
    /// Gets what the look depends on: part of the image's cache tag.
    /// </summary>
    public string Signature => string.Create(CultureInfo.InvariantCulture, $"{DrawingVersion}|{Text}|{Color}|{Position}");

    /// <summary>
    /// The badge for these counts, or null if none is to be shown.
    /// </summary>
    public static PosterBadge? For(Counts? counts, PluginConfiguration config)
    {
        if (counts is null || counts.Total <= 0)
        {
            return null;
        }

        bool complete = counts.Have >= counts.Total;
        if (complete && config.HideComplete)
        {
            return null;
        }

        return new PosterBadge(
            complete
                ? string.Create(CultureInfo.InvariantCulture, $"✓ {counts.Total}")
                : string.Create(CultureInfo.InvariantCulture, $"{counts.Have}/{counts.Total}"),
            complete
                ? PluginConfiguration.SanitizeColor(config.CompleteColor, PluginConfiguration.DefaultCompleteColor)
                : PluginConfiguration.SanitizeColor(config.IncompleteColor, PluginConfiguration.DefaultIncompleteColor),
            PluginConfiguration.SanitizePosition(config.Position));
    }
}
