using Ohrbob.Server.Shared.Data;
using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Web.Models;

public class FeedMarkersViewModel
{
    public Feed Feed { get; set; } = new();
    public Episode? Episode { get; set; }
    public FeedMarkersDto Markers { get; set; } = new();
    public string? StationId { get; set; }
    public string? FeedColor { get; set; }
}
