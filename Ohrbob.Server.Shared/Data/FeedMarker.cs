using System;

namespace Ohrbob.Server.Shared.Data;

/// <summary>
/// One account's marker pair for a feed. The start marker is measured from the
/// beginning of an episode, the end marker backwards from its end, so the same
/// pair applies to episodes of different lengths.
/// </summary>
public class FeedMarker : DbEntry
{
    public string FeedId { get; set; } = string.Empty;
    public string FeedUrl { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public double StartSeconds { get; set; }
    public double EndOffsetSeconds { get; set; }
}
