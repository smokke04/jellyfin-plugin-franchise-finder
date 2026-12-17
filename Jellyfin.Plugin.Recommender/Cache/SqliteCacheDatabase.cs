using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Jellyfin.Plugin.Recommender.Cache;

/// <summary>
/// Persists the cache in a SQLite file: one row per title, collection, Wikidata link and franchise, so the nightly
/// refresh can be incremental and the store scales with the library.
/// </summary>
public static class SqliteCacheDatabase
{
    /// <summary>The schema version.</summary>
    public const int SchemaVersion = 1;

    private static readonly JsonSerializerOptions _json = new() { PropertyNameCaseInsensitive = true };

    private static readonly string[] _schema =
    [
        "CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT NOT NULL)",
        "CREATE TABLE IF NOT EXISTS titles (key TEXT PRIMARY KEY, fetched_at TEXT NOT NULL, json TEXT NOT NULL)",
        "CREATE TABLE IF NOT EXISTS collections (id INTEGER PRIMARY KEY, json TEXT NOT NULL)",
        "CREATE TABLE IF NOT EXISTS wikidata (key TEXT PRIMARY KEY, json TEXT NOT NULL)",
        "CREATE TABLE IF NOT EXISTS wikidata_values (qid TEXT PRIMARY KEY, json TEXT NOT NULL)",
        "CREATE TABLE IF NOT EXISTS franchises (id TEXT PRIMARY KEY, position INTEGER NOT NULL, json TEXT NOT NULL)",
    ];

    /// <summary>
    /// Loads the cache, or null when the database doesn't exist yet.
    /// </summary>
    /// <param name="path">The database file.</param>
    /// <returns>The cache, or null.</returns>
    public static RecommenderCache? Load(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        using var db = Open(path);
        var meta = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in Rows(db, "SELECT key, value FROM meta"))
        {
            meta[k] = v;
        }

        var titles = new Dictionary<string, CachedTitle>(StringComparer.Ordinal);
        foreach (var (k, json) in Rows(db, "SELECT key, json FROM titles"))
        {
            titles[k] = Parse<CachedTitle>(json);
        }

        var collections = new Dictionary<int, TmdbCollectionInfo>();
        foreach (var (k, json) in Rows(db, "SELECT id, json FROM collections"))
        {
            collections[int.Parse(k, CultureInfo.InvariantCulture)] = Parse<TmdbCollectionInfo>(json);
        }

        var wikidata = new Dictionary<string, WikidataLinks>(StringComparer.Ordinal);
        foreach (var (k, json) in Rows(db, "SELECT key, json FROM wikidata"))
        {
            wikidata[k] = Parse<WikidataLinks>(json);
        }

        var values = new Dictionary<string, WikidataValue>(StringComparer.Ordinal);
        foreach (var (k, json) in Rows(db, "SELECT qid, json FROM wikidata_values"))
        {
            values[k] = Parse<WikidataValue>(json);
        }

        var franchises = new List<Franchise>();
        foreach (var (_, json) in Rows(db, "SELECT id, json FROM franchises ORDER BY position"))
        {
            franchises.Add(Parse<Franchise>(json));
        }

        return new RecommenderCache
        {
            RefreshedAt = meta.TryGetValue("refreshed_at", out var r) ? DateTime.Parse(r, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind) : default,
            Titles = titles,
            Collections = collections,
            Wikidata = wikidata,
            WikidataValues = values,
            Franchises = franchises,
        };
    }

    /// <summary>
    /// Replaces the stored cache in one transaction.
    /// </summary>
    /// <param name="path">The database file.</param>
    /// <param name="cache">The cache.</param>
    public static void Save(string path, RecommenderCache cache)
    {
        ArgumentNullException.ThrowIfNull(cache);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var db = Open(path);
        using var tx = db.BeginTransaction();
        foreach (var table in new[] { "meta", "titles", "collections", "wikidata", "wikidata_values", "franchises" })
        {
            Exec(db, tx, "DELETE FROM " + table);
        }

        Exec(db, tx, "INSERT INTO meta VALUES ('schema_version', $a)", SchemaVersion.ToString(CultureInfo.InvariantCulture));
        Exec(db, tx, "INSERT INTO meta VALUES ('refreshed_at', $a)", cache.RefreshedAt.ToString("O", CultureInfo.InvariantCulture));
        foreach (var t in cache.Titles.Values)
        {
            Exec(db, tx, "INSERT INTO titles VALUES ($a, $b, $c)", t.Key, t.FetchedAt.ToString("O", CultureInfo.InvariantCulture), JsonSerializer.Serialize(t));
        }

        foreach (var c in cache.Collections.Values)
        {
            Exec(db, tx, "INSERT INTO collections VALUES ($a, $b)", c.Id, JsonSerializer.Serialize(c));
        }

        foreach (var (k, w) in cache.Wikidata)
        {
            Exec(db, tx, "INSERT INTO wikidata VALUES ($a, $b)", k, JsonSerializer.Serialize(w));
        }

        foreach (var (k, v) in cache.WikidataValues)
        {
            Exec(db, tx, "INSERT INTO wikidata_values VALUES ($a, $b)", k, JsonSerializer.Serialize(v));
        }

        for (var i = 0; i < cache.Franchises.Count; i++)
        {
            Exec(db, tx, "INSERT INTO franchises VALUES ($a, $b, $c)", cache.Franchises[i].Id, i, JsonSerializer.Serialize(cache.Franchises[i]));
        }

        tx.Commit();
    }

    private static SqliteConnection Open(string path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        foreach (var sql in _schema)
        {
            Exec(db, null, sql);
        }

        return db;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Only constant SQL from this class; values are parameters.")]
    private static void Exec(SqliteConnection db, SqliteTransaction? tx, string sql, params object[] args)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++)
        {
            cmd.Parameters.AddWithValue("$" + (char)('a' + i), args[i]);
        }

        cmd.ExecuteNonQuery();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities", Justification = "Only constant SQL from this class; values are parameters.")]
    private static List<(string Key, string Value)> Rows(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        using var reader = cmd.ExecuteReader();
        var rows = new List<(string Key, string Value)>();
        while (reader.Read())
        {
            rows.Add((Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture)!, reader.GetString(1)));
        }

        return rows;
    }

    private static T Parse<T>(string json) => JsonSerializer.Deserialize<T>(json, _json) ?? throw new JsonException("Empty row in recommender cache");
}
