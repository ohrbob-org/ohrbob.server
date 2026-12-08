namespace Ohrbob.Web.Models;

/// <summary>One tab in a <see cref="PanoramaViewModel"/>.</summary>
public class PanoramaTab
{
    /// <summary>DOM id of the tab button, e.g. <c>account-tab</c>.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Visible tab label, e.g. <c>account &amp; billing</c>.</summary>
    public string Label { get; init; } = string.Empty;

    /// <summary>DOM id of the pane the tab controls, e.g. <c>account-pane</c>.</summary>
    public string PaneId { get; init; } = string.Empty;

    public bool Active { get; init; }
}

/// <summary>
/// The Metro pivot tab row shared by the station editor and the account page.
/// It renders the scrollable, draggable tab header; the panorama itself is the
/// consumer's markup and is driven by <c>wwwroot/js/panorama.js</c>.
/// </summary>
public class PanoramaViewModel
{
    public string NavId { get; init; } = "pivotNav";

    public string TrackId { get; init; } = "pivotTrack";

    public string AriaLabel { get; init; } = "Sections";

    public IReadOnlyList<PanoramaTab> Tabs { get; init; } = Array.Empty<PanoramaTab>();
}
