using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.Recommender.Cache;
using Jellyfin.Plugin.Recommender.Library;
using Jellyfin.Plugin.Recommender.Recommendations;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Recommender.Api;

/// <summary>
/// Answers Jellyfin's own "similar items" endpoints with the recommender's picks (franchise first, then similar), so
/// native apps (Android TV, Streamyfin, mobile) show them in their "More like this" row. Registered with a lower route
/// order than Jellyfin's, and constrained to items we have data for; all other requests reach Jellyfin unchanged.
/// </summary>
[ApiController]
[Authorize]
public class SimilarItemsController : ControllerBase
{
    private const string UserIdClaim = "Jellyfin-UserId";
    private readonly CacheStore _store;
    private readonly LibraryIndex _index;
    private readonly WatchStateService _watch;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IDtoService _dtoService;

    /// <summary>
    /// Initializes a new instance of the <see cref="SimilarItemsController"/> class.
    /// </summary>
    /// <param name="store">The cache store.</param>
    /// <param name="index">The library index.</param>
    /// <param name="watch">The watch state service.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="userManager">The user manager.</param>
    /// <param name="dtoService">The DTO service.</param>
    public SimilarItemsController(CacheStore store, LibraryIndex index, WatchStateService watch, ILibraryManager libraryManager, IUserManager userManager, IDtoService dtoService)
    {
        _store = store;
        _index = index;
        _watch = watch;
        _libraryManager = libraryManager;
        _userManager = userManager;
        _dtoService = dtoService;
    }

    /// <summary>
    /// Gets similar items: the franchise first (in next-in-line order), then similar titles from outside it.
    /// </summary>
    /// <param name="itemId">The item id.</param>
    /// <param name="userId">The user id (the signed-in user is used when absent).</param>
    /// <param name="limit">The maximum number of items.</param>
    /// <param name="fields">Extra DTO fields, comma separated, as in Jellyfin's API.</param>
    /// <returns>The items.</returns>
    [HttpGet("Items/{itemId:recommenderitem}/Similar", Order = -100)]
    [HttpGet("Movies/{itemId:recommenderitem}/Similar", Order = -100)]
    [HttpGet("Shows/{itemId:recommenderitem}/Similar", Order = -100)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<QueryResult<BaseItemDto>> GetSimilarItems(
        [FromRoute] Guid itemId,
        [FromQuery] Guid? userId,
        [FromQuery] int? limit,
        [FromQuery] string? fields)
    {
        var claim = User.Claims.FirstOrDefault(c => c.Type == UserIdClaim)?.Value;
        // API-key requests carry an empty user id, and GetUserById throws on Guid.Empty.
        var user = Guid.TryParse(claim, out var claimId) && claimId != Guid.Empty ? _userManager.GetUserById(claimId) : null;
        user ??= userId is Guid u && u != Guid.Empty ? _userManager.GetUserById(u) : null; // API-key callers may pass userId
        var key = LibraryIndex.KeyOf(_libraryManager.GetItemById(itemId));
        if (user is null || key is null)
        {
            return new QueryResult<BaseItemDto>(0, 0, []);
        }

        var snap = _index.Get();
        var states = _watch.Get(user).States;
        var rows = DetailRowsBuilder.Build(_store.Current, key, snap.Keys, k => states.GetValueOrDefault(k), DateTime.UtcNow);
        var items = rows.FranchiseKeys.Concat(rows.SimilarKeys)
            .Distinct(StringComparer.Ordinal)
            .Select(k => snap.ByKey.GetValueOrDefault(k))
            .OfType<BaseItem>()
            .Where(i => i.IsVisible(user))
            .Take(Math.Clamp(limit ?? 24, 1, 100))
            .ToList();

        var options = new DtoOptions { EnableUserData = true };
        var extra = (fields ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(f => Enum.TryParse<ItemFields>(f, true, out var field) ? field : (ItemFields?)null)
            .OfType<ItemFields>()
            .ToArray();
        if (extra.Length > 0)
        {
            options.Fields = extra;
        }

        var dtos = _dtoService.GetBaseItemDtos(items, options, user);
        return new QueryResult<BaseItemDto>(0, dtos.Count, dtos);
    }
}
