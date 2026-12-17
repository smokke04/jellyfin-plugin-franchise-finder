using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.Recommender.Cache;

namespace Jellyfin.Plugin.Recommender.Recommendations;

/// <summary>
/// Content similarity between two titles from TMDB data: recommendations/similar links, shared keywords and genres.
/// </summary>
public static class TitleSimilarity
{
    /// <summary>TMDB genre id of Animation (movie and TV).</summary>
    public const int AnimationGenre = 16;

    /// <summary>
    /// Scores how similar <paramref name="b"/> is to <paramref name="a"/> (0 = unrelated, typically up to ~6).
    /// </summary>
    /// <param name="a">The title being viewed.</param>
    /// <param name="b">The candidate.</param>
    /// <returns>The score.</returns>
    public static double Score(CachedTitle a, CachedTitle b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var score = (3.0 * RankWeight(a.Recommendations, b.Key))
            + (1.0 * RankWeight(a.Similar, b.Key)) // TMDB "similar" is noisy (Shrek the Third ~ Star Wars)
            + (1.5 * RankWeight(b.Recommendations, a.Key))
            + (4.0 * Jaccard(a.KeywordIds, b.KeywordIds))
            + (1.0 * Jaccard(a.Genres, b.Genres));

        // Animation next to live action (Shrek on a Star Wars page) is the most jarring mismatch: gate it hard.
        if (a.Genres.Contains(AnimationGenre) != b.Genres.Contains(AnimationGenre))
        {
            score *= 0.35;
        }

        return score;
    }

    private static double RankWeight(IReadOnlyList<string> list, string key)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], key, StringComparison.Ordinal))
            {
                return 1.0 - (0.5 * i / list.Count); // first = 1, last = 0.5
            }
        }

        return 0;
    }

    private static double Jaccard(IReadOnlyList<int> x, IReadOnlyList<int> y)
    {
        if (x.Count == 0 || y.Count == 0)
        {
            return 0;
        }

        var inter = x.Intersect(y).Count();
        return inter == 0 ? 0 : (double)inter / x.Union(y).Count();
    }
}
