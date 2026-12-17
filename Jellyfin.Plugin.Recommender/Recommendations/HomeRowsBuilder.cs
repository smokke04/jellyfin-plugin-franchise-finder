using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.Recommender.Cache;

namespace Jellyfin.Plugin.Recommender.Recommendations;

/// <summary>
/// Builds the per-user home rows: top picks, two "Because you watched" rows, and next in your franchises (opt-in, last).
/// </summary>
public static class HomeRowsBuilder
{
    /// <summary>Number of "Because you watched" rows.</summary>
    public const int BecauseRows = 2;

    /// <summary>A "Because you watched" row needs at least this many titles.</summary>
    public const int MinBecauseItems = 4;

    /// <summary>Only titles watched within this window seed a "Because you watched" row.</summary>
    public static readonly TimeSpan BecauseWindow = TimeSpan.FromDays(120);

    /// <summary>
    /// Builds the rows.
    /// </summary>
    /// <param name="cache">The cache.</param>
    /// <param name="inLibrary">Keys in the library.</param>
    /// <param name="watch">The user's watch state.</param>
    /// <param name="favourites">The user's favourites.</param>
    /// <param name="now">The current time.</param>
    /// <param name="nextUpEnabled">The user's next-in-franchise setting.</param>
    /// <returns>Non-empty rows in display order.</returns>
    public static IReadOnlyList<HomeRow> Build(
        RecommenderCache cache,
        IReadOnlySet<string> inLibrary,
        IReadOnlyDictionary<string, WatchState> watch,
        IReadOnlySet<string> favourites,
        DateTime now,
        bool nextUpEnabled)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(watch);
        WatchState W(string k) => watch.TryGetValue(k, out var w) ? w : WatchState.None;
        var rows = new List<HomeRow>();

        var nextUp = nextUpEnabled ? TopPicksBuilder.NextInFranchises(cache, inLibrary, W).Take(12).ToList() : [];

        var picks = TopPicksBuilder.Build(cache, inLibrary, watch, favourites, now, 20 + nextUp.Count, includeNextUp: false)
            .Where(k => !nextUp.Contains(k))
            .Take(20)
            .ToList();
        if (picks.Count > 0)
        {
            rows.Add(new HomeRow("toppicks", null, picks));
        }

        // Seeds: most recently watched titles, one per franchise.
        var franchiseOf = cache.Franchises.SelectMany(f => f.Members.Select(m => (m.Key, f.Id))).ToDictionary(x => x.Key, x => x.Id, StringComparer.Ordinal);
        var usedFranchises = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, state) in watch.Where(kv => kv.Value.LastPlayed is DateTime lp && now - lp < BecauseWindow && inLibrary.Contains(kv.Key)).OrderByDescending(kv => kv.Value.LastPlayed))
        {
            if (rows.Count(r => r.Kind == "because") >= BecauseRows)
            {
                break;
            }

            var f = franchiseOf.GetValueOrDefault(key) ?? "title:" + key;
            if (!usedFranchises.Add(f))
            {
                continue;
            }

            var similar = DetailRowsBuilder.Build(cache, key, inLibrary, W, now).SimilarKeys;
            if (similar.Count >= MinBecauseItems)
            {
                rows.Add(new HomeRow("because", key, similar));
            }
        }

        // "Next in your franchises" (opt-in) comes last.
        if (nextUp.Count > 0)
        {
            rows.Add(new HomeRow("nextup", null, nextUp));
        }

        return rows;
    }
}
