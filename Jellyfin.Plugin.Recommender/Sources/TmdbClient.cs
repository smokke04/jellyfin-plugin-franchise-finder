using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Recommender.Cache;
using Jellyfin.Plugin.Recommender.MetadataLanguage;
using MediaBrowser.Common.Net;

namespace Jellyfin.Plugin.Recommender.Sources;

/// <summary>
/// Minimal TMDB v3 client for the nightly refresh.
/// </summary>
public sealed class TmdbClient
{
    private const string BaseUrl = "https://api.themoviedb.org/3";
    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="TmdbClient"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    public TmdbClient(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    /// <summary>
    /// Fetches a movie or series with its recommendations, similar titles and keywords.
    /// </summary>
    /// <param name="key">"movie:&lt;id&gt;" or "tv:&lt;id&gt;".</param>
    /// <param name="apiKey">The TMDB v3 API key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The title, or null when TMDB doesn't know it.</returns>
    public async Task<CachedTitle?> GetTitleAsync(string key, string apiKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        var kind = key.StartsWith("movie:", StringComparison.Ordinal) ? "movie" : "tv";
        var id = key[(key.IndexOf(':', StringComparison.Ordinal) + 1)..];
        using var doc = await GetAsync($"/{kind}/{id}?append_to_response=recommendations,similar,keywords", apiKey, cancellationToken).ConfigureAwait(false);
        if (doc is null)
        {
            return null;
        }

        var r = doc.RootElement;
        var keywords = r.TryGetProperty("keywords", out var kw)
            ? (kw.TryGetProperty("keywords", out var k1) ? k1 : kw.TryGetProperty("results", out var k2) ? k2 : default)
            : default;
        var keywordList = keywords.ValueKind == JsonValueKind.Array ? keywords.EnumerateArray().ToList() : [];

        return new CachedTitle
        {
            Key = key,
            Title = Str(r, kind == "movie" ? "title" : "name") ?? string.Empty,
            ReleaseDate = NullIfEmpty(Str(r, kind == "movie" ? "release_date" : "first_air_date")),
            CollectionId = r.TryGetProperty("belongs_to_collection", out var c) && c.ValueKind == JsonValueKind.Object ? c.GetProperty("id").GetInt32() : null,
            Genres = Array(r, "genres").Select(g => g.GetProperty("id").GetInt32()).ToList(),
            KeywordIds = keywordList.Select(k => k.GetProperty("id").GetInt32()).ToList(),
            Keywords = keywordList.Select(k => (Str(k, "name") ?? string.Empty).ToLowerInvariant()).ToList(),
            Recommendations = Results(r, "recommendations", kind),
            Similar = Results(r, "similar", kind),
            VoteAverage = r.TryGetProperty("vote_average", out var va) && va.ValueKind == JsonValueKind.Number ? va.GetDouble() : 0,
            VoteCount = r.TryGetProperty("vote_count", out var vc) && vc.ValueKind == JsonValueKind.Number ? vc.GetInt32() : 0,
        };
    }

    /// <summary>
    /// Fetches a title's original language and, for movies, its cast.
    /// </summary>
    /// <param name="key">"movie:&lt;id&gt;" or "tv:&lt;id&gt;".</param>
    /// <param name="apiKey">The TMDB v3 API key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The origin, or null when TMDB doesn't know the title.</returns>
    public async Task<TitleOrigin?> GetOriginAsync(string key, string apiKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        var movie = key.StartsWith("movie:", StringComparison.Ordinal);
        var id = key[(key.IndexOf(':', StringComparison.Ordinal) + 1)..];
        using var doc = await GetAsync(movie ? $"/movie/{id}?append_to_response=credits" : $"/tv/{id}", apiKey, cancellationToken).ConfigureAwait(false);
        if (doc is null)
        {
            return null;
        }

        var r = doc.RootElement;
        var cast = movie && r.TryGetProperty("credits", out var credits)
            ? Array(credits, "cast").Where(c => c.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.Number).Select(c => c.GetProperty("id").GetInt32()).ToList()
            : [];
        return new TitleOrigin(Str(r, "original_language"), cast);
    }

    /// <summary>
    /// Fetches a movie collection with all of its parts.
    /// </summary>
    /// <param name="id">The collection id.</param>
    /// <param name="apiKey">The TMDB v3 API key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The collection, or null.</returns>
    public async Task<TmdbCollectionInfo?> GetCollectionAsync(int id, string apiKey, CancellationToken cancellationToken)
    {
        using var doc = await GetAsync("/collection/" + id.ToString(CultureInfo.InvariantCulture), apiKey, cancellationToken).ConfigureAwait(false);
        if (doc is null)
        {
            return null;
        }

        var r = doc.RootElement;
        return new TmdbCollectionInfo
        {
            Id = id,
            Name = Str(r, "name") ?? string.Empty,
            Parts = Array(r, "parts")
                .OrderBy(p => Str(p, "release_date") is { Length: > 0 } d ? d : "9999", StringComparer.Ordinal)
                .Select(p => "movie:" + p.GetProperty("id").GetInt32().ToString(CultureInfo.InvariantCulture))
                .ToList(),
        };
    }

    private static List<string> Results(JsonElement r, string property, string kind)
    {
        if (!r.TryGetProperty(property, out var p))
        {
            return [];
        }

        return Array(p, "results")
            .Select(x => (Str(x, "media_type") ?? kind) + ":" + x.GetProperty("id").GetInt32().ToString(CultureInfo.InvariantCulture))
            .ToList();
    }

    private static IEnumerable<JsonElement> Array(JsonElement e, string property)
    {
        return e.TryGetProperty(property, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];
    }

    private static string? Str(JsonElement e, string property)
    {
        return e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    private async Task<JsonDocument?> GetAsync(string pathAndQuery, string apiKey, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(NamedClient.Default);
        var sep = pathAndQuery.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        var url = new Uri($"{BaseUrl}{pathAndQuery}{sep}api_key={Uri.EscapeDataString(apiKey)}");
        for (var attempt = 0; ; attempt++)
        {
            using var response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < 5)
            {
                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2 * (attempt + 1));
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
                continue;
            }

            response.EnsureSuccessStatusCode();
            var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                return await JsonDocument.ParseAsync(stream, default, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
