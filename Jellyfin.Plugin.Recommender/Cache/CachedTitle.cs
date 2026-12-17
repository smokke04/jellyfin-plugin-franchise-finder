using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.Recommender.Cache;

/// <summary>
/// TMDB data for one movie or series.
/// </summary>
public sealed record CachedTitle
{
    /// <summary>Gets the key ("movie:11", "tv:4194").</summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>Gets when this title was last fetched from TMDB (drives the incremental refresh).</summary>
    public DateTime FetchedAt { get; init; }

    /// <summary>Gets the TMDB title.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Gets the release or first-air date (yyyy-MM-dd), if known.</summary>
    public string? ReleaseDate { get; init; }

    /// <summary>Gets the TMDB collection id (movies only).</summary>
    public int? CollectionId { get; init; }

    /// <summary>Gets the TMDB genre ids.</summary>
    public IReadOnlyList<int> Genres { get; init; } = [];

    /// <summary>Gets the TMDB keyword ids.</summary>
    public IReadOnlyList<int> KeywordIds { get; init; } = [];

    /// <summary>Gets the TMDB keyword names (lower case).</summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    /// <summary>Gets the TMDB recommendations as keys (may include titles outside the library).</summary>
    public IReadOnlyList<string> Recommendations { get; init; } = [];

    /// <summary>Gets the TMDB similar titles as keys (may include titles outside the library).</summary>
    public IReadOnlyList<string> Similar { get; init; } = [];

    /// <summary>Gets the TMDB vote average.</summary>
    public double VoteAverage { get; init; }

    /// <summary>Gets the TMDB vote count.</summary>
    public int VoteCount { get; init; }
}
