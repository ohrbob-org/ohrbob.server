using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Web.Models;

/// <summary>A list of stations used to add a feed with one click per station.</summary>
public class StationPickerViewModel
{
    public string FeedUrl { get; init; } = string.Empty;

    public string FeedTitle { get; init; } = string.Empty;

    public IReadOnlyList<StationWithFeedsDto> Stations { get; init; } = Array.Empty<StationWithFeedsDto>();
}
