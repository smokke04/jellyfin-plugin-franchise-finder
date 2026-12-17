using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.Recommender.Cache;
using Jellyfin.Plugin.Recommender.Franchises;
using Jellyfin.Plugin.Recommender.Recommendations;
using Xunit;

namespace Jellyfin.Plugin.Recommender.Tests;

public class TopPicksTests
{
    private static readonly RecommenderCache Raw = CacheStore.Deserialize(
        System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "blockbusters.json")))!;

    private static readonly RecommenderCache Library = Raw with { Franchises = FranchiseBuilder.Build(Raw, null) };
    private static readonly HashSet<string> All = Library.Titles.Keys.ToHashSet();
    private static readonly DateTime Now = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void StarWarsFan_GetsNextEpisodeFirst_AndAtMostTwoPerFranchise()
    {
        var watch = new Dictionary<string, WatchState>
        {
            ["movie:11"] = new(true, false, Now.AddDays(-10)),
            ["movie:1891"] = new(true, false, Now.AddDays(-3)),
        };
        var picks = TopPicksBuilder.Build(Library, All, watch, new HashSet<string>(), Now, 20);
        Assert.Equal("movie:1892", picks[0]); // Return of the Jedi
        Assert.Equal(20, picks.Count);
        var perFranchise = picks.Select(k => Library.Franchises.FirstOrDefault(f => f.Members.Any(m => m.Key == k))?.Id).OfType<string>().GroupBy(x => x);
        Assert.All(perFranchise, g => Assert.True(g.Count() <= 2, g.Key));
    }

    [Fact]
    public void NextUp_MostRecentFranchiseFirst_ExtrasNeverNext()
    {
        var watch = new Dictionary<string, WatchState>
        {
            ["movie:1726"] = new(true, false, Now.AddDays(-200)), // Iron Man
            ["movie:671"] = new(true, false, Now.AddDays(-2)), // Harry Potter 1
            ["movie:1228710"] = new(true, false, Now.AddDays(-30)), // The Mandalorian and Grogu (last non-extra Star Wars)
        };
        var next = TopPicksBuilder.NextInFranchises(Library, All, k => watch.GetValueOrDefault(k)).ToList();
        Assert.Equal("movie:672", next[0]); // Chamber of Secrets
        Assert.Equal("movie:11", next[1]); // after the last spin-off: back to the start of the saga, not the Holiday Special
        Assert.DoesNotContain("movie:74849", next);
    }

    [Fact]
    public void ColdStart_ReturnsWellRatedTitles()
    {
        var picks = TopPicksBuilder.Build(Library, All, new Dictionary<string, WatchState>(), new HashSet<string>(), Now, 10);
        Assert.Equal(10, picks.Count);
        Assert.All(picks, k => Assert.True(Library.Titles[k].VoteAverage >= 7, Library.Titles[k].Title));
    }
}
