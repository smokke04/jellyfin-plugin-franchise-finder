using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.Recommender.Cache;

namespace Jellyfin.Plugin.Recommender.Recommendations;

/// <summary>
/// Builds the detail-page rows (PLAN.md, "Detail page rows").
/// </summary>
public static class DetailRowsBuilder
{
    /// <summary>Maximum titles in "More like this".</summary>
    public const int MaxSimilar = 20;

    /// <summary>At most this many titles from any one other franchise in "More like this".</summary>
    public const int MaxPerOtherFranchise = 2;

    /// <summary>A franchise row with fewer titles than this is folded into the front of "More like this".</summary>
    public const int MinFranchiseRow = 4;

    /// <summary>Candidates scoring below this are not similar enough to show.</summary>
    public const double MinSimilarScore = 0.35;

    /// <summary>
    /// Builds both rows for one title.
    /// </summary>
    /// <param name="cache">The cache.</param>
    /// <param name="key">The title being viewed.</param>
    /// <param name="inLibrary">Keys currently in the library (the cache may be up to a day old).</param>
    /// <param name="watch">The viewing user's state per key.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The rows.</returns>
    public static DetailRows Build(RecommenderCache cache, string key, IReadOnlySet<string> inLibrary, Func<string, WatchState> watch, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(inLibrary);
        ArgumentNullException.ThrowIfNull(watch);
        if (!cache.Titles.TryGetValue(key, out var me))
        {
            return new DetailRows(null, [], []);
        }

        var franchiseOf = new Dictionary<string, Franchise>(StringComparer.Ordinal);
        foreach (var f in cache.Franchises)
        {
            foreach (var m in f.Members)
            {
                franchiseOf[m.Key] = f;
            }
        }

        franchiseOf.TryGetValue(key, out var franchise);
        var franchiseKeys = franchise is null ? [] : FranchiseRow(cache, franchise, me, inLibrary, watch);
        var similar = SimilarRow(cache, me, franchise, franchiseOf, inLibrary, watch, now);
        if (franchiseKeys.Count is > 0 and < MinFranchiseRow)
        {
            // Two or three titles don't deserve a row of their own: they lead "More like this" instead.
            return new DetailRows(franchise, [], franchiseKeys.Concat(similar).Take(MaxSimilar).ToList());
        }

        return new DetailRows(franchise, franchiseKeys, similar);
    }

    /// <summary>
    /// Orders titles in "next up" order: the first unwatched title after the most recently watched one goes first,
    /// then the rest in their given order.
    /// </summary>
    /// <param name="ordered">Titles in release (or story) order.</param>
    /// <param name="watch">The user's state per key.</param>
    /// <returns>The reordered keys.</returns>
    public static IReadOnlyList<string> NextUp(IReadOnlyList<string> ordered, Func<string, WatchState> watch)
    {
        ArgumentNullException.ThrowIfNull(ordered);
        ArgumentNullException.ThrowIfNull(watch);
        var last = -1;
        DateTime? lastDate = null;
        for (var i = 0; i < ordered.Count; i++)
        {
            var w = watch(ordered[i]);
            if (w.Watched && (lastDate is null || (w.LastPlayed ?? DateTime.MinValue) >= lastDate))
            {
                last = i;
                lastDate = w.LastPlayed ?? DateTime.MinValue;
            }
        }

        var next = -1;
        for (var i = last + 1; i < ordered.Count && last >= 0; i++)
        {
            if (!watch(ordered[i]).Watched)
            {
                next = i;
                break;
            }
        }

        var result = ordered.ToList();
        if (next > 0)
        {
            result.RemoveAt(next);
            result.Insert(0, ordered[next]);
        }

        return result;
    }

    private static List<string> FranchiseRow(RecommenderCache cache, Franchise franchise, CachedTitle me, IReadOnlySet<string> inLibrary, Func<string, WatchState> watch)
    {
        var members = franchise.Members.Where(m => inLibrary.Contains(m.Key) && cache.Titles.ContainsKey(m.Key)).ToList();
        var myTier = franchise.Members.First(m => m.Key == me.Key).Tier;

        // Own group: the title's own collection (Iron Man → Iron Man Collection), else the franchise's main tier (Rogue One → the saga).
        bool InOwnGroup(FranchiseMember m) => me.CollectionId is int c && myTier != FranchiseTier.Extra
            ? cache.Titles[m.Key].CollectionId == c
            : m.Tier == FranchiseTier.Main;

        // On a member of the group, what comes next is the next entry after *this* one (Episode III → IV, V, VI, I, II).
        // Otherwise (Rogue One → the saga) the user's own next-up: first unwatched after their most recent one.
        var group = members.Where(InOwnGroup).Select(m => m.Key).ToList();
        var at = group.IndexOf(me.Key);
        IReadOnlyList<string> own = at >= 0 ? group.Skip(at + 1).Concat(group.Take(at)).ToList() : NextUp(group, watch);
        var ownSet = own.ToHashSet(StringComparer.Ordinal);
        var rest = members.Where(m => !ownSet.Contains(m.Key) && m.Tier != FranchiseTier.Extra);
        rest = franchise.IsBig
            ? rest.OrderByDescending(m => TitleSimilarity.Score(me, cache.Titles[m.Key])).ThenBy(m => cache.Titles[m.Key].ReleaseDate ?? "9999", StringComparer.Ordinal)
            : rest.OrderBy(m => m.Tier).ThenBy(m => cache.Titles[m.Key].ReleaseDate ?? "9999", StringComparer.Ordinal);
        var extras = members.Where(m => !ownSet.Contains(m.Key) && m.Tier == FranchiseTier.Extra).Select(m => m.Key);

        return own.Concat(rest.Select(m => m.Key)).Concat(extras).Where(k => k != me.Key).ToList();
    }

    private static List<string> SimilarRow(
        RecommenderCache cache,
        CachedTitle me,
        Franchise? franchise,
        Dictionary<string, Franchise> franchiseOf,
        IReadOnlySet<string> inLibrary,
        Func<string, WatchState> watch,
        DateTime now)
    {
        var exclude = franchise?.Members.Select(m => m.Key).ToHashSet(StringComparer.Ordinal) ?? [];
        exclude.Add(me.Key);
        var scored = new List<(string Key, double Score)>();
        foreach (var k in inLibrary)
        {
            if (exclude.Contains(k) || !cache.Titles.TryGetValue(k, out var t))
            {
                continue;
            }

            var w = watch(k);
            if (w.InProgress)
            {
                continue; // already in Continue Watching
            }

            var score = TitleSimilarity.Score(me, t);
            if (score < MinSimilarScore)
            {
                continue;
            }

            score *= RecentlyWatchedFactor(w, now);
            score += 0.1 * Math.Clamp((t.VoteAverage - 6.5) / 2.0, -1, 1); // small quality tie-breaker
            scored.Add((k, score));
        }

        var perFranchise = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var (k, _) in scored.OrderByDescending(x => x.Score).ThenBy(x => x.Key, StringComparer.Ordinal))
        {
            if (franchiseOf.TryGetValue(k, out var other))
            {
                var n = perFranchise.GetValueOrDefault(other.Id);
                if (n >= MaxPerOtherFranchise)
                {
                    continue;
                }

                perFranchise[other.Id] = n + 1;
            }

            result.Add(k);
            if (result.Count == MaxSimilar)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>
    /// Down-weights recently watched titles; the penalty fades (half-life ~2 months) so favourites come back.
    /// </summary>
    /// <param name="w">The watch state.</param>
    /// <param name="now">The current time.</param>
    /// <returns>A factor in (0.3, 1].</returns>
    public static double RecentlyWatchedFactor(WatchState w, DateTime now)
    {
        if (w.LastPlayed is not DateTime last)
        {
            return w.Played ? 0.85 : 1.0; // marked played, date unknown: mild
        }

        var days = Math.Max(0, (now - last).TotalDays);
        return 1.0 - (0.7 * Math.Pow(0.5, days / 60.0));
    }
}
