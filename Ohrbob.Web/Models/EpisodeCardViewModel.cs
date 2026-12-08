using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Web.Models;

/// <summary>One playlist row (episode card) with the station it belongs to.</summary>
public enum EpisodeCardVariant
{
    Playlist,
    Feed
}

public class EpisodeCardViewModel
{
    public EpisodeCardVariant Variant { get; init; } = EpisodeCardVariant.Playlist;

    // Playlist variant (station editor).
    public StationWithFeedsDto? Station { get; init; }

    public EpisodePlayStateDto? Item { get; init; }

    // Feed variant (Discover feed details).
    public PodcastEpisode? FeedEpisode { get; init; }
}
