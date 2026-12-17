using System;
using Jellyfin.Plugin.Recommender.Cache;
using Jellyfin.Plugin.Recommender.Library;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.Recommender.Api;

/// <summary>
/// Route constraint "recommenderitem": matches only items the recommender has data for (library movies and series,
/// and their seasons/episodes), and only while "More like this everywhere" is on. Everything else falls through to
/// Jellyfin's own endpoint.
/// </summary>
public sealed class RecommenderItemRouteConstraint : IRouteConstraint
{
    /// <summary>The constraint name used in route templates.</summary>
    public const string Name = "recommenderitem";

    /// <inheritdoc />
    public bool Match(HttpContext? httpContext, IRouter? route, string routeKey, RouteValueDictionary values, RouteDirection routeDirection)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (httpContext is null
            || Plugin.Instance?.Configuration.OverrideSimilarItems != true
            || !values.TryGetValue(routeKey, out var raw)
            || !Guid.TryParse(Convert.ToString(raw, System.Globalization.CultureInfo.InvariantCulture), out var id))
        {
            return false;
        }

        var libraryManager = httpContext.RequestServices.GetService<ILibraryManager>();
        var store = httpContext.RequestServices.GetService<CacheStore>();
        var key = LibraryIndex.KeyOf(libraryManager?.GetItemById(id));
        return key is not null && store is not null && store.Current.Titles.ContainsKey(key);
    }
}
