using Ohrbob.Server.Shared.Requests;

namespace Ohrbob.Web.Models;

public class RewindViewModel
{
    public string AccountName { get; set; } = string.Empty;
    public string ActiveProfileName { get; set; } = string.Empty;
    public RewindDto Stats { get; set; } = new();
    public RewindProfileStatDto? TopProfile { get; set; }
    public string AccentColor { get; set; } = "#f97316";
    public int ActiveProfileHue { get; set; }
    public StationCardViewModel? FavoriteStationCard { get; set; }

    public bool IsEmpty =>
        Stats.Current.ListenMinutes == 0 &&
        Stats.Current.EpisodeCount == 0 &&
        Stats.Current.FeedCount == 0 &&
        Stats.Current.StationCount == 0;
}
