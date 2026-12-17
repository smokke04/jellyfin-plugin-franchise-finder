using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.Recommender.Cache;

/// <summary>
/// A franchise member.
/// </summary>
/// <param name="Key">The title key.</param>
/// <param name="Tier">The tier.</param>
public sealed record FranchiseMember(string Key, FranchiseTier Tier);
