namespace Ohrbob.Server.Shared.Requests;

/// <summary>
/// Effective markers for an account and feed. The effective values are the
/// account's own override when it has one, otherwise the feed suggestion,
/// otherwise <c>null</c>. The suggestion is always reported separately so the
/// editor can show it as a reference.
/// </summary>
public class FeedMarkersDto
{
    public string FeedId { get; set; } = string.Empty;
    public string FeedUrl { get; set; } = string.Empty;
    public bool HasOverride { get; set; }
    public double? StartSeconds { get; set; }
    public double? EndOffsetSeconds { get; set; }
    public double? SuggestedStartSeconds { get; set; }
    public double? SuggestedEndOffsetSeconds { get; set; }
    public int SuggestionSampleCount { get; set; }
}

public class SaveFeedMarkersRequest
{
    public double StartSeconds { get; set; }
    public double EndOffsetSeconds { get; set; }
}
