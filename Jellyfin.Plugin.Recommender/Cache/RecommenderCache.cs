using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.Recommender.Cache;

/// <summary>
/// Everything the nightly refresh learned about the library. Keys are "movie:&lt;tmdb id&gt;" or "tv:&lt;tmdb id&gt;".
/// </summary>
public sealed record RecommenderCache
{
    /// <summary>Gets the cache format version.</summary>
    public int Version { get; init; } = 1;

    /// <summary>Gets when the cache was built.</summary>
    public DateTime RefreshedAt { get; init; }

    /// <summary>Gets the TMDB data per library title.</summary>
    public IReadOnlyDictionary<string, CachedTitle> Titles { get; init; } = new Dictionary<string, CachedTitle>();

    /// <summary>Gets the TMDB collections referenced by library titles, by collection id.</summary>
    public IReadOnlyDictionary<int, TmdbCollectionInfo> Collections { get; init; } = new Dictionary<int, TmdbCollectionInfo>();

    /// <summary>Gets the Wikidata franchise links per library title.</summary>
    public IReadOnlyDictionary<string, WikidataLinks> Wikidata { get; init; } = new Dictionary<string, WikidataLinks>();

    /// <summary>Gets facts about the Wikidata franchise/series values, by QID.</summary>
    public IReadOnlyDictionary<string, WikidataValue> WikidataValues { get; init; } = new Dictionary<string, WikidataValue>();

    /// <summary>Gets the merged franchise graph.</summary>
    public IReadOnlyList<Franchise> Franchises { get; init; } = [];
}
