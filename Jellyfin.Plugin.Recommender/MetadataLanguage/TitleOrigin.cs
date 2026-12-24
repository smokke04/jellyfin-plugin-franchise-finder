using System.Collections.Generic;

namespace Jellyfin.Plugin.Recommender.MetadataLanguage;

/// <summary>
/// What the metadata language rules need to know about a TMDB title.
/// </summary>
/// <param name="OriginalLanguage">TMDB original_language ("hu").</param>
/// <param name="CastIds">TMDB person ids of the cast (movies only; empty for series).</param>
public sealed record TitleOrigin(string? OriginalLanguage, IReadOnlyCollection<int> CastIds);
