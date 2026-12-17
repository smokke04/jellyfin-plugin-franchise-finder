using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Recommender.Cache;
using Jellyfin.Plugin.Recommender.Franchises;
using Jellyfin.Plugin.Recommender.Sources;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Recommender.Tasks;

/// <summary>
/// Nightly: fetches TMDB and Wikidata data for every library movie and series, then rebuilds the franchise graph.
/// </summary>
public class RefreshCacheTask : IScheduledTask
{
    /// <summary>Titles are re-fetched from TMDB after this long.</summary>
    public static readonly TimeSpan TitleMaxAge = TimeSpan.FromDays(7);

    private readonly ILibraryManager _libraryManager;
    private readonly CacheStore _store;
    private readonly TmdbClient _tmdb;
    private readonly WikidataClient _wikidata;
    private readonly ILogger<RefreshCacheTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="RefreshCacheTask"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="store">The cache store.</param>
    /// <param name="tmdb">The TMDB client.</param>
    /// <param name="wikidata">The Wikidata client.</param>
    /// <param name="logger">The logger.</param>
    public RefreshCacheTask(ILibraryManager libraryManager, CacheStore store, TmdbClient tmdb, WikidataClient wikidata, ILogger<RefreshCacheTask> logger)
    {
        _libraryManager = libraryManager;
        _store = store;
        _tmdb = tmdb;
        _wikidata = wikidata;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Refresh recommendation data";

    /// <inheritdoc />
    public string Key => "RecommenderRefreshCache";

    /// <inheritdoc />
    public string Description => "Fetches TMDB recommendations, collections and keywords and Wikidata franchise links for the library, and rebuilds the franchise graph.";

    /// <inheritdoc />
    public string Category => "Franchise Finder";

    /// <summary>
    /// Gets the library's movies and series as cache keys ("movie:11", "tv:4194").
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <returns>The distinct keys.</returns>
    public static HashSet<string> LibraryKeys(ILibraryManager libraryManager)
    {
        ArgumentNullException.ThrowIfNull(libraryManager);
        var items = libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            Recursive = true,
            IsVirtualItem = false,
        });
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var id = item.GetProviderId(MetadataProvider.Tmdb);
            if (!string.IsNullOrEmpty(id))
            {
                keys.Add((item is MediaBrowser.Controller.Entities.Movies.Movie ? "movie:" : "tv:") + id);
            }
        }

        return keys;
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var apiKey = Plugin.Instance?.Configuration.TmdbApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            _logger.LogWarning("Recommender: no TMDB API key set in the plugin settings; skipping refresh");
            return;
        }

        var previous = _store.Current;
        var keys = LibraryKeys(_libraryManager);
        _logger.LogInformation("Recommender: refreshing {Count} titles", keys.Count);

        // 1. TMDB titles (0-80 %): only new titles and those older than the max age (spreads the load as the library grows).
        //    A failed fetch keeps the previous data.
        var now = DateTime.UtcNow;
        var titles = new ConcurrentDictionary<string, CachedTitle>(StringComparer.Ordinal);
        var due = new List<string>();
        foreach (var key in keys)
        {
            if (previous.Titles.TryGetValue(key, out var old) && now - old.FetchedAt < TitleMaxAge)
            {
                titles[key] = old;
            }
            else
            {
                due.Add(key);
            }
        }

        _logger.LogInformation("Recommender: {Due} of {Count} titles are new or older than {Days} days; fetching them", due.Count, keys.Count, TitleMaxAge.TotalDays);
        var done = 0;
        var failed = 0;
        await Parallel.ForEachAsync(due, new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = cancellationToken }, async (key, ct) =>
        {
            try
            {
                var t = await _tmdb.GetTitleAsync(key, apiKey, ct).ConfigureAwait(false);
                if (t is not null)
                {
                    titles[key] = t with { FetchedAt = now };
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                Interlocked.Increment(ref failed);
                if (previous.Titles.TryGetValue(key, out var old))
                {
                    titles[key] = old;
                }

                _logger.LogDebug(ex, "Recommender: TMDB fetch failed for {Key}", key);
            }

            progress.Report(80.0 * Interlocked.Increment(ref done) / Math.Max(1, due.Count));
        }).ConfigureAwait(false);

        if (failed > 0)
        {
            _logger.LogWarning("Recommender: {Failed} of {Count} TMDB fetches failed; kept previous data for them", failed, due.Count);
        }

        // 2. TMDB collections (80-90 %): those of re-fetched titles, plus any not cached yet.
        var dueSet = due.ToHashSet(StringComparer.Ordinal);
        var collections = new ConcurrentDictionary<int, TmdbCollectionInfo>();
        var collectionIds = new List<int>();
        foreach (var id in titles.Values.Select(t => t.CollectionId).OfType<int>().Distinct())
        {
            var refresh = titles.Values.Any(t => t.CollectionId == id && dueSet.Contains(t.Key));
            if (!refresh && previous.Collections.TryGetValue(id, out var old))
            {
                collections[id] = old;
            }
            else
            {
                collectionIds.Add(id);
            }
        }

        await Parallel.ForEachAsync(collectionIds, new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = cancellationToken }, async (id, ct) =>
        {
            try
            {
                var c = await _tmdb.GetCollectionAsync(id, apiKey, ct).ConfigureAwait(false);
                if (c is not null)
                {
                    collections[id] = c;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                if (previous.Collections.TryGetValue(id, out var old))
                {
                    collections[id] = old;
                }

                _logger.LogDebug(ex, "Recommender: TMDB collection fetch failed for {Id}", id);
            }
        }).ConfigureAwait(false);
        progress.Report(90);

        // 3. Wikidata (90-98 %). On failure keep yesterday's links.
        IReadOnlyDictionary<string, WikidataLinks> links = previous.Wikidata;
        IReadOnlyDictionary<string, WikidataValue> values = previous.WikidataValues;
        try
        {
            var newLinks = await _wikidata.GetLinksAsync(keys, cancellationToken).ConfigureAwait(false);
            var qids = newLinks.Values.SelectMany(l => l.Franchises.Concat(l.Series)).Select(r => r.Qid).Distinct().ToList();
            values = await _wikidata.GetValuesAsync(qids, cancellationToken).ConfigureAwait(false);
            links = newLinks;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Recommender: Wikidata query failed; keeping previous franchise links");
        }

        progress.Report(98);

        // 4. Franchise graph.
        var cache = new RecommenderCache
        {
            RefreshedAt = now,
            Titles = new Dictionary<string, CachedTitle>(titles, StringComparer.Ordinal),
            Collections = new Dictionary<int, TmdbCollectionInfo>(collections),
            Wikidata = links.Where(kv => keys.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal),
            WikidataValues = values,
        };
        cache = cache with { Franchises = FranchiseBuilder.Build(cache, _store.LoadOverrides()) };
        await _store.SaveAsync(cache, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Recommender: cached {Titles} titles, {Franchises} franchises", cache.Titles.Count, cache.Franchises.Count);
        progress.Report(100);
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        return
        [
            new TaskTriggerInfo { Type = TaskTriggerInfoType.DailyTrigger, TimeOfDayTicks = TimeSpan.FromHours(3.5).Ticks },
        ];
    }
}
