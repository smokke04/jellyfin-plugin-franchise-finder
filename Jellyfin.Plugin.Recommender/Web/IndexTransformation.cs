using System;

namespace Jellyfin.Plugin.Recommender.Web;

/// <summary>
/// File Transformation callback: adds the rows script to jellyfin-web's index.html.
/// </summary>
public static class IndexTransformation
{
    /// <summary>
    /// The File Transformation key. File Transformation groups transformations by this exact string and runs only one
    /// group per file (exact name first, else the first matching regex), so it must be the same "index.html" other
    /// plugins use. As a regex it also matches JS chunks like "session-login-index-html.*.chunk.js", which is why
    /// <see cref="Transform"/> leaves anything without &lt;/body&gt; untouched.
    /// </summary>
    public const string FileNamePattern = "index.html";

    /// <summary>The marker that makes the injection idempotent.</summary>
    public const string Marker = "Recommender/ClientScript";

    /// <summary>
    /// Injects the script tag before &lt;/body&gt;.
    /// </summary>
    /// <param name="payload">The payload with the current index.html.</param>
    /// <returns>The transformed index.html.</returns>
    public static string Transform(IndexTransformPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var html = payload.Contents ?? string.Empty;
        if (html.Contains(Marker, StringComparison.Ordinal))
        {
            return html;
        }

        // index.html is served from /web/, so "../Recommender/..." also works behind a base URL.
        var version = typeof(IndexTransformation).Assembly.GetName().Version?.ToString() ?? "0";
        var tag = $"<script defer src=\"../{Marker}?v={version}\"></script>";
        var at = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return at < 0 ? html : html.Insert(at, tag); // not an HTML page: never touch it
    }
}
