using System.Security.Cryptography;
using System.Text;
using Jellyfin.Plugin.SeasonBadge.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace Jellyfin.Plugin.SeasonBadge.Posters;

/// <summary>
/// Puts badges into the posters the server hands out, so that every app shows them. The original images stay as they
/// are: the ones with a badge are kept in the server's cache folder.
/// </summary>
public sealed class PosterBadgeService
{
    private readonly BadgeCounts _counts;
    private readonly string _folder;
    private readonly ILogger<PosterBadgeService> _logger;

    public PosterBadgeService(BadgeCounts counts, IApplicationPaths paths, ILogger<PosterBadgeService> logger)
    {
        _counts = counts;
        _folder = Path.Combine(paths.CachePath, "season-badge");
        _logger = logger;
    }

    /// <summary>
    /// The badge a series or season gets, or null.
    /// </summary>
    public PosterBadge? GetBadge(BaseItem item)
    {
        PluginConfiguration? config = Plugin.Instance?.Configuration;
        if (config is null
            || !config.BadgesInPosters
            || !(item is Series ? config.ShowOnSeries : item is Season && config.ShowOnSeasons))
        {
            return null;
        }

        return PosterBadge.For(_counts.Get(item, null, config), config);
    }

    /// <summary>
    /// The tag clients keep an image under: another one as soon as the badge changes.
    /// </summary>
    public static string Tag(string original, PosterBadge badge) => Hash(original + "|" + badge.Signature);

    /// <summary>
    /// Returns the file of an image with the badge, drawn on first use.
    /// </summary>
    public async Task<(string Path, string? MimeType, DateTime DateModified)> AddBadgeAsync(
        (string Path, string? MimeType, DateTime DateModified) image, PosterBadge badge)
    {
        SKEncodedImageFormat? format = image.MimeType switch
        {
            "image/jpeg" => SKEncodedImageFormat.Jpeg,
            "image/png" => SKEncodedImageFormat.Png,
            "image/webp" => SKEncodedImageFormat.Webp,
            _ => null
        };
        if (format is null)
        {
            return image;
        }

        string file = Path.Combine(_folder, Hash(image.Path + "|" + File.GetLastWriteTimeUtc(image.Path).Ticks + "|" + badge.Signature) + "." + format.ToString()!.ToLowerInvariant());
        if (!File.Exists(file))
        {
            byte[]? drawn = PosterPainter.Draw(await File.ReadAllBytesAsync(image.Path).ConfigureAwait(false), format.Value, badge);
            if (drawn is null)
            {
                return image;
            }

            Directory.CreateDirectory(_folder);
            string temp = file + "." + Guid.NewGuid().ToString("N");
            await File.WriteAllBytesAsync(temp, drawn).ConfigureAwait(false);
            File.Move(temp, file, true); // whole or not at all, also when two clients ask at once
            _logger.LogDebug("Season Badge: drew {Badge} into {Path}", badge.Text, image.Path);
        }

        DateTime written = File.GetLastWriteTimeUtc(file);
        return (file, image.MimeType, written > image.DateModified ? written : image.DateModified);
    }

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0, 16));
}
