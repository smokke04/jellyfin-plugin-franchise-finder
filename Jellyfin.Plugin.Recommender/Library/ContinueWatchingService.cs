using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.TV;
using MediaBrowser.Model.Querying;

namespace Jellyfin.Plugin.Recommender.Library;

/// <summary>
/// One "Continue Watching" row: Jellyfin's own Continue Watching (partly watched) and Next Up (next episode),
/// merged and ordered by when each was last watched, one card per series.
/// </summary>
public sealed class ContinueWatchingService
{
    /// <summary>Maximum cards in the row.</summary>
    public const int MaxItems = 24;

    /// <summary>Like Jellyfin's default "max days in Next Up".</summary>
    public static readonly TimeSpan NextUpCutoff = TimeSpan.FromDays(365);

    private readonly ILibraryManager _libraryManager;
    private readonly ITVSeriesManager _tvSeriesManager;
    private readonly IUserDataManager _userDataManager;
    private readonly HiddenContinueStore _hidden;

    /// <summary>
    /// Initializes a new instance of the <see cref="ContinueWatchingService"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="tvSeriesManager">The TV series manager.</param>
    /// <param name="userDataManager">The user data manager.</param>
    /// <param name="hidden">The per-user hidden entries.</param>
    public ContinueWatchingService(ILibraryManager libraryManager, ITVSeriesManager tvSeriesManager, IUserDataManager userDataManager, HiddenContinueStore hidden)
    {
        _hidden = hidden;
        _libraryManager = libraryManager;
        _tvSeriesManager = tvSeriesManager;
        _userDataManager = userDataManager;
    }

    /// <summary>
    /// Gets the row's items, most recently watched first.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="state">The user's library state (series last-watched dates).</param>
    /// <returns>The items.</returns>
    public IReadOnlyList<BaseItem> Get(User user, UserLibraryState state)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(state);
        var resume = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode],
            IsResumable = true,
            Recursive = true,
            IsVirtualItem = false,
            OrderBy = [(ItemSortBy.DatePlayed, SortOrder.Descending)],
            Limit = MaxItems,
        });
        var resumeData = _userDataManager.GetUserDataBatch(resume, user);

        var nextUp = _tvSeriesManager.GetNextUp(
            new NextUpQuery
            {
                User = user,
                Limit = MaxItems,
                NextUpDateCutoff = DateTime.UtcNow - NextUpCutoff,
                EnableResumable = false,
                EnableRewatching = false,
            },
            new DtoOptions(false)).Items;

        var entries = new List<(BaseItem Item, DateTime Last, bool Resume)>();
        foreach (var item in resume)
        {
            entries.Add((item, resumeData.TryGetValue(item.Id, out var d) ? d.LastPlayedDate ?? DateTime.MinValue : DateTime.MinValue, true));
        }

        foreach (var item in nextUp)
        {
            var key = LibraryIndex.KeyOf(item);
            var last = key is not null && state.States.TryGetValue(key, out var s) ? s.LastPlayed ?? DateTime.MinValue : DateTime.MinValue;
            entries.Add((item, last, false));
        }

        var hidden = _hidden.Get(user.Id);
        var seenSeries = new HashSet<Guid>();
        var result = new List<BaseItem>();
        foreach (var (item, last, _) in entries.OrderByDescending(e => e.Last).ThenByDescending(e => e.Resume))
        {
            // Removed with the ✕: stays hidden until watched again after that.
            if (hidden.TryGetValue(HideId(item), out var hiddenAt) && last <= hiddenAt)
            {
                continue;
            }

            if (item is Episode e && !seenSeries.Add(e.SeriesId))
            {
                continue; // one card per series; a partly watched episode wins over the next one
            }

            result.Add(item);
            if (result.Count == MaxItems)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>
    /// Gets the id an item is hidden under: its series for episodes, else itself.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The id.</returns>
    public static Guid HideId(BaseItem item) => item is Episode e ? e.SeriesId : item?.Id ?? Guid.Empty;
}
