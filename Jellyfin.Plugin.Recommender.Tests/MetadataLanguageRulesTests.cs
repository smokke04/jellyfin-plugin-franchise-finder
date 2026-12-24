using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Jellyfin.Plugin.Recommender.MetadataLanguage;
using Xunit;

namespace Jellyfin.Plugin.Recommender.Tests;

public class MetadataLanguageRulesTests
{
    private const string Json = """
        {
          "languages": ["hu"],
          "lock_fields": ["Genres"],
          "people": {"18841": "Bud Spencer", "15140": "Terence Hill"},
          "include": {"movie:7229": "Tais-toi !", "name:Jungle Book live (2021)": "no TMDB id"},
          "exclude": {"movie:999": "Hungarian co-production in English"}
        }
        """;

    private static readonly Dictionary<string, TitleOrigin> Tmdb = new()
    {
        ["movie:36558"] = new("hu", []),
        ["tv:1"] = new("hu", []),
        ["movie:10"] = new("it", [18841, 15140, 5]),
        ["movie:11"] = new("en", [5]),
        ["tv:2"] = new("it", [18841]), // people only count for movies
        ["movie:999"] = new("hu", []),
    };

    private static readonly MetadataLanguageRules Rules = MetadataLanguageRules.Parse(Json);

    private static Task<string?> Reason(string name, string? key)
        => Rules.ReasonAsync(name, key, k => Task.FromResult(Tmdb.GetValueOrDefault(k)));

    [Fact]
    public void Parse_DefaultsToHungarian()
    {
        Assert.Equal("hu", Rules.Language);
        Assert.Equal("HU", Rules.Country);
        Assert.Equal(["Genres"], Rules.LockFields);
        var bare = MetadataLanguageRules.Parse("{}");
        Assert.Contains("hu", bare.Languages);
        Assert.Equal(["Genres"], bare.LockFields);
    }

    [Fact]
    public void Parse_RejectsBadInput()
    {
        Assert.Throws<FormatException>(() => MetadataLanguageRules.Parse("{nope"));
        Assert.Throws<FormatException>(() => MetadataLanguageRules.Parse("""{"people": {"Bud": "x"}}"""));
    }

    [Theory]
    [InlineData("Glass Tiger 2", "movie:36558", "original language hu")]
    [InlineData("Hunyadi", "tv:1", "original language hu")]
    [InlineData("Trinity", "movie:10", "cast: Bud Spencer, Terence Hill")]
    [InlineData("Tais-toi !", "movie:7229", "include list")]
    [InlineData("Jungle Book live (2021)", null, "include list")]
    [InlineData("English film", "movie:11", null)]
    [InlineData("Italian series", "tv:2", null)]
    [InlineData("Excluded", "movie:999", null)]
    [InlineData("No id", null, null)]
    [InlineData("Unknown to TMDB", "movie:404", null)]
    public async Task Reason_FollowsRules(string name, string? key, string? expected)
    {
        Assert.Equal(expected, await Reason(name, key));
    }

    [Fact]
    public async Task IncludeAndExclude_DoNotCallTmdb()
    {
        var calls = 0;
        await Rules.ReasonAsync("x", "movie:7229", _ => { calls++; return Task.FromResult<TitleOrigin?>(null); });
        await Rules.ReasonAsync("x", "movie:999", _ => { calls++; return Task.FromResult<TitleOrigin?>(null); });
        Assert.Equal(0, calls);
    }
}
