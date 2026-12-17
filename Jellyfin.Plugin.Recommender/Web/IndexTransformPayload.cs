namespace Jellyfin.Plugin.Recommender.Web;

/// <summary>
/// What File Transformation passes to the callback: the current file contents.
/// </summary>
public sealed class IndexTransformPayload
{
    /// <summary>Gets or sets the file contents.</summary>
    public string? Contents { get; set; }
}
