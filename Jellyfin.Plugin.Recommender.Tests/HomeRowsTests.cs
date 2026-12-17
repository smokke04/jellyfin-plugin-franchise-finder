using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.Recommender.Cache;
using Jellyfin.Plugin.Recommender.Franchises;
using Jellyfin.Plugin.Recommender.Recommendations;
using Xunit;

namespace Jellyfin.Plugin.Recommender.Tests;

public class HomeRowsTests
{
    private static readonly RecommenderCache Raw = CacheStore.Deserialize(
        System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "blockbusters.json")))!;

    private static readonly RecommenderCache Library = Raw with { Franchises = FranchiseBuilder.Build(Raw, null) };
    private static readonly HashSet<string> All = Library.Titles.Keys.ToHashSet();
    private static readonly DateTime Now = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    private static readonly Dictionary<string, WatchState> Watch = new()
    {
        ["movie:1891"] = new(true, false, Now.AddDays(-1)), // Empire
        ["movie:11"] = new(true, false, Now.AddDays(-2)), // A New Hope (same franchise: no second Star Wars "because" row)
        ["movie:808"] = new(true, false, Now.AddDays(-5)), // Shrek
    };

    [Fact]
    public void Rows_NextUpTopPicksAndTwoBecauseRowsFromDifferentFranchises()
    {
        var rows = HomeRowsBuilder.Build(Library, All, Watch, new HashSet<string>(), Now, true);
        Assert.Equal(["nextup", "toppicks", "because", "because"], rows.Select(r => r.Kind));
        Assert.Equal("movie:1892", rows[0].Keys[0]);
        Assert.Equal(["movie:1891", "movie:808"], rows.Where(r => r.Kind == "because").Select(r => r.SeedKey));
        Assert.Empty(rows[1].Keys.Intersect(rows[0].Keys));
    }

    [Fact]
    public void NextUpDisabled_NoNextUpRow()
    {
        var rows = HomeRowsBuilder.Build(Library, All, Watch, new HashSet<string>(), Now, false);
        Assert.DoesNotContain(rows, r => r.Kind == "nextup");
    }
}
