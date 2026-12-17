namespace Jellyfin.Plugin.Recommender.Api;

/// <summary>
/// The signed-in user's recommender settings.
/// </summary>
public sealed class UserSettingsDto
{
    /// <summary>Gets or sets a value indicating whether "next in your franchises" is shown.</summary>
    public bool NextUp { get; set; } = true;
}
