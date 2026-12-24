using System;
using System.Diagnostics.CodeAnalysis;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.Recommender.Configuration;

/// <summary>
/// Plugin configuration (server-wide). Per-user settings are stored separately.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets the TMDB v3 API key used by the nightly metadata refresh.
    /// </summary>
    public string TmdbApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the nightly per-user playlist is created.
    /// </summary>
    public bool EnablePlaylists { get; set; } = true;

    /// <summary>
    /// Gets or sets the name of the nightly per-user playlist.
    /// </summary>
    public string PlaylistName { get; set; } = "Recommended for you";

    /// <summary>
    /// Gets or sets the users who turned on "Next in your franchises" (off by default) on their home screen and playlist.
    /// </summary>
    [SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "XML-serialized plugin configuration")]
    public Guid[] NextUpEnabledUserIds { get; set; } = [];

    /// <summary>
    /// Gets or sets the length of the nightly playlist.
    /// </summary>
    public int PlaylistSize { get; set; } = 30;

    /// <summary>
    /// Gets or sets a value indicating whether Jellyfin's own "similar items" endpoints return the recommender's picks,
    /// so native apps (Android TV, Streamyfin, mobile) show them in their "More like this" row.
    /// </summary>
    public bool OverrideSimilarItems { get; set; } = true;

    /// <summary>
    /// Gets or sets the franchise overrides as JSON (same format as overrides.json; edited on the settings page).
    /// </summary>
    public string OverridesJson { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the metadata language rules (per-item Hungarian metadata) are available.
    /// Not on the settings page: set it in the plugin's XML configuration to show that section and the scheduled task.
    /// </summary>
    public bool MetadataLanguageUnlocked { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the nightly metadata language task changes items (off: it only reports).
    /// </summary>
    public bool MetadataLanguageApply { get; set; }

    /// <summary>
    /// Gets or sets the metadata language rules as JSON (see <see cref="MetadataLanguage.MetadataLanguageRules"/>).
    /// </summary>
    public string MetadataLanguageRulesJson { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the most items one run may change; a run that would change more changes nothing.
    /// </summary>
    public int MetadataLanguageMaxChanges { get; set; } = 30;
}
