using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.Recommender.Cache;

/// <summary>
/// A merged franchise, with members sorted by tier, then release date.
/// </summary>
public sealed record Franchise
{
    /// <summary>Gets the stable id ("wd:Q462", "col:10" or "title:movie:11"); the overrides file refers to it.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets the display name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether this is a big franchise (3+ TMDB collections, e.g. the MCU), where the rest of the franchise is ordered by similarity instead of release date.</summary>
    public bool IsBig { get; init; }

    /// <summary>Gets the members.</summary>
    public IReadOnlyList<FranchiseMember> Members { get; init; } = [];
}
