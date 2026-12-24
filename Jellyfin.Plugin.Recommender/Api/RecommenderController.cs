using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mime;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.Recommender.Cache;
using Jellyfin.Plugin.Recommender.Library;
using Jellyfin.Plugin.Recommender.Recommendations;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Recommender.Api;

/// <summary>
/// Recommendation rows for jellyfin-web, plus the script that renders them.
/// </summary>
[ApiController]
[Route("Recommender")]
public class RecommenderController : ControllerBase
{
    private const string UserIdClaim = "Jellyfin-UserId";

    private static readonly DtoOptions ContinueDtoOptions = new() { Fields = [ItemFields.PrimaryImageAspectRatio], EnableUserData = true };
    private readonly CacheStore _store;
    private readonly LibraryIndex _index;
    private readonly WatchStateService _watch;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IDtoService _dtoService;
    private readonly ContinueWatchingService _continueWatching;
    private readonly HiddenContinueStore _hidden;

    /// <summary>
    /// Initializes a new instance of the <see cref="RecommenderController"/> class.
    /// </summary>
    /// <param name="store">The cache store.</param>
    /// <param name="index">The library index.</param>
    /// <param name="watch">The watch state service.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="dtoService">The DTO service.</param>
    /// <param name="continueWatching">The combined Continue Watching / Next Up service.</param>
    /// <param name="hidden">The per-user hidden Continue Watching entries.</param>
    public RecommenderController(CacheStore store, LibraryIndex index, WatchStateService watch, ILibraryManager libraryManager, IUserManager userManager, IDtoService dtoService, ContinueWatchingService continueWatching, HiddenContinueStore hidden)
    {
        _hidden = hidden;
        _continueWatching = continueWatching;
        _store = store;
        _index = index;
        _watch = watch;
        _libraryManager = libraryManager;
        _userManager = userManager;
        _dtoService = dtoService;
    }

    /// <summary>
    /// Gets the detail-page rows for an item, for the signed-in user.
    /// </summary>
    /// <param name="itemId">The item id (movie, series, season or episode).</param>
    /// <returns>The rows; empty when the item has no recommendations.</returns>
    [HttpGet("Items/{itemId}/Rows")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<RecommendationRow>> GetRows([FromRoute] Guid itemId)
    {
        var user = CurrentUser();
        if (user is null)
        {
            return Forbid();
        }

        var key = LibraryIndex.KeyOf(_libraryManager.GetItemById(itemId));
        if (key is null)
        {
            return Array.Empty<RecommendationRow>();
        }

        var snap = _index.Get();
        var states = _watch.Get(user).States;
        var rows = DetailRowsBuilder.Build(_store.Current, key, snap.Keys, k => states.GetValueOrDefault(k), DateTime.UtcNow);

        var result = new List<RecommendationRow>();
        if (rows.Franchise is not null && rows.FranchiseKeys.Count > 0)
        {
            result.Add(new RecommendationRow { Kind = "franchise", Title = "More from " + rows.Franchise.Name, CoversFranchise = true, Items = ToDtos(rows.FranchiseKeys, snap, user) });
        }

        if (rows.SimilarKeys.Count > 0)
        {
            result.Add(new RecommendationRow { Kind = "similar", Title = "More like this", CoversFranchise = rows.Franchise is not null && rows.FranchiseKeys.Count == 0, Items = ToDtos(rows.SimilarKeys, snap, user) });
        }

        return result.Where(r => r.Items.Count > 0).ToList();
    }

    /// <summary>
    /// Gets the signed-in user's home rows.
    /// </summary>
    /// <returns>The rows.</returns>
    [HttpGet("Home")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<RecommendationRow>> GetHome()
    {
        var user = CurrentUser();
        if (user is null)
        {
            return Forbid();
        }

        var snap = _index.Get();
        var state = _watch.Get(user);
        var rows = HomeRowsBuilder.Build(_store.Current, snap.Keys, state.States, state.Favourites, DateTime.UtcNow, NextUpEnabled(user.Id));
        var result = new List<RecommendationRow>();
        var continueItems = _continueWatching.Get(user, state);
        if (continueItems.Count > 0)
        {
            result.Add(new RecommendationRow { Kind = "continue", Title = "Continue Watching", Items = _dtoService.GetBaseItemDtos(continueItems, ContinueDtoOptions, user) });
        }

        return result.Concat(rows
            .Select(r => new RecommendationRow
            {
                Kind = r.Kind,
                Title = r.Kind switch
                {
                    "nextup" => "Next in your franchises",
                    "toppicks" => "Top picks for you",
                    _ => "Because you watched " + (r.SeedKey is not null && snap.ByKey.TryGetValue(r.SeedKey, out var seed) ? seed.Name : string.Empty),
                },
                Items = ToDtos(r.Keys, snap, user),
            })
            .Where(r => r.Items.Count > 0))
            .ToList();
    }

    /// <summary>
    /// Removes a movie or series from the signed-in user's Continue Watching row until it is watched again.
    /// Watch progress is not changed.
    /// </summary>
    /// <param name="itemId">The movie, episode or series id.</param>
    /// <returns>No content.</returns>
    [HttpPost("Continue/{itemId}/Hide")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public ActionResult HideFromContinue([FromRoute] Guid itemId)
    {
        var user = CurrentUser();
        var item = _libraryManager.GetItemById(itemId);
        if (user is null || item is null)
        {
            return user is null ? Forbid() : NotFound();
        }

        _hidden.Hide(user.Id, ContinueWatchingService.HideId(item));
        return NoContent();
    }

    /// <summary>
    /// Gets the signed-in user's settings.
    /// </summary>
    /// <returns>The settings.</returns>
    [HttpGet("Settings")]
    [Authorize]
    public ActionResult<UserSettingsDto> GetSettings()
    {
        var user = CurrentUser();
        return user is null ? Forbid() : new UserSettingsDto { NextUp = NextUpEnabled(user.Id) };
    }

    /// <summary>
    /// Updates the signed-in user's settings.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The saved settings.</returns>
    [HttpPost("Settings")]
    [Authorize]
    public ActionResult<UserSettingsDto> SetSettings([FromBody] UserSettingsDto settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var user = CurrentUser();
        var plugin = Plugin.Instance;
        if (user is null || plugin is null)
        {
            return Forbid();
        }

        var enabled = plugin.Configuration.NextUpEnabledUserIds.Where(id => id != user.Id);
        plugin.Configuration.NextUpEnabledUserIds = (settings.NextUp ? enabled.Append(user.Id) : enabled).ToArray();
        plugin.SaveConfiguration();
        return new UserSettingsDto { NextUp = NextUpEnabled(user.Id) };
    }

    /// <summary>
    /// Gets the last report of the metadata language task (administrators only; 404 unless unlocked).
    /// </summary>
    /// <returns>The report as plain text.</returns>
    [HttpGet("MetadataLanguage/Report")]
    [Authorize(Policy = "RequiresElevation")]
    [Produces("text/plain")]
    public ActionResult GetMetadataLanguageReport()
    {
        if (Plugin.Instance?.Configuration.MetadataLanguageUnlocked != true)
        {
            return NotFound();
        }

        var path = Tasks.MetadataLanguageTask.ReportPath;
        return Content(System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : "The task has not run yet.", "text/plain");
    }

    /// <summary>
    /// Gets the jellyfin-web script that renders the rows (injected into index.html through File Transformation).
    /// </summary>
    /// <returns>The script.</returns>
    [HttpGet("ClientScript")]
    [AllowAnonymous]
    [Produces("application/javascript")]
    public ActionResult GetClientScript()
    {
        var stream = typeof(RecommenderController).Assembly.GetManifestResourceStream("Jellyfin.Plugin.Recommender.Web.rows.js");
        return stream is null ? NotFound() : File(stream, "application/javascript");
    }

    private static bool NextUpEnabled(Guid userId) => Plugin.Instance?.Configuration.NextUpEnabledUserIds.Contains(userId) == true;

    private User? CurrentUser()
    {
        var claim = User.Claims.FirstOrDefault(c => c.Type == UserIdClaim)?.Value;
        return Guid.TryParse(claim, out var id) && id != Guid.Empty ? _userManager.GetUserById(id) : null; // empty for API keys
    }

    private IReadOnlyList<MediaBrowser.Model.Dto.BaseItemDto> ToDtos(IReadOnlyList<string> keys, LibrarySnapshot snap, User user)
    {
        var items = keys
            .Select(k => snap.ByKey.GetValueOrDefault(k))
            .OfType<BaseItem>()
            .Where(i => i.IsVisible(user)) // respects per-user library access and parental settings
            .ToList();
        var options = new DtoOptions
        {
            Fields = [ItemFields.PrimaryImageAspectRatio],
            ImageTypeLimit = 1,
            EnableUserData = true,
        };
        return _dtoService.GetBaseItemDtos(items, options, user);
    }
}
