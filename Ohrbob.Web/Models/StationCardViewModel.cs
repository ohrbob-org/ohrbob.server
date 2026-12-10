using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Web.Models;

/// <summary>One Listen station card. The partial is shared by the Listen grid and the component demo.</summary>
public enum StationCardVariant
{
    Listen,
    Manage,
    Select
}

public class StationCardViewModel
{
    public StationCardVariant Variant { get; init; } = StationCardVariant.Listen;

    public StationWithFeedsDto Station { get; init; } = new();

    public bool IsActive { get; init; }

    public bool IsSubscribed { get; init; }

    /// <summary>Whether the station is selected. Only used by <see cref="StationCardVariant.Select"/>.</summary>
    public bool IsSelected { get; init; }

    /// <summary>Form field name posted by the Select checkbox. Defaults to the profile edit contract.</summary>
    public string CheckboxName { get; init; } = "selectedStations";
}
