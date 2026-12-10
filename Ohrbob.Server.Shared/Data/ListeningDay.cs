using System;
using System.Collections.Generic;

namespace Ohrbob.Server.Shared.Data;

/// <summary>
/// Daily listening rollup used by the Rewind. One document per account, profile and
/// UTC day. Playback seconds are accumulated from the player's status heartbeat; the
/// per-episode dictionaries let the Rewind apply its counting threshold and attribute
/// episodes to their feed and station at read time.
/// </summary>
public class ListeningDay : DbEntry
{
    public string AccountId { get; set; } = string.Empty;
    public string ProfileId { get; set; } = string.Empty;
    public DateTime Day { get; set; }
    public long ListenSeconds { get; set; }

    /// <summary>Episode id → accumulated playback seconds on this day.</summary>
    public Dictionary<string, int> EpisodeSeconds { get; set; } = new();

    /// <summary>Episode id → feed id, used to count distinct feeds.</summary>
    public Dictionary<string, string> EpisodeFeeds { get; set; } = new();

    /// <summary>Episode id → station id, used to count distinct stations.</summary>
    public Dictionary<string, string> EpisodeStations { get; set; } = new();
}
