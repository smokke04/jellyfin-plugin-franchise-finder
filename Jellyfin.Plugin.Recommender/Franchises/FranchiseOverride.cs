using System.Collections.Generic;

namespace Jellyfin.Plugin.Recommender.Franchises;

/// <summary>
/// Overrides for one franchise. Title keys are "movie:&lt;tmdb id&gt;" or "tv:&lt;tmdb id&gt;".
/// </summary>
public sealed record FranchiseOverride
{
    /// <summary>Gets a new display name.</summary>
    public string? Name { get; init; }

    /// <summary>Gets titles to add (they leave any other franchise).</summary>
    public IReadOnlyList<string> Add { get; init; } = [];

    /// <summary>Gets titles to remove.</summary>
    public IReadOnlyList<string> Remove { get; init; } = [];

    /// <summary>Gets titles forced into the main tier.</summary>
    public IReadOnlyList<string> Main { get; init; } = [];

    /// <summary>Gets titles forced into the spin-off tier.</summary>
    public IReadOnlyList<string> SpinOffs { get; init; } = [];

    /// <summary>Gets a value forcing "big franchise" ordering (rest of the franchise by similarity) on or off.</summary>
    public bool? Big { get; init; }

    /// <summary>Gets titles forced into the extras tier.</summary>
    public IReadOnlyList<string> Extras { get; init; } = [];
}
