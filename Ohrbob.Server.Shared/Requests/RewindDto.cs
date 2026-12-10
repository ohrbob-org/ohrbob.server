using System;
using System.Collections.Generic;

namespace Ohrbob.Server.Shared.Requests;

/// <summary>
/// Account-year-to-date listening summary for the Rewind page.
/// </summary>
public class RewindDto
{
    public DateTime PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }
    public int YearNumber { get; set; }
    public bool HasComparison { get; set; }
    public RewindStatsDto Current { get; set; } = new();
    public RewindStatsDto? Previous { get; set; }
    public List<RewindProfileStatDto> Profiles { get; set; } = new();
    public RewindPodcastStatDto? FavoritePodcast { get; set; }
    public RewindStationStatDto? FavoriteStation { get; set; }
}

public class RewindStatsDto
{
    public int ListenMinutes { get; set; }
    public int EpisodeCount { get; set; }
    public int FeedCount { get; set; }
    public int StationCount { get; set; }
    public int OwnedStationCount { get; set; }
    public int FollowedStationCount { get; set; }
}

public class RewindPodcastStatDto
{
    public string FeedId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ImageUrl { get; set; } = string.Empty;
    public int ListenMinutes { get; set; }
}

public class RewindStationStatDto
{
    public string StationId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int ListenMinutes { get; set; }
    public int FeedCount { get; set; }
    public bool IsOwned { get; set; }
}

public class RewindProfileStatDto
{
    public string ProfileId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int ListenMinutes { get; set; }
    public string? Portrait { get; set; }
    public string? Color { get; set; }
    public int HueOffset { get; set; }
}
