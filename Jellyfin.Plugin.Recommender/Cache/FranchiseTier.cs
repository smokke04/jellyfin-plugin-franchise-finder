using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.Recommender.Cache;

/// <summary>
/// Position of a title inside its franchise.
/// </summary>
public enum FranchiseTier
{
    /// <summary>Core entries (the franchise's own collection, e.g. the Star Wars saga).</summary>
    Main = 0,

    /// <summary>Other films and series.</summary>
    SpinOff = 1,

    /// <summary>Lego, parodies, specials: always last.</summary>
    Extra = 2,
}
