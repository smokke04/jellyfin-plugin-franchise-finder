using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.Recommender.MetadataLanguage;

/// <summary>
/// Which titles get a per-item metadata language (for example Hungarian) while the library default stays English.
/// JSON format: {"language": "hu", "country": "HU", "languages": ["hu"], "lock_fields": ["Genres"],
/// "people": {"18841": "Bud Spencer"}, "include": {"movie:7229": "note"}, "exclude": {"name:Exact title": "note"}}.
/// Include and exclude keys are "movie:&lt;tmdb id&gt;", "tv:&lt;tmdb id&gt;" or "name:&lt;exact title&gt;".
/// Production country is ignored on purpose (Hungarian co-productions in English).
/// </summary>
public sealed class MetadataLanguageRules
{
    private MetadataLanguageRules(
        string language,
        string country,
        HashSet<string> languages,
        Dictionary<int, string> people,
        HashSet<string> include,
        HashSet<string> exclude,
        IReadOnlyList<string> lockFields)
    {
        Language = language;
        Country = country;
        Languages = languages;
        People = people;
        Include = include;
        Exclude = exclude;
        LockFields = lockFields;
    }

    /// <summary>Gets the metadata language set on matching items ("hu").</summary>
    public string Language { get; }

    /// <summary>Gets the metadata country set on matching items ("HU").</summary>
    public string Country { get; }

    /// <summary>Gets the TMDB original languages that match.</summary>
    public IReadOnlySet<string> Languages { get; }

    /// <summary>Gets the TMDB people whose movies match, by id.</summary>
    public IReadOnlyDictionary<int, string> People { get; }

    /// <summary>Gets the keys that always match.</summary>
    public IReadOnlySet<string> Include { get; }

    /// <summary>Gets the keys that never match.</summary>
    public IReadOnlySet<string> Exclude { get; }

    /// <summary>Gets the Jellyfin field names (MetadataField) locked before the refresh so they keep the library language (Genres).</summary>
    public IReadOnlyList<string> LockFields { get; }

    /// <summary>
    /// Parses the rules.
    /// </summary>
    /// <param name="json">The rules JSON.</param>
    /// <returns>The rules.</returns>
    /// <exception cref="FormatException">The JSON is invalid.</exception>
    public static MetadataLanguageRules Parse(string json)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException e)
        {
            throw new FormatException("rules are not valid JSON: " + e.Message, e);
        }

        using (doc)
        {
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("rules must be a JSON object");
            }

            var language = Str(r, "language") ?? "hu";
            var people = new Dictionary<int, string>();
            foreach (var (id, name) in Keys(r, "people"))
            {
                if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var personId))
                {
                    throw new FormatException("people keys must be TMDB person ids: " + id);
                }

                people[personId] = name;
            }

            return new MetadataLanguageRules(
                language.ToLowerInvariant(),
                (Str(r, "country") ?? "HU").ToUpperInvariant(),
                new HashSet<string>(Strings(r, "languages") ?? [language], StringComparer.OrdinalIgnoreCase),
                people,
                Keys(r, "include").Select(k => k.Key).ToHashSet(StringComparer.Ordinal),
                Keys(r, "exclude").Select(k => k.Key).ToHashSet(StringComparer.Ordinal),
                Strings(r, "lock_fields") ?? ["Genres"]);
        }
    }

    /// <summary>
    /// Decides why a title should get the rules' language.
    /// </summary>
    /// <param name="name">The Jellyfin title.</param>
    /// <param name="key">"movie:&lt;id&gt;", "tv:&lt;id&gt;", or null without a TMDB id.</param>
    /// <param name="fetch">Looks the key up on TMDB; null when TMDB doesn't know it.</param>
    /// <returns>The reason, or null when the title doesn't match.</returns>
    public async Task<string?> ReasonAsync(string name, string? key, Func<string, Task<TitleOrigin?>> fetch)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        var nameKey = "name:" + name;
        if (Exclude.Contains(nameKey) || (key is not null && Exclude.Contains(key)))
        {
            return null;
        }

        if (Include.Contains(nameKey) || (key is not null && Include.Contains(key)))
        {
            return "include list";
        }

        if (key is null)
        {
            return null;
        }

        var origin = await fetch(key).ConfigureAwait(false);
        if (origin is null)
        {
            return null;
        }

        if (origin.OriginalLanguage is { } lang && Languages.Contains(lang))
        {
            return "original language " + lang;
        }

        if (key.StartsWith("movie:", StringComparison.Ordinal))
        {
            var hits = origin.CastIds.Where(People.ContainsKey).Select(id => People[id]).Distinct().Order(StringComparer.Ordinal).ToList();
            if (hits.Count > 0)
            {
                return "cast: " + string.Join(", ", hits);
            }
        }

        return null;
    }

    private static string? Str(JsonElement e, string property)
        => e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static List<string>? Strings(JsonElement e, string property)
        => e.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : null;

    // Objects map keys to notes; plain arrays of keys are accepted too.
    private static IEnumerable<(string Key, string Note)> Keys(JsonElement e, string property)
    {
        if (!e.TryGetProperty(property, out var v))
        {
            return [];
        }

        return v.ValueKind switch
        {
            JsonValueKind.Object => v.EnumerateObject().Select(p => (p.Name, p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? string.Empty : string.Empty)).ToList(),
            JsonValueKind.Array => v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => (x.GetString()!, string.Empty)).ToList(),
            _ => [],
        };
    }
}
