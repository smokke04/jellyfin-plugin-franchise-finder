using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.Recommender.Franchises;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Recommender.Cache;

/// <summary>
/// Holds the current cache in memory and persists it in a SQLite database (cache.db) in the plugin data folder.
/// </summary>
public sealed class CacheStore
{
    private static readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private readonly ILogger<CacheStore> _logger;
    private RecommenderCache? _current;

    /// <summary>
    /// Initializes a new instance of the <see cref="CacheStore"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    public CacheStore(ILogger<CacheStore> logger)
    {
        _logger = logger;
    }

    /// <summary>Gets the plugin data folder.</summary>
    public static string DataFolder => Plugin.Instance?.DataFolderPath ?? Path.Combine(Path.GetTempPath(), "jellyfin-recommender");

    /// <summary>Gets the cache database path.</summary>
    public static string CachePath => Path.Combine(DataFolder, "cache.db");

    /// <summary>Gets the path of the JSON cache used by early dev builds (migrated once, then deleted).</summary>
    public static string LegacyJsonPath => Path.Combine(DataFolder, "cache.json");

    /// <summary>Gets the overrides file path.</summary>
    public static string OverridesPath => Path.Combine(DataFolder, "overrides.json");

    /// <summary>
    /// Gets the current cache, loading it from disk on first use. Empty when no refresh has run yet.
    /// </summary>
    public RecommenderCache Current
    {
        get
        {
            var c = Volatile.Read(ref _current);
            if (c is not null)
            {
                return c;
            }

            c = Load() ?? new RecommenderCache();
            Interlocked.CompareExchange(ref _current, c, null);
            return Volatile.Read(ref _current)!;
        }
    }

    /// <summary>
    /// Parses a cache file.
    /// </summary>
    /// <param name="json">The JSON text.</param>
    /// <returns>The cache, or null.</returns>
    public static RecommenderCache? Deserialize(string json) => JsonSerializer.Deserialize<RecommenderCache>(json, _json);

    /// <summary>
    /// Reads the overrides file, if present. A broken file is logged and ignored.
    /// </summary>
    /// <returns>The overrides, or null.</returns>
    public FranchiseOverrides? LoadOverrides()
    {
        // The settings page wins; overrides.json in the data folder is the fallback.
        var json = Plugin.Instance?.Configuration.OverridesJson;
        var source = "plugin settings";
        if (string.IsNullOrWhiteSpace(json))
        {
            if (!File.Exists(OverridesPath))
            {
                return null;
            }

            json = File.ReadAllText(OverridesPath);
            source = OverridesPath;
        }

        try
        {
            return DeserializeOverrides(json);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Ignoring invalid franchise overrides from {Source}", source);
            return null;
        }
    }

    /// <summary>
    /// Parses franchise overrides.
    /// </summary>
    /// <param name="json">The JSON text.</param>
    /// <returns>The overrides, or null.</returns>
    public static FranchiseOverrides? DeserializeOverrides(string json) => JsonSerializer.Deserialize<FranchiseOverrides>(json, _json);

    /// <summary>
    /// Replaces the current cache and writes it to disk atomically.
    /// </summary>
    /// <param name="cache">The new cache.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public Task SaveAsync(RecommenderCache cache, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SqliteCacheDatabase.Save(CachePath, cache);
        Volatile.Write(ref _current, cache);
        return Task.CompletedTask;
    }

    private RecommenderCache? Load()
    {
        try
        {
            if (!File.Exists(CachePath) && File.Exists(LegacyJsonPath))
            {
                var legacy = Deserialize(File.ReadAllText(LegacyJsonPath));
                if (legacy is not null)
                {
                    SqliteCacheDatabase.Save(CachePath, legacy);
                }

                File.Delete(LegacyJsonPath);
                return legacy;
            }

            return SqliteCacheDatabase.Load(CachePath);
        }
        catch (Exception ex) when (ex is JsonException or IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            _logger.LogError(ex, "Could not read cache {Path}; it will be rebuilt by the next refresh", CachePath);
            return null;
        }
    }
}
