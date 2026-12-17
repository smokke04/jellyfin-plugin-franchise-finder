using System;
using System.Collections.Generic;
using Jellyfin.Plugin.Recommender.Recommendations;

namespace Jellyfin.Plugin.Recommender.Library;

/// <summary>
/// One user's relationship with the library.
/// </summary>
/// <param name="States">Watch state per key (missing = never touched).</param>
/// <param name="Favourites">Favourite keys.</param>
/// <param name="NextEpisode">Per series key, the episode to play next (first unplayed, specials excluded).</param>
public sealed record UserLibraryState(
    IReadOnlyDictionary<string, WatchState> States,
    IReadOnlySet<string> Favourites,
    IReadOnlyDictionary<string, Guid> NextEpisode);
