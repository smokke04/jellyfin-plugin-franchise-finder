using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Recommender.Cache;
using Jellyfin.Plugin.Recommender.MetadataLanguage;
using Jellyfin.Plugin.Recommender.Sources;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Recommender.Tasks;

/// <summary>
/// Nightly: gives the titles matching the metadata language rules their own metadata language (Hungarian),
/// locks the rules' fields (Genres) so they keep the library language, and refreshes only those items.
/// Hidden unless <see cref="Configuration.PluginConfiguration.MetadataLanguageUnlocked"/> is set.
/// </summary>
public class MetadataLanguageTask : IScheduledTask, IConfigurableScheduledTask
{
    private readonly ILibraryManager _libraryManager;
    private readonly IProviderManager _providerManager;
    private readonly IFileSystem _fileSystem;
    private readonly TmdbClient _tmdb;
    private readonly ILogger<MetadataLanguageTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="MetadataLanguageTask"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="providerManager">The provider manager.</param>
    /// <param name="fileSystem">The file system.</param>
    /// <param name="tmdb">The TMDB client.</param>
    /// <param name="logger">The logger.</param>
    public MetadataLanguageTask(ILibraryManager libraryManager, IProviderManager providerManager, IFileSystem fileSystem, TmdbClient tmdb, ILogger<MetadataLanguageTask> logger)
    {
        _libraryManager = libraryManager;
        _providerManager = providerManager;
        _fileSystem = fileSystem;
        _tmdb = tmdb;
        _logger = logger;
    }

    /// <summary>Gets the path of the last run's report (shown on the settings page).</summary>
    public static string ReportPath => Path.Combine(CacheStore.DataFolder, "metadata-language-report.txt");

    /// <inheritdoc />
    public string Name => "Apply metadata language rules";

    /// <inheritdoc />
    public string Key => "RecommenderMetadataLanguage";

    /// <inheritdoc />
    public string Description => "Gives titles matching the metadata language rules their own metadata language and refreshes them.";

    /// <inheritdoc />
    public string Category => "Franchise Finder";

    /// <inheritdoc />
    public bool IsHidden => Plugin.Instance?.Configuration.MetadataLanguageUnlocked != true;

    /// <inheritdoc />
    public bool IsEnabled => true;

    /// <inheritdoc />
    public bool IsLogged => true;

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        return [new TaskTriggerInfo { Type = TaskTriggerInfoType.DailyTrigger, TimeOfDayTicks = TimeSpan.FromHours(4).Ticks }];
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var config = Plugin.Instance?.Configuration;
        if (config is null || !config.MetadataLanguageUnlocked)
        {
            return;
        }

        var report = new StringBuilder();
        report.Append(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm}  {(config.MetadataLanguageApply ? "apply" : "report only")}\n");
        try
        {
            await RunAsync(config, report, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (FormatException e)
        {
            report.Append("\nerror: ").Append(e.Message).Append('\n');
        }
        finally
        {
            var text = report.ToString();
            _logger.LogInformation("Metadata language rules:\n{Report}", text);
            Directory.CreateDirectory(CacheStore.DataFolder);
            await File.WriteAllTextAsync(ReportPath, text, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static string Label(BaseItem item)
    {
        var y = item.ProductionYear;
        return y is { } year && !item.Name.Contains($"({year})", StringComparison.Ordinal) ? $"{item.Name} ({year})" : item.Name;
    }

    private static string Kind(BaseItem item) => item is Movie ? "Movie " : "Series";

    private async Task RunAsync(Configuration.PluginConfiguration config, StringBuilder report, IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(config.MetadataLanguageRulesJson))
        {
            throw new FormatException("no rules set");
        }

        var rules = MetadataLanguageRules.Parse(config.MetadataLanguageRulesJson);
        var lockFields = rules.LockFields
            .Select(n => Enum.TryParse<MetadataField>(n, true, out var f) ? f : throw new FormatException("unknown lock field: " + n))
            .ToList();
        var apiKey = config.TmdbApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new FormatException("no TMDB API key set");
        }

        var items = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
            Recursive = true,
            IsVirtualItem = false,
        })
            .OrderBy(i => i is Movie ? 0 : 1)
            .ThenBy(i => i.SortName ?? i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var todo = new List<(BaseItem Item, string? Key, string Why)>();
        var already = new List<(BaseItem Item, string Why)>();
        var stale = new List<BaseItem>();
        var noId = 0;
        for (var n = 0; n < items.Count; n++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress.Report(90.0 * n / items.Count);
            var item = items[n];
            var tmdbId = item.GetProviderId(MetadataProvider.Tmdb);
            var key = string.IsNullOrEmpty(tmdbId) ? null : (item is Movie ? "movie:" : "tv:") + tmdbId;
            noId += key is null ? 1 : 0;
            var why = await rules.ReasonAsync(item.Name, key, k => _tmdb.GetOriginAsync(k, apiKey, cancellationToken)).ConfigureAwait(false);
            var isSet = string.Equals(item.PreferredMetadataLanguage, rules.Language, StringComparison.OrdinalIgnoreCase);
            if (why is null)
            {
                if (isSet)
                {
                    stale.Add(item); // reported, not changed back automatically
                }

                continue;
            }

            if (isSet
                && string.Equals(item.PreferredMetadataCountryCode, rules.Country, StringComparison.OrdinalIgnoreCase)
                && lockFields.All(f => item.LockedFields.Contains(f)))
            {
                already.Add((item, why));
            }
            else
            {
                todo.Add((item, key, why));
            }
        }

        report.Append(CultureInfo.InvariantCulture, $"{items.Count} movies/series, {noId} without TMDB id\n");
        report.Append(CultureInfo.InvariantCulture, $"\nalready {rules.Language}/{rules.Country}, skipped: {already.Count}\n");
        foreach (var (item, why) in already)
        {
            report.Append(CultureInfo.InvariantCulture, $"  {Kind(item)} {Label(item)}  [{why}]\n");
        }

        if (stale.Count > 0)
        {
            report.Append(CultureInfo.InvariantCulture, $"\nset to {rules.Language} but no longer matching (left as is): {stale.Count}\n");
            foreach (var item in stale)
            {
                report.Append(CultureInfo.InvariantCulture, $"  {Kind(item)} {Label(item)}\n");
            }
        }

        report.Append(CultureInfo.InvariantCulture, $"\n{(config.MetadataLanguageApply ? "changing" : "would change")}: {todo.Count}\n");
        foreach (var (item, key, why) in todo)
        {
            var locked = item.IsLocked ? "  (item metadata is locked: text will not refresh)" : string.Empty;
            report.Append(CultureInfo.InvariantCulture, $"  {Kind(item)} {Label(item)}  {key ?? "no tmdb id"}  [{why}]{locked}\n");
        }

        if (todo.Count == 0)
        {
            report.Append("\nno new titles\n");
            return;
        }

        if (!config.MetadataLanguageApply)
        {
            report.Append("\nreport only: nothing changed\n");
            return;
        }

        if (todo.Count > config.MetadataLanguageMaxChanges)
        {
            report.Append(CultureInfo.InvariantCulture, $"\n{todo.Count} changes > max {config.MetadataLanguageMaxChanges}; aborting, nothing changed\n");
            return;
        }

        report.Append('\n');
        foreach (var (item, _, _) in todo)
        {
            item.PreferredMetadataLanguage = rules.Language;
            item.PreferredMetadataCountryCode = rules.Country;
            item.LockedFields = item.LockedFields.Union(lockFields).ToArray();
            await item.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, cancellationToken).ConfigureAwait(false);

            // Same as the dashboard's "Replace all metadata" refresh, keeping the existing images.
            _providerManager.QueueRefresh(
                item.Id,
                new MetadataRefreshOptions(new DirectoryService(_fileSystem))
                {
                    MetadataRefreshMode = MetadataRefreshMode.FullRefresh,
                    ImageRefreshMode = MetadataRefreshMode.Default,
                    ReplaceAllMetadata = true,
                    ReplaceAllImages = false,
                    RegenerateTrickplay = false,
                    ForceSave = true,
                    RemoveOldMetadata = true,
                    IsAutomated = false,
                },
                RefreshPriority.High);
            report.Append(CultureInfo.InvariantCulture, $"  set + refresh queued: {Label(item)}  (locked: {string.Join(", ", item.LockedFields)})\n");
        }

        report.Append(CultureInfo.InvariantCulture, $"\ndone: {todo.Count} items set to {rules.Language}/{rules.Country}; Jellyfin refreshes them in the background\n");
        progress.Report(100);
    }
}
