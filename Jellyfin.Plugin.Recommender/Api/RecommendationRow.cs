using System.Collections.Generic;
using MediaBrowser.Model.Dto;

namespace Jellyfin.Plugin.Recommender.Api;

/// <summary>
/// One row of recommendations.
/// </summary>
public sealed class RecommendationRow
{
    /// <summary>Gets the row kind ("franchise", "similar").</summary>
    public string Kind { get; init; } = string.Empty;

    /// <summary>Gets the row title.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the row shows the title's franchise (so jellyfin-web's own "Collections" section is redundant).</summary>
    public bool CoversFranchise { get; init; }

    /// <summary>Gets the items.</summary>
    public IReadOnlyList<BaseItemDto> Items { get; init; } = [];
}
