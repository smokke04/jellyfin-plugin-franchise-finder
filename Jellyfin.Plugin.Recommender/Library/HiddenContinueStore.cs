using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Jellyfin.Plugin.Recommender.Cache;

namespace Jellyfin.Plugin.Recommender.Library;

/// <summary>
/// Per-user "removed from Continue Watching" marks (the red ✕). Keyed by movie id or series id with the time it was
/// hidden; an entry stays hidden until it is watched again after that time. Watch progress is never changed.
/// </summary>
public sealed class HiddenContinueStore
{
    private readonly object _lock = new();
    private Dictionary<Guid, Dictionary<Guid, DateTime>>? _data;

    private static string FilePath => Path.Combine(CacheStore.DataFolder, "hidden-continue.json");

    /// <summary>
    /// Hides a movie or series for a user.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="id">The movie id or series id.</param>
    public void Hide(Guid userId, Guid id)
    {
        lock (_lock)
        {
            var data = Load();
            if (!data.TryGetValue(userId, out var mine))
            {
                mine = [];
                data[userId] = mine;
            }

            mine[id] = DateTime.UtcNow;
            Directory.CreateDirectory(CacheStore.DataFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(data));
        }
    }

    /// <summary>
    /// Gets when a movie or series was hidden by the user, if it was.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <returns>Hidden ids and when.</returns>
    public IReadOnlyDictionary<Guid, DateTime> Get(Guid userId)
    {
        lock (_lock)
        {
            return Load().TryGetValue(userId, out var mine) ? new Dictionary<Guid, DateTime>(mine) : new Dictionary<Guid, DateTime>();
        }
    }

    private Dictionary<Guid, Dictionary<Guid, DateTime>> Load()
    {
        if (_data is null)
        {
            try
            {
                _data = File.Exists(FilePath) ? JsonSerializer.Deserialize<Dictionary<Guid, Dictionary<Guid, DateTime>>>(File.ReadAllText(FilePath)) : null;
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                _data = null;
            }

            _data ??= [];
        }

        return _data;
    }
}
