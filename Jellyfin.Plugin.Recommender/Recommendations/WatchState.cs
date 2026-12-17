using System;

namespace Jellyfin.Plugin.Recommender.Recommendations;

/// <summary>
/// What a user has done with one title.
/// </summary>
/// <param name="Played">Whether it is marked played (series: fully watched).</param>
/// <param name="InProgress">Whether it is partly watched (already in Continue Watching).</param>
/// <param name="LastPlayed">When it was last played, if ever.</param>
public readonly record struct WatchState(bool Played, bool InProgress, DateTime? LastPlayed)
{
    /// <summary>Gets the state of a title never touched.</summary>
    public static WatchState None => default;

    /// <summary>Gets a value indicating whether the title was ever watched (fully or partly).</summary>
    public bool Watched => Played || LastPlayed is not null;
}
