using System.Collections.Generic;
using Jellyfin.Plugin.Recommender.Cache;

namespace Jellyfin.Plugin.Recommender.Recommendations;

/// <summary>
/// The two detail-page rows, as title keys.
/// </summary>
/// <param name="Franchise">The title's franchise, or null.</param>
/// <param name="FranchiseKeys">"More from &lt;Franchise&gt;" (empty without a franchise).</param>
/// <param name="SimilarKeys">"More like this".</param>
public sealed record DetailRows(Franchise? Franchise, IReadOnlyList<string> FranchiseKeys, IReadOnlyList<string> SimilarKeys);
