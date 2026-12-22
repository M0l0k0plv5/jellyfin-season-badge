using Jellyfin.Plugin.SeasonBadge.Posters;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.SeasonBadge;

public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<StatsService>();
        serviceCollection.AddSingleton<PlaceholderService>();
        serviceCollection.AddSingleton<BadgeCounts>();
        serviceCollection.AddSingleton<PosterBadgeService>();
        ImageProcessorProxy.Register(serviceCollection);
    }
}
