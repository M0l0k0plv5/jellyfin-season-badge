using System.Reflection;
using MediaBrowser.Controller.Drawing;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SeasonBadge.Posters;

/// <summary>
/// Stands in front of Jellyfin's image processor: every poster and every image tag comes from there. A proxy instead
/// of a class of its own, so that a server version with more methods than this one knows still starts.
/// Whatever goes wrong here, the image goes out as it is.
/// </summary>
public class ImageProcessorProxy : DispatchProxy
{
    private IImageProcessor _inner = null!;
    private IServiceProvider _services = null!;
    private ILogger _logger = null!;

    /// <summary>
    /// Puts the proxy in place of the registered image processor.
    /// </summary>
    public static void Register(IServiceCollection services)
    {
        ServiceDescriptor? original = services.LastOrDefault(d => d.ServiceType == typeof(IImageProcessor));
        if (original?.ImplementationType is not Type type || original.Lifetime != ServiceLifetime.Singleton)
        {
            return; // not registered as known: left alone
        }

        services.Remove(original);
        services.AddSingleton(type);
        services.AddSingleton(provider =>
        {
            IImageProcessor inner = (IImageProcessor)provider.GetRequiredService(type);
            ILogger logger = provider.GetRequiredService<ILogger<ImageProcessorProxy>>();
            try
            {
                return Wrap(inner, provider, logger);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Season Badge: no badges in posters");
                return inner;
            }
        });
    }

    internal static IImageProcessor Wrap(IImageProcessor inner, IServiceProvider services, ILogger logger)
    {
        IImageProcessor result = Create<IImageProcessor, ImageProcessorProxy>();
        ImageProcessorProxy proxy = (ImageProcessorProxy)(object)result;
        proxy._inner = inner;
        proxy._services = services;
        proxy._logger = logger;
        return result;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        object? result = targetMethod!.Invoke(_inner, BindingFlags.DoNotWrapExceptions, null, args, null);
        return (targetMethod.Name, args) switch
        {
            (nameof(IImageProcessor.GetImageCacheTag), [BaseItem item, ItemImageInfo { Type: ImageType.Primary }]) when result is string tag
                => GetBadge(item) is { } badge ? PosterBadgeService.Tag(tag, badge) : tag,
            (nameof(IImageProcessor.ProcessImage), [ImageProcessingOptions { Item: Series or Season, Image.Type: ImageType.Primary } options])
                when result is Task<(string Path, string? MimeType, DateTime DateModified)> image
                => AddBadgeAsync(options.Item, image),
            _ => result
        };
    }

    private PosterBadge? GetBadge(BaseItem item)
    {
        if (item is not (Series or Season))
        {
            return null;
        }

        try
        {
            // Asked for only now: it needs the library, which needs the image processor
            return _services.GetRequiredService<PosterBadgeService>().GetBadge(item);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Season Badge: no badge for {Name}", item.Name);
            return null;
        }
    }

    private async Task<(string Path, string? MimeType, DateTime DateModified)> AddBadgeAsync(
        BaseItem item, Task<(string Path, string? MimeType, DateTime DateModified)> image)
    {
        (string Path, string? MimeType, DateTime DateModified) original = await image.ConfigureAwait(false);
        if (GetBadge(item) is not { } badge)
        {
            return original;
        }

        try
        {
            return await _services.GetRequiredService<PosterBadgeService>().AddBadgeAsync(original, badge).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Season Badge: could not draw the badge for {Name}", item.Name);
            return original;
        }
    }
}
