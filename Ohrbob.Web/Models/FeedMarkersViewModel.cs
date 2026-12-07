using Ohrbob.Server.Shared.Data;
using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Web.Models;

public class FeedMarkersViewModel
{
    public const int PageSize = 50;

    public Feed Feed { get; set; } = new();
    public List<Episode> Episodes { get; set; } = new();
    public FeedMarkersDto Markers { get; set; } = new();
    public string? SelectedEpisodeId { get; set; }
    public string? StationId { get; set; }
    public string? StationName { get; set; }
    public string? FeedColor { get; set; }
    public int InitialTake { get; set; } = PageSize;
}
