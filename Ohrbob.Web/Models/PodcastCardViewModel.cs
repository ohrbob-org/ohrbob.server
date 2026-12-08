namespace Ohrbob.Web.Models;

public enum PodcastCardVariant
{
    Discover,
    Share
}

/// <summary>A podcast/feed card: the Discover result or the share-page feed tile.</summary>
public class PodcastCardViewModel
{
    public PodcastCardVariant Variant { get; init; } = PodcastCardVariant.Discover;

    public PodcastSearchResult Feed { get; init; } = new();

    // Share variant.
    public string FeedColor { get; init; } = string.Empty;

    public bool ShowAddButton { get; init; }

    public string AddTargetId { get; init; } = string.Empty;

    public long EpisodeCount { get; init; }

    public int? EpisodesToPlay { get; init; }

    public DateTime? LastUpdated { get; init; }
}
