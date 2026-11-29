using System;

namespace Ohrbob.Server.Shared.Data;

/// <summary>
/// The portraits the web frontend currently hosts. Ohrbob.Web discovers the
/// folder at startup and publishes this document through the API, so the player
/// can build portrait URLs (and defaults) for player-only clients without
/// access to the web's file system.
/// </summary>
public class PortraitCatalogue
{
    /// <summary>Fixed id: the catalogue is a single document.</summary>
    public const string DocumentId = "current";

    public string Id { get; set; } = DocumentId;

    /// <summary>File names inside <c>wwwroot/images/portraits</c>, sorted ordinally.</summary>
    public string[] Portraits { get; set; } = Array.Empty<string>();

    public DateTime UpdatedAt { get; set; }
}
