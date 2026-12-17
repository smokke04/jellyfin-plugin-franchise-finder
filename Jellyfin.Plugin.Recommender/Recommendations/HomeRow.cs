using System.Collections.Generic;

namespace Jellyfin.Plugin.Recommender.Recommendations;

/// <summary>
/// One home-screen row, as title keys.
/// </summary>
/// <param name="Kind">"nextup", "toppicks" or "because".</param>
/// <param name="SeedKey">For "because": the title it is based on.</param>
/// <param name="Keys">The titles.</param>
public sealed record HomeRow(string Kind, string? SeedKey, IReadOnlyList<string> Keys);
