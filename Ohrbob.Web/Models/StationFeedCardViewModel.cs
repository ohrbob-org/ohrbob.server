using Ohrbob.Server.Shared.Data;
using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Web.Models;

/// <summary>One feed row in the station editor's rotation pane.</summary>
public class StationFeedCardViewModel
{
    public int Index { get; init; }

    public StationFeedSchedule Schedule { get; init; } = new();

    public FeedStatsDto Feed { get; init; } = new();
}
