using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.Recommender.Cache;

/// <summary>
/// Facts about a Wikidata franchise or series value, used to drop lists and catalogues.
/// </summary>
public sealed record WikidataValue
{
    /// <summary>Gets how many Wikidata items point at this value through P8345 or P179.</summary>
    public int MemberCount { get; init; }

    /// <summary>Gets the English labels of the value's "instance of" (P31) classes.</summary>
    public IReadOnlyList<string> Types { get; init; } = [];
}
