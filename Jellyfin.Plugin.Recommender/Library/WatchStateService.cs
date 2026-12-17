using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.Recommender.Recommendations;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.Recommender.Library;

/// <summary>
/// Per-user watch state, favourites and next episodes for every library movie and series, cached briefly.
/// </summary>
public sealed class WatchStateService
{
    /// <summary>A series last watched longer ago than this no longer counts as in progress (Next Up has a similar cutoff).</summary>
    public static readonly TimeSpan SeriesInProgressWindow = TimeSpan.FromDays(365);

    private static readonly TimeSpan _maxAge = TimeSpan.FromMinutes(1);
    private readonly LibraryIndex _index;
    private readonly IUserDataManager _userDataManager;
    private readonly ConcurrentDictionary<Guid, (DateTime At, UserLibraryState State)> _cache = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="WatchStateService"/> class.
    /// </summary>
    /// <param name="index">The library index.</param>
    /// <param name="userDataManager">The user data manager.</param>
    public WatchStateService(LibraryIndex index, IUserDataManager userDataManager)
    {
        _index = index;
        _userDataManager = userDataManager;
    }

    /// <summary>
    /// Gets the user's state.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <returns>The state.</returns>
    public UserLibraryState Get(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (_cache.TryGetValue(user.Id, out var c) && DateTime.UtcNow - c.At < _maxAge)
        {
            return c.State;
        }

        var state = Compute(user);
        _cache[user.Id] = (DateTime.UtcNow, state);
        return state;
    }

    private UserLibraryState Compute(User user)
    {
        var snap = _index.Get();
        var states = new Dictionary<string, WatchState>(StringComparer.Ordinal);
        var favourites = new HashSet<string>(StringComparer.Ordinal);
        var nextEpisode = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var titles = snap.ByKey.ToList();
        var data = _userDataManager.GetUserDataBatch(titles.Select(kv => kv.Value).ToList(), user);
        var seriesKeys = new Dictionary<Guid, string>();
        foreach (var (key, item) in titles)
        {
            data.TryGetValue(item.Id, out var d);
            if (d?.IsFavorite == true)
            {
                favourites.Add(key);
            }

            if (item is Series)
            {
                seriesKeys[item.Id] = key;
                continue;
            }

            if (d is not null && (d.Played || d.LastPlayedDate is not null || d.PlaybackPositionTicks > 0))
            {
                states[key] = new WatchState(d.Played, !d.Played && d.PlaybackPositionTicks > 0, d.LastPlayedDate);
            }
        }

        // Series: from their episodes. All played = played; some played recently = in progress (it is in Next Up).
        var episodes = snap.Episodes.Where(e => seriesKeys.ContainsKey(e.SeriesId)).ToList();
        var epData = _userDataManager.GetUserDataBatch(episodes.Cast<BaseItem>().ToList(), user);
        foreach (var group in episodes.GroupBy(e => e.SeriesId))
        {
            var key = seriesKeys[group.Key];
            var ordered = group
                .Where(e => (e.ParentIndexNumber ?? 1) > 0) // no specials
                .OrderBy(e => e.ParentIndexNumber ?? 1)
                .ThenBy(e => e.IndexNumber ?? int.MaxValue)
                .ToList();
            var played = 0;
            DateTime? last = null;
            Guid? next = null;
            foreach (var e in ordered)
            {
                epData.TryGetValue(e.Id, out var d);
                if (d?.Played == true)
                {
                    played++;
                }
                else
                {
                    next ??= e.Id;
                }

                if (d?.LastPlayedDate is DateTime lp && (last is null || lp > last))
                {
                    last = lp;
                }
            }

            nextEpisode[key] = next ?? ordered.FirstOrDefault()?.Id ?? Guid.Empty;
            if (played == 0 && last is null)
            {
                continue;
            }

            var all = played == ordered.Count;
            var inProgress = !all && last is DateTime l && DateTime.UtcNow - l < SeriesInProgressWindow;
            states[key] = new WatchState(all, inProgress, last);
        }

        return new UserLibraryState(states, favourites, nextEpisode);
    }
}
