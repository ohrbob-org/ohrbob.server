using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Web.Models;

/// <summary>One playlist row (episode card) with the station it belongs to.</summary>
public class EpisodeCardViewModel
{
    public StationWithFeedsDto Station { get; init; } = new();

    public EpisodePlayStateDto Item { get; init; } = new();
}
