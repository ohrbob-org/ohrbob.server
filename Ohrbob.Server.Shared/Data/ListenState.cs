using System;

namespace Ohrbob.Server.Shared.Data;

public class ListenState : DbEntry
{
    public string UserId { get; set; } = string.Empty;
    public string EpisodeId { get; set; } = string.Empty;
    public string StationId { get; set; } = string.Empty;
    public bool IsListened { get; set; }
    public int PositionSeconds { get; set; }

    /// <summary>
    /// When the player last reported this playhead. Used to measure real listening
    /// time between heartbeats for the Rewind. Null for states that predate it.
    /// </summary>
    public DateTime? LastPlaybackReportAt { get; set; }
}