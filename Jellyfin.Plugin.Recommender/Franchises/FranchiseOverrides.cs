using System.Collections.Generic;

namespace Jellyfin.Plugin.Recommender.Franchises;

/// <summary>
/// The manual overrides file (overrides.json in the plugin data folder). It always wins over the automatic sources.
/// </summary>
public sealed record FranchiseOverrides
{
    /// <summary>Gets per-franchise overrides, keyed by franchise id (e.g. "wd:Q462") or by its automatic name.</summary>
    public IReadOnlyDictionary<string, FranchiseOverride> Franchises { get; init; } = new Dictionary<string, FranchiseOverride>();

    /// <summary>Gets groups of franchise ids or names to merge into one (the first one's id and name win).</summary>
    public IReadOnlyList<IReadOnlyList<string>> Merge { get; init; } = [];
}
