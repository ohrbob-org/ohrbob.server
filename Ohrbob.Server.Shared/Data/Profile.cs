using System;

namespace Ohrbob.Server.Shared.Data;

#nullable enable
public class Profile : DbEntry
{

    public string AccountId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty; 
    public string StreamToken { get; set; } = string.Empty;
    public string[] AllowedStationIds { get; set; } = Array.Empty<string>();
    public string[] SubscribedStationIds { get; set; } = Array.Empty<string>();

    public string? Color { get; set; }

    /// <summary>
    /// Key of the chosen portrait (<c>portrait-001</c>…<c>portrait-100</c>), or
    /// null to use the deterministic default. See <see cref="ProfilePortraits"/>.
    /// </summary>
    public string? Portrait { get; set; }

    public string? LastActiveStationId { get; set; }
    public string? LastActiveEpisodeId { get; set; }
}
#nullable disable