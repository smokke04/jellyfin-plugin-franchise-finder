using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.Recommender.Cache;

/// <summary>
/// A TMDB collection.
/// </summary>
public sealed record TmdbCollectionInfo
{
    /// <summary>Gets the collection id.</summary>
    public int Id { get; init; }

    /// <summary>Gets the collection name, e.g. "Star Wars Collection".</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the parts as keys, in TMDB order.</summary>
    public IReadOnlyList<string> Parts { get; init; } = [];
}
