using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.Recommender.Cache;

/// <summary>
/// Wikidata franchise links of one library title.
/// </summary>
public sealed record WikidataLinks
{
    /// <summary>Gets the item QID.</summary>
    public string Qid { get; init; } = string.Empty;

    /// <summary>Gets the media franchise values (P8345).</summary>
    public IReadOnlyList<WikidataRef> Franchises { get; init; } = [];

    /// <summary>Gets the part-of-the-series values (P179).</summary>
    public IReadOnlyList<WikidataRef> Series { get; init; } = [];
}
