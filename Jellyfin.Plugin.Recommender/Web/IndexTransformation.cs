using System;

namespace Jellyfin.Plugin.Recommender.Web;

/// <summary>
/// File Transformation callback: adds the rows script to jellyfin-web's index.html.
/// </summary>
public static class IndexTransformation
{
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
        return at < 0 ? html + tag : html.Insert(at, tag);
    }
}
