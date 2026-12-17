using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.Recommender.Cache;
using Jellyfin.Plugin.Recommender.Franchises;
using Jellyfin.Plugin.Recommender.Recommendations;
using Xunit;

namespace Jellyfin.Plugin.Recommender.Tests;

public class DetailRowsTests
{
    private static readonly RecommenderCache Raw = CacheStore.Deserialize(
        System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "blockbusters.json")))!;

    private static readonly RecommenderCache Library = Raw with { Franchises = FranchiseBuilder.Build(Raw, null) };
    private static readonly HashSet<string> All = Library.Titles.Keys.ToHashSet();
    private static readonly DateTime Now = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    private static DetailRows Rows(string key, Func<string, WatchState>? watch = null) =>
        DetailRowsBuilder.Build(Library, key, All, watch ?? (_ => WatchState.None), Now);

    [Fact]
    public void RogueOne_SagaFirst_ThenSpinOffsByRelease_HolidaySpecialLast()
    {
        var r = Rows("movie:330459");
        Assert.Equal("Star Wars", r.Franchise!.Name);
        Assert.Equal(["movie:11", "movie:1891", "movie:1892", "movie:1893", "movie:1894", "movie:1895"], r.FranchiseKeys.Take(6));
        Assert.Equal(["movie:12180", "tv:4194", "movie:348350"], r.FranchiseKeys.Skip(6).Take(3)); // Clone Wars film, series, Solo
        Assert.Equal("movie:74849", r.FranchiseKeys[^1]);
        Assert.DoesNotContain("movie:330459", r.FranchiseKeys);
        Assert.Equal(14, r.FranchiseKeys.Count);
    }

    [Fact]
    public void WatchedEpisodeIV_EpisodeVIsNextUp()
    {
        var r = Rows("movie:11", k => k == "movie:11" ? new WatchState(true, false, Now.AddDays(-1)) : WatchState.None);
        Assert.Equal("movie:1891", r.FranchiseKeys[0]);
    }

    [Fact]
    public void NextUp_MovesFirstUnwatchedAfterLatestWatched()
    {
        var w = new Dictionary<string, WatchState> { ["b"] = new(true, false, Now) };
        Assert.Equal(["c", "a", "b", "d"], DetailRowsBuilder.NextUp(["a", "b", "c", "d"], k => w.GetValueOrDefault(k)));
        Assert.Equal(["a", "b", "c", "d"], DetailRowsBuilder.NextUp(["a", "b", "c", "d"], _ => WatchState.None));
    }

    [Fact]
    public void IronMan_OwnCollectionFirst_InBigMcu()
    {
        var r = Rows("movie:1726");
        Assert.True(r.Franchise!.IsBig);
        Assert.Equal(["movie:10138", "movie:68721"], r.FranchiseKeys.Take(2));
    }

    [Fact]
    public void MoreLikeThis_NeverRepeatsFranchise_AtMostTwoPerOtherFranchise()
    {
        foreach (var key in new[] { "movie:24428", "movie:11", "movie:155", "movie:120" })
        {
            var r = Rows(key);
            Assert.NotEmpty(r.SimilarKeys);
            Assert.Empty(r.SimilarKeys.Intersect(r.FranchiseKeys));
            var counts = r.SimilarKeys
                .Select(k => Library.Franchises.FirstOrDefault(f => f.Members.Any(m => m.Key == k))?.Id)
                .OfType<string>().GroupBy(x => x).Select(g => g.Count());
            Assert.All(counts, n => Assert.True(n <= DetailRowsBuilder.MaxPerOtherFranchise));
        }
    }

    [Fact]
    public void MoreLikeThis_HidesInProgress()
    {
        var first = Rows("movie:24428").SimilarKeys[0];
        var r = Rows("movie:24428", k => k == first ? new WatchState(false, true, Now) : WatchState.None);
        Assert.DoesNotContain(first, r.SimilarKeys);
    }

    [Fact]
    public void Print()
    {
        if (Environment.GetEnvironmentVariable("PRINT_ROWS") is not { } keys)
        {
            return;
        }

        foreach (var key in keys.Split(','))
        {
            var r = Rows(key);
            Console.WriteLine($"== {Library.Titles[key].Title}");
            Console.WriteLine($"  More from {r.Franchise?.Name}: " + string.Join(" | ", r.FranchiseKeys.Select(k => Library.Titles[k].Title)));
            Console.WriteLine("  More like this: " + string.Join(" | ", r.SimilarKeys.Select(k => Library.Titles[k].Title)));
        }
    }
}
