using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.Recommender.Cache;

namespace Jellyfin.Plugin.Recommender.Recommendations;

/// <summary>
/// Per-user "Top picks": next entries of franchises the user is following first, then titles similar to what they
/// watched and liked (recent and favourite titles count more), with at most two titles per franchise.
/// </summary>
public static class TopPicksBuilder
{
    /// <summary>At most this many "next in franchise" titles lead the list.</summary>
    public const int MaxNextUp = 3;

    /// <summary>
    /// Builds the list.
    /// </summary>
    /// <param name="cache">The cache.</param>
    /// <param name="inLibrary">Keys currently in the library.</param>
    /// <param name="watch">The user's watch state per key.</param>
    /// <param name="favourites">The user's favourite keys.</param>
    /// <param name="now">The current time.</param>
    /// <param name="limit">The maximum length.</param>
    /// <param name="includeNextUp">Whether "next in franchise" titles lead the list (per-user setting).</param>
    /// <returns>Keys, best first.</returns>
    public static IReadOnlyList<string> Build(
        RecommenderCache cache,
        IReadOnlySet<string> inLibrary,
        IReadOnlyDictionary<string, WatchState> watch,
        IReadOnlySet<string> favourites,
        DateTime now,
        int limit,
        bool includeNextUp = true)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(inLibrary);
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentNullException.ThrowIfNull(favourites);
        WatchState W(string k) => watch.TryGetValue(k, out var w) ? w : WatchState.None;

        var franchiseOf = new Dictionary<string, Franchise>(StringComparer.Ordinal);
        foreach (var f in cache.Franchises)
        {
            foreach (var m in f.Members)
            {
                franchiseOf[m.Key] = f;
            }
        }

        var result = new List<string>();
        var perFranchise = new Dictionary<string, int>(StringComparer.Ordinal);
        bool TryAdd(string key)
        {
            if (result.Contains(key))
            {
                return false;
            }

            if (franchiseOf.TryGetValue(key, out var f))
            {
                var n = perFranchise.GetValueOrDefault(f.Id);
                if (n >= DetailRowsBuilder.MaxPerOtherFranchise)
                {
                    return false;
                }

                perFranchise[f.Id] = n + 1;
            }

            result.Add(key);
            return true;
        }

        if (includeNextUp)
        {
            foreach (var key in NextInFranchises(cache, inLibrary, W).Take(MaxNextUp))
            {
                TryAdd(key);
            }
        }

        // Seeds: everything watched or favourited, weighted by recency and affection.
        var seeds = new List<(CachedTitle Title, double Weight)>();
        foreach (var key in watch.Keys.Concat(favourites).Distinct())
        {
            if (!cache.Titles.TryGetValue(key, out var t))
            {
                continue;
            }

            var w = W(key);
            var weight = (favourites.Contains(key) ? 2.0 : 0) + (w.Played ? 1.0 : w.Watched ? 0.5 : 0);
            var recency = w.LastPlayed is DateTime lp ? 0.3 + (0.7 * Math.Pow(0.5, Math.Max(0, (now - lp).TotalDays) / 180.0)) : 0.5;
            seeds.Add((t, weight * recency));
        }

        var scored = new List<(string Key, double Score)>();
        foreach (var key in inLibrary)
        {
            if (!cache.Titles.TryGetValue(key, out var t))
            {
                continue;
            }

            var w = W(key);
            if (w.InProgress)
            {
                continue; // already in Continue Watching / Next Up
            }

            var quality = 0.15 * Math.Clamp((t.VoteAverage - 6.5) / 2.0, -1, 1) * Math.Min(1, Math.Log10(t.VoteCount + 1) / 3);
            var score = seeds.Count == 0
                ? quality // cold start: well-rated titles
                : seeds.Sum(s => s.Weight * TitleSimilarity.Score(s.Title, t)) + quality;
            score *= DetailRowsBuilder.RecentlyWatchedFactor(w, now);
            scored.Add((key, score));
        }

        foreach (var (key, _) in scored.OrderByDescending(x => x.Score).ThenBy(x => x.Key, StringComparer.Ordinal))
        {
            if (result.Count >= limit)
            {
                break;
            }

            TryAdd(key);
        }

        return result.Take(limit).ToList();
    }

    /// <summary>
    /// For each franchise the user has watched something of (most recent first), the next unwatched entry after the
    /// most recently watched one, in franchise order (main, then spin-offs; extras never).
    /// </summary>
    /// <param name="cache">The cache.</param>
    /// <param name="inLibrary">Keys currently in the library.</param>
    /// <param name="watch">The user's state per key.</param>
    /// <returns>Keys.</returns>
    public static IEnumerable<string> NextInFranchises(RecommenderCache cache, IReadOnlySet<string> inLibrary, Func<string, WatchState> watch)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(inLibrary);
        ArgumentNullException.ThrowIfNull(watch);
        var found = new List<(string Key, DateTime Last)>();
        foreach (var f in cache.Franchises)
        {
            // Extras (Holiday Special, Lego) are never "next".
            var keys = f.Members.Where(m => m.Tier != FranchiseTier.Extra && inLibrary.Contains(m.Key)).Select(m => m.Key).ToList();
            var last = keys.Select(k => watch(k).LastPlayed).OfType<DateTime>().DefaultIfEmpty().Max();
            if (last == default || keys.All(k => watch(k).Watched))
            {
                continue;
            }

            var next = DetailRowsBuilder.NextUp(keys, watch)[0];
            if (!watch(next).Watched)
            {
                found.Add((next, last));
            }
        }

        return found.OrderByDescending(x => x.Last).Select(x => x.Key);
    }
}
