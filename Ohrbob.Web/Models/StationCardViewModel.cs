using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Web.Models;

/// <summary>One Listen station card. The partial is shared by the Listen grid and the component demo.</summary>
public enum StationCardVariant
{
    Listen,
    Manage
}

public class StationCardViewModel
{
    public StationCardVariant Variant { get; init; } = StationCardVariant.Listen;

    public StationWithFeedsDto Station { get; init; } = new();

    public bool IsActive { get; init; }

    public bool IsSubscribed { get; init; }
}
