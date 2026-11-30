using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Web.Models;

/// <summary>One page of playlist rows plus the feed metadata needed to render them.</summary>
public class PlaylistItemsViewModel
{
    public StationWithFeedsDto Station { get; set; } = new();
    public List<EpisodePlayStateDto> Items { get; set; } = new();
}
