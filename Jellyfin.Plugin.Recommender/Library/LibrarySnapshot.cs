using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;

namespace Jellyfin.Plugin.Recommender.Library;

/// <summary>
/// An immutable view of the library.
/// </summary>
/// <param name="BuiltAt">When it was built.</param>
/// <param name="ByKey">Movies and series by key.</param>
/// <param name="Episodes">All episodes (for series watch state).</param>
public sealed record LibrarySnapshot(DateTime BuiltAt, IReadOnlyDictionary<string, BaseItem> ByKey, IReadOnlyList<Episode> Episodes)
{
    /// <summary>Gets the keys in the library.</summary>
    public IReadOnlySet<string> Keys { get; } = ByKey.Keys.ToHashSet(StringComparer.Ordinal);
}
