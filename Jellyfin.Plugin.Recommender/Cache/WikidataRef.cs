using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.Recommender.Cache;

/// <summary>
/// A Wikidata item reference.
/// </summary>
/// <param name="Qid">The QID, e.g. Q462.</param>
/// <param name="Label">The English label (may equal the QID when there is none).</param>
public sealed record WikidataRef(string Qid, string Label);
