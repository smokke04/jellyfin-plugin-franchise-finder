using Jellyfin.Plugin.Recommender.Api;
using Jellyfin.Plugin.Recommender.Cache;
using Jellyfin.Plugin.Recommender.Library;
using Jellyfin.Plugin.Recommender.Sources;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.Recommender;

/// <summary>
/// Registers the plugin's services.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<CacheStore>();
        serviceCollection.Configure<RouteOptions>(o => o.ConstraintMap[RecommenderItemRouteConstraint.Name] = typeof(RecommenderItemRouteConstraint));
        serviceCollection.AddSingleton<TmdbClient>();
        serviceCollection.AddSingleton<WikidataClient>();
        serviceCollection.AddSingleton<LibraryIndex>();
        serviceCollection.AddSingleton<WatchStateService>();
        serviceCollection.AddSingleton<HiddenContinueStore>();
        serviceCollection.AddSingleton<ContinueWatchingService>();
    }
}
