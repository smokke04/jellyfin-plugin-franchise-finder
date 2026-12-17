using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Recommender.Cache;
using MediaBrowser.Common.Net;

namespace Jellyfin.Plugin.Recommender.Sources;

/// <summary>
/// Wikidata SPARQL client: finds franchise (P8345) and series (P179) links for library titles by TMDB id
/// (P4947 movie, P4983 TV), and facts about those franchise/series values.
/// </summary>
public sealed class WikidataClient
{
    private const string Endpoint = "https://query.wikidata.org/sparql";
    private const int BatchSize = 250;
    private const string EntityPrefix = "http://www.wikidata.org/entity/";
    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="WikidataClient"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    public WikidataClient(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    /// <summary>
    /// Gets franchise and series links for the given title keys.
    /// </summary>
    /// <param name="keys">Keys ("movie:11", "tv:4194").</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Links by key, for the titles Wikidata knows.</returns>
    public async Task<Dictionary<string, WikidataLinks>> GetLinksAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var acc = new Dictionary<string, (string Qid, List<WikidataRef> Franchises, List<WikidataRef> Series)>(StringComparer.Ordinal);
        foreach (var batch in keys.Chunk(BatchSize))
        {
            string Values(string prefix) => string.Join(' ', batch.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).Select(k => '"' + k[prefix.Length..] + '"'));
            var query = $$"""
                SELECT ?item ?kind ?tmdb ?prop ?val ?valLabel WHERE {
                  { VALUES ?tmdb { {{Values("movie:")}} } ?item wdt:P4947 ?tmdb . BIND("movie" AS ?kind) }
                  UNION { VALUES ?tmdb { {{Values("tv:")}} } ?item wdt:P4983 ?tmdb . BIND("tv" AS ?kind) }
                  VALUES ?prop { wdt:P8345 wdt:P179 }
                  OPTIONAL { ?item ?prop ?val . }
                  SERVICE wikibase:label { bd:serviceParam wikibase:language "en". }
                }
                """;
            foreach (var row in await QueryAsync(query, cancellationToken).ConfigureAwait(false))
            {
                var key = Value(row, "kind") + ":" + Value(row, "tmdb");
                if (!acc.TryGetValue(key, out var entry))
                {
                    entry = (Qid(Value(row, "item")), [], []);
                    acc[key] = entry;
                }

                var val = Value(row, "val");
                if (val is null)
                {
                    continue;
                }

                var r = new WikidataRef(Qid(val), Value(row, "valLabel") ?? Qid(val));
                var list = Value(row, "prop")!.EndsWith("P8345", StringComparison.Ordinal) ? entry.Franchises : entry.Series;
                if (!list.Contains(r))
                {
                    list.Add(r);
                }
            }
        }

        return acc.ToDictionary(kv => kv.Key, kv => new WikidataLinks { Qid = kv.Value.Qid, Franchises = kv.Value.Franchises, Series = kv.Value.Series }, StringComparer.Ordinal);
    }

    /// <summary>
    /// Gets member counts and types of franchise/series values, used to drop lists and catalogues.
    /// </summary>
    /// <param name="qids">The QIDs.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Facts by QID.</returns>
    public async Task<Dictionary<string, WikidataValue>> GetValuesAsync(IReadOnlyCollection<string> qids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(qids);
        var result = new Dictionary<string, WikidataValue>(StringComparer.Ordinal);
        foreach (var batch in qids.Chunk(BatchSize))
        {
            var query = $$"""
                SELECT ?v (COUNT(DISTINCT ?m) AS ?n) (GROUP_CONCAT(DISTINCT ?tL; separator="|") AS ?types) WHERE {
                  VALUES ?v { {{string.Join(' ', batch.Select(q => "wd:" + q))}} }
                  OPTIONAL { ?m wdt:P179|wdt:P8345 ?v . }
                  OPTIONAL { ?v wdt:P31 ?t . ?t rdfs:label ?tL . FILTER(lang(?tL) = "en") }
                } GROUP BY ?v
                """;
            foreach (var row in await QueryAsync(query, cancellationToken).ConfigureAwait(false))
            {
                result[Qid(Value(row, "v")!)] = new WikidataValue
                {
                    MemberCount = int.TryParse(Value(row, "n"), out var n) ? n : 0,
                    Types = (Value(row, "types") ?? string.Empty).Split('|', StringSplitOptions.RemoveEmptyEntries),
                };
            }
        }

        return result;
    }

    private static string Qid(string? uri) => uri is not null && uri.StartsWith(EntityPrefix, StringComparison.Ordinal) ? uri[EntityPrefix.Length..] : uri ?? string.Empty;

    private static string? Value(JsonElement row, string name)
    {
        return row.TryGetProperty(name, out var v) && v.TryGetProperty("value", out var s) ? s.GetString() : null;
    }

    private async Task<List<JsonElement>> QueryAsync(string query, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(NamedClient.Default);
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = new FormUrlEncodedContent([new("query", query), new("format", "json")]),
        };
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("JellyfinRecommenderPlugin", typeof(WikidataClient).Assembly.GetName().Version?.ToString() ?? "0"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/sparql-results+json"));
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var doc = await JsonDocument.ParseAsync(stream, default, cancellationToken).ConfigureAwait(false);
            return doc.RootElement.GetProperty("results").GetProperty("bindings").EnumerateArray().Select(e => e.Clone()).ToList();
        }
    }
}
