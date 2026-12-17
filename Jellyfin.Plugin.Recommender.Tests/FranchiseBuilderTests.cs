using System.Linq;
using Jellyfin.Plugin.Recommender.Cache;
using Jellyfin.Plugin.Recommender.Franchises;
using Xunit;

namespace Jellyfin.Plugin.Recommender.Tests;

public class FranchiseBuilderTests
{
    // ~130 well-known titles with real TMDB + Wikidata data (2026-12-17).
    private static readonly RecommenderCache Library = CacheStore.Deserialize(
        System.IO.File.ReadAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "Fixtures", "blockbusters.json")))!;

    private static Franchise Of(System.Collections.Generic.IReadOnlyList<Franchise> fs, string key) =>
        fs.Single(f => f.Members.Any(m => m.Key == key));

    [Fact]
    public void StarWars_HasFilmsSeriesAndExtrasInTierOrder()
    {
        var sw = Of(FranchiseBuilder.Build(Library, null), "movie:11");
        Assert.Equal("Star Wars", sw.Name);
        Assert.Equal("wd:Q462", sw.Id);

        string[] main = ["movie:11", "movie:1891", "movie:1892", "movie:1893", "movie:1894", "movie:1895"]; // Episodes IV, V, VI, I, II, III (release order)
        string[] spinOffs = ["movie:330459", "movie:348350", "movie:12180", "tv:4194", "tv:289219", "tv:203085", "movie:1228710"];
        Assert.Equal(main, sw.Members.Where(m => m.Tier == FranchiseTier.Main).Select(m => m.Key));
        Assert.Superset(spinOffs.ToHashSet(), sw.Members.Where(m => m.Tier == FranchiseTier.SpinOff).Select(m => m.Key).ToHashSet());
        Assert.Equal(["movie:74849"], sw.Members.Where(m => m.Tier == FranchiseTier.Extra).Select(m => m.Key)); // Holiday Special last
        Assert.Equal(FranchiseTier.Extra, sw.Members[^1].Tier);
    }

    [Fact]
    public void CatalogueSeries_DoNotMergeFranchises()
    {
        var fs = FranchiseBuilder.Build(Library, null);
        var batman = Of(fs, "movie:155"); // The Dark Knight
        Assert.DoesNotContain(batman.Members, m => m.Key == "movie:27205"); // Inception (BBC 100 Greatest list)
    }

    [Fact]
    public void ParodyFranchise_HasNoExtrasTier()
    {
        var scary = Of(FranchiseBuilder.Build(Library, null), "movie:4247"); // Scary Movie
        Assert.DoesNotContain(scary.Members, m => m.Tier == FranchiseTier.Extra);
    }

    [Fact]
    public void Overrides_Win()
    {
        var o = new FranchiseOverrides
        {
            Franchises = new System.Collections.Generic.Dictionary<string, FranchiseOverride>
            {
                ["Star Wars"] = new() { Name = "Star Wars Saga", Remove = ["tv:4194"], Extras = ["movie:12180"] },
                ["My Picks"] = new() { Add = ["movie:155", "movie:27205"] },
            },
        };
        var fs = FranchiseBuilder.Build(Library, o);
        var sw = Of(fs, "movie:11");
        Assert.Equal("Star Wars Saga", sw.Name);
        Assert.DoesNotContain(sw.Members, m => m.Key == "tv:4194");
        Assert.Equal(FranchiseTier.Extra, sw.Members.Single(m => m.Key == "movie:12180").Tier);
        Assert.Equal("My Picks", Of(fs, "movie:27205").Name);
        Assert.Equal("My Picks", Of(fs, "movie:155").Name);
    }
}

public class FranchiseMergeTests
{
    private static readonly RecommenderCache Library = CacheStore.Deserialize(
        System.IO.File.ReadAllText(System.IO.Path.Combine(System.AppContext.BaseDirectory, "Fixtures", "blockbusters.json")))!;

    [Fact]
    public void LordOfTheRingsAndHobbit_MergeByName_LotrIsMain()
    {
        var o = CacheStore.DeserializeOverrides("""{"merge": [["The Lord of the Rings", "Middle-earth"]]}""");
        var fs = FranchiseBuilder.Build(Library, o);
        var f = fs.Single(x => x.Members.Any(m => m.Key == "movie:120")); // Fellowship
        Assert.Equal("The Lord of the Rings", f.Name);
        Assert.Contains(f.Members, m => m.Key == "movie:49051" && m.Tier == FranchiseTier.SpinOff); // An Unexpected Journey
        Assert.Equal(FranchiseTier.Main, f.Members.Single(m => m.Key == "movie:120").Tier);
    }
}
