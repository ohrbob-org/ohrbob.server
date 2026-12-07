using System;

namespace Ohrbob.Server.Shared.Data;

/// <summary>
/// The stored "most likely" marker pair for a feed: the arithmetic mean of all
/// active <see cref="FeedMarker"/> overrides for that feed.
/// </summary>
public class FeedMarkerSuggestion : DbEntry
{
    public string FeedId { get; set; } = string.Empty;
    public string FeedUrl { get; set; } = string.Empty;
    public double StartSeconds { get; set; }
    public double EndOffsetSeconds { get; set; }
    public int SampleCount { get; set; }
    public DateTime? ComputedAt { get; set; }
}
