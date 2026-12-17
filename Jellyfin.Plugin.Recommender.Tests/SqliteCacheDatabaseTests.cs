using System;
using System.IO;
using System.Linq;
using Jellyfin.Plugin.Recommender.Cache;
using Jellyfin.Plugin.Recommender.Franchises;
using Xunit;

namespace Jellyfin.Plugin.Recommender.Tests;

public class SqliteCacheDatabaseTests
{
    [Fact]
    public void RoundTrip_KeepsEverything()
    {
        var raw = CacheStore.Deserialize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "blockbusters.json")))!;
        var cache = raw with
        {
            RefreshedAt = new DateTime(2026, 12, 17, 3, 30, 0, DateTimeKind.Utc),
            Titles = raw.Titles.ToDictionary(kv => kv.Key, kv => kv.Value with { FetchedAt = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc) }),
            Franchises = FranchiseBuilder.Build(raw, null),
        };
        var path = Path.Combine(Path.GetTempPath(), "recommender-test-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            SqliteCacheDatabase.Save(path, cache);
            SqliteCacheDatabase.Save(path, cache); // saving twice replaces, never duplicates
            var back = SqliteCacheDatabase.Load(path)!;
            Assert.Equal(cache.RefreshedAt, back.RefreshedAt);
            Assert.Equal(cache.Titles.Count, back.Titles.Count);
            Assert.Equal(cache.Collections.Count, back.Collections.Count);
            Assert.Equal(cache.Wikidata.Count, back.Wikidata.Count);
            Assert.Equal(cache.WikidataValues.Count, back.WikidataValues.Count);
            Assert.Equal(cache.Franchises.Select(f => f.Id), back.Franchises.Select(f => f.Id));
            Assert.Equal(cache.Franchises[0].Members, back.Franchises[0].Members);
            var t = back.Titles["movie:11"];
            Assert.Equal(cache.Titles["movie:11"].FetchedAt, t.FetchedAt);
            Assert.Equal(cache.Titles["movie:11"].Recommendations, t.Recommendations);
            Assert.Equal(cache.Titles["movie:11"].Keywords, t.Keywords);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
