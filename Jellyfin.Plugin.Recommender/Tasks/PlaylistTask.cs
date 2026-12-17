using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.Recommender.Cache;
using Jellyfin.Plugin.Recommender.Library;
using Jellyfin.Plugin.Recommender.Recommendations;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Playlists;
using MediaBrowser.Model.Playlists;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Recommender.Tasks;

/// <summary>
/// Nightly: refreshes each user's private "Recommended for you" playlist (for apps that don't show injected rows).
/// Series appear as their next episode to watch, because a playlist can't hold a whole series.
/// </summary>
public class PlaylistTask : IScheduledTask
{
    private readonly IUserManager _userManager;
    private readonly IPlaylistManager _playlistManager;
    private readonly ILibraryManager _libraryManager;
    private readonly CacheStore _store;
    private readonly LibraryIndex _index;
    private readonly WatchStateService _watch;
    private readonly ILogger<PlaylistTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaylistTask"/> class.
    /// </summary>
    /// <param name="userManager">The user manager.</param>
    /// <param name="playlistManager">The playlist manager.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="store">The cache store.</param>
    /// <param name="index">The library index.</param>
    /// <param name="watch">The watch state service.</param>
    /// <param name="logger">The logger.</param>
    public PlaylistTask(IUserManager userManager, IPlaylistManager playlistManager, ILibraryManager libraryManager, CacheStore store, LibraryIndex index, WatchStateService watch, ILogger<PlaylistTask> logger)
    {
        _userManager = userManager;
        _playlistManager = playlistManager;
        _libraryManager = libraryManager;
        _store = store;
        _index = index;
        _watch = watch;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Refresh recommendation playlists";

    /// <inheritdoc />
    public string Key => "RecommenderPlaylists";

    /// <inheritdoc />
    public string Description => "Rebuilds each user's private recommendations playlist.";

    /// <inheritdoc />
    public string Category => "Franchise Finder";

    private static string MapPath => Path.Combine(CacheStore.DataFolder, "playlists.json");

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var config = Plugin.Instance?.Configuration;
        if (config is null || !config.EnablePlaylists)
        {
            return;
        }

        var cache = _store.Current;
        if (cache.Titles.Count == 0)
        {
            _logger.LogWarning("Recommender: no recommendation data yet; run \"Refresh recommendation data\" first");
            return;
        }

        var map = LoadMap();
        var users = _userManager.GetUsers().ToList();
        var snap = _index.Get();
        for (var i = 0; i < users.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var user = users[i];
            try
            {
                var state = _watch.Get(user);
                var picks = TopPicksBuilder.Build(cache, snap.Keys, state.States, state.Favourites, DateTime.UtcNow, Math.Clamp(config.PlaylistSize, 5, 100), config.NextUpEnabledUserIds.Contains(user.Id));
                var ids = picks
                    .Select(k => snap.ByKey.GetValueOrDefault(k) switch
                    {
                        Series => state.NextEpisode.GetValueOrDefault(k),
                        BaseItem item => item.Id,
                        _ => Guid.Empty,
                    })
                    .Where(id => id != Guid.Empty)
                    .Select(_libraryManager.GetItemById)
                    .OfType<BaseItem>()
                    .Where(item => item.IsVisible(user))
                    .Select(item => item.Id)
                    .ToArray();
                map[user.Id] = await WriteAsync(user, map.GetValueOrDefault(user.Id), config.PlaylistName, ids).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Recommender: playlist for {User} failed", user.Username);
            }

            progress.Report(100.0 * (i + 1) / users.Count);
        }

        SaveMap(map);
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        return [new TaskTriggerInfo { Type = TaskTriggerInfoType.DailyTrigger, TimeOfDayTicks = TimeSpan.FromHours(4.5).Ticks }];
    }

    private async Task<Guid> WriteAsync(User user, Guid knownId, string name, Guid[] ids)
    {
        // Update in place (stable id for apps that pinned it); only our own playlist, never one the user made with the same name.
        var existing = knownId == Guid.Empty ? null : _playlistManager.GetPlaylistForUser(knownId, user.Id);
        if (existing is not null)
        {
            await _playlistManager.UpdatePlaylist(new PlaylistUpdateRequest { Id = existing.Id, UserId = user.Id, Name = name, Ids = ids }).ConfigureAwait(false);
            return existing.Id;
        }

        var created = await _playlistManager.CreatePlaylist(new PlaylistCreationRequest
        {
            Name = name,
            UserId = user.Id,
            ItemIdList = ids,
            MediaType = MediaType.Video,
            Public = false,
        }).ConfigureAwait(false);
        return Guid.Parse(created.Id);
    }

    private Dictionary<Guid, Guid> LoadMap()
    {
        try
        {
            return File.Exists(MapPath) ? JsonSerializer.Deserialize<Dictionary<Guid, Guid>>(File.ReadAllText(MapPath)) ?? [] : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            _logger.LogWarning(ex, "Recommender: could not read {Path}; playlists will be recreated", MapPath);
            return [];
        }
    }

    private static void SaveMap(Dictionary<Guid, Guid> map)
    {
        Directory.CreateDirectory(CacheStore.DataFolder);
        File.WriteAllText(MapPath, JsonSerializer.Serialize(map));
    }
}
