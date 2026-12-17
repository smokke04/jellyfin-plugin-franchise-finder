using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.Recommender.Cache;

namespace Jellyfin.Plugin.Recommender.Franchises;

/// <summary>
/// Merges TMDB collections and Wikidata franchise/series links into franchises, then applies the overrides file.
/// </summary>
public static partial class FranchiseBuilder
{
    /// <summary>A P179 series with more members than this is treated as a catalogue (e.g. a studio's filmography) unless it is typed as a franchise.</summary>
    public const int MaxPlainSeriesSize = 30;

    /// <summary>A franchise spanning this many TMDB collections (the MCU) is "big": its other entries are ordered by similarity.</summary>
    public const int BigFranchiseCollections = 3;

    private static readonly string[] _extraKeywords = ["lego", "parody", "spoof", "variety show", "holiday special", "tv special"];

    /// <summary>
    /// Builds the franchises of the library.
    /// </summary>
    /// <param name="cache">The cache with titles, collections and Wikidata links (its Franchises are ignored).</param>
    /// <param name="overrides">The overrides file, if any.</param>
    /// <returns>Franchises with at least two library titles, largest first.</returns>
    public static IReadOnlyList<Franchise> Build(RecommenderCache cache, FranchiseOverrides? overrides)
    {
        ArgumentNullException.ThrowIfNull(cache);
        var titles = cache.Titles;
        var uf = new UnionFind();
        var usedWikidata = new Dictionary<string, List<WikidataRef>>();

        foreach (var t in titles.Values)
        {
            uf.Find(t.Key);
            if (t.CollectionId is int col)
            {
                uf.Union(t.Key, "col:" + col.ToString(CultureInfo.InvariantCulture));
            }

            if (cache.Wikidata.TryGetValue(t.Key, out var links))
            {
                var refs = links.Franchises.Where(r => IsUsable(cache, r, false)).ToList();
                if (refs.Count == 0)
                {
                    refs = links.Series.Where(r => IsUsable(cache, r, true)).ToList();
                }

                foreach (var r in refs)
                {
                    uf.Union(t.Key, "wd:" + r.Qid);
                }

                usedWikidata[t.Key] = refs;
            }
        }

        // Automatic groups, each with an id and a name.
        var groups = new Dictionary<string, Group>(StringComparer.Ordinal);
        foreach (var members in titles.Keys.GroupBy(uf.Find))
        {
            var g = NameGroup(cache, members.ToList(), usedWikidata);
            groups[g.Id] = g;
        }

        ApplyOverrides(groups, titles, overrides);

        return groups.Values
            .Where(g => g.Members.Count >= 2)
            .Select(g => new Franchise { Id = g.Id, Name = g.Name, IsBig = IsBig(cache, g), Members = AssignTiers(cache, g) })
            .OrderByDescending(f => f.Members.Count)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsBig(RecommenderCache cache, Group g)
    {
        return g.Override?.Big ?? g.Members
            .Select(k => cache.Titles.TryGetValue(k, out var t) ? t.CollectionId : null)
            .OfType<int>()
            .Distinct()
            .Count() >= BigFranchiseCollections;
    }

    private static bool IsUsable(RecommenderCache cache, WikidataRef r, bool isSeries)
    {
        if (!cache.WikidataValues.TryGetValue(r.Qid, out var v))
        {
            return true;
        }

        var types = string.Join(' ', v.Types).ToLowerInvariant();
        if (types.Contains("list", StringComparison.Ordinal))
        {
            return false; // e.g. "BBC's 100 Greatest Films of the 21st Century"
        }

        return !isSeries || v.MemberCount <= MaxPlainSeriesSize || types.Contains("franchise", StringComparison.Ordinal);
    }

    private static Group NameGroup(RecommenderCache cache, List<string> members, Dictionary<string, List<WikidataRef>> usedWikidata)
    {
        var bestWd = members
            .SelectMany(k => usedWikidata.TryGetValue(k, out var refs) ? refs : [])
            .Where(r => !QidPattern().IsMatch(r.Label))
            .GroupBy(r => r.Qid)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .FirstOrDefault();
        if (bestWd is not null)
        {
            return new Group("wd:" + bestWd.Key, bestWd.First().Label, members);
        }

        var bestCol = members
            .Select(k => cache.Titles[k].CollectionId)
            .OfType<int>()
            .GroupBy(c => c)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key)
            .FirstOrDefault();
        if (bestCol is not null)
        {
            var name = cache.Collections.TryGetValue(bestCol.Key, out var c) ? StripCollection(c.Name) : cache.Titles[members[0]].Title;
            return new Group("col:" + bestCol.Key.ToString(CultureInfo.InvariantCulture), name, members);
        }

        members.Sort(StringComparer.Ordinal);
        return new Group("title:" + members[0], cache.Titles[members[0]].Title, members);
    }

    private static void ApplyOverrides(Dictionary<string, Group> groups, IReadOnlyDictionary<string, CachedTitle> titles, FranchiseOverrides? overrides)
    {
        if (overrides is null)
        {
            return;
        }

        foreach (var merge in overrides.Merge)
        {
            var resolved = merge.Select(r => Resolve(groups, r)).OfType<Group>().Distinct().ToList();
            foreach (var other in resolved.Skip(1))
            {
                resolved[0].Members.UnionWith(other.Members);
                groups.Remove(other.Id);
            }
        }

        foreach (var (reference, o) in overrides.Franchises)
        {
            var g = Resolve(groups, reference);
            if (g is null)
            {
                if (o.Add.Count == 0)
                {
                    continue;
                }

                g = new Group(reference, o.Name ?? reference, []);
                groups[g.Id] = g;
            }

            g.Members.ExceptWith(o.Remove);
            foreach (var key in o.Add.Where(titles.ContainsKey))
            {
                foreach (var other in groups.Values)
                {
                    other.Members.Remove(key);
                }

                g.Members.Add(key);
            }

            if (!string.IsNullOrWhiteSpace(o.Name))
            {
                g.Name = o.Name;
            }

            g.Override = o;
        }
    }

    private static Group? Resolve(Dictionary<string, Group> groups, string reference)
    {
        return groups.TryGetValue(reference, out var g)
            ? g
            : groups.Values.FirstOrDefault(x => string.Equals(x.Name, reference, StringComparison.OrdinalIgnoreCase));
    }

    private static List<FranchiseMember> AssignTiers(RecommenderCache cache, Group g)
    {
        var members = g.Members.Where(cache.Titles.ContainsKey).Select(k => cache.Titles[k]).ToList();

        // Extras: Lego, parodies, specials. If most of the franchise looks like that (Scary Movie), it is the franchise itself.
        var extras = members.Where(IsExtra).Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        if (extras.Count * 2 >= members.Count)
        {
            extras.Clear();
        }

        // Main: the franchise's own TMDB collection (the "Star Wars Collection" in "Star Wars"). Without one, everything is main.
        var name = Normalize(g.Name);
        var mainCollection = members
            .Select(t => t.CollectionId)
            .OfType<int>()
            .Distinct()
            .FirstOrDefault(c => cache.Collections.TryGetValue(c, out var col) && Normalize(StripCollection(col.Name)) == name);

        var o = g.Override;
        FranchiseTier TierOf(CachedTitle t)
        {
            if (o is not null)
            {
                if (o.Extras.Contains(t.Key))
                {
                    return FranchiseTier.Extra;
                }

                if (o.SpinOffs.Contains(t.Key))
                {
                    return FranchiseTier.SpinOff;
                }

                if (o.Main.Contains(t.Key))
                {
                    return FranchiseTier.Main;
                }
            }

            if (extras.Contains(t.Key))
            {
                return FranchiseTier.Extra;
            }

            return mainCollection == 0 || t.CollectionId == mainCollection ? FranchiseTier.Main : FranchiseTier.SpinOff;
        }

        return members
            .Select(t => (Title: t, Tier: TierOf(t)))
            .OrderBy(x => x.Tier)
            .ThenBy(x => x.Title.ReleaseDate ?? "9999", StringComparer.Ordinal)
            .ThenBy(x => x.Title.Key, StringComparer.Ordinal)
            .Select(x => new FranchiseMember(x.Title.Key, x.Tier))
            .ToList();
    }

    private static bool IsExtra(CachedTitle t)
    {
        return t.Keywords.Any(k => _extraKeywords.Contains(k))
            || ExtraTitlePattern().IsMatch(t.Title);
    }

    private static string StripCollection(string name)
    {
        return name.EndsWith(" Collection", StringComparison.OrdinalIgnoreCase) ? name[..^" Collection".Length] : name;
    }

    private static string Normalize(string name)
    {
        var n = name.Trim().ToLowerInvariant();
        return n.StartsWith("the ", StringComparison.Ordinal) ? n[4..] : n;
    }

    [GeneratedRegex(@"^Q\d+$")]
    private static partial Regex QidPattern();

    [GeneratedRegex(@"\bLEGO\b|\bHoliday Special\b", RegexOptions.IgnoreCase)]
    private static partial Regex ExtraTitlePattern();

    private sealed class Group(string id, string name, IEnumerable<string> members)
    {
        public string Id { get; } = id;

        public string Name { get; set; } = name;

        public HashSet<string> Members { get; } = new(members, StringComparer.Ordinal);

        public FranchiseOverride? Override { get; set; }
    }

    private sealed class UnionFind
    {
        private readonly Dictionary<string, string> _parent = new(StringComparer.Ordinal);

        public string Find(string x)
        {
            if (!_parent.TryGetValue(x, out var p))
            {
                _parent[x] = x;
                return x;
            }

            while (true)
            {
                if (p == x)
                {
                    return x;
                }

                var grand = _parent[p];
                _parent[x] = grand; // path halving
                x = grand;
                p = _parent[x];
            }
        }

        public void Union(string a, string b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb)
            {
                _parent[ra] = rb;
            }
        }
    }
}
