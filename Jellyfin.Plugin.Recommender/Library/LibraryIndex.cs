using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.Recommender.Library;

/// <summary>
/// Maps cache keys ("movie:11", "tv:4194") to library items and back. Rebuilt at most every few minutes.
/// </summary>
public sealed class LibraryIndex
{
    private static readonly TimeSpan _maxAge = TimeSpan.FromMinutes(5);
    private readonly ILibraryManager _libraryManager;
    private readonly object _lock = new();
    private LibrarySnapshot? _snapshot;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryIndex"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    public LibraryIndex(ILibraryManager libraryManager)
    {
        _libraryManager = libraryManager;
    }

    /// <summary>
    /// Gets the current snapshot.
    /// </summary>
    /// <returns>The snapshot.</returns>
    public LibrarySnapshot Get()
    {
        lock (_lock)
        {
            if (_snapshot is null || DateTime.UtcNow - _snapshot.BuiltAt > _maxAge)
            {
                _snapshot = Build();
            }

            return _snapshot;
        }
    }

    /// <summary>
    /// Gets the cache key for a movie or series (episodes and seasons map to their series).
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The key, or null without a TMDB id.</returns>
    public static string? KeyOf(BaseItem? item)
    {
        var target = item switch
        {
            Episode e => e.Series,
            Season s => s.Series,
            _ => item,
        };
        var id = target?.GetProviderId(MetadataProvider.Tmdb);
        return target switch
        {
            _ when string.IsNullOrEmpty(id) => null,
            Movie => "movie:" + id,
            Series => "tv:" + id,
            _ => null,
        };
    }

    private LibrarySnapshot Build()
    {
        var items = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            Recursive = true,
            IsVirtualItem = false,
        });
        var byKey = new Dictionary<string, BaseItem>(StringComparer.Ordinal);
        foreach (var item in items.OrderBy(i => i.DateCreated))
        {
            if (KeyOf(item) is string key)
            {
                byKey.TryAdd(key, item); // several versions of one title: keep the oldest entry
            }
        }

        var episodes = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Episode],
            Recursive = true,
            IsVirtualItem = false,
        }).OfType<Episode>().ToList();

        return new LibrarySnapshot(DateTime.UtcNow, byKey, episodes);
    }
}
